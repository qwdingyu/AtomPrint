using Microsoft.Extensions.Options;
using System.Text.Json;
using ZL.Print.WebAgent.Models;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 打印分发后台工作器：
    /// 从持久队列拉取任务，执行并按策略处理成功/重试/死信。
    /// 设计目标：
    /// 1) 常驻稳定运行，不因单任务异常中断主循环；
    /// 2) 可控重试，避免不可重试任务反复占用队列；
    /// 3) 分组公平调度，降低单分组长期霸占风险。
    /// </summary>
    public class PrintDispatchWorker : BackgroundService
    {
        private readonly ILogger<PrintDispatchWorker> _logger;
        private readonly PrintDispatchService _dispatchService;
        private readonly PrintExecutionService _executionService;
        private readonly WebhookService _webhookService;
        private readonly PrintDispatchOptions _options;
        private readonly object _partitionLock = new();
        private readonly Dictionary<string, DateTime> _partitionNextAvailableAtUtc = new(StringComparer.Ordinal);
        private DateTime _lastRecoveryAtUtc = DateTime.MinValue;

        public PrintDispatchWorker(
            ILogger<PrintDispatchWorker> logger,
            PrintDispatchService dispatchService,
            PrintExecutionService executionService,
            WebhookService webhookService,
            IOptions<PrintDispatchOptions> options)
        {
            _logger = logger;
            _dispatchService = dispatchService;
            _executionService = executionService;
            _webhookService = webhookService;
            _options = options.Value ?? new PrintDispatchOptions();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // 启动时将关键参数写日志，方便现场排障时核对实际生效配置。
            var pollIntervalMs = _options.PollIntervalMs <= 0 ? 300 : _options.PollIntervalMs;
            var batchSize = _options.BatchSize <= 0 ? 20 : _options.BatchSize;
            var recoveryIntervalSeconds = _options.RecoveryIntervalSeconds <= 0 ? 30 : _options.RecoveryIntervalSeconds;
            _logger.LogInformation(
                "Print dispatch worker started. PollIntervalMs={PollIntervalMs}, BatchSize={BatchSize}, RecoveryIntervalSeconds={RecoveryIntervalSeconds}",
                pollIntervalMs,
                batchSize,
                recoveryIntervalSeconds);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var now = DateTime.UtcNow;
                    if (_lastRecoveryAtUtc == DateTime.MinValue ||
                        (now - _lastRecoveryAtUtc).TotalSeconds >= recoveryIntervalSeconds)
                    {
                        // 周期性回收“卡在 Processing”的任务，避免进程异常后永久悬挂。
                        _lastRecoveryAtUtc = now;
                        await _dispatchService.RecoverStaleProcessingJobsAsync(stoppingToken);
                        CleanupExpiredPartitionSlots(now);
                    }

                    var jobs = await _dispatchService.FetchDueJobsAsync(batchSize, stoppingToken);
                    if (jobs.Count == 0)
                    {
                        // 无任务时短暂休眠，降低 CPU 空转。
                        await Task.Delay(pollIntervalMs, stoppingToken);
                        continue;
                    }

                    // 对同一批次做分组公平重排，尽量让不同分组都能获得执行窗口。
                    var scheduledJobs = ReorderByPartitionFairness(jobs);
                    foreach (var job in scheduledJobs)
                    {
                        if (stoppingToken.IsCancellationRequested)
                        {
                            break;
                        }

                        var claimed = await _dispatchService.TryMarkProcessingAsync(job.Id, stoppingToken);
                        if (!claimed)
                        {
                            // 任务可能被其它 worker 或并发流程抢占，直接跳过即可。
                            continue;
                        }

                        if (!TryAcquireDispatchSlot(job.PartitionKey, out var nextAllowedAtUtc))
                        {
                            await _dispatchService.ReleaseProcessingAsQueuedAsync(
                                job.Id,
                                nextAllowedAtUtc,
                                $"Partition rate-limited until {nextAllowedAtUtc:O}.",
                                stoppingToken);
                            continue;
                        }

                        try
                        {
                            var transportTaskId = $"{job.TaskId}#A{job.AttemptCount + 1}";
                            await _executionService.ExecuteDispatchJobAsync(job, transportTaskId);
                            await _dispatchService.MarkSuccessAsync(job.Id, "Dispatched by worker.", stoppingToken);

                            _ = _webhookService.NotifyAsync("JobSuccess", new
                            {
                                JobId = job.TaskId,
                                job.JobType,
                                job.Address,
                                Attempt = job.AttemptCount + 1,
                                Timestamp = DateTime.UtcNow
                            });
                        }
                        catch (Exception ex)
                        {
                            if (IsNonRetryable(ex))
                            {
                                // 协议不兼容、payload 非法等确定性错误，直接死信，避免无效重试。
                                var deadLetter = await _dispatchService.MarkDeadLetterAsync(job.Id, ex.Message, stoppingToken);
                                _logger.LogError(
                                    ex,
                                    "Dispatch job moved to dead-letter (non-retryable). TaskId={TaskId}, JobType={JobType}, Address={Address}, Attempt={Attempt}",
                                    job.TaskId,
                                    job.JobType,
                                    job.Address,
                                    deadLetter.AttemptCount);

                                _ = _webhookService.NotifyAsync("JobError", new
                                {
                                    JobId = job.TaskId,
                                    job.JobType,
                                    job.Address,
                                    Error = ex.Message,
                                    Attempt = deadLetter.AttemptCount,
                                    NonRetryable = true,
                                    Timestamp = DateTime.UtcNow
                                });
                                continue;
                            }

                            // 可重试错误（例如网络抖动）走指数退避重试路径。
                            var failure = await _dispatchService.MarkFailureAsync(job.Id, ex.Message, stoppingToken);
                            if (failure.IsDeadLetter)
                            {
                                _logger.LogError(
                                    ex,
                                    "Dispatch job moved to dead-letter. TaskId={TaskId}, JobType={JobType}, Address={Address}, Attempt={Attempt}",
                                    job.TaskId,
                                    job.JobType,
                                    job.Address,
                                    failure.AttemptCount);

                                _ = _webhookService.NotifyAsync("JobError", new
                                {
                                    JobId = job.TaskId,
                                    job.JobType,
                                    job.Address,
                                    Error = ex.Message,
                                    Attempt = failure.AttemptCount,
                                    Timestamp = DateTime.UtcNow
                                });
                            }
                            else
                            {
                                _logger.LogWarning(
                                    ex,
                                    "Dispatch job failed, scheduled retry. TaskId={TaskId}, Attempt={Attempt}, NextAttemptAt={NextAttemptAt}",
                                    job.TaskId,
                                    failure.AttemptCount,
                                    failure.NextAttemptAtUtc);
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // 主循环兜底：任何异常都不退出 worker，保证服务持续可用。
                    _logger.LogError(ex, "Unhandled dispatch worker loop error.");
                    await Task.Delay(pollIntervalMs, stoppingToken);
                }
            }

            _logger.LogInformation("Print dispatch worker stopped.");
        }

        private bool TryAcquireDispatchSlot(string? partitionKey, out DateTime nextAllowedAtUtc)
        {
            // 每个 partition 最小发送间隔，防止同产线/同设备瞬时洪峰打满链路缓冲。
            var minIntervalMs = _options.MinIntervalMsPerPartition;
            if (minIntervalMs < 0)
            {
                minIntervalMs = 0;
            }

            var now = DateTime.UtcNow;
            var key = string.IsNullOrWhiteSpace(partitionKey) ? "__default" : partitionKey.Trim();
            if (minIntervalMs == 0)
            {
                nextAllowedAtUtc = now;
                return true;
            }

            lock (_partitionLock)
            {
                if (_partitionNextAvailableAtUtc.TryGetValue(key, out var existing) && existing > now)
                {
                    nextAllowedAtUtc = existing;
                    return false;
                }

                nextAllowedAtUtc = now.AddMilliseconds(minIntervalMs);
                _partitionNextAvailableAtUtc[key] = nextAllowedAtUtc;
                return true;
            }
        }

        private void CleanupExpiredPartitionSlots(DateTime nowUtc)
        {
            lock (_partitionLock)
            {
                if (_partitionNextAvailableAtUtc.Count == 0)
                {
                    return;
                }

                var expiredKeys = _partitionNextAvailableAtUtc
                    .Where(pair => pair.Value <= nowUtc)
                    .Select(pair => pair.Key)
                    .ToList();
                if (expiredKeys.Count == 0)
                {
                    return;
                }

                foreach (var key in expiredKeys)
                {
                    _partitionNextAvailableAtUtc.Remove(key);
                }
            }
        }

        private IReadOnlyList<ZL.Print.WebAgent.Data.PrintDispatchJob> ReorderByPartitionFairness(
            IReadOnlyList<ZL.Print.WebAgent.Data.PrintDispatchJob> jobs)
        {
            // 轻量公平策略：按分组建队列，轮询每组最多取 N 个（N=MaxConsecutiveJobsPerPartition）。
            var maxConsecutive = _options.MaxConsecutiveJobsPerPartition;
            if (maxConsecutive <= 0 || jobs.Count <= 1)
            {
                return jobs;
            }

            var queues = new Dictionary<string, Queue<ZL.Print.WebAgent.Data.PrintDispatchJob>>(StringComparer.Ordinal);
            var partitionOrder = new List<string>();
            foreach (var job in jobs)
            {
                var key = string.IsNullOrWhiteSpace(job.PartitionKey) ? "__default" : job.PartitionKey.Trim();
                if (!queues.TryGetValue(key, out var queue))
                {
                    queue = new Queue<ZL.Print.WebAgent.Data.PrintDispatchJob>();
                    queues[key] = queue;
                    partitionOrder.Add(key);
                }

                queue.Enqueue(job);
            }

            var reordered = new List<ZL.Print.WebAgent.Data.PrintDispatchJob>(jobs.Count);
            while (reordered.Count < jobs.Count)
            {
                var addedAny = false;
                foreach (var key in partitionOrder)
                {
                    if (!queues.TryGetValue(key, out var queue) || queue.Count == 0)
                    {
                        continue;
                    }

                    var budget = maxConsecutive;
                    while (budget > 0 && queue.Count > 0)
                    {
                        reordered.Add(queue.Dequeue());
                        budget--;
                        addedAny = true;
                    }
                }

                if (!addedAny)
                {
                    // 防守式退出，避免异常数据导致死循环。
                    break;
                }
            }

            return reordered;
        }

        private static bool IsNonRetryable(Exception ex)
        {
            // 顺着 InnerException 链向下判断，避免外层包装异常遮蔽真实错误类型。
            Exception? current = ex;
            while (current != null)
            {
                if (current is PrintRequestRejectedException ||
                    current is JsonException ||
                    current is NotSupportedException)
                {
                    return true;
                }

                current = current.InnerException;
            }

            return false;
        }
    }
}
