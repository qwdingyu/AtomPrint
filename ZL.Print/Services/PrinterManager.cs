using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ZL.Print.Contracts;
using ZL.Print.Core;
using System.Runtime.InteropServices;

namespace ZL.Print.Services
{
    /// <summary>
    /// 全局打印机生命周期与连接池管理。
    /// 核心逻辑从 WebAgent 抽离，支持所有 .NET 应用类型。
    /// </summary>
    public class PrinterManager : IDisposable
    {
        private readonly ILogger<PrinterManager> _logger;
        private readonly ConcurrentDictionary<string, PrinterRecord> _printerPool = new();
        private readonly ConcurrentDictionary<string, string> _extendedStatus = new();

        public ZL.Print.Core.Tracing.JobTracker JobTracker { get; } = new();
        public ConcurrentQueue<(string taskId, string address, string type, string protocol)> ActiveTasks { get; } = new();

        /// <summary>
        /// 日志钩子 - 允许 UI 层订阅底层物理链路的详细活动日志
        /// </summary>
        public Action<string, string, string, string?>? OnLog { get; set; }

        /// <summary>
        /// 外部状态检测器 - 允许 Sentinel 等插件注入深层状态解析逻辑
        /// 参数: Connection, ConnectionType, Protocol -> 返回: HealthSummary
        /// </summary>
        public Func<ZL.Print.Contracts.IConnection, string, string, Task<string>>? StatusInspector { get; set; }

        public PrinterManager(ILogger<PrinterManager> logger)
        {
            _logger = logger;
            // 默认启动后台清理,但不一定启动轮询(由宿主决定)
        }

        private static string NormalizeAddress(string address)
        {
            return address?.Trim() ?? string.Empty;
        }

        private static string NormalizeType(string type)
        {
            return string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();
        }

        private static string NormalizeProtocol(string protocol)
        {
            return string.IsNullOrWhiteSpace(protocol) ? "ZPL" : protocol.Trim().ToUpperInvariant();
        }

        private static string BuildPoolKey(string address, string type, string protocol)
        {
            return $"{NormalizeType(type)}|{NormalizeProtocol(protocol)}|{NormalizeAddress(address)}";
        }

        private static bool SupportsBidirectionalStatus(string type)
        {
            var normalizedType = NormalizeType(type);
            return normalizedType == "tcp" || normalizedType == "serial" || normalizedType == "com";
        }

        private static bool IsTransportFailure(Exception ex)
        {
            if (ex is IOException || ex is SocketException || ex is TimeoutException)
            {
                return true;
            }

            var inner = ex.InnerException;
            while (inner != null)
            {
                if (inner is IOException || inner is SocketException || inner is TimeoutException)
                {
                    return true;
                }

                inner = inner.InnerException;
            }

            return false;
        }

        private static (string host, int port) ParseTcpEndpoint(string address)
        {
            var endpoint = NormalizeAddress(address);
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                throw new ArgumentException("TCP address is required.");
            }

            const int defaultPort = 9100;

            // Bracketed IPv6 form: [fe80::1]:9100
            if (endpoint.StartsWith("[", StringComparison.Ordinal))
            {
                var endBracket = endpoint.IndexOf(']');
                if (endBracket <= 1)
                {
                    throw new ArgumentException($"Invalid TCP address format: '{endpoint}'.");
                }

                var host = endpoint.Substring(1, endBracket - 1);
                if (endBracket == endpoint.Length - 1)
                {
                    return (host, defaultPort);
                }

                if (endpoint[endBracket + 1] != ':')
                {
                    throw new ArgumentException($"Invalid TCP address format: '{endpoint}'.");
                }

                var portSegment = endpoint.Substring(endBracket + 2);
                if (!int.TryParse(portSegment, out var bracketedPort) || bracketedPort <= 0 || bracketedPort > 65535)
                {
                    throw new ArgumentException($"Invalid TCP port in address '{endpoint}'.");
                }

                return (host, bracketedPort);
            }

            // Unbracketed IPv6 (no explicit port)
            if (endpoint.Count(c => c == ':') > 1)
            {
                return (endpoint, defaultPort);
            }

            var separator = endpoint.LastIndexOf(':');
            if (separator <= 0)
            {
                return (endpoint, defaultPort);
            }

            if (separator == endpoint.Length - 1)
            {
                throw new ArgumentException($"Invalid TCP address format: '{endpoint}'.");
            }

            var maybePort = endpoint.Substring(separator + 1);
            if (!int.TryParse(maybePort, out var port) || port <= 0 || port > 65535)
            {
                throw new ArgumentException($"Invalid TCP port in address '{endpoint}'.");
            }

            var hostPart = endpoint.Substring(0, separator);
            if (string.IsNullOrWhiteSpace(hostPart))
            {
                throw new ArgumentException($"Invalid TCP host in address '{endpoint}'.");
            }

            return (hostPart, port);
        }

        private static (string portName, int baudRate) ParseSerialEndpoint(string address)
        {
            var endpoint = NormalizeAddress(address);
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                throw new ArgumentException("Serial address is required.");
            }

            const int defaultBaudRate = 9600;
            var separator = endpoint.LastIndexOf(':');
            if (separator <= 0 || separator == endpoint.Length - 1)
            {
                return (endpoint, defaultBaudRate);
            }

            var maybeBaud = endpoint.Substring(separator + 1);
            if (!int.TryParse(maybeBaud, out var baudRate))
            {
                return (endpoint, defaultBaudRate);
            }

            if (baudRate < 1200 || baudRate > 921600)
            {
                throw new ArgumentException($"Invalid baud rate '{baudRate}' in serial address '{endpoint}'.");
            }

            var portName = endpoint.Substring(0, separator);
            if (string.IsNullOrWhiteSpace(portName))
            {
                throw new ArgumentException($"Invalid serial port in address '{endpoint}'.");
            }

            return (portName, baudRate);
        }

        private CancellationTokenSource? _monitorCts;

        /// <summary>
        /// 启动后台健康监测与状态预热
        /// </summary>
        public void StartBackgroundMonitoring(int intervalSeconds = 30)
        {
            if (_monitorCts != null) return;
            _monitorCts = new CancellationTokenSource();
            var cts = _monitorCts;

            _ = Task.Run(async () => 
            {
                _logger.LogInformation("启动打印机后台健康监测服务 (间隔: {Interval}s)", intervalSeconds);
                while (!cts.Token.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(intervalSeconds * 1000, cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    
                    // 1. 自动裁撤闲置连接 (10分钟不活动则断开句柄)
                    CleanupIdleConnections(TimeSpan.FromMinutes(10));

                    // 2. 健康扫描
                    foreach (var record in _printerPool.Values)
                    {
                        try
                        {
                            // 直接对已知记录执行锁检查和状态更新，无需重新传入 IP/Type
                            if (await record.Lock.WaitAsync(0))
                            {
                                try {
                                    if (SupportsBidirectionalStatus(record.Type))
                                    {
                                        record.LastStatus = record.Printer.GetStatus();
                                    }
                                    else
                                    {
                                        // Driver/file transport is write-focused: avoid sending status commands that may print as garbage.
                                        record.LastStatus = record.Printer.Connection.IsOpen ? PrinterStatus.Unknown : PrinterStatus.Offline;
                                    }

                                    if (StatusInspector != null && SupportsBidirectionalStatus(record.Type))
                                    {
                                        var summary = await StatusInspector(record.Printer.Connection, record.Type, record.Protocol);
                                        if (!string.IsNullOrEmpty(summary))
                                        {
                                            UpdateExtendedStatus(record.PoolKey, summary);
                                        }
                                    }
                                } finally {
                                    record.Lock.Release();
                                }
                            }
                        }
                        catch { /* 忽略后台探测异常 */ }
                    }
                }
            }, cts.Token);
        }

        /// <summary>
        /// 在锁定的会话中执行打印机操作
        /// </summary>
        public async Task ExecuteAsync(string address, string type, string protocol, Func<Printer, Task> action, string? taskId = null)
        {
            var normalizedAddress = NormalizeAddress(address);
            var normalizedType = NormalizeType(type);
            var normalizedProtocol = NormalizeProtocol(protocol);
            var poolKey = BuildPoolKey(normalizedAddress, normalizedType, normalizedProtocol);

            // 1. 幂等性与物理追踪开启
            if (!string.IsNullOrEmpty(taskId))
            {
                var safeTaskId = taskId!;
                if (!JobTracker.TryBeginTask(safeTaskId, out var existing))
                {
                    _logger?.LogWarning("任务 {TaskId} 已存在或处理中，忽略重复请求 (Idempotency Blocked)", taskId);
                    return; // 幂等性拦截
                }
            }

            var printerRecord = _printerPool.GetOrAdd(poolKey, _ => 
            {
                OnLog?.Invoke(normalizedAddress, "INFO", $"Creating connection ({normalizedType}/{normalizedProtocol})", null);
                _logger?.LogInformation("Creating new connection for {Address}", normalizedAddress);
                var conn = CreateConnection(normalizedType, normalizedAddress);
                var prot = CreateProtocol(normalizedProtocol);
                return new PrinterRecord(poolKey, normalizedAddress, new Printer(conn, prot), normalizedType, normalizedProtocol);
            });

            // 核心防护：设置锁申请超时 (30s)。防止因前序任务挂死导致后续所有任务无限期待待 (Deadlock Breaker)。
            if (!await printerRecord.Lock.WaitAsync(TimeSpan.FromSeconds(30)))
            {
                OnLog?.Invoke(normalizedAddress, "ERROR", "Printer resource lock timeout (30s). Device might be stuck.", taskId);
                if (!string.IsNullOrEmpty(taskId))
                {
                    var safeTaskId = taskId!;
                    JobTracker.UpdateState(safeTaskId, ZL.Print.Core.Tracing.PhysicalState.Failed, r => r.ErrorDetail = "Resource Lock Timeout");
                }
                throw new TimeoutException($"Printer {normalizedAddress} is busy (Lock timeout 30s).");
            }

            try
            {
                printerRecord.LastStatus = PrinterStatus.Busy;
                printerRecord.LastUsed = DateTime.Now;
                if (!printerRecord.Printer.Connection.IsOpen)
                {
                    OnLog?.Invoke(normalizedAddress, "INFO", $"Connecting to printer...", taskId);
                    _logger?.LogInformation("Connecting to {Address}...", normalizedAddress);
                    var reconnecting = printerRecord.LastConnectedAtUtc.HasValue;
                    
                    try 
                    {
                        printerRecord.Printer.Connect();
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning("First connection attempt failed for {Address}: {Msg}. Retrying once...", normalizedAddress, ex.Message);
                        OnLog?.Invoke(normalizedAddress, "WARN", "Connection attempt 1 failed. Retrying...", taskId);
                        
                        await Task.Delay(500); // 避让重试
                        printerRecord.Printer.Connect(); // 第二次尝试，失败则抛出
                    }

                    printerRecord.MarkConnected(reconnecting);
                    
                    OnLog?.Invoke(normalizedAddress, "SUCCESS", $"Connected successfully.", taskId);
                }

                // 2. 指令去抖 (Debouncing)
                // 防止连续快速打印任务导致的打印机缓冲区溢出或处理逻辑冲突
                var timeSinceLastCmd = DateTime.Now - printerRecord.LastCommandTime;
                if (timeSinceLastCmd.TotalMilliseconds < 100)
                {
                    int delay = 100 - (int)timeSinceLastCmd.TotalMilliseconds;
                    _logger?.LogDebug("去抖保护生效: 等待 {Delay}ms (Address: {Address})", delay, normalizedAddress);
                    await Task.Delay(delay);
                }

                // 3. 忙碌自愈 (Busy Self-Healing)
                // 仅对双向链路执行状态轮询，避免驱动/文件通道误发状态指令。
                int busyRetries = 3;
                while (busyRetries > 0 && SupportsBidirectionalStatus(normalizedType))
                {
                    var status = printerRecord.Printer.GetStatus();
                    if ((status & PrinterStatus.Busy) != 0 || (status & PrinterStatus.BufferFull) != 0)
                    {
                        _logger?.LogWarning("打印机忙碌/缓冲区满，执行自愈等待 (剩余重试: {Count})", busyRetries);
                        OnLog?.Invoke(normalizedAddress, "WARN", $"Printer busy, self-healing retry {4 - busyRetries}/3...", taskId);
                        await Task.Delay(200); 
                        busyRetries--;
                        if (busyRetries == 0) throw new Exception("Printer remains busy after multiple retries.");
                    }
                    else
                    {
                        break;
                    }
                }

                // 执行核心逻辑
                OnLog?.Invoke(normalizedAddress, "TRACE", $"Sending print data...", taskId);
                _logger?.LogInformation("Sending data to {Address} [TaskId={TaskId}]", normalizedAddress, taskId);
                await action(printerRecord.Printer);
                OnLog?.Invoke(normalizedAddress, "SUCCESS", $"Data delivered to transport.", taskId);
                
                printerRecord.LastCommandTime = DateTime.Now;
                printerRecord.LastUsed = DateTime.Now;
                printerRecord.LastStatus = PrinterStatus.Ready;
                printerRecord.MarkCommandSucceeded();


                // 2. 状态更新：指令已交付
                if (!string.IsNullOrEmpty(taskId))
                {
                    var safeTaskId = taskId!;
                    JobTracker.UpdateState(safeTaskId, ZL.Print.Core.Tracing.PhysicalState.Printing);
                    
                    // 队列背压保护：防止追踪服务宕机导致内存溢出
                    if (ActiveTasks.Count > 2000) ActiveTasks.TryDequeue(out _);
                    
                    ActiveTasks.Enqueue((safeTaskId, normalizedAddress, normalizedType, normalizedProtocol));
                }
            }
            catch (Exception ex)
            {
                // 非链路异常不应误判设备离线，避免工业现场误报警。
                var isTransportFailure = IsTransportFailure(ex);
                printerRecord.LastStatus = isTransportFailure ? PrinterStatus.Offline : PrinterStatus.Unknown;
                if (isTransportFailure)
                {
                    printerRecord.MarkTransportFailure(ex.Message);
                }
                OnLog?.Invoke(normalizedAddress, "ERROR", $"Execution failed: {ex.Message}", taskId);
                if (!string.IsNullOrEmpty(taskId))
                {
                    var safeTaskId = taskId!;
                    JobTracker.UpdateState(safeTaskId, ZL.Print.Core.Tracing.PhysicalState.Failed, r => r.ErrorDetail = ex.Message);
                }
                throw;
            }
            finally
            {
                printerRecord.Lock.Release();
            }
        }

        public List<PrinterPoolInfo> GetPoolInfo()
        {
            return _printerPool.Select(p => new PrinterPoolInfo
            {
                Address = p.Value.Address,
                Type = p.Value.Type,
                Protocol = p.Value.Protocol,
                PoolKey = p.Value.PoolKey,
                IsOpen = p.Value.Printer.Connection.IsOpen,
                LastUsed = p.Value.LastUsed,
                Status = p.Value.LastStatus,
                TotalJobs = p.Value.TotalJobs,
                ReconnectCount = p.Value.ReconnectCount,
                TransportFailureCount = p.Value.TransportFailureCount,
                ConsecutiveTransportFailures = p.Value.ConsecutiveTransportFailures,
                LastConnectedAtUtc = p.Value.LastConnectedAtUtc,
                LastTransportFailureAtUtc = p.Value.LastTransportFailureAtUtc,
                LastTransportFailureMessage = p.Value.LastTransportFailureMessage,
                HealthSummary = _extendedStatus.TryGetValue(p.Value.PoolKey, out var health) ? health : string.Empty
            }).ToList();
        }

        /// <summary>
        /// 更新设备的扩展健康描述 (由外部诊断系统提供)
        /// </summary>
        public void UpdateExtendedStatus(string poolKey, string summary)
        {
            _extendedStatus[poolKey] = summary;
        }

        public async Task<PrinterStatus> QueryStatusAsync(string address, string type, string protocol)
        {
            var normalizedAddress = NormalizeAddress(address);
            var normalizedType = NormalizeType(type);
            var normalizedProtocol = NormalizeProtocol(protocol);
            var poolKey = BuildPoolKey(normalizedAddress, normalizedType, normalizedProtocol);

            if (normalizedType == "tcp" && normalizedAddress.StartsWith("198.18.", StringComparison.Ordinal))
            {
                return PrinterStatus.Offline;
            }

            var printerRecord = _printerPool.GetOrAdd(poolKey, _ => 
            {
                var conn = CreateConnection(normalizedType, normalizedAddress);
                var prot = CreateProtocol(normalizedProtocol);
                return new PrinterRecord(poolKey, normalizedAddress, new Printer(conn, prot), normalizedType, normalizedProtocol);
            });

            // Non-blocking detection
            if (!await printerRecord.Lock.WaitAsync(0))
            {
                return printerRecord.LastStatus == PrinterStatus.Offline ? PrinterStatus.Offline : PrinterStatus.Busy;
            }

            try
            {
                // Core fix: Remove overly optimistic caching, perform real detection every time
                if (!printerRecord.Printer.Connection.IsOpen)
                {
                    var reconnecting = printerRecord.LastConnectedAtUtc.HasValue;
                    try 
                    { 
                        printerRecord.Printer.Connect();
                        printerRecord.MarkConnected(reconnecting);
                    } 
                    catch (Exception ex)
                    {
                        _logger?.LogDebug("Device [{Address}] connection failed: {Error}", normalizedAddress, ex.Message);
                        printerRecord.LastStatus = PrinterStatus.Offline;
                        printerRecord.MarkTransportFailure(ex.Message);
                        return PrinterStatus.Offline;
                    }
                }

                PrinterStatus current;
                if (SupportsBidirectionalStatus(normalizedType))
                {
                    current = printerRecord.Printer.GetStatus();
                }
                else
                {
                    // File/driver transports cannot reliably read status; avoid false "Ready".
                    current = printerRecord.Printer.Connection.IsOpen ? PrinterStatus.Unknown : PrinterStatus.Offline;
                }

                printerRecord.LastStatus = current;
                return current;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Query device [{Address}] status error: {Error}", normalizedAddress, ex.Message);
                printerRecord.LastStatus = PrinterStatus.Offline;
                printerRecord.MarkTransportFailure(ex.Message);
                return PrinterStatus.Offline;
            }
            finally
            {
                printerRecord.Lock.Release();
            }
        }

        public async Task<long> QueryOdometerAsync(string address, string type, string protocol)
        {
            try 
            {
                var normalizedAddress = NormalizeAddress(address);
                var normalizedType = NormalizeType(type);
                var normalizedProtocol = NormalizeProtocol(protocol);
                var poolKey = BuildPoolKey(normalizedAddress, normalizedType, normalizedProtocol);

                var printerRecord = _printerPool.GetOrAdd(poolKey, _ => 
                {
                    var conn = CreateConnection(normalizedType, normalizedAddress);
                    var prot = CreateProtocol(normalizedProtocol);
                    return new PrinterRecord(poolKey, normalizedAddress, new Printer(conn, prot), normalizedType, normalizedProtocol);
                });

                // 里程计查询属于辅助功能，严禁阻塞核心打印。
                if (!await printerRecord.Lock.WaitAsync(0))
                {
                    return 0; 
                }
                try
                {
                    if (!SupportsBidirectionalStatus(normalizedType))
                    {
                        return 0;
                    }

                    if (!printerRecord.Printer.Connection.IsOpen)
                    {
                        printerRecord.Printer.Connect();
                    }

                    // 1. 发送里程查询指令
                    byte[] cmd = printerRecord.Printer.Protocol.GetOdometerCommand();
                    if (cmd == null || cmd.Length == 0) return 0;

                    printerRecord.Printer.Send(cmd);
                    
                    // 2. 读取响应
                    byte[] resp = printerRecord.Printer.Connection.Read(800);
                    if (resp != null && resp.Length > 0)
                    {
                        return printerRecord.Printer.Protocol.ParseOdometer(resp);
                    }
                    
                    return 0;
                }
                finally
                {
                    printerRecord.Lock.Release();
                }
            }
            catch 
            {
                return 0;
            }
        }

        private IConnection CreateConnection(string type, string address)
        {
            type = type?.ToLower() ?? "tcp";
            if (type == "tcp")
            {
                var (host, port) = ParseTcpEndpoint(address);
                return new ZL.Print.Transports.TcpConnection(host, port);
            }
            if (type == "usb" || type == "file")
            {
                if (string.IsNullOrWhiteSpace(address))
                {
                    throw new ArgumentException("USB/file address is required.");
                }

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    return new ZL.Print.Transports.WinSpoolConnection(address);
                else
                    return new ZL.Print.Transports.FileConnection(address); 
            }
            if (type == "serial" || type == "com")
            {
                var (portName, baudRate) = ParseSerialEndpoint(address);
                return new ZL.Print.Transports.SerialConnection(portName, baudRate);
            }
            throw new NotSupportedException($"Connection type {type} not supported.");
        }
        
        private IPrinterProtocol CreateProtocol(string protocol)
        {
            switch(protocol?.ToUpper())
            {
                case "TSPL": return new ZL.Print.Protocols.Tspl.TsplProtocol();
                case "CPCL": return new ZL.Print.Protocols.Cpcl.CpclProtocol();
                case "ESC/POS": 
                case "ESCPOS": return new ZL.Print.Protocols.EscPos.EscPosProtocol();
                default: return new ZL.Print.Protocols.Zpl.ZplProtocol();
            }
        }
        
        /// <summary>
        /// 自动化资源裁撤：清理超过 10 分钟未活动的物理连接。
        /// 解决工控场景下长期运行导致的句柄泄露与内存堆积。
        /// </summary>
        public void CleanupIdleConnections(TimeSpan idleTimeout)
        {
            var cutoff = DateTime.Now - idleTimeout;
            foreach (var kvp in _printerPool.ToList())
            {
                var record = kvp.Value;
                if (record.LastUsed < cutoff && record.Lock.CurrentCount > 0)
                {
                    // 确认当前没有任务锁定
                    if (record.Lock.Wait(0))
                    {
                        try
                        {
                            if (record.Printer.Connection.IsOpen)
                            {
                                _logger?.LogInformation("Auto-Cleanup: Closing idle connection for {Address}", record.Address);
                                record.Printer.Dispose();
                                record.LastStatus = PrinterStatus.Standby;
                            }
                        }
                        finally
                        {
                            record.Lock.Release();
                        }
                    }
                }
            }
        }

        public void Dispose()
        {
            _monitorCts?.Cancel();
            foreach (var p in _printerPool.Values)
            {
                p.Dispose();
            }
            _printerPool.Clear();
            _extendedStatus.Clear();
        }

        private class PrinterRecord : IDisposable
        {
            public string PoolKey { get; }
            public string Address { get; }
            public Printer Printer { get; }
            public string Type { get; set; }
            public string Protocol { get; set; }
            public SemaphoreSlim Lock { get; } = new(1, 1);
            public DateTime LastUsed { get; set; }
            public DateTime LastCommandTime { get; set; } = DateTime.MinValue;
            public PrinterStatus LastStatus { get; set; } = PrinterStatus.Unknown;
            public int TotalJobs { get; private set; }
            public int ReconnectCount { get; private set; }
            public int TransportFailureCount { get; private set; }
            public int ConsecutiveTransportFailures { get; private set; }
            public DateTime? LastConnectedAtUtc { get; private set; }
            public DateTime? LastTransportFailureAtUtc { get; private set; }
            public string LastTransportFailureMessage { get; private set; } = string.Empty;

            public PrinterRecord(string poolKey, string address, Printer printer, string type, string protocol)
            {
                PoolKey = poolKey;
                Address = address;
                Printer = printer;
                Type = type;
                Protocol = protocol;
                LastUsed = DateTime.Now;
            }

            public void MarkConnected(bool reconnecting)
            {
                if (reconnecting)
                {
                    ReconnectCount++;
                }

                LastConnectedAtUtc = DateTime.UtcNow;
                ConsecutiveTransportFailures = 0;
            }

            public void MarkCommandSucceeded()
            {
                TotalJobs++;
                ConsecutiveTransportFailures = 0;
            }

            public void MarkTransportFailure(string message)
            {
                TransportFailureCount++;
                ConsecutiveTransportFailures++;
                LastTransportFailureAtUtc = DateTime.UtcNow;
                LastTransportFailureMessage = message ?? string.Empty;
            }

            public void Dispose()
            {
                Printer?.Dispose();
                Lock?.Dispose();
            }
        }
    }
}
