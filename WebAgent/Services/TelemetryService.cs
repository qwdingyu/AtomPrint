using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZL.Print.Sentinel.Contracts;
using ZL.Print.Sentinel.Core;
using ZL.Print.WebAgent.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 遥测服务 - 负责将诊断数据上报到云端进行分析和改进
    /// 帮助优化协议库的兼容性和稳定性
    /// </summary>
    public class TelemetryService
    {
        private readonly ILogger<TelemetryService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly TelemetryOptions _options;
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public TelemetryService(
            ILogger<TelemetryService> logger,
            IServiceScopeFactory scopeFactory,
            IOptions<TelemetryOptions> options)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _options = options.Value ?? new TelemetryOptions();
        }

        /// <summary>
        /// 异步上报兼容性报告
        /// </summary>
        public async Task ReportCompatibilityAsync(DiagnosticResult result, DiagnosticContext context)
        {
            try
            {
                // 构建遥测报告
                var report = new
                {
                    Timestamp = DateTime.UtcNow,
                    Protocol = result.Protocol,
                    Vendor = context.DetectedVendor ?? "Unknown",
                    Model = result.Fingerprint?.ModelName ?? "Unknown",
                    Firmware = result.Fingerprint?.FirmwareVersion ?? "Unknown",
                    ConnectionType = context.ConnectionType.ToString(),
                    ProbeLevel = context.ProbeLevel.ToString(),
                    Success = result.Fingerprint != null,
                    RawData = result.RawData
                };

                await EnqueueAsync("AUTO_DIAGNOSTIC", "COMPATIBILITY", report);
                _logger.LogDebug("遥测数据已入队: {Protocol} - {Model}", result.Protocol, report.Model);
            }
            catch (Exception ex)
            {
                // 遥测失败不应影响主流程
                _logger.LogWarning(ex, "遥测数据上报失败,已忽略");
            }
        }

        /// <summary>
        /// 上报错误信息
        /// </summary>
        public async Task ReportErrorAsync(string protocol, string error, string context)
        {
            try
            {
                var errorReport = new
                {
                    Timestamp = DateTime.UtcNow,
                    Protocol = protocol,
                    Error = error,
                    Context = context
                };

                await EnqueueAsync("AUTO_ERROR", "ERROR", errorReport);
                _logger.LogDebug("错误遥测已入队: {Protocol} - {Error}", protocol, error);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "错误遥测上报失败,已忽略");
            }
        }

        public async Task<TelemetryOutboxItem> EnqueueAsync(string source, string eventType, object payload)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var endpoint = (_options.Endpoint ?? string.Empty).Trim();
            var status = !_options.Enabled
                ? "Paused"
                : string.IsNullOrWhiteSpace(endpoint)
                    ? "Blocked"
                    : "Queued";

            var item = new TelemetryOutboxItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Source = string.IsNullOrWhiteSpace(source) ? "UNKNOWN" : source.Trim(),
                EventType = string.IsNullOrWhiteSpace(eventType) ? "UNKNOWN" : eventType.Trim(),
                PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
                Endpoint = endpoint,
                Status = status,
                AttemptCount = 0,
                NextAttemptAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            db.TelemetryOutboxItems.Add(item);
            await db.SaveChangesAsync();
            return item;
        }

        public async Task<object> GetOutboxStatusAsync()
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var rows = await db.TelemetryOutboxItems
                .AsNoTracking()
                .GroupBy(x => x.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();
            var latest = await db.TelemetryOutboxItems
                .AsNoTracking()
                .OrderByDescending(x => x.UpdatedAtUtc)
                .Take(10)
                .ToListAsync();

            return new
            {
                Enabled = _options.Enabled,
                Endpoint = _options.Endpoint,
                StatusBreakdown = rows,
                Recent = latest
            };
        }
    }
}
