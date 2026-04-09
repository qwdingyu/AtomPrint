using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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
    /// <summary>
    /// HTTP polling based cloud bridge:
    /// periodically claims remote jobs, enqueues them locally, and ACKs the remote side.
    /// </summary>
    public class CloudBridgeService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly PrintDispatchService _dispatchService;
        private readonly ILogger<CloudBridgeService> _logger;
        private readonly CloudBridgeOptions _options;
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public CloudBridgeService(
            IServiceScopeFactory scopeFactory,
            IHttpClientFactory httpClientFactory,
            PrintDispatchService dispatchService,
            IOptions<CloudBridgeOptions> options,
            ILogger<CloudBridgeService> logger)
        {
            _scopeFactory = scopeFactory;
            _httpClientFactory = httpClientFactory;
            _dispatchService = dispatchService;
            _logger = logger;
            _options = options.Value ?? new CloudBridgeOptions();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await UpdateStateAsync(state =>
            {
                state.AgentId = _options.AgentId;
                state.Enabled = _options.Enabled;
                state.ServerUrl = _options.ServerUrl ?? string.Empty;
            }, stoppingToken);

            if (!_options.Enabled)
            {
                _logger.LogInformation("CloudBridge disabled.");
                return;
            }

            if (string.IsNullOrWhiteSpace(_options.ServerUrl))
            {
                await UpdateStateErrorAsync("CloudBridge server URL is empty.", stoppingToken);
                _logger.LogWarning("CloudBridge enabled but ServerUrl is empty.");
                return;
            }

            var client = _httpClientFactory.CreateClient(nameof(CloudBridgeService));
            client.Timeout = TimeSpan.FromSeconds(10);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PollOnceAsync(client, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "CloudBridge polling cycle failed.");
                    await UpdateStateErrorAsync(ex.Message, stoppingToken);
                }

                var delayMs = _options.PollIntervalMs <= 0 ? 5000 : _options.PollIntervalMs;
                await Task.Delay(delayMs, stoppingToken);
            }
        }

        private async Task PollOnceAsync(HttpClient client, CancellationToken ct)
        {
            var limit = _options.MaxJobsPerPoll <= 0 ? 5 : Math.Min(_options.MaxJobsPerPoll, 100);
            var claimUri = BuildUri(_options.ServerUrl, _options.ClaimPath, new Dictionary<string, string>
            {
                ["agentId"] = _options.AgentId,
                ["limit"] = limit.ToString()
            });

            using var response = await client.GetAsync(claimUri, ct);
            var payload = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"CloudBridge claim failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            var envelope = ParseClaimEnvelope(payload);
            await UpdateStateAsync(state =>
            {
                state.LastPollAtUtc = DateTime.UtcNow;
                state.PollCount += 1;
                state.LastError = string.Empty;
            }, ct);

            if (envelope.Jobs.Count == 0)
            {
                return;
            }

            var acceptedJobs = 0;
            var duplicateJobs = 0;
            string? batchLastError = null;

            foreach (var job in envelope.Jobs)
            {
                try
                {
                    var result = await _dispatchService.EnqueueAsync(
                        jobType: string.IsNullOrWhiteSpace(job.JobType) ? "text" : job.JobType,
                        address: job.Address ?? string.Empty,
                        type: job.Type ?? "tcp",
                        protocol: job.Protocol ?? "ZPL",
                        payloadJson: !string.IsNullOrWhiteSpace(job.PayloadJson)
                            ? job.PayloadJson
                            : JsonSerializer.Serialize(job.Payload ?? new { }, JsonOptions),
                        taskId: job.TaskId,
                        maxAttempts: job.MaxAttempts,
                        priority: job.Priority,
                        partitionKey: job.PartitionKey,
                        source: "CloudBridge",
                        expirySeconds: job.ExpirySeconds);

                    await AckAsync(client, new CloudBridgeAckRequest
                    {
                        AgentId = _options.AgentId,
                        TaskId = result.TaskId,
                        Accepted = true,
                        IsDuplicate = result.IsDuplicate,
                        Message = result.IsDuplicate ? "Duplicate task reused locally." : "Accepted into local dispatch queue."
                    }, ct);

                    if (result.IsDuplicate) duplicateJobs += 1;
                    else acceptedJobs += 1;
                }
                catch (Exception ex)
                {
                    batchLastError = ex.Message;
                    _logger.LogWarning(
                        ex,
                        "CloudBridge job handling failed. AgentId={AgentId}, TaskId={TaskId}",
                        _options.AgentId,
                        job.TaskId);

                    if (!string.IsNullOrWhiteSpace(job.TaskId))
                    {
                        try
                        {
                            await AckAsync(client, new CloudBridgeAckRequest
                            {
                                AgentId = _options.AgentId,
                                TaskId = job.TaskId,
                                Accepted = false,
                                IsDuplicate = false,
                                Message = BuildFailureAckMessage(ex.Message)
                            }, ct);
                        }
                        catch (Exception ackEx)
                        {
                            _logger.LogWarning(
                                ackEx,
                                "CloudBridge failure ACK failed. AgentId={AgentId}, TaskId={TaskId}",
                                _options.AgentId,
                                job.TaskId);
                        }
                    }
                }
            }

            if (acceptedJobs > 0 || duplicateJobs > 0 || !string.IsNullOrWhiteSpace(batchLastError))
            {
                var nowUtc = DateTime.UtcNow;
                await UpdateStateAsync(state =>
                {
                    if (acceptedJobs > 0 || duplicateJobs > 0)
                    {
                        state.LastSuccessAtUtc = nowUtc;
                        state.AcceptedJobs += acceptedJobs;
                        state.DuplicateJobs += duplicateJobs;
                    }

                    state.LastError = batchLastError ?? string.Empty;
                }, ct);
            }
        }

        private static string BuildFailureAckMessage(string? error)
        {
            const int maxLen = 240;
            if (string.IsNullOrWhiteSpace(error))
            {
                return "Local enqueue failed.";
            }

            var normalized = error.Trim();
            if (normalized.Length <= maxLen)
            {
                return normalized;
            }

            return normalized.Substring(0, maxLen);
        }

        private async Task AckAsync(HttpClient client, CloudBridgeAckRequest ack, CancellationToken ct)
        {
            var uri = BuildUri(_options.ServerUrl, _options.AckPath, null);
            var content = new StringContent(JsonSerializer.Serialize(ack, JsonOptions), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(uri, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"CloudBridge ack failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            }
        }

        private static CloudBridgeClaimEnvelope ParseClaimEnvelope(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new CloudBridgeClaimEnvelope();
            }

            try
            {
                var direct = JsonSerializer.Deserialize<CloudBridgeClaimEnvelope>(json, JsonOptions);
                if (direct != null && direct.Jobs != null)
                {
                    return direct;
                }
            }
            catch
            {
                // fall through
            }

            try
            {
                var wrapped = JsonSerializer.Deserialize<CloudBridgeWrappedClaimEnvelope>(json, JsonOptions);
                if (wrapped?.Data?.Jobs != null)
                {
                    return wrapped.Data;
                }
            }
            catch
            {
                // ignored
            }

            return new CloudBridgeClaimEnvelope();
        }

        private static string BuildUri(string serverUrl, string path, IDictionary<string, string>? query)
        {
            var baseUri = (serverUrl ?? string.Empty).TrimEnd('/');
            var normalizedPath = (path ?? string.Empty).StartsWith("/") ? path : "/" + path;
            var builder = new UriBuilder(baseUri + normalizedPath);
            if (query != null && query.Count > 0)
            {
                builder.Query = string.Join("&", query.Select(pair =>
                    $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
            }
            return builder.ToString();
        }

        private async Task UpdateStateErrorAsync(string message, CancellationToken ct)
        {
            await UpdateStateAsync(state =>
            {
                state.LastPollAtUtc = DateTime.UtcNow;
                state.LastError = message ?? string.Empty;
            }, ct);
        }

        private async Task UpdateStateAsync(Action<CloudBridgeState> update, CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var state = await db.CloudBridgeStates.FirstOrDefaultAsync(x => x.AgentId == _options.AgentId, ct);
            if (state == null)
            {
                state = new CloudBridgeState
                {
                    AgentId = _options.AgentId,
                    Enabled = _options.Enabled,
                    ServerUrl = _options.ServerUrl ?? string.Empty,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                db.CloudBridgeStates.Add(state);
            }

            update(state);
            state.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    public class CloudBridgeClaimEnvelope
    {
        public List<CloudBridgeJob> Jobs { get; set; } = new();
    }

    public class CloudBridgeWrappedClaimEnvelope
    {
        public CloudBridgeClaimEnvelope Data { get; set; } = new();
    }

    public class CloudBridgeJob
    {
        public string TaskId { get; set; } = string.Empty;
        public string JobType { get; set; } = "text";
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Protocol { get; set; } = "ZPL";
        public string? PayloadJson { get; set; }
        public object? Payload { get; set; }
        public int? MaxAttempts { get; set; }
        public int Priority { get; set; }
        public string? PartitionKey { get; set; }
        public int? ExpirySeconds { get; set; }
    }

    public class CloudBridgeAckRequest
    {
        public string AgentId { get; set; } = string.Empty;
        public string TaskId { get; set; } = string.Empty;
        public bool Accepted { get; set; }
        public bool IsDuplicate { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
