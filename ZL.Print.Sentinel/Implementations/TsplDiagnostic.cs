using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using ZL.Print.Contracts;

using ZL.Print.Sentinel.Contracts;
using ZL.Print.Sentinel.Core;

namespace ZL.Print.Sentinel.Implementations
{
    /// <summary>
    /// TSPL协议诊断实现 - TSC/Argox打印机专用
    /// 支持设备指纹、传感器监测、里程表读取等功能
    /// </summary>
    public class TsplDiagnostic : DiagnosticProviderBase
    {
        public override string ProtocolName => "TSPL";

        public override DiagnosticCapability GetCapabilities()
        {
            return new DiagnosticCapability
            {
                ProtocolName = "TSPL",
                SupportsFingerprint = true,
                SupportsSensorMonitor = true,
                SupportsOdometer = true,
                SupportsCalibration = true,
                SupportsSelfTest = true,
                SupportsConfigBackup = false,
                SupportsFirmwareUpgrade = false,
                SupportedCommands = new List<string>
                {
                    "<ESC>A - 获取打印机信息",
                    "<ESC>!? - 获取状态",
                    "<ESC>!M - 获取内存信息",
                    "<ESC>!T - 获取打印里程",
                    "<ESC>!R - 获取碳带信息",
                    "<ESC>!C - 获取切刀计数",
                    "SELFTEST - 自检打印",
                    "INITIALPRINTER - 恢复出厂",
                    "KILL - 清空缓存"
                }
            };
        }

        #region Probing Logic

        protected override async Task<bool> ProbeLevel1Async(IConnection connection, DiagnosticContext context)
        {
            // Level 1: 尝试 <ESC>A (获取打印机信息)
            try
            {
                var response = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x41, 0x0D, 0x0A }, 1000);
                if (response != null && response.Length > 0)
                {
                    string info = Encoding.ASCII.GetString(response);
                    context.DetectedVendor = info.Contains("TSC") || info.Contains("TTP") ? "TSC" : "Generic TSPL";
                    context.DeviceModel = info.Trim();
                    return true;
                }
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("ESC A:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel2Async(IConnection connection, DiagnosticContext context)
        {
            // Level 2: 尝试 <ESC>!? (实时状态)
            try
            {
                var response = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x3F }, 1000);
                return response != null && response.Length > 0;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("ESC !?:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel3Async(IConnection connection, DiagnosticContext context)
        {
            // Level 3: 尝试 <ESC>!T (打印里程) - 经济机型可能不支持
            try
            {
                var response = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x54, 0x0D, 0x0A }, 1000);
                return response != null && response.Length > 5;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("ESC !T:" + ex.GetType().Name);
            }
            return false;
        }

        #endregion

        public override async Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection)
        {
            var fingerprint = new DeviceFingerprint();

            try
            {
                // 1. 获取打印机信息 (<ESC>A)
                var infoData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x41, 0x0D, 0x0A }, 1000);
                if (infoData != null)
                {
                    ParsePrinterInfo(Encoding.ASCII.GetString(infoData), fingerprint);
                }

                // 2. 获取内存信息 (<ESC>!M)
                var memData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x4D, 0x0D, 0x0A }, 1000);
                if (memData != null)
                {
                    ParseMemoryInfo(Encoding.ASCII.GetString(memData), fingerprint);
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
                // 使用 <ESC>!? 获取状态
                var statusData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x3F }, 1000);
                if (statusData != null && statusData.Length > 0)
                {
                    ParseStatusByte(statusData[0], status);
                    hasRealtimeData = true;
                }

                // 尝试获取碳带信息 (<ESC>!R)
                var ribbonData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x52, 0x0D, 0x0A }, 1000);
                if (ribbonData != null)
                {
                    ParseRibbonInfo(Encoding.ASCII.GetString(ribbonData), status);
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
                // 使用 <ESC>!T 获取打印里程
                var odometerData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x54, 0x0D, 0x0A }, 1000);
                if (odometerData != null && odometerData.Length > 0)
                {
                    ParseOdometerInfo(Encoding.ASCII.GetString(odometerData), odometer);
                    odometer.Availability = DataAvailability.Available;
                }

                // 尝试获取切刀计数 (<ESC>!C)
                var cutterData = await SendAndRetryAsync(connection, new byte[] { 0x1B, 0x21, 0x43, 0x0D, 0x0A }, 1000);
                if (cutterData != null && cutterData.Length > 0)
                {
                    ParseCutterCount(Encoding.ASCII.GetString(cutterData), odometer);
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
            connection.Write(Encoding.ASCII.GetBytes("AUTOSENSE\r\n"));
            await Task.Delay(3000);
            return true;
        }

        public override async Task<bool> SelfTestAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("SELFTEST\r\n"));
            return true;
        }

        public override async Task<bool> FactoryResetAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("INITIALPRINTER\r\n"));
            await Task.Delay(5000);
            return true;
        }

        public override async Task<bool> ClearBufferAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("KILL\r\n"));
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

        public override Task<Dictionary<string, string>> GetConfigurationSnapshotAsync(IConnection connection)
        {
            var config = new Dictionary<string, string> { ["Note"] = "TSPL configuration requires multiple SGD-like commands." };
            return Task.FromResult(config);
        }

        public override Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection)
        {
            return Task.FromResult(new List<StoredResource>());
        }

        #region Parsing Methods

        private void ParsePrinterInfo(string response, DeviceFingerprint fingerprint)
        {
            var lines = response.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.ToUpper().Contains("MODEL:")) fingerprint.ModelName = ExtractValue(line);
                else if (line.ToUpper().Contains("FIRMWARE:")) fingerprint.FirmwareVersion = ExtractValue(line);
                else if (line.ToUpper().Contains("SERIAL:")) fingerprint.SerialNumber = ExtractValue(line);
                else if (line.ToUpper().Contains("RESOLUTION:"))
                {
                    var dpiStr = ExtractValue(line);
                    if (int.TryParse(System.Text.RegularExpressions.Regex.Match(dpiStr, @"\d+").Value, out int dpi))
                        fingerprint.Resolution = dpi;
                }
            }
        }

        private void ParseMemoryInfo(string response, DeviceFingerprint fingerprint)
        {
            var parts = response.Split(',');
            foreach (var part in parts)
            {
                var match = System.Text.RegularExpressions.Regex.Match(part, @"(\d+)\s*(MB|KB|B)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    long val = long.Parse(match.Groups[1].Value);
                    string unit = match.Groups[2].Value.ToUpper();
                    if (unit == "MB") val *= 1024;
                    else if (unit == "B") val /= 1024;

                    if (part.ToUpper().Contains("TOTAL")) fingerprint.Memory.TotalMemory = val;
                    else if (part.ToUpper().Contains("FREE")) fingerprint.Memory.AvailableMemory = val;
                }
            }
        }

        private void ParseStatusByte(byte statusByte, SensorStatus status)
        {
            status.IsHeadOpen = (statusByte & 0x01) != 0;
            status.IsPaperOut = (statusByte & 0x04) != 0;
            status.IsRibbonOut = (statusByte & 0x08) != 0;
            status.IsPaused = (statusByte & 0x10) != 0;

            status.MediaSensor.IsNormal = !status.IsPaperOut;
            status.MediaSensor.Status = status.IsPaperOut ? "Paper Out" : "Normal";

            // --- 归一化逻辑 ---
            if (status.IsHeadOpen) {
                status.Summary = "打印头已打开";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaperOut) {
                status.Summary = "缺纸";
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

        private void ParseRibbonInfo(string response, SensorStatus status)
        {
            if (response.ToUpper().Contains("OK") || response.ToUpper().Contains("NORMAL"))
            {
                status.RibbonSensor.IsNormal = true;
                status.RibbonSensor.Status = "Normal";
            }
        }

        private void ParseOdometerInfo(string response, OdometerData odometer)
        {
            var matchDigits = System.Text.RegularExpressions.Regex.Matches(response, @"\d+");
            if (matchDigits.Count > 0)
                odometer.TotalPrintedLength = long.Parse(matchDigits[0].Value);
            
            odometer.IsMaintenanceDue = odometer.TotalPrintedLength > 1000000;
        }

        private void ParseCutterCount(string response, OdometerData odometer)
        {
            var match = System.Text.RegularExpressions.Regex.Match(response, @"\d+");
            if (match.Success) odometer.CutterCount = long.Parse(match.Value);
        }

        private string ExtractValue(string line)
        {
            var parts = line.Split(new[] { ':', '=' }, 2);
            return parts.Length > 1 ? parts[1].Trim() : string.Empty;
        }

        #endregion
    }
}
