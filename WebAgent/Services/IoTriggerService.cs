using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Data;
using System.Collections.Concurrent;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// IO 边缘触发服务 (Master 模式)。
    /// 循环轮询远程 Modbus IO 模块，检测光电开关或脚踏开关信号，自动执行打印。
    /// 实现了“信号-模板-打印机”的零代码闭环。
    /// </summary>
    public class IoTriggerService : BackgroundService
    {
        private readonly ILogger<IoTriggerService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly Dictionary<string, int> _lastStates = new Dictionary<string, int>();
        private readonly ConcurrentDictionary<string, TcpClient> _connectionPool = new();

        public IoTriggerService(ILogger<IoTriggerService> logger, IServiceScopeFactory scopeFactory)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("🚀 IO 自动触发服务已启动，正在监听边缘信号...");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PollTriggersAsync(stoppingToken);
                    
                    // 核心修正：增加轮询间歇，防止 CPU/DB 空转
                    await Task.Delay(200, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break; // 正常退出
                }
                catch (Exception ex)
                {
                    _logger.LogError("IO 轮询周期异常: {Msg}", ex.Message);
                    try { await Task.Delay(1000, stoppingToken); } catch { break; }
                }
            }
        }

        private List<IoTriggerConfig> _cachedConfigs = new();
        private DateTime _lastCacheTime = DateTime.MinValue;
        private readonly TimeSpan _cacheDuration = TimeSpan.FromSeconds(10);
        private bool _isFeatureEnabled = false;

        private async Task PollTriggersAsync(CancellationToken ct)
        {
            // 1. 缓存刷新策略 (每10秒同步一次 DB，包含 SystemParameters 开关 check)
            if (DateTime.UtcNow - _lastCacheTime > _cacheDuration)
            {
                using (var scope = _scopeFactory.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                    
                    // Check Feature Toggle
                    var feature = await db.SystemParameters.FindAsync(new object[]{ "Feature.IoTrigger.Enabled" }, ct);
                    _isFeatureEnabled = feature != null && feature.Value.ToLower() == "true";

                    if (_isFeatureEnabled) {
                        _cachedConfigs = await db.IoTriggerConfigs
                            .Where(c => c.IsEnabled)
                            .AsNoTracking() // 纯读取，无需追踪
                            .ToListAsync(ct);
                    } else {
                        _cachedConfigs.Clear();
                    }
                    
                    _lastCacheTime = DateTime.UtcNow;
                }
            }

            if (!_isFeatureEnabled) return; // Feature disabled, skip polling using return. This effectively sleeps for 200ms in the main loop.

            // 使用本地快照进行轮询
            // ... (rest of logic)

            // 使用本地快照进行轮询
            var configs = _cachedConfigs;
            if (configs == null || !configs.Any()) return;

            foreach (var cfg in configs)
            {
                try
                {
                    int currentValue = await ReadRemoteIoAsync(cfg);
                    
                    // 边缘检测: 0 -> 1 触发 (或根据 Config 指定的触发值)
                    string stateKey = cfg.Id;
                    _lastStates.TryGetValue(stateKey, out int lastVal);

                    if (currentValue == cfg.TriggerValue && lastVal != cfg.TriggerValue)
                    {
                        var now = DateTime.UtcNow;
                        // 简单的防抖 (防止 1秒内多次触发? 暂时不加，依赖轮询间隔)
                        
                        _logger.LogInformation("🎯 [IO 触发] 节点:{Name} 信号命中! 模板:{Tpl}", cfg.Name, cfg.TemplateName);
                        
                        // 触发命中时，才按需创建 Scope 进行重型操作
                        using (var scope = _scopeFactory.CreateScope())
                        {
                            var smartPrint = scope.ServiceProvider.GetRequiredService<SmartPrintService>();
                            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                            
                            // 执行打印
                            _ = smartPrint.SmartPrintAsync(cfg.TemplateName, new Dictionary<string, string>(), cfg.TargetPrinterId);
                            
                            // 更新最后触发时间 (需重新 Attach 或 Find)
                            var entity = await db.IoTriggerConfigs.FindAsync(cfg.Id);
                            if (entity != null)
                            {
                                entity.LastTriggerTime = now;
                                await db.SaveChangesAsync(ct);
                            }
                        }
                    }

                    _lastStates[stateKey] = currentValue;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("IO 节点 [{Name}] 通讯失败: {Msg}", cfg.Name, ex.Message);
                }
            }
        }

        /// <summary>
        /// 具备复用能力的 Modbus TCP 主站实现
        /// </summary>
        private async Task<int> ReadRemoteIoAsync(IoTriggerConfig cfg)
        {
            string key = $"{cfg.RemoteIp}:{cfg.RemotePort}";
            
            if (!_connectionPool.TryGetValue(key, out var client) || !client.Connected)
            {
                if (client != null) { try { client.Dispose(); } catch { } }
                
                client = new TcpClient();
                var connectTask = client.ConnectAsync(cfg.RemoteIp, cfg.RemotePort);
                if (await Task.WhenAny(connectTask, Task.Delay(500)) != connectTask)
                {
                    client.Dispose();
                    throw new Exception("Modbus Connection Timeout");
                }
                _connectionPool[key] = client;
            }

            var stream = client.GetStream();
            stream.ReadTimeout = 800;

            byte funcCode = (byte)(cfg.IoType == "DI" ? 0x02 : 0x01);
            byte[] request = new byte[] {
                0x00, (byte)new Random().Next(1, 255), // Transaction ID
                0x00, 0x00, 0x00, 0x06, 
                (byte)cfg.SlaveId,
                funcCode,
                (byte)(cfg.Address >> 8), (byte)(cfg.Address & 0xFF), 
                0x00, 0x01 
            };

            await stream.WriteAsync(request, 0, request.Length);

            byte[] response = new byte[12];
            int read = await stream.ReadAsync(response, 0, response.Length);
            
            if (read < 9) throw new Exception("Invalid Modbus response length");
            return (response[9] & 0x01);
        }

        public override void Dispose()
        {
            foreach (var client in _connectionPool.Values)
            {
                try { client.Dispose(); } catch { }
            }
            base.Dispose();
        }
    }
}
