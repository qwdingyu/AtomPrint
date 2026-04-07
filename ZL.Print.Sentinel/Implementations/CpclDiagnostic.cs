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
    /// CPCL协议诊断实现 - Intermec/Honeywell/Zebra Mobile专用
    /// 支持设备指纹、传感器监测等功能
    /// </summary>
    public class CpclDiagnostic : DiagnosticProviderBase
    {
        public override string ProtocolName => "CPCL";

        public override DiagnosticCapability GetCapabilities()
        {
            return new DiagnosticCapability
            {
                ProtocolName = "CPCL",
                SupportsFingerprint = true,
                SupportsSensorMonitor = true,
                SupportsOdometer = false,
                SupportsCalibration = true,
                SupportsSelfTest = true,
                SupportsConfigBackup = false,
                SupportsFirmwareUpgrade = false,
                SupportedCommands = new List<string>
                {
                    "! U1 getvar \"device.unique_id\" - 序列号",
                    "! U1 getvar \"device.firmware_version\" - 固件版本",
                    "! U1 getvar \"media.status\" - 介质状态",
                    "! U1 getvar \"ribbon.status\" - 碳带状态",
                    "! U1 getvar \"device.head_up\" - 打印头状态",
                    "SELFTEST - 自检打印"
                }
            };
        }

        #region Probing Logic

        protected override async Task<bool> ProbeLevel1Async(IConnection connection, DiagnosticContext context)
        {
            // Level 1: 尝试 ! U1 getvar "device.product_name"
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.product_name\"\r\n"), 1500);
                if (response != null && response.Length > 0)
                {
                    string text = Encoding.ASCII.GetString(response);
                    context.DeviceModel = ExtractCpclValue(text);
                    context.DetectedVendor = text.Contains("Zebra") ? "Zebra" : "Generic CPCL";
                    return true;
                }
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("getvar product_name:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel2Async(IConnection connection, DiagnosticContext context)
        {
            // Level 2: 尝试 ! U1 getvar "media.status"
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"media.status\"\r\n"), 1500);
                return response != null && response.Length > 0;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("getvar media.status:" + ex.GetType().Name);
            }
            return false;
        }

        protected override async Task<bool> ProbeLevel3Async(IConnection connection, DiagnosticContext context)
        {
            // Level 3: 尝试获取内部变量，很多国产CPCL机不支持 getvar
            try
            {
                var response = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.unique_id\"\r\n"), 1500);
                return response != null && response.Length > 5;
            }
            catch (Exception ex)
            {
                context.FailedCommands.Add("getvar device.unique_id:" + ex.GetType().Name);
            }
            return false;
        }

        #endregion

        public override async Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection)
        {
            var fingerprint = new DeviceFingerprint();
            try
            {
                // 获取序列号
                var snData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.unique_id\"\r\n"), 1500);
                if (snData != null) fingerprint.SerialNumber = ExtractCpclValue(Encoding.ASCII.GetString(snData));

                // 获取固件
                var fwData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.firmware_version\"\r\n"), 1500);
                if (fwData != null) fingerprint.FirmwareVersion = ExtractCpclValue(Encoding.ASCII.GetString(fwData));

                // 获取型号
                var modelData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.product_name\"\r\n"), 1500);
                if (modelData != null) fingerprint.ModelName = ExtractCpclValue(Encoding.ASCII.GetString(modelData));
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
                // 纸张状态
                var mediaData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"media.status\"\r\n"), 1500);
                if (mediaData != null && mediaData.Length > 0)
                {
                    string res = Encoding.ASCII.GetString(mediaData).ToLower();
                    status.IsPaperOut = res.Contains("out") || res.Contains("not_found");
                    status.MediaSensor.IsNormal = !status.IsPaperOut;
                    status.MediaSensor.Status = status.IsPaperOut ? "Paper Out" : "Normal";
                    hasRealtimeData = true;
                }

                // 打印头状态
                var headData = await SendAndRetryAsync(connection, Encoding.ASCII.GetBytes("! U1 getvar \"device.head_up\"\r\n"), 1500);
                if (headData != null && headData.Length > 0)
                {
                    string res = Encoding.ASCII.GetString(headData).ToLower();
                    status.IsHeadOpen = res.Contains("true") || res.Contains("1") || res.Contains("up");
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
                status.Summary = "打印头已打开";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaperOut) {
                status.Summary = "缺纸";
                status.Severity = StatusSeverity.Critical;
            } else if (status.IsPaused) {
                status.Summary = "设备暂停";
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

        public override async Task<bool> CalibrateAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("! U1 setvar \"media.sense_mode\" \"gap\"\r\n"));
            await Task.Delay(2000);
            return true;
        }

        public override async Task<bool> SelfTestAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("SELFTEST\r\n"));
            return true;
        }

        public override async Task<bool> FactoryResetAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("RESET\r\n"));
            return true;
        }

        public override async Task<bool> ClearBufferAsync(IConnection connection)
        {
            connection.Write(Encoding.ASCII.GetBytes("CANCEL\r\n"));
            return true;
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
            return Task.FromResult(new Dictionary<string, string>());
        }

        public override Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection)
        {
            return Task.FromResult(new List<StoredResource>());
        }

        private string ExtractCpclValue(string response)
        {
            var parts = response.Split(':');
            return parts.Length > 1 ? parts[1].Trim().Trim('"') : response.Trim();
        }
    }
}
