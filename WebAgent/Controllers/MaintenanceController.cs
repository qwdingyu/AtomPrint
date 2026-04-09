using Microsoft.AspNetCore.Mvc;
using ZL.Print.WebAgent.Services;
using ZL.Print.Services;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using ZL.Print.Contracts;
using ZL.Print.Sentinel.Contracts;
using ZL.Print.Sentinel.Core;
using ZL.Print.Sentinel.Licensing;
using ZL.Print.WebAgent.Attributes;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [AuthorizeRole("Operator", "Admin")]
    public class MaintenanceController : ControllerBase
    {
        private const string ErrorLicenseRequired = "SENTINEL_LICENSE_REQUIRED";
        private const string ErrorCapabilityUnsupported = "SENTINEL_CAPABILITY_UNSUPPORTED";
        private const string ErrorOperationFailed = "SENTINEL_OPERATION_FAILED";
        private const string ErrorSafetyConfirmationRequired = "SENTINEL_SAFETY_CONFIRMATION_REQUIRED";
        private const string ErrorHwidReadFailed = "SENTINEL_HWID_READ_FAILED";

        private readonly ILogger<MaintenanceController> _logger;
        private readonly PrinterManager _printerManager;
        private readonly SmartPrintService _smartPrint;
        private readonly DeviceDiscoveryService _discovery;
        private readonly PrintDbContext _db;
        private readonly DiagnosticOrchestrator _diagnostics;
        private readonly TelemetryService _telemetry;
        private readonly LicenseManager _license;
        private readonly PrintDispatchService _dispatchService;

        public MaintenanceController(
            ILogger<MaintenanceController> logger,
            PrinterManager printerManager, 
            SmartPrintService smartPrint, 
            DeviceDiscoveryService discovery, 
            PrintDbContext db,
            DiagnosticOrchestrator diagnostics,
            TelemetryService telemetry,
            LicenseManager license,
            PrintDispatchService dispatchService)
        {
            _logger = logger;
            _printerManager = printerManager;
            _smartPrint = smartPrint;
            _discovery = discovery;
            _db = db;
            _diagnostics = diagnostics;
            _telemetry = telemetry;
            _license = license;
            _dispatchService = dispatchService;
        }

        [HttpGet("discover")]
        public async Task<IActionResult> Discover()
        {
            var netDevices = await _discovery.DiscoverNetworkPrintersAsync();
            var usbDevices = _discovery.DiscoverUsbPrinters();
            var serialDevices = _discovery.DiscoverSerialPorts();

            var all = new List<DeviceInfo>();
            all.AddRange(netDevices);
            all.AddRange(usbDevices);
            all.AddRange(serialDevices);

            return Ok(ApiResult<List<DeviceInfo>>.Ok(all));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("diagnostics")]
        public async Task<IActionResult> RunDiagnostics([FromBody] DiagnosticRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail(
                    "未授权的诊断功能。请在 Sentinel 模块中注册有效的授权码即可开启增值诊断服务。",
                    ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                DiagnosticResult? result = null;

                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) => 
                {
                    result = await provider.RunFullDiagnosticAsync(printer.Connection);
                });

                if (result == null)
                {
                    return BadRequest(ApiResult<object>.Fail("诊断执行失败,未能获取数据。", ErrorOperationFailed));
                }

                // 记录审计日志
                var ev = new PrinterEventLog
                {
                    Id = Guid.NewGuid().ToString(),
                    Timestamp = DateTime.UtcNow,
                    PrinterId = req.PrinterId ?? "Unknown",
                    PrinterName = req.PrinterName ?? "Unknown",
                    EventType = "SENTINEL_DIAGNOSTIC",
                    Status = "Info",
                    Details = JsonSerializer.Serialize(result)
                };
                _db.PrinterEventLogs.Add(ev);
                await _db.SaveChangesAsync();

                // 为了兼容旧版前端,将关键字段平铺到字典中返回
                var legacyResult = new Dictionary<string, string>
                {
                    ["Printer_Model"] = string.IsNullOrEmpty(result.Fingerprint.ModelName) ? "Unknown ZPL Device" : result.Fingerprint.ModelName,
                    ["FW_Version"] = string.IsNullOrEmpty(result.Fingerprint.FirmwareVersion) ? "N/A" : result.Fingerprint.FirmwareVersion,
                    ["Status"] = result.Sensors.Summary ?? "Ready",
                    ["ProbeLevel"] = result.RawData.TryGetValue("ProbeLevel", out var lv) ? lv : "Basic"
                };

                return Ok(ApiResult<Dictionary<string, string>>.Ok(legacyResult));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Run diagnostics failed");
                return BadRequest(ApiResult<object>.Fail("诊断执行失败。请检查设备连接与协议配置。", ErrorOperationFailed));
            }
        }

        [AuthorizeRole("Admin")]
        [HttpPost("command")]
        public async Task<IActionResult> DirectCommand([FromBody] DirectCommandRequest req)
        {
            try
            {
                string response = "";

                await _printerManager.ExecuteAsync(req.Address, req.Type, "RAW", async (printer) => 
                {
                    if (req.IsHex)
                    {
                        byte[] bytes = HexStringToByteArray(req.Command);
                        printer.Connection.Write(bytes);
                    }
                    else
                    {
                        printer.Send(req.Command);
                    }

                    // Attempt to read response for 1000ms
                    byte[] respData = printer.Connection.Read(1000);
                    if (respData != null && respData.Length > 0)
                    {
                        response = req.IsHex ? BitConverter.ToString(respData).Replace("-", " ") : System.Text.Encoding.ASCII.GetString(respData);
                    }
                });

                return Ok(ApiResult<string>.Ok(response));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Direct command failed");
                return BadRequest(ApiResult<string>.Fail("指令发送失败。"));
            }
        }

        private byte[] HexStringToByteArray(string hex)
        {
            hex = hex.Replace(" ", "").Replace("\n", "").Replace("\r", "");
            int NumberChars = hex.Length;
            byte[] bytes = new byte[NumberChars / 2];
            for (int i = 0; i < NumberChars; i += 2)
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            return bytes;
        }

        [HttpGet("events")]
        public async Task<IActionResult> GetEvents([FromQuery] string? printerId = null, [FromQuery] int limit = 50)
        {
            var query = _db.PrinterEventLogs.AsQueryable();
            if(!string.IsNullOrEmpty(printerId)) query = query.Where(e => e.PrinterId == printerId);

            var list = await query.OrderByDescending(e => e.Timestamp).Take(limit).ToListAsync();
            return Ok(ApiResult<List<PrinterEventLog>>.Ok(list));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("log-event")]
        public async Task<IActionResult> LogEvent([FromBody] PrinterEventLog ev)
        {
            ev.Id = Guid.NewGuid().ToString();
            ev.Timestamp = DateTime.UtcNow;
            _db.PrinterEventLogs.Add(ev);
            await _db.SaveChangesAsync();
            return Ok(ApiResult<object>.Ok(null!));
        }

        [AuthorizeRole("Admin")]
        [HttpPost("test-print")]
        public async Task<IActionResult> TestPrint([FromBody] TestPrintRequest req)
        {
            string testZpl = @"^XA
^CI28
^FO50,50^A0N,50,50^FDSYSTEM SELF-TEST^FS
^FO50,120^A0N,30,30^FDTarget: " + req.TargetName + @"^FS
^FO50,160^A0N,30,30^FDTime: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + @"^FS
^FO50,210^GB700,3,3^FS
^FO50,250^A0N,25,25^FDConnection: " + req.Address + @" (" + req.Type + @")^FS
^FO50,300^B3N,N,80,Y,N^FDPASS^FS
^XZ";

            try
            {
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) => 
                {
                    printer.Send(testZpl);
                });

                return Ok(ApiResult<object>.Ok(new { Status = "Success" }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Test print failed");
                return BadRequest(ApiResult<object>.Fail(ex.Message, "TEST_PRINT_FAILED"));
            }
        }

        // ==================== 新增: 诊断系统API ====================

        /// <summary>
        /// 获取所有支持的协议及其诊断能力
        /// </summary>
        [HttpGet("diagnostic/capabilities")]
        public IActionResult GetDiagnosticCapabilities()
        {
            try
            {
                var capabilities = _diagnostics.GetAllCapabilities();
                return Ok(ApiResult<Dictionary<string, DiagnosticCapability>>.Ok(capabilities));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get diagnostic capabilities failed");
                return BadRequest(ApiResult<object>.Fail("读取诊断能力失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 提取设备指纹信息
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/fingerprint")]
        public async Task<IActionResult> GetFingerprint([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的指纹识别功能。请联系管理员注册授权。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                
                DeviceFingerprint? fingerprint = null;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) =>
                {
                    fingerprint = await provider.GetFingerprintAsync(printer.Connection);
                });

                return Ok(ApiResult<DeviceFingerprint>.Ok(fingerprint!));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get fingerprint failed");
                return BadRequest(ApiResult<object>.Fail("读取设备指纹失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 获取传感器实时状态
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/sensors")]
        public async Task<IActionResult> GetSensorStatus([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的传感器监测功能。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                
                SensorStatus? sensors = null;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) =>
                {
                    sensors = await provider.GetSensorStatusAsync(printer.Connection);
                });

                return Ok(ApiResult<SensorStatus>.Ok(sensors!));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get sensor status failed");
                return BadRequest(ApiResult<object>.Fail("读取传感器状态失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 读取打印机里程表
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/odometer")]
        public async Task<IActionResult> GetOdometer([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的里程表读取功能。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                
                OdometerData? odometer = null;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) =>
                {
                    odometer = await provider.GetOdometerAsync(printer.Connection);
                });

                return Ok(ApiResult<OdometerData>.Ok(odometer!));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get odometer failed");
                return BadRequest(ApiResult<object>.Fail("读取里程计失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 执行完整诊断 (一次性获取所有信息)
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/full")]
        public async Task<IActionResult> RunFullDiagnostic([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的深度诊断功能。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                
                DiagnosticResult? result = null;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) =>
                {
                    // RunFullDiagnosticAsync 已包含能力探测，不再重复执行额外探测。
                    result = await provider.RunFullDiagnosticAsync(printer.Connection);
                });

                // 异步上报遥测数据（火而忘，不干扰主流程）。
                if (result != null)
                {
                    var contextData = BuildDiagnosticContext(result, req.Type);
                    _ = _telemetry.ReportCompatibilityAsync(result, contextData);
                }

                // 保存诊断记录到数据库
                var ev = new PrinterEventLog
                {
                    Id = Guid.NewGuid().ToString(),
                    Timestamp = DateTime.UtcNow,
                    PrinterId = req.PrinterId ?? "Unknown",
                    PrinterName = req.PrinterName ?? "Unknown",
                    EventType = "FULL_DIAGNOSTIC",
                    Status = "Info",
                    Details = JsonSerializer.Serialize(result)
                };
                _db.PrinterEventLogs.Add(ev);
                await _db.SaveChangesAsync();

                return Ok(ApiResult<DiagnosticResult>.Ok(result!));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Run full diagnostic failed");
                return BadRequest(ApiResult<object>.Fail("执行完整诊断失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 手动上传兼容性报告至远端，帮助优化协议库
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/telemetry")]
        public async Task<IActionResult> UploadTelemetry([FromBody] TelemetryUploadRequest req)
        {
            try
            {
                var queued = await _telemetry.EnqueueAsync(
                    string.IsNullOrWhiteSpace(req.Source) ? "UI_MANUAL" : req.Source,
                    "MANUAL_UPLOAD",
                    req.Report);
                return Ok(ApiResult<object>.Ok(new
                {
                    Queued = true,
                    queued.Id,
                    queued.Status,
                    queued.Endpoint
                }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Upload telemetry failed");
                return BadRequest(ApiResult<object>.Fail("上传遥测失败。", ErrorOperationFailed));
            }
        }

        [AuthorizeRole("Admin")]
        [HttpGet("telemetry/status")]
        public async Task<IActionResult> GetTelemetryStatus()
        {
            try
            {
                var status = await _telemetry.GetOutboxStatusAsync();
                return Ok(ApiResult<object>.Ok(status));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get telemetry status failed");
                return BadRequest(ApiResult<object>.Fail("读取遥测状态失败。", ErrorOperationFailed));
            }
        }

        [AuthorizeRole("Admin")]
        [HttpGet("cloudbridge/status")]
        public async Task<IActionResult> GetCloudBridgeStatus()
        {
            try
            {
                var state = await _db.CloudBridgeStates
                    .AsNoTracking()
                    .OrderByDescending(x => x.UpdatedAtUtc)
                    .FirstOrDefaultAsync();
                return Ok(ApiResult<object>.Ok((object?)state ?? new { Status = "Unavailable" }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get cloud bridge status failed");
                return BadRequest(ApiResult<object>.Fail("读取云桥状态失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 执行传感器校准
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/calibrate")]
        public async Task<IActionResult> Calibrate([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的远程校准功能。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                var capabilities = provider.GetCapabilities();
                if (!capabilities.SupportsCalibration)
                {
                    return BadRequest(ApiResult<object>.Fail("该协议设备不支持远程校准。", ErrorCapabilityUnsupported));
                }
                
                bool success = false;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async (printer) =>
                {
                    success = await provider.CalibrateAsync(printer.Connection);
                });

                if (!success)
                {
                    return BadRequest(ApiResult<object>.Fail("远程校准命令未被设备接受。", ErrorOperationFailed));
                }

                return Ok(ApiResult<object>.Ok(new { Success = success }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Calibrate failed");
                return BadRequest(ApiResult<object>.Fail("远程校准失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 执行设备自检（打印自检页）
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/self-test")]
        public async Task<IActionResult> SelfTest([FromBody] DiagnosticTargetRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的自检功能。", ErrorLicenseRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                var capabilities = provider.GetCapabilities();
                if (!capabilities.SupportsSelfTest)
                {
                    return BadRequest(ApiResult<object>.Fail("该协议设备不支持自检操作。", ErrorCapabilityUnsupported));
                }

                bool success = false;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async printer =>
                {
                    success = await provider.SelfTestAsync(printer.Connection);
                });

                if (!success)
                {
                    return BadRequest(ApiResult<object>.Fail("设备未接受自检命令。", ErrorOperationFailed));
                }

                await SaveMaintenanceAuditLogAsync("SENTINEL_SELF_TEST", "Success", req, new { req.Protocol, req.Address });
                return Ok(ApiResult<object>.Ok(new { Success = true }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Self test failed");
                return BadRequest(ApiResult<object>.Fail("执行自检失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 清空设备缓存队列。为避免误调用，要求强制确认。
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/clear-buffer")]
        public async Task<IActionResult> ClearBuffer([FromBody] DiagnosticMaintenanceRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的缓存清理功能。", ErrorLicenseRequired));
            }

            if (!HasSafetyConfirmation(req, "CLEAR_BUFFER"))
            {
                return BadRequest(ApiResult<object>.Fail(
                    "危险操作需要显式确认。请设置 Force=true 且 Confirmation=CLEAR_BUFFER。",
                    ErrorSafetyConfirmationRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                bool success = false;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async printer =>
                {
                    success = await provider.ClearBufferAsync(printer.Connection);
                });

                if (!success)
                {
                    return BadRequest(ApiResult<object>.Fail("设备未接受缓存清理命令。", ErrorOperationFailed));
                }

                await SaveMaintenanceAuditLogAsync("SENTINEL_CLEAR_BUFFER", "Success", req, new { req.Protocol, req.Address, req.Force });
                return Ok(ApiResult<object>.Ok(new { Success = true }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Clear buffer failed");
                return BadRequest(ApiResult<object>.Fail("执行缓存清理失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 恢复出厂设置。该操作不可逆，必须二次确认。
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("diagnostic/factory-reset")]
        public async Task<IActionResult> FactoryReset([FromBody] DiagnosticMaintenanceRequest req)
        {
            if (!await _license.IsFeatureAllowedAsync("Diagnostics"))
            {
                return BadRequest(ApiResult<object>.Fail("未授权的出厂重置功能。", ErrorLicenseRequired));
            }

            if (!HasSafetyConfirmation(req, "FACTORY_RESET"))
            {
                return BadRequest(ApiResult<object>.Fail(
                    "危险操作需要显式确认。请设置 Force=true 且 Confirmation=FACTORY_RESET。",
                    ErrorSafetyConfirmationRequired));
            }

            try
            {
                var provider = _diagnostics.GetProvider(req.Protocol);
                bool success = false;
                await _printerManager.ExecuteAsync(req.Address, req.Type, req.Protocol, async printer =>
                {
                    success = await provider.FactoryResetAsync(printer.Connection);
                });

                if (!success)
                {
                    return BadRequest(ApiResult<object>.Fail("设备未接受出厂重置命令。", ErrorOperationFailed));
                }

                await SaveMaintenanceAuditLogAsync("SENTINEL_FACTORY_RESET", "Success", req, new { req.Protocol, req.Address, req.Force });
                return Ok(ApiResult<object>.Ok(new { Success = true }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Factory reset failed");
                return BadRequest(ApiResult<object>.Fail("执行出厂重置失败。", ErrorOperationFailed));
            }
        }

        /// <summary>
        /// 获取当前运行环境的硬件指纹 (HWID)
        /// </summary>
        [HttpGet("sentinel/hwid")]
        public IActionResult GetHwid()
        {
            try
            {
                string hwid = HardwareIdProvider.GetHardwareId();
                return Ok(ApiResult<string>.Ok(hwid));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get HWID failed");
                return BadRequest(ApiResult<string>.Fail("读取硬件指纹失败。", ErrorHwidReadFailed));
            }
        }

        /// <summary>
        /// 获取分发队列运行总览：用于上线后快速判断是否积压、是否有死信风险。
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpGet("dispatch/overview")]
        public async Task<IActionResult> GetDispatchOverview(CancellationToken ct)
        {
            try
            {
                var overview = await _dispatchService.GetOverviewAsync(ct);
                return Ok(ApiResult<DispatchQueueOverview>.Ok(overview));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Get dispatch overview failed");
                return BadRequest(ApiResult<object>.Fail("读取分发队列总览失败。"));
            }
        }

        /// <summary>
        /// 死信重放：用于现场修复参数/网络后快速恢复任务。
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("dispatch/deadletter/replay")]
        public async Task<IActionResult> ReplayDeadLetters(
            [FromBody] DispatchDeadLetterReplayRequest? req,
            CancellationToken ct)
        {
            try
            {
                var limit = req?.Limit ?? 20;
                var taskId = req?.TaskId;
                var replayed = await _dispatchService.ReplayDeadLettersAsync(taskId, limit, ct);
                return Ok(ApiResult<DispatchDeadLetterReplayResult>.Ok(replayed));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Replay dead letters failed");
                return BadRequest(ApiResult<object>.Fail("死信重放失败。"));
            }
        }

        /// <summary>
        /// 手动触发 Processing 超时任务回收。
        /// </summary>
        [AuthorizeRole("Admin")]
        [HttpPost("dispatch/recover-stale")]
        public async Task<IActionResult> RecoverStaleDispatchJobs(CancellationToken ct)
        {
            try
            {
                var recovered = await _dispatchService.RecoverStaleProcessingJobsAsync(ct);
                return Ok(ApiResult<object>.Ok(new
                {
                    Recovered = recovered,
                    Timestamp = DateTime.UtcNow
                }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Recover stale dispatch jobs failed");
                return BadRequest(ApiResult<object>.Fail("回收卡死任务失败。"));
            }
        }

        private async Task SaveMaintenanceAuditLogAsync(
            string eventType,
            string status,
            DiagnosticTargetRequest req,
            object details)
        {
            var ev = new PrinterEventLog
            {
                Id = Guid.NewGuid().ToString(),
                Timestamp = DateTime.UtcNow,
                PrinterId = req.PrinterId ?? "Unknown",
                PrinterName = req.PrinterName ?? "Unknown",
                EventType = eventType,
                Status = status,
                Details = JsonSerializer.Serialize(details)
            };

            _db.PrinterEventLogs.Add(ev);
            await _db.SaveChangesAsync();
        }

        private static bool HasSafetyConfirmation(DiagnosticMaintenanceRequest req, string expectedToken)
        {
            if (!req.Force)
            {
                return false;
            }

            return string.Equals(
                req.Confirmation?.Trim(),
                expectedToken,
                StringComparison.OrdinalIgnoreCase);
        }

        private static DiagnosticContext BuildDiagnosticContext(DiagnosticResult result, string requestType)
        {
            var context = new DiagnosticContext
            {
                ConnectionType = MapConnectionType(requestType),
                SupportsBidirectional = true,
                ProbeLevel = DiagnosticCapabilityLevel.Basic,
                DetectedVendor = string.Empty
            };

            if (result.RawData.TryGetValue("ConnectionType", out var connectionTypeRaw)
                && Enum.TryParse(connectionTypeRaw, out ConnectionType parsedConnectionType))
            {
                context.ConnectionType = parsedConnectionType;
                context.SupportsBidirectional = parsedConnectionType != ConnectionType.UsbDriver;
            }

            if (result.RawData.TryGetValue("ProbeLevel", out var probeLevelRaw)
                && Enum.TryParse(probeLevelRaw, out DiagnosticCapabilityLevel parsedProbeLevel))
            {
                context.ProbeLevel = parsedProbeLevel;
            }

            if (result.RawData.TryGetValue("DetectedVendor", out var vendorRaw))
            {
                context.DetectedVendor = vendorRaw;
            }

            context.DeviceModel = result.Fingerprint?.ModelName ?? string.Empty;
            return context;
        }

        private static ConnectionType MapConnectionType(string type)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                return ConnectionType.Network;
            }

            switch (type.Trim().ToLowerInvariant())
            {
                case "tcp":
                    return ConnectionType.Network;
                case "serial":
                case "com":
                    return ConnectionType.Serial;
                case "usb":
                case "file":
                    return ConnectionType.UsbDriver;
                default:
                    return ConnectionType.Network;
            }
        }
    }

    public class TelemetryUploadRequest
    {
        public string Source { get; set; } = "UI_MANUAL";
        public object Report { get; set; } = new { };
    }

    public class DirectCommandRequest
    {
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Command { get; set; } = string.Empty;
        public bool IsHex { get; set; } = false;
    }

    public class TestPrintRequest
    {
        public string TargetName { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Protocol { get; set; } = "ZPL";
    }

    public class DiagnosticRequest
    {
        public string PrinterId { get; set; } = string.Empty;
        public string PrinterName { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Protocol { get; set; } = "ZPL";
    }

    public class DiagnosticTargetRequest
    {
        public string? PrinterId { get; set; }
        public string? PrinterName { get; set; }
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Protocol { get; set; } = "ZPL";
    }

    public class DiagnosticMaintenanceRequest : DiagnosticTargetRequest
    {
        /// <summary>
        /// 危险维护命令必须显式设置为 true。
        /// </summary>
        public bool Force { get; set; }

        /// <summary>
        /// 危险命令二次确认口令（如 FACTORY_RESET / CLEAR_BUFFER）。
        /// </summary>
        public string Confirmation { get; set; } = string.Empty;
    }

    public class DispatchDeadLetterReplayRequest
    {
        /// <summary>
        /// 可选：指定 TaskId 时仅重放该死信任务。
        /// </summary>
        public string? TaskId { get; set; }

        /// <summary>
        /// 未指定 TaskId 时，按时间顺序重放前 N 条死信（1-200）。
        /// </summary>
        public int Limit { get; set; } = 20;
    }
}
