using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZL.Print.Contracts;
using ZL.Print.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// Modbus 工业网桥服务。
    /// 使 PLC 能够像控制电磁阀一样通过寄存器读写来驱动标签打印。
    /// </summary>
    public class ModbusBridgeService : BackgroundService
    {
        private readonly ILogger<ModbusBridgeService> _logger;
        private readonly PrinterManager _printerManager;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly byte[] _registers = new byte[ModbusConstants.RegisterPoolSize * 2]; 
        private TcpListener? _server;
        private const int RegisterCount = ModbusConstants.RegisterPoolSize;
        
        private const int Port = 502; 
        private const int RegControl = ModbusConstants.ControlTrigger - ModbusConstants.AddressBase;
        private const int RegStatus = ModbusConstants.ControlStatus - ModbusConstants.AddressBase;
        private const int RegTemplate = ModbusConstants.ControlTemplate - ModbusConstants.AddressBase;

        public ModbusBridgeService(
            ILogger<ModbusBridgeService> logger, 
            PrinterManager printerManager,
            IServiceScopeFactory scopeFactory)
        {
            _logger = logger;
            _printerManager = printerManager;
            _scopeFactory = scopeFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("工业网桥 (Modbus TCP) 模式已就绪，端口: {Port}", Port);
            
            try
            {
                try
                {
                    _server = new TcpListener(IPAddress.Any, Port);
                    _server.Start();
                }
                catch 
                {
                    _server = new TcpListener(IPAddress.Any, 5020);
                    _server.Start();
                    _logger.LogWarning("端口 502 被占用，已降级至 5020");
                }

                _ = Task.Run(() => HandleClientsAsync(stoppingToken), stoppingToken);
                _ = Task.Run(() => MonitorRegistersAsync(stoppingToken), stoppingToken);

                await Task.Delay(-1, stoppingToken);
            }
            catch (OperationCanceledException) { }
            finally
            {
                _server?.Stop();
            }
        }

        private async Task HandleClientsAsync(CancellationToken ct)
        {
            if (_server == null)
            {
                return;
            }

            while (!ct.IsCancellationRequested)
            {
                var client = await _server.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => ProcessModbusRequest(client, ct), ct);
            }
        }

        private void ProcessModbusRequest(TcpClient client, CancellationToken ct)
        {
            using (client)
            using (var stream = client.GetStream())
            {
                byte[] buffer = new byte[260];
                while (!ct.IsCancellationRequested && client.Connected)
                {
                    try 
                    {
                        int read = stream.Read(buffer, 0, buffer.Length);
                        if (read < 6) break;

                        byte funcCode = buffer[7];
                        if (funcCode == 0x03) HandleRead(stream, buffer);
                        else if (funcCode == 0x06) HandleWriteSingle(stream, buffer);
                        else if (funcCode == 0x10) HandleWriteMultiple(stream, buffer);
                    }
                    catch { break; }
                }
            }
        }

        private void HandleRead(NetworkStream stream, byte[] request)
        {
            int startAddress = (request[8] << 8) | request[9];
            int count = (request[10] << 8) | request[11];

            byte[] response = new byte[9 + count * 2];
            Array.Copy(request, 0, response, 0, 6);
            response[5] = (byte)(3 + count * 2); 
            response[6] = request[6];
            response[7] = request[7];
            response[8] = (byte)(count * 2);

            lock (_registers)
            {
                for (int i = 0; i < count; i++)
                {
                    int regAddr = startAddress + i;
                    int index = (regAddr >= 40001) ? (regAddr - 40001) : regAddr;
                    if (index >= 0 && index < RegisterCount)
                    {
                        response[9 + i * 2] = _registers[index * 2];
                        response[10 + i * 2] = _registers[index * 2 + 1];
                    }
                }
            }
            stream.Write(response, 0, response.Length);
        }

        private void HandleWriteSingle(NetworkStream stream, byte[] request)
        {
            int regAddr = (request[8] << 8) | request[9];
            int index = (regAddr >= 40001) ? (regAddr - 40001) : regAddr;
            
            lock (_registers)
            {
                if (index >= 0 && index < RegisterCount)
                {
                    _registers[index * 2] = request[10];
                    _registers[index * 2 + 1] = request[11];
                }
            }
            stream.Write(request, 0, 12);
        }

        private void HandleWriteMultiple(NetworkStream stream, byte[] request)
        {
            int regAddr = (request[8] << 8) | request[9];
            int index = (regAddr >= 40001) ? (regAddr - 40001) : regAddr;
            int count = (request[10] << 8) | request[11];

            lock (_registers)
            {
                for (int i = 0; i < count; i++)
                {
                    int targetIdx = index + i;
                    if (targetIdx >= 0 && targetIdx < RegisterCount)
                    {
                        _registers[targetIdx * 2] = request[13 + i * 2];
                        _registers[targetIdx * 2 + 1] = request[14 + i * 2];
                    }
                }
            }

            byte[] response = new byte[12];
            Array.Copy(request, 0, response, 0, 12);
            response[5] = 6;
            stream.Write(response, 0, 12);
        }

        private async Task MonitorRegistersAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                ushort trigger = 0;
                lock (_registers) trigger = (ushort)((_registers[RegControl * 2] << 8) | _registers[RegControl * 2 + 1]);

                if (trigger == 1) 
                {
                    _logger.LogInformation("⚡ PLC 触发 Modbus 打印任务...");
                    SetStatus(0); // Clear status (Busy)

                    try
                    {
                        await ExecuteDynamicPrintAsync();
                        SetStatus(0x01); // 成功回传
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError("Modbus 执行异常: {Msg}", ex.Message);
                        // 判定细分状态
                        if (ex.Message.Contains("PaperOut")) SetStatus(0x02);
                        else SetStatus(0x03); // 其它错误或离线
                    }
                    finally
                    {
                        ResetTrigger();
                    }
                }
                await Task.Delay(200, ct); 
            }
        }

        private async Task ExecuteDynamicPrintAsync()
        {
            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
                
                // 1. 获取模板
                int templateIdx = 0;
                lock(_registers) templateIdx = (ushort)((_registers[RegTemplate * 2] << 8) | _registers[RegTemplate * 2 + 1]);
                
                var templates = await db.LabelTemplates.OrderBy(t => t.CreatedAt).ToListAsync();
                if (templateIdx >= templates.Count) throw new Exception("Template Not Found (Index out of range)");
                var template = templates[templateIdx];

                // 2. 获取映射并提取数据
                // 优先选取当前模板的映射，同时也支持 Global 全局映射
                var mappings = await db.ModbusPointMappings
                    .Where(m => m.IsEnabled && (m.TemplateName == template.Name || m.TemplateName == "Global"))
                    .ToListAsync();
                
                var data = new Dictionary<string, string>();
                
                lock (_registers)
                {
                    foreach (var m in mappings)
                    {
                        int index = m.RegisterAddress - 40001;
                        if (index < 0 || index >= RegisterCount) continue;
                        
                        // 提取寄存器中的原始字节
                        byte[] bytes = new byte[Math.Min(m.Length * 2, (RegisterCount - index) * 2)];
                        Array.Copy(_registers, index * 2, bytes, 0, bytes.Length);
                        
                        // 根据变量名注入数据 (VariableName 去掉可能存在的括號)
                        string cleanVar = m.VariableName.Replace("{", "").Replace("}", "");
                        data[cleanVar] = Encoding.ASCII.GetString(bytes).Trim('\0', ' ');
                    }
                }

                // 3. 调用核心智能打印服务 (享受 HA、审计、SN 自动递增等全量保障)
                var smartPrint = scope.ServiceProvider.GetRequiredService<SmartPrintService>();
                var result = await smartPrint.SmartPrintAsync(template.Name, data);

                _logger.LogInformation("✅ Modbus 任务投递成功, 最终执行端: {Prn}, JobId: {Id}", result.PrinterUsed, result.JobId);
            }
        }

        private void SetStatus(ushort status)
        {
            lock (_registers)
            {
                _registers[RegStatus * 2] = (byte)(status >> 8);
                _registers[RegStatus * 2 + 1] = (byte)(status & 0xFF);
            }
        }

        private void ResetTrigger()
        {
            lock (_registers)
            {
                _registers[RegControl * 2] = 0;
                _registers[RegControl * 2 + 1] = 0;
            }
        }
    }
}
