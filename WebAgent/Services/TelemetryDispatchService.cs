using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    public class TelemetryDispatchService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<TelemetryDispatchService> _logger;
        private readonly TelemetryOptions _options;

        public TelemetryDispatchService(
            IServiceScopeFactory scopeFactory,
            IHttpClientFactory httpClientFactory,
            IOptions<TelemetryOptions> options,
            ILogger<TelemetryDispatchService> logger)
        {
            _scopeFactory = scopeFactory;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _options = options.Value ?? new TelemetryOptions();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await NormalizePendingItemsAsync(stoppingToken);
                    if (_options.Enabled && !string.IsNullOrWhiteSpace(_options.Endpoint))
                    {
                        await FlushOnceAsync(stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Telemetry dispatch cycle failed.");
                }

                var delayMs = _options.FlushIntervalMs <= 0 ? 5000 : _options.FlushIntervalMs;
                await Task.Delay(delayMs, stoppingToken);
            }
        }

        private async Task NormalizePendingItemsAsync(CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var items = await db.TelemetryOutboxItems
                .Where(x => x.Status == "Paused" || x.Status == "Blocked")
                .Take(100)
                .ToListAsync(ct);

            if (items.Count == 0)
            {
                return;
            }

            foreach (var item in items)
            {
                item.Endpoint = string.IsNullOrWhiteSpace(item.Endpoint) ? _options.Endpoint ?? string.Empty : item.Endpoint;
                item.Status = _options.Enabled && !string.IsNullOrWhiteSpace(item.Endpoint) ? "Queued" : item.Status;
                item.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);
        }

        private async Task FlushOnceAsync(CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var batchSize = _options.BatchSize <= 0 ? 20 : Math.Min(_options.BatchSize, 200);
            var now = DateTime.UtcNow;
            var items = await db.TelemetryOutboxItems
                .Where(x => (x.Status == "Queued" || x.Status == "Retrying") && x.NextAttemptAtUtc <= now)
                .OrderBy(x => x.NextAttemptAtUtc)
                .Take(batchSize)
                .ToListAsync(ct);

            if (items.Count == 0)
            {
                return;
            }

            var client = _httpClientFactory.CreateClient(nameof(TelemetryDispatchService));
            client.Timeout = TimeSpan.FromSeconds(5);

            foreach (var item in items)
            {
                try
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, item.Endpoint)
                    {
                        Content = new StringContent(item.PayloadJson, Encoding.UTF8, "application/json")
                    };
                    request.Headers.Add("X-Atom-Telemetry-Source", item.Source);
                    request.Headers.Add("X-Atom-Telemetry-Event", item.EventType);

                    using var response = await client.SendAsync(request, ct);
                    item.AttemptCount += 1;
                    item.UpdatedAtUtc = DateTime.UtcNow;
                    if (response.IsSuccessStatusCode)
                    {
                        item.Status = "Success";
                        item.CompletedAtUtc = DateTime.UtcNow;
                        item.LastError = string.Empty;
                    }
                    else
                    {
                        ScheduleRetry(item, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
                    }
                }
                catch (Exception ex)
                {
                    item.AttemptCount += 1;
                    item.UpdatedAtUtc = DateTime.UtcNow;
                    ScheduleRetry(item, ex.Message);
                }
            }

            await db.SaveChangesAsync(ct);
        }

        private void ScheduleRetry(TelemetryOutboxItem item, string error)
        {
            item.LastError = error ?? string.Empty;
            var maxAttempts = _options.MaxAttempts <= 0 ? 5 : _options.MaxAttempts;
            if (item.AttemptCount >= maxAttempts)
            {
                item.Status = "DeadLetter";
                item.CompletedAtUtc = DateTime.UtcNow;
                return;
            }

            var baseDelay = _options.RetryBaseDelaySeconds <= 0 ? 5 : _options.RetryBaseDelaySeconds;
            var maxDelay = _options.RetryMaxDelaySeconds < baseDelay ? baseDelay : _options.RetryMaxDelaySeconds;
            var factor = Math.Pow(2, Math.Max(0, item.AttemptCount - 1));
            var delay = Math.Min(maxDelay, (int)Math.Round(baseDelay * factor));
            item.Status = "Retrying";
            item.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(delay);
        }
    }
}
