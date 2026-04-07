using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using System.Net.Http;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    public class WebhookService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<WebhookService> _logger;
        private readonly HttpClient _httpClient;

        public WebhookService(
            IServiceScopeFactory scopeFactory,
            IHttpClientFactory httpClientFactory,
            ILogger<WebhookService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _httpClient = httpClientFactory.CreateClient(nameof(WebhookService));
            _httpClient.Timeout = TimeSpan.FromSeconds(5);
        }

        public async Task NotifyAsync(string eventType, object payload)
        {
            if (string.IsNullOrWhiteSpace(eventType))
            {
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var urls = await db.PrintWebhooks.AsNoTracking()
                .Where(w => w.IsEnabled &&
                            w.EventType != null &&
                            w.Url != null &&
                            w.EventType == eventType)
                .Select(w => w.Url!)
                .ToListAsync();

            if (urls.Count == 0)
            {
                return;
            }

            var json = JsonSerializer.Serialize(payload);
            foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var content = new StringContent(json, Encoding.UTF8, "application/json");
                    using var response = await _httpClient.PostAsync(url, content);
                    if (response.IsSuccessStatusCode)
                    {
                        _logger.LogInformation("Webhook notified. Event: {EventType}, Url: {Url}, Status: {Status}",
                            eventType, url, response.StatusCode);
                    }
                    else
                    {
                        _logger.LogWarning("Webhook responded with non-success status. Event: {EventType}, Url: {Url}, Status: {Status}",
                            eventType, url, response.StatusCode);
                    }
                }
                catch (Exception ex)
                {
                    // 单个回调失败不影响其余 URL，避免“一个故障拖垮全局通知”。
                    _logger.LogError(ex, "Webhook delivery failed. Event: {EventType}, Url: {Url}", eventType, url);
                }
            }
        }
    }
}
