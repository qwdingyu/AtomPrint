using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ZL.Print.Contracts;
using ZL.Print.Sentinel.Contracts;
using ZL.Print.Sentinel.Implementations;
using ZL.Print.Sentinel.Core;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Data;
using Microsoft.EntityFrameworkCore;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 诊断编排器 - 统一管理所有协议的诊断提供者
    /// 负责路由、缓存和协调各协议的诊断逻辑
    /// </summary>
    public class DiagnosticOrchestrator
    {
        private readonly ILogger<DiagnosticOrchestrator> _logger;
        private readonly Dictionary<string, IDiagnosticProvider> _providers;
        private int _healthCheckTimeoutMs = 350;

        public DiagnosticOrchestrator(ILogger<DiagnosticOrchestrator> logger)
        {
            _logger = logger;
            
            // 注册所有协议的诊断提供者
            _providers = new Dictionary<string, IDiagnosticProvider>(StringComparer.OrdinalIgnoreCase)
            {
                ["ZPL"] = new ZplDiagnostic(),
                ["TSPL"] = new TsplDiagnostic(),
                ["CPCL"] = new CpclDiagnostic(),
                ["ESC/POS"] = new EscPosDiagnostic(),
                ["ESCPOS"] = new EscPosDiagnostic() // 别名
            };

            _logger.LogInformation("诊断编排器已初始化，支持 {Count} 个协议", _providers.Count);
        }

        /// <summary>
        /// 从数据库同步系统配置到诊断引擎
        /// </summary>
        public async Task SyncSettingsAsync(PrintDbContext db)
        {
            try
            {
                var @params = await db.SystemParameters
                    .Where(p => p.Key.StartsWith("Diagnostic."))
                    .ToListAsync();

                if (!@params.Any()) return;

                int retryCount = ParseIntParam(@params, "Diagnostic.RetryCount", 2, 0, 5);
                int timeoutMs = ParseIntParam(@params, "Diagnostic.TimeoutMs", 2000, 100, 30000);
                int healthCheckTimeoutMs = ParseIntParam(@params, "Diagnostic.HealthCheckTimeoutMs", 350, 100, 2000);
                bool probeEnabled = ParseBoolParam(@params, "Diagnostic.ProbeEnabled", true);
                bool fallbackEnabled = ParseBoolParam(@params, "Diagnostic.FallbackEnabled", true);
                _healthCheckTimeoutMs = healthCheckTimeoutMs;

                _logger.LogInformation(
                    "同步诊断配置: 重试={Retry}, 超时={Timeout}ms, 探测={Probe}, 降级={Fallback}, 健康探测超时={HealthTimeout}ms",
                    retryCount,
                    timeoutMs,
                    probeEnabled,
                    fallbackEnabled,
                    _healthCheckTimeoutMs);

                foreach (var provider in _providers.Values)
                {
                    if (provider is DiagnosticProviderBase baseProvider)
                    {
                        baseProvider.UpdateStrategy(s =>
                        {
                            s.RetryCount = retryCount;
                            s.GlobalTimeoutMs = timeoutMs;
                            s.EnableProbing = probeEnabled;
                            s.EnableFallback = fallbackEnabled;
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "同步诊断配置时出错");
            }
        }

        /// <summary>
        /// 获取指定协议的诊断提供者
        /// </summary>
        public IDiagnosticProvider GetProvider(string protocol)
        {
            if (string.IsNullOrEmpty(protocol))
            {
                throw new ArgumentException("协议名称不能为空", nameof(protocol));
            }

            if (_providers.TryGetValue(protocol, out var provider))
            {
                return provider;
            }

            throw new NotSupportedException($"不支持的协议: {protocol}。当前支持: {string.Join(", ", _providers.Keys)}");
        }

        /// <summary>
        /// 轻量健康探测：用于后台监控场景，优先保证不阻塞主打印链路。
        /// </summary>
        public async Task<string> TryGetHealthSummaryAsync(IConnection connection, string type, string protocol)
        {
            if (!IsProtocolSupported(protocol))
            {
                return string.Empty;
            }

            try
            {
                // 使用瞬时 provider，避免修改线上 provider 的共享策略。
                var provider = CreateTransientProvider(protocol);
                provider.UpdateStrategy(s =>
                {
                    s.EnableProbing = false;
                    s.EnableFallback = true;
                    s.RetryCount = 0;
                    s.GlobalTimeoutMs = _healthCheckTimeoutMs;
                });

                var sensors = await provider.GetSensorStatusAsync(connection);
                if (sensors.Availability == DataAvailability.Unavailable
                    || sensors.Availability == DataAvailability.Timeout
                    || string.IsNullOrWhiteSpace(sensors.Summary))
                {
                    return string.Empty;
                }

                return sensors.Summary;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "轻量健康探测失败: Protocol={Protocol}, Type={Type}", protocol, type);
                return string.Empty;
            }
        }

        /// <summary>
        /// 获取所有协议的诊断能力声明
        /// </summary>
        public Dictionary<string, DiagnosticCapability> GetAllCapabilities()
        {
            var result = new Dictionary<string, DiagnosticCapability>();
            
            foreach (var kvp in _providers)
            {
                try
                {
                    result[kvp.Key] = kvp.Value.GetCapabilities();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "获取 {Protocol} 协议能力声明时出错", kvp.Key);
                }
            }

            return result;
        }

        /// <summary>
        /// 检查指定协议是否被支持
        /// </summary>
        public bool IsProtocolSupported(string protocol)
        {
            return !string.IsNullOrEmpty(protocol) && _providers.ContainsKey(protocol);
        }

        /// <summary>
        /// 获取所有支持的协议名称
        /// </summary>
        public IEnumerable<string> GetSupportedProtocols()
        {
            return _providers.Keys.Distinct();
        }

        private static DiagnosticProviderBase CreateTransientProvider(string protocol)
        {
            switch (NormalizeProtocol(protocol))
            {
                case "ZPL":
                    return new ZplDiagnostic();
                case "TSPL":
                    return new TsplDiagnostic();
                case "CPCL":
                    return new CpclDiagnostic();
                case "ESC/POS":
                    return new EscPosDiagnostic();
                default:
                    throw new NotSupportedException($"不支持的协议: {protocol}");
            }
        }

        private static string NormalizeProtocol(string protocol)
        {
            if (string.IsNullOrWhiteSpace(protocol))
            {
                return string.Empty;
            }

            var normalized = protocol.Trim().ToUpperInvariant();
            return normalized == "ESCPOS" ? "ESC/POS" : normalized;
        }

        private static int ParseIntParam(
            List<SystemParameter> parameters,
            string key,
            int defaultValue,
            int minValue,
            int maxValue)
        {
            var raw = parameters.FirstOrDefault(p => p.Key == key)?.Value;
            if (!int.TryParse(raw, out var parsed))
            {
                return defaultValue;
            }

            return Math.Min(maxValue, Math.Max(minValue, parsed));
        }

        private static bool ParseBoolParam(List<SystemParameter> parameters, string key, bool defaultValue)
        {
            var raw = parameters.FirstOrDefault(p => p.Key == key)?.Value;
            if (!bool.TryParse(raw, out var parsed))
            {
                return defaultValue;
            }

            return parsed;
        }
    }
}
