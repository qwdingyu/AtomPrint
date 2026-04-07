using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ZL.Print.Contracts;
using ZL.Print.Sentinel.Contracts;

namespace ZL.Print.Sentinel.Core
{
    /// <summary>
    /// 诊断提供者基类 - 提供工业级加固逻辑，如能力探测、重试和降级策略。
    /// </summary>
    public abstract class DiagnosticProviderBase : IDiagnosticProvider
    {
        public abstract string ProtocolName { get; }

        protected DiagnosticStrategy Strategy { get; } = new DiagnosticStrategy();

        /// <summary>
        /// 更新诊断策略
        /// </summary>
        public void UpdateStrategy(Action<DiagnosticStrategy> configure)
        {
            configure?.Invoke(Strategy);
        }

        public abstract DiagnosticCapability GetCapabilities();

        /// <summary>
        /// 探测打印机能力等级
        /// </summary>
        public virtual async Task<DiagnosticContext> ProbeCapabilitiesAsync(IConnection connection)
        {
            var capabilities = GetCapabilities();
            var context = new DiagnosticContext
            {
                ConnectionType = connection.GetConnectionType(),
                SupportsBidirectional = connection.GetConnectionType() != ConnectionType.UsbDriver
            };

            if (!context.SupportsBidirectional)
            {
                context.ProbeLevel = DiagnosticCapabilityLevel.Basic;
                return context;
            }

            // 支持关闭主动探测：用于高并发场景，避免额外命令占用链路。
            if (!Strategy.EnableProbing)
            {
                context.ProbeLevel = InferProbeLevelFromCapabilities(capabilities);
                context.DetectedVendor = "ProbeDisabled";
                return context;
            }

            // 执行三级探测
            try
            {
                // Level 1: 尝试基础查询
                bool lv1Success = await ProbeLevel1Async(connection, context);
                if (lv1Success)
                {
                    context.ProbeLevel = DiagnosticCapabilityLevel.Basic;
                    
                    // Level 2: 尝试实时状态
                    bool lv2Success = await ProbeLevel2Async(connection, context);
                    if (lv2Success)
                    {
                        context.ProbeLevel = DiagnosticCapabilityLevel.RealtimeStatus;
                        
                        // Level 3: 尝试高级诊断
                        bool lv3Success = await ProbeLevel3Async(connection, context);
                        if (lv3Success)
                        {
                            context.ProbeLevel = DiagnosticCapabilityLevel.AdvancedDiagnostic;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"探测过程中出现异常: {ex.Message}");
            }

            return context;
        }

        protected abstract Task<bool> ProbeLevel1Async(IConnection connection, DiagnosticContext context);
        protected abstract Task<bool> ProbeLevel2Async(IConnection connection, DiagnosticContext context);
        protected abstract Task<bool> ProbeLevel3Async(IConnection connection, DiagnosticContext context);

        public abstract Task<DeviceFingerprint> GetFingerprintAsync(IConnection connection);
        public abstract Task<SensorStatus> GetSensorStatusAsync(IConnection connection);
        public abstract Task<OdometerData> GetOdometerAsync(IConnection connection);

        public virtual async Task<DiagnosticResult> RunFullDiagnosticAsync(IConnection connection)
        {
            var capabilities = GetCapabilities();
            // 1. 首先探测能力 (必须串行)；支持策略关闭探测。
            var context = Strategy.EnableProbing
                ? await ProbeCapabilitiesAsync(connection)
                : BuildContextWithoutProbe(connection, capabilities);

            var result = new DiagnosticResult
            {
                Protocol = ProtocolName,
                Capabilities = capabilities,
                Timestamp = DateTime.UtcNow
            };

            // 2. 串行获取数据，防止 TCP 流数据错位
            // 获取指纹
            result.Fingerprint = await GetFingerprintAsync(connection);

            // 获取传感器状态
            if (!capabilities.SupportsSensorMonitor)
            {
                result.Sensors.Summary = "协议不支持实时状态";
                result.Sensors.Severity = StatusSeverity.Unknown;
                result.Sensors.Availability = DataAvailability.Unsupported;
            }
            else if (context.ProbeLevel >= DiagnosticCapabilityLevel.RealtimeStatus)
            {
                try
                {
                    result.Sensors = await GetSensorStatusAsync(connection);
                }
                catch (Exception ex)
                {
                    if (!Strategy.EnableFallback)
                    {
                        throw;
                    }

                    result.Sensors.Summary = $"读取传感器失败: {ex.Message}";
                    result.Sensors.Severity = StatusSeverity.Unknown;
                    result.Sensors.Availability = ToAvailability(ex);
                    result.RawData["SensorError"] = ex.Message;
                }
            }
            else
            {
                result.Sensors.MediaSensor.Status = $"N/A (Level {context.ProbeLevel})";
                result.Sensors.Summary = $"能力等级不足: {context.ProbeLevel}";
                result.Sensors.Severity = StatusSeverity.Unknown;
                result.Sensors.Availability = DataAvailability.Unavailable;
            }

            // 获取里程表
            if (!capabilities.SupportsOdometer)
            {
                result.Odometer.TotalPrintedLength = -1;
                result.Odometer.Availability = DataAvailability.Unsupported;
            }
            else if (context.ProbeLevel >= DiagnosticCapabilityLevel.AdvancedDiagnostic)
            {
                try
                {
                    result.Odometer = await GetOdometerAsync(connection);
                    if (result.Odometer.Availability == DataAvailability.Unavailable
                        && result.Odometer.TotalPrintedLength >= 0)
                    {
                        result.Odometer.Availability = DataAvailability.Available;
                    }
                }
                catch (Exception ex)
                {
                    if (!Strategy.EnableFallback)
                    {
                        throw;
                    }

                    result.Odometer.TotalPrintedLength = -1;
                    result.Odometer.Availability = ToAvailability(ex);
                    result.RawData["OdometerError"] = ex.Message;
                }
            }
            else
            {
                result.Odometer.TotalPrintedLength = -1;
                result.Odometer.Availability = DataAvailability.Unavailable;
            }

            // 存入探测到的上下文信息
            result.RawData["ProbeLevel"] = context.ProbeLevel.ToString();
            result.RawData["ConnectionType"] = context.ConnectionType.ToString();
            result.RawData["DetectedVendor"] = context.DetectedVendor;
            if (context.FailedCommands.Count > 0)
            {
                result.RawData["FailedCommands"] = string.Join(" | ", context.FailedCommands);
            }

            return result;
        }

        public abstract Task<bool> CalibrateAsync(IConnection connection);
        public abstract Task<bool> SelfTestAsync(IConnection connection);
        public abstract Task<bool> FactoryResetAsync(IConnection connection);
        public abstract Task<bool> ClearBufferAsync(IConnection connection);

        public abstract Task<RawCommandResult> ExecuteRawCommandAsync(
            IConnection connection, 
            string command, 
            bool isHex = false, 
            int timeoutMs = 2000);

        public abstract Task<Dictionary<string, string>> GetConfigurationSnapshotAsync(IConnection connection);
        public abstract Task<List<StoredResource>> ListStoredResourcesAsync(IConnection connection);

        // ==================== 通用工具方法 ====================

        protected async Task<byte[]> SendAndRetryAsync(IConnection connection, byte[] data, int timeoutMs = 1000)
        {
            int effectiveTimeoutMs = ResolveTimeout(timeoutMs);
            int attempts = Math.Max(1, Strategy.RetryCount + 1);
            int preReadDelayMs = Math.Max(20, Math.Min(100, effectiveTimeoutMs / 6));

            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    connection.Write(data);
                    // 轻量等待打印机回包，避免忙等。
                    await Task.Delay(preReadDelayMs);
                    var response = connection.Read(effectiveTimeoutMs);
                    if (response != null && response.Length > 0)
                    {
                        return response;
                    }
                }
                catch
                {
                    if (i == attempts - 1) throw;
                }
                
                // 小步退避，防止在工业链路上放大抖动。
                if (i < attempts - 1)
                {
                    await Task.Delay(Math.Min(250 * (i + 1), effectiveTimeoutMs));
                }
            }

            if (!Strategy.EnableFallback)
            {
                throw new TimeoutException($"No response after {attempts} attempts ({effectiveTimeoutMs}ms each).");
            }

            return Array.Empty<byte>();
        }

        /// <summary>
        /// 统一解析超时参数；当外部设置全局超时后，单命令超时会被上限约束。
        /// </summary>
        protected int ResolveTimeout(int preferredTimeoutMs)
        {
            const int defaultTimeoutMs = 1000;
            int globalTimeoutMs = Strategy.GlobalTimeoutMs > 0 ? Strategy.GlobalTimeoutMs : defaultTimeoutMs;
            int preferred = preferredTimeoutMs > 0 ? preferredTimeoutMs : globalTimeoutMs;
            int bounded = Math.Min(preferred, globalTimeoutMs);
            return Math.Max(50, bounded);
        }

        private static DataAvailability ToAvailability(Exception ex)
        {
            if (HasTimeoutException(ex))
            {
                return DataAvailability.Timeout;
            }

            return DataAvailability.Unavailable;
        }

        private static bool HasTimeoutException(Exception ex)
        {
            Exception? current = ex;
            while (current != null)
            {
                if (current is TimeoutException)
                {
                    return true;
                }

                if (current is IOException io && io.InnerException is TimeoutException)
                {
                    return true;
                }

                current = current.InnerException;
            }

            return false;
        }

        private static DiagnosticCapabilityLevel InferProbeLevelFromCapabilities(DiagnosticCapability capabilities)
        {
            if (capabilities.SupportsOdometer)
            {
                return DiagnosticCapabilityLevel.AdvancedDiagnostic;
            }

            if (capabilities.SupportsSensorMonitor)
            {
                return DiagnosticCapabilityLevel.RealtimeStatus;
            }

            return DiagnosticCapabilityLevel.Basic;
        }

        private static DiagnosticContext BuildContextWithoutProbe(IConnection connection, DiagnosticCapability capabilities)
        {
            return new DiagnosticContext
            {
                ConnectionType = connection.GetConnectionType(),
                SupportsBidirectional = connection.GetConnectionType() != ConnectionType.UsbDriver,
                ProbeLevel = connection.GetConnectionType() == ConnectionType.UsbDriver
                    ? DiagnosticCapabilityLevel.Basic
                    : InferProbeLevelFromCapabilities(capabilities),
                DetectedVendor = "ProbeDisabled"
            };
        }

        protected byte[] HexToBytes(string hex)
        {
            hex = hex.Replace(" ", "").Replace("\n", "").Replace("\r", "");
            if (hex.Length % 2 != 0) hex = "0" + hex;
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < hex.Length; i += 2)
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            return bytes;
        }
    }
}
