using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ZL.Print.Contracts;

using ZL.Print.Sentinel.Contracts;
using ZL.Print.Sentinel.Core;

namespace ZL.Print.Sentinel.Implementations
{
    /// <summary>
    /// ZPL协议诊断实现 - Zebra打印机专用
    /// 支持完整的设备指纹、传感器监测、里程表读取等功能
    /// </summary>
    public class ZplDiagnostic : DiagnosticProviderBase
    {
        public override string ProtocolName => "ZPL";

        public override DiagnosticCapability GetCapabilities()
        {
            return new DiagnosticCapability
            {
                ProtocolName = "ZPL",
                SupportsFingerprint = true,
                SupportsSensorMonitor = true,
                SupportsOdometer = true,
                SupportsCalibration = true,
                SupportsSelfTest = true,
                SupportsConfigBackup = true,
                SupportsFirmwareUpgrade = false,
                SupportedCommands = new List<string>
                {
                    "~HI - 主机识别",
                    "~HS - 主机状态",
                    "~HM - 内存状态",
                    "~HD - 打印头诊断",
                    "^HH - 配置矩阵",
                    "~HQES - 扩展状态",
                    "~JC - 传感器校准",
                    "~WC - 打印配置标签",
                    "^JUF - 恢复出厂设置"
                }
            };
        }

        #region Probing Logic

        protected override async Task<bool> ProbeLevel1Async(IConnection connection, DiagnosticContext context)
        {
            // Level 1: 尝试 ~HI (主机识别)
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HI\r\n"), 1000);
                if (response != null && response.Length > 0)
                {
                    string hiResponse = Encoding.ASCII.GetString(response);
                    context.DetectedVendor = hiResponse.Contains("ZTC") || hiResponse.Contains("Zebra") ? "Zebra" : "Generic ZPL";
                    context.DeviceModel = hiResponse.Trim();
                    return true;
                }
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add($"~HI:{ex.GetType().Name}");
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel2Async(IConnection connection, DiagnosticContext context)
        {
            // Level 2: 尝试 ~HS (主机状态)
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HS\r\n"), 1000);
                return response != null && response.Length >= 3;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add($"~HS:{ex.GetType().Name}");
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel3Async(IConnection connection, DiagnosticContext context)
        {
            // Level 3: 尝试 ^HH (配置矩阵) - 这是较高级的指令，某些国产机不支持
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("^XA^HH^XZ\r\n"), 2000);
                return response != null && response.Length > 20;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("^HH:" + ex.GetType().Name);
            }
            return false;
        }

        #endregion

        public override async Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection)
        {
            var fingerprint = new DeviceFingerprint();

            try
            {
                // 1. 获取主机识别信息 (~HI)
                var hiData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HI\r\n"), 1000);
                if (hiData != null)
                {
                    ParseHostIdentification(Encoding.ASCII.GetString(hiData), fingerprint);
                }

                // 2. 尝试获取配置矩阵 (^HH)
                var hhData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("^XA^HH^XZ\r\n"), 2000);
                if (hhData != null)
                {
                    ParseConfigurationMatrix(Encoding.ASCII.GetString(hhData), fingerprint);
                }

                // 3. 获取内存状态 (~HM)
                var hmData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HM\r\n"), 1000);
                if (hmData != null)
                {
                    ParseMemoryStatus(Encoding.ASCII.GetString(hmData), fingerprint);
                }
            }
            catch (Exception ex)
            {
                fingerprint.ModelName = $"Error: {ex.Message}";
            }

            return fingerprint;
        }

        public override async Task<SensorStatus> GetSensorStatusAsync(IConnection connection)
        {
            var status = new SensorStatus
            {
                Availability = DataAvailability.Unavailable
            };
            bool hasRealtimeData = false;

            try
            {
                // 使用 ~HS 获取主机状态
                var hsData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HS\r\n"), 1000);
                if (hsData != null && hsData.Length > 0)
                {
                    ParseHostStatus(Encoding.ASCII.GetString(hsData), status);
                    hasRealtimeData = true;
                }

                // 尝试获取扩展状态 (~HQES)
                var hqesData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HQES\r\n"), 1000);
                if (hqesData != null && hqesData.Length > 0)
                {
                    ParseExtendedStatus(Encoding.ASCII.GetString(hqesData), status);
                }
            }
            catch (Exception ex)
            {
                status.MediaSensor.Status = $"Error: {ex.Message}";
                status.Summary = $"读取失败: {ex.Message}";
                status.Severity = StatusSeverity.Unknown;
                status.Availability = ex is TimeoutException ? DataAvailability.Timeout : DataAvailability.Unavailable;
                return status;
            }

            status.Availability = hasRealtimeData ? DataAvailability.Available : DataAvailability.Unavailable;
            return status;
        }

        public override async Task<OdometerData> GetOdometerAsync(IConnection connection)
        {
            var odometer = new OdometerData
            {
                TotalPrintedLength = -1,
                Availability = DataAvailability.Unavailable
            };

            try
            {
                // 使用 ~HD 获取打印头诊断信息
                var hdData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("~HD\r\n"), 1500);
                if (hdData != null && hdData.Length > 0)
                {
                    ParseHeadDiagnostic(Encoding.ASCII.GetString(hdData), odometer);
                    odometer.Availability = DataAvailability.Available;
                }
            }
            catch (Exception ex)
            {
                odometer.Availability = ex is TimeoutException ? DataAvailability.Timeout : DataAvailability.Unavailable;
            }

            return odometer;
        }

        public override async Task<bool> CalibrateAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("~JC\r\n"));
            await Task.Delay(2000);
            return true;
        }

        public override async Task<bool> SelfTestAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("~WC\r\n"));
            return true;
        }

        public override async Task<bool> FactoryResetAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("^XA^JUF^XZ\r\n"));
            await Task.Delay(3000);
            return true;
        }

        public override async Task<bool> ClearBufferAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("~JA\r\n"));
            return true;
        }

        public override async Task<RawCommandResult> ExecuteRawCommandAsync(
            IConnection connection, 
            string command, 
            bool isHex = false, 
            int timeoutMs = 2000)
        {
            var result = new RawCommandResult
            {
                Command = command,
                IsHexMode = isHex
            };

            var sw = Stopwatch.StartNew();
            try
            {
                byte[] cmdBytes = isHex ? HexToBytes(command) : Encoding.ASCII.GetBytes(command + "\r\n");
                connection.Write(cmdBytes);
                
                var response = connection.Read(timeoutMs);
                sw.Stop();

                if (response != null && response.Length > 0)
                {
                    result.RawBytes = response;
                    result.Response = isHex ? BitConverter.ToString(response) : Encoding.ASCII.GetString(response);
                    result.Success = true;
                }
                else
                {
                    result.Response = "(无响应)";
                    result.Success = true;
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = ex.Message;
                sw.Stop();
            }

            result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
            return result;
        }

        public override async Task<Dictionary<string, string>> GetConfigurationSnapshotAsync(IConnection connection)
        {
            var config = new Dictionary<string, string>();
            var data = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("^XA^HH^XZ\r\n"), 2000);
            if (data != null)
            {
                config["HH"] = Encoding.ASCII.GetString(data);
            }
            return config;
        }

        public override async Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection)
        {
            var resources = new List<StoredResource>();
            var data = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("^XA^WD*.*^XZ\r\n"), 2000);
            if (data != null && data.Length > 0)
            {
                var parsed = ParseStoredResources(Encoding.ASCII.GetString(data));
                if (parsed.Count > 0)
                {
                    resources.AddRange(parsed);
                }
                else
                {
                    resources.Add(new StoredResource
                    {
                        Name = "All Objects",
                        Type = "Directory",
                        Size = data.Length,
                        Location = "Unknown"
                    });
                }
            }
            return resources;
        }

        #region Parsing Methods

        private void ParseHostIdentification(string response, DeviceFingerprint fingerprint)
        {
            if (string.IsNullOrEmpty(response)) return;
            // 示例: "ZTC ZT410-203dpi ZPL"
            fingerprint.ModelName = response.Trim();
        }

        private void ParseConfigurationMatrix(string response, DeviceFingerprint fingerprint)
        {
            if (string.IsNullOrEmpty(response)) return;
            var lines = response.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.Contains("FIRMWARE")) fingerprint.FirmwareVersion = ExtractValue(line);
                else if (line.Contains("SERIAL")) fingerprint.SerialNumber = ExtractValue(line);
                else if (line.Contains("RESOLUTION"))
                {
                    if (int.TryParse(ExtractValue(line), out int dpi)) fingerprint.Resolution = dpi;
                }
            }
        }

        private void ParseMemoryStatus(string response, DeviceFingerprint fingerprint)
        {
            if (string.IsNullOrEmpty(response)) return;
            var parts = response.Split(',');
            if (parts.Length >= 2)
            {
                if (long.TryParse(parts[0].Trim(), out long total)) fingerprint.Memory.TotalMemory = total / 1024;
                var availMatch = System.Text.RegularExpressions.Regex.Match(parts[1], @"\d+");
                if (availMatch.Success) fingerprint.Memory.AvailableMemory = long.Parse(availMatch.Value) / 1024;
            }
        }

        private void ParseHostStatus(string response, SensorStatus status)
        {
            // ZPL ~HS 返回三个部分，由 STX (0x02) 和 ETX (0x03) 包装
            var lines = response.Split(new[] { '\x02', '\x03' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 0)
            {
                var line1 = lines[0].Split(',');
                if (line1.Length >= 3)
                {
                    status.IsPaperOut = line1[1] == "1";
                    status.IsPaused = line1[2] == "1";
                }
            }
            if (lines.Length > 1)
            {
                var line2 = lines[1].Split(',');
                if (line2.Length >= 3)
                {
                    status.IsHeadOpen = line2[2] == "1"; 
                    status.IsRibbonOut = line2.Length >= 4 && line2[3] == "1";
                }
            }

            // --- 归一化逻辑 ---
            if (status.IsHeadOpen) {
                status.Summary = "打印头已打开";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaperOut) {
                status.Summary = "缺纸/介质错误";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsRibbonOut) {
                status.Summary = "缺碳带";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaused) {
                status.Summary = "设备暂停";
                status.Severity = StatusSeverity.Warning;
            } else {
                status.Summary = "就绪";
                status.Severity = StatusSeverity.Healthy;
            }
        }

        private void ParseExtendedStatus(string response, SensorStatus status)
        {
            if (response.Contains("TEMP"))
            {
                var match = System.Text.RegularExpressions.Regex.Match(response, @"TEMP:(\d+)");
                if (match.Success)
                {
                    status.HeadTemperature.CurrentTemperature = int.Parse(match.Groups[1].Value);
                    status.HeadTemperature.Status = status.HeadTemperature.CurrentTemperature > 60 ? "Warning" : "Normal";
                }
            }
        }

        private void ParseHeadDiagnostic(string response, OdometerData odometer)
        {
            if (string.IsNullOrEmpty(response)) return;
            var matchInches = System.Text.RegularExpressions.Regex.Match(response, @"(\d+)\s+INCHES");
            if (matchInches.Success) odometer.TotalPrintedLength = long.Parse(matchInches.Groups[1].Value);
            
            var matchLabels = System.Text.RegularExpressions.Regex.Match(response, @"(\d+)\s+LABELS");
            if (matchLabels.Success) odometer.TotalLabelCount = long.Parse(matchLabels.Groups[1].Value);

            odometer.IsMaintenanceDue = odometer.TotalPrintedLength > 1000000;
        }

        private string ExtractValue(string line)
        {
            var parts = line.Split(':');
            return parts.Length > 1 ? parts[1].Trim() : string.Empty;
        }

        private List<StoredResource> ParseStoredResources(string response)
        {
            var resources = new List<StoredResource>();
            if (string.IsNullOrWhiteSpace(response))
            {
                return resources;
            }

            var lines = response.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                // 典型 ^WD 行里经常包含 "R:NAME.EXT,<size>"、"E:FORM.GRF,<size>" 等。
                var locationMatch = Regex.Match(line, @"\b([A-Z]):", RegexOptions.CultureInvariant);
                var fileMatch = Regex.Match(line, @"([A-Za-z0-9_\-]+\.[A-Za-z0-9]{1,8})", RegexOptions.CultureInvariant);
                var sizeMatch = Regex.Match(line, @"(\d+)\s*$", RegexOptions.CultureInvariant);

                if (!fileMatch.Success)
                {
                    continue;
                }

                var fileName = fileMatch.Groups[1].Value;
                var dotIndex = fileName.LastIndexOf('.');
                var extension = dotIndex >= 0 && dotIndex < fileName.Length - 1
                    ? fileName.Substring(dotIndex + 1).ToUpperInvariant()
                    : string.Empty;
                var type = extension switch
                {
                    "FNT" or "TTF" => "Font",
                    "GRF" or "PNG" or "BMP" => "Image",
                    "FMT" or "LBL" => "Form",
                    "ZPL" => "Template",
                    _ => "File"
                };

                long size = 0;
                if (sizeMatch.Success)
                {
                    long.TryParse(sizeMatch.Groups[1].Value, out size);
                }

                resources.Add(new StoredResource
                {
                    Name = fileName,
                    Type = type,
                    Size = size,
                    Location = locationMatch.Success ? locationMatch.Groups[1].Value : "Unknown"
                });
            }

            return resources;
        }

        #endregion
    }
}
