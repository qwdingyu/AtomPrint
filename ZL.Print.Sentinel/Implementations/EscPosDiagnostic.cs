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
    /// ESC/POS协议诊断实现 - Epson/Star/Citizen票据打印机专用
    /// </summary>
    public class EscPosDiagnostic : DiagnosticProviderBase
    {
        public override string ProtocolName => "ESC/POS";

        public override DiagnosticCapability GetCapabilities()
        {
            return new DiagnosticCapability
            {
                ProtocolName = "ESC/POS",
                SupportsFingerprint = true,
                SupportsSensorMonitor = true,
                SupportsOdometer = false,
                SupportsCalibration = false,
                SupportsSelfTest = true,
                SupportsConfigBackup = false,
                SupportsFirmwareUpgrade = false,
                SupportedCommands = new List<string>
                {
                    "GS I 65 - 型号ID",
                    "GS I 67 - 固件版本",
                    "DLE EOT 4 - 纸张状态"
                }
            };
        }

        #region Probing Logic

        protected override async Task<bool> ProbeLevel1Async(IConnection connection, DiagnosticContext context)
        {
            // Level 1: 尝试 GS I 65 (型号识别)
            try
            {
                var response = await SendAndRetryAsync(connection, new byte[] { 0x1D, 0x49, 0x41 }, 1000);
                if (response != null && response.Length > 0)
                {
                    string info = Encoding.ASCII.GetString(response);
                    context.DeviceModel = info.Trim();
                    context.DetectedVendor = info.Contains("Epson") || info.Contains("TM") ? "Epson" : "Generic ESC/POS";
                    return true;
                }
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("GS I 65:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel2Async(IConnection connection, DiagnosticContext context)
        {
            // Level 2: 尝试 DLE EOT 4 (实时状态)
            try
            {
                var response = await SendAndRetryAsync(connection, new byte[] { 0x10, 0x04, 0x04 }, 1000);
                return response != null && response.Length > 0;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("DLE EOT 4:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel3Async(IConnection connection, DiagnosticContext context)
        {
            // ESC/POS 通常不支持高阶里程/配置诊断，明确标记为不通过，避免误判。
            return await Task.FromResult(false);
        }

        #endregion

        public override async Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection)
        {
            var fingerprint = new DeviceFingerprint();
            try
            {
                var modelData = await SendAndRetryAsync(connection, new byte[] { 0x1D, 0x49, 0x41 }, 1000);
                if (modelData != null) fingerprint.ModelName = Encoding.ASCII.GetString(modelData).Trim();

                var fwData = await SendAndRetryAsync(connection, new byte[] { 0x1D, 0x49, 0x43 }, 1000);
                if (fwData != null) fingerprint.FirmwareVersion = Encoding.ASCII.GetString(fwData).Trim();
                
                fingerprint.Resolution = 203;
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
                var paperData = await SendAndRetryAsync(connection, new byte[] { 0x10, 0x04, 0x04 }, 1000);
                if (paperData != null && paperData.Length > 0)
                {
                    byte sb = paperData[0];
                    status.IsPaperOut = (sb & 0x60) != 0;
                    status.MediaSensor.IsNormal = !status.IsPaperOut;
                    hasRealtimeData = true;
                }

                var offlineData = await SendAndRetryAsync(connection, new byte[] { 0x10, 0x04, 0x02 }, 1000);
                if (offlineData != null && offlineData.Length > 0)
                {
                    status.IsHeadOpen = (offlineData[0] & 0x04) != 0;
                }
            }
            catch (Exception ex)
            {
                status.Summary = $"读取失败: {ex.Message}";
                status.Severity = StatusSeverity.Unknown;
                status.Availability = ex is TimeoutException ? DataAvailability.Timeout : DataAvailability.Unavailable;
                return status;
            }

            // --- 归一化逻辑 ---
            if (status.IsHeadOpen) {
                status.Summary = "打印机盖已打开";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaperOut) {
                status.Summary = "缺纸";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaused) {
                status.Summary = "设备脱机";
                status.Severity = StatusSeverity.Warning;
            } else {
                status.Summary = "就绪";
                status.Severity = StatusSeverity.Healthy;
            }

            status.Availability = hasRealtimeData ? DataAvailability.Available : DataAvailability.Unavailable;
            return status;
        }

        public override Task<OdometerData> GetOdometerAsync(IConnection connection)
        {
            return Task.FromResult(new OdometerData
            {
                TotalPrintedLength = -1,
                Availability = DataAvailability.Unsupported
            });
        }

        public override Task<bool> CalibrateAsync(IConnection connection)
        {
            return Task.FromResult(false);
        }

        public override async Task<bool> SelfTestAsync(IConnection connection)
        {
            connection.Write(new byte[] { 0x12, 0x56 }); // DC2 V
            return await Task.FromResult(true);
        }

        public override async Task<bool> FactoryResetAsync(IConnection connection)
        {
            connection.Write(new byte[] { 0x1B, 0x40 }); // ESC @
            return await Task.FromResult(true);
        }

        public override async Task<bool> ClearBufferAsync(IConnection connection)
        {
            connection.Write(new byte[] { 0x18 }); // CAN
            return await Task.FromResult(true);
        }

        public override async Task<RawCommandResult> ExecuteRawCommandAsync(
            IConnection connection, 
            string command, 
            bool isHex = false, 
            int timeoutMs = 2000)
        {
            var result = new RawCommandResult { Command = command, IsHexMode = isHex };
            var sw = Stopwatch.StartNew();
            try
            {
                byte[] cmdBytes = isHex ? HexToBytes(command) : Encoding.ASCII.GetBytes(command);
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
            return Task.FromResult(new Dictionary<string, string>());
        }

        public override Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection)
        {
            return Task.FromResult(new List<StoredResource>());
        }
    }
}
