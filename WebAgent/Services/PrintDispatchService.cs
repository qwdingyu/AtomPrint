using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 持久化分发任务服务：
    /// 负责入队、抢占、状态流转、重试与死信落库。
    /// </summary>
    public class PrintDispatchService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<PrintDispatchService> _logger;
        private readonly PrintDispatchOptions _options;

        public PrintDispatchService(
            IServiceScopeFactory scopeFactory,
            IOptions<PrintDispatchOptions> options,
            ILogger<PrintDispatchService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value ?? new PrintDispatchOptions();
        }

        public async Task<PrintDispatchEnqueueResult> EnqueueAsync(
            string jobType,
            string address,
            string type,
            string protocol,
            string payloadJson,
            string? taskId = null,
            int? maxAttempts = null,
            int priority = 0,
            string? partitionKey = null,
            string source = "api",
            int? expirySeconds = null)
        {
            // 调用方可传 TaskId 做业务幂等；未传则平台生成。
            var effectiveTaskId = string.IsNullOrWhiteSpace(taskId)
                ? Guid.NewGuid().ToString("N")
                : taskId.Trim();

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var existing = await db.PrintDispatchJobs.AsNoTracking()
                .FirstOrDefaultAsync(j => j.TaskId == effectiveTaskId);
            if (existing != null)
            {
                // 幂等返回：同 TaskId 重复提交直接返回已存在任务，不重复入队。
                return ToResult(existing, isDuplicate: true);
            }

            var effectiveAttempts = maxAttempts ?? _options.DefaultMaxAttempts;
            // 防御性边界：限制最大重试次数，避免错误配置导致无限重试/过高负载。
            if (effectiveAttempts < 1) effectiveAttempts = 1;
            if (effectiveAttempts > 20) effectiveAttempts = 20;
            var effectivePriority = NormalizePriority(priority);
            var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();
            var normalizedProtocol = string.IsNullOrWhiteSpace(protocol) ? "ZPL" : protocol.Trim().ToUpperInvariant();
            var normalizedAddress = address?.Trim() ?? string.Empty;
            var effectivePartitionKey = string.IsNullOrWhiteSpace(partitionKey)
                ? BuildDefaultPartitionKey(normalizedAddress, normalizedType, normalizedProtocol)
                : partitionKey.Trim();

            var now = DateTime.UtcNow;
            
            // 计算过期时间
            DateTime? expiresAt = null;
            if (expirySeconds.HasValue && expirySeconds.Value > 0)
            {
                expiresAt = now.AddSeconds(expirySeconds.Value);
            }
            else if (_options.DefaultExpirySeconds > 0)
            {
                expiresAt = now.AddSeconds(_options.DefaultExpirySeconds);
            }

            var job = new PrintDispatchJob
            {
                Id = Guid.NewGuid().ToString("N"),
                TaskId = effectiveTaskId,
                JobType = string.IsNullOrWhiteSpace(jobType) ? PrintJobType.Text : jobType.Trim().ToLowerInvariant(),
                Priority = effectivePriority,
                PartitionKey = effectivePartitionKey,
                Address = normalizedAddress,
                Type = normalizedType,
                Protocol = normalizedProtocol,
                PayloadJson = payloadJson ?? string.Empty,
                Status = PrintDispatchStatus.Queued,
                AttemptCount = 0,
                MaxAttempts = effectiveAttempts,
                NextAttemptAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = expiresAt,
                Source = source
            };

            db.PrintDispatchJobs.Add(job);
            await UpsertJobLogAsync(
                db,
                taskId: effectiveTaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: payloadJson,
                status: "Queued",
                message: "Accepted into dispatch queue.");

            try
            {
                await db.SaveChangesAsync();
                return ToResult(job, isDuplicate: false);
            }
            catch (DbUpdateException ex)
            {
                // 并发插入冲突时回读最新数据，保持“幂等成功”语义。
                _logger.LogWarning(ex, "Enqueue conflict for TaskId={TaskId}", effectiveTaskId);
                var latest = await db.PrintDispatchJobs.AsNoTracking()
                    .FirstOrDefaultAsync(j => j.TaskId == effectiveTaskId);
                if (latest != null)
                {
                    return ToResult(latest, isDuplicate: true);
                }

                throw;
            }
        }

        public async Task<PrintDispatchEnqueueResult?> GetByTaskIdAsync(string taskId)
        {
            if (string.IsNullOrWhiteSpace(taskId))
            {
                return null;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.AsNoTracking()
                .FirstOrDefaultAsync(j => j.TaskId == taskId.Trim());
            if (job == null)
            {
                return null;
            }

            return ToResult(job, isDuplicate: false);
        }

        public async Task<DispatchQueueOverview> GetOverviewAsync(CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var now = DateTime.UtcNow;
            var processingTimeoutSeconds = _options.ProcessingTimeoutSeconds <= 0 ? 180 : _options.ProcessingTimeoutSeconds;
            var staleBefore = now.AddSeconds(-processingTimeoutSeconds);

            var statusCounts = await db.PrintDispatchJobs.AsNoTracking()
                .GroupBy(j => j.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            var countByStatus = statusCounts
                .Where(x => !string.IsNullOrWhiteSpace(x.Status))
                .ToDictionary(x => x.Status, x => x.Count, StringComparer.OrdinalIgnoreCase);

            var queuedCount = GetCount(countByStatus, PrintDispatchStatus.Queued);
            var processingCount = GetCount(countByStatus, PrintDispatchStatus.Processing);
            var successCount = GetCount(countByStatus, PrintDispatchStatus.Success);
            var deadLetterCount = GetCount(countByStatus, PrintDispatchStatus.DeadLetter);
            var expiredCount = GetCount(countByStatus, PrintDispatchStatus.Expired);
            var totalCount = queuedCount + processingCount + successCount + deadLetterCount + expiredCount;

            var dueQueuedCount = await db.PrintDispatchJobs.AsNoTracking()
                .CountAsync(
                    j => j.Status == PrintDispatchStatus.Queued &&
                         j.NextAttemptAtUtc <= now,
                    ct);

            var staleProcessingCount = await db.PrintDispatchJobs.AsNoTracking()
                .CountAsync(
                    j => j.Status == PrintDispatchStatus.Processing &&
                         j.UpdatedAtUtc <= staleBefore,
                    ct);

            var oldestQueuedCreatedAtUtc = await db.PrintDispatchJobs.AsNoTracking()
                .Where(j => j.Status == PrintDispatchStatus.Queued)
                .MinAsync(j => (DateTime?)j.CreatedAtUtc, ct);

            var oldestDeadLetterCompletedAtUtc = await db.PrintDispatchJobs.AsNoTracking()
                .Where(j => j.Status == PrintDispatchStatus.DeadLetter)
                .MinAsync(j => (DateTime?)(j.CompletedAtUtc ?? j.UpdatedAtUtc), ct);

            var topQueuedPartitionRows = await db.PrintDispatchJobs.AsNoTracking()
                .Where(j => j.Status == PrintDispatchStatus.Queued)
                .GroupBy(j => j.PartitionKey)
                .Select(g => new { PartitionKey = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.PartitionKey)
                .Take(10)
                .ToListAsync(ct);
            var topQueuedPartitions = topQueuedPartitionRows
                .Select(x => new DispatchPartitionBacklog
                {
                    PartitionKey = string.IsNullOrWhiteSpace(x.PartitionKey) ? "__default" : x.PartitionKey,
                    Count = x.Count
                })
                .ToList();

            return new DispatchQueueOverview
            {
                GeneratedAtUtc = now,
                Total = totalCount,
                Queued = queuedCount,
                Processing = processingCount,
                Success = successCount,
                DeadLetter = deadLetterCount,
                Expired = expiredCount,
                DueQueued = dueQueuedCount,
                StaleProcessing = staleProcessingCount,
                OldestQueuedAgeSeconds = GetAgeSeconds(oldestQueuedCreatedAtUtc, now),
                OldestDeadLetterAgeSeconds = GetAgeSeconds(oldestDeadLetterCompletedAtUtc, now),
                TopQueuedPartitions = topQueuedPartitions
            };
        }

        public async Task<DispatchDeadLetterReplayResult> ReplayDeadLettersAsync(
            string? taskId,
            int limit,
            CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var now = DateTime.UtcNow;
            var effectiveLimit = limit <= 0 ? 1 : Math.Min(limit, 200);
            List<PrintDispatchJob> candidates;
            if (!string.IsNullOrWhiteSpace(taskId))
            {
                var one = await db.PrintDispatchJobs
                    .FirstOrDefaultAsync(
                        j => j.TaskId == taskId.Trim() &&
                             j.Status == PrintDispatchStatus.DeadLetter,
                        ct);
                candidates = one == null
                    ? new List<PrintDispatchJob>()
                    : new List<PrintDispatchJob> { one };
            }
            else
            {
                candidates = await db.PrintDispatchJobs
                    .Where(j => j.Status == PrintDispatchStatus.DeadLetter)
                    .OrderBy(j => j.CompletedAtUtc ?? j.UpdatedAtUtc)
                    .Take(effectiveLimit)
                    .ToListAsync(ct);
            }

            if (candidates.Count == 0)
            {
                return new DispatchDeadLetterReplayResult
                {
                    RequestedTaskId = taskId?.Trim() ?? string.Empty,
                    ReplayedCount = 0,
                    ReplayedTaskIds = new List<string>(),
                    Message = "No dead-letter jobs matched the replay criteria."
                };
            }

            var replayedTaskIds = new List<string>(candidates.Count);
            foreach (var job in candidates)
            {
                var previousError = job.LastError;
                job.Status = PrintDispatchStatus.Queued;
                job.AttemptCount = 0;
                job.NextAttemptAtUtc = now;
                job.UpdatedAtUtc = now;
                job.ProcessingStartedAtUtc = null;
                job.CompletedAtUtc = null;
                job.LastError = string.IsNullOrWhiteSpace(previousError)
                    ? "Replayed from dead-letter by maintenance API."
                    : $"Replayed from dead-letter. Previous error: {Truncate(previousError, 512)}";
                replayedTaskIds.Add(job.TaskId);

                await UpsertJobLogAsync(
                    db,
                    taskId: job.TaskId,
                    jobType: job.JobType,
                    address: job.Address,
                    payload: job.PayloadJson,
                    status: "Queued",
                    message: "Replayed from dead-letter by maintenance API.");
            }

            await db.SaveChangesAsync(ct);
            return new DispatchDeadLetterReplayResult
            {
                RequestedTaskId = taskId?.Trim() ?? string.Empty,
                ReplayedCount = replayedTaskIds.Count,
                ReplayedTaskIds = replayedTaskIds,
                Message = replayedTaskIds.Count == 1
                    ? "Dead-letter job has been replayed."
                    : $"{replayedTaskIds.Count} dead-letter jobs have been replayed."
            };
        }

        public async Task<List<PrintDispatchJob>> FetchDueJobsAsync(int batchSize, CancellationToken ct)
        {
            var effectiveBatchSize = batchSize <= 0 ? 1 : batchSize;
            if (effectiveBatchSize > 200) effectiveBatchSize = 200;

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var now = DateTime.UtcNow;
            
            // 过滤：状态为 Queued 且到了尝试时间 且 未过期
            return await db.PrintDispatchJobs.AsNoTracking()
                .Where(j => j.Status == PrintDispatchStatus.Queued && 
                            j.NextAttemptAtUtc <= now &&
                            (j.ExpiresAtUtc == null || j.ExpiresAtUtc > now))
                .OrderByDescending(j => j.Priority)
                .ThenBy(j => j.CreatedAtUtc)
                .Take(effectiveBatchSize)
                .ToListAsync(ct);
        }

        public async Task<bool> TryMarkProcessingAsync(string jobId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(jobId))
            {
                return false;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var now = DateTime.UtcNow;

            // 原子抢占：避免并发 worker 同时读取 Queued 并重复执行。
            var claimed = await db.PrintDispatchJobs
                .Where(j =>
                    j.Id == jobId &&
                    j.Status == PrintDispatchStatus.Queued &&
                    j.NextAttemptAtUtc <= now &&
                    (j.ExpiresAtUtc == null || j.ExpiresAtUtc > now))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(j => j.Status, PrintDispatchStatus.Processing)
                        .SetProperty(j => j.UpdatedAtUtc, now)
                        .SetProperty(j => j.ProcessingStartedAtUtc, now),
                    ct);

            if (claimed == 0)
            {
                // 如果是“到点但已过期”的任务，转为 Expired，防止反复被轮询命中。
                var hasExpiredCandidate = await db.PrintDispatchJobs.AsNoTracking()
                    .AnyAsync(
                        j => j.Id == jobId &&
                             j.Status == PrintDispatchStatus.Queued &&
                             j.NextAttemptAtUtc <= now &&
                             j.ExpiresAtUtc != null &&
                             j.ExpiresAtUtc <= now,
                        ct);
                if (hasExpiredCandidate)
                {
                    await MarkExpiredAsync(jobId, ct);
                }

                return false;
            }

            var claimedJob = await db.PrintDispatchJobs.AsNoTracking()
                .FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (claimedJob == null)
            {
                return true;
            }

            await UpsertJobLogAsync(
                db,
                taskId: claimedJob.TaskId,
                jobType: claimedJob.JobType,
                address: claimedJob.Address,
                payload: claimedJob.PayloadJson,
                status: "Processing",
                message: $"Attempt {claimedJob.AttemptCount + 1}/{claimedJob.MaxAttempts}");
            await db.SaveChangesAsync(ct);
            return true;
        }

        public async Task MarkExpiredAsync(string jobId, CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null) return;

            if (string.Equals(job.Status, PrintDispatchStatus.Success, StringComparison.Ordinal) ||
                string.Equals(job.Status, PrintDispatchStatus.DeadLetter, StringComparison.Ordinal) ||
                string.Equals(job.Status, PrintDispatchStatus.Expired, StringComparison.Ordinal))
            {
                return;
            }

            job.Status = PrintDispatchStatus.Expired;
            job.CompletedAtUtc = DateTime.UtcNow;
            job.UpdatedAtUtc = DateTime.UtcNow;
            job.LastError = "Job expired before execution.";
            
            await UpsertJobLogAsync(
                db,
                taskId: job.TaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: job.PayloadJson,
                status: "Expired",
                message: "Job expired before execution.");
            
            await db.SaveChangesAsync(ct);
        }

        public async Task MarkSuccessAsync(string jobId, string? message, CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null)
            {
                return;
            }

            if (!string.Equals(job.Status, PrintDispatchStatus.Processing, StringComparison.Ordinal))
            {
                return;
            }

            job.Status = PrintDispatchStatus.Success;
            job.AttemptCount += 1;
            job.UpdatedAtUtc = DateTime.UtcNow;
            job.CompletedAtUtc = DateTime.UtcNow;
            job.ProcessingStartedAtUtc = null;
            job.LastError = null;
            await UpsertJobLogAsync(
                db,
                taskId: job.TaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: job.PayloadJson,
                status: "Success",
                message: string.IsNullOrWhiteSpace(message) ? "Delivered to printer." : message);
            await db.SaveChangesAsync(ct);
        }

        public async Task<DispatchFailureResult> MarkFailureAsync(string jobId, string error, CancellationToken ct)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null)
            {
                return new DispatchFailureResult(true, 0, DateTime.UtcNow);
            }

            if (!string.Equals(job.Status, PrintDispatchStatus.Processing, StringComparison.Ordinal))
            {
                var terminal = string.Equals(job.Status, PrintDispatchStatus.Success, StringComparison.Ordinal) ||
                               string.Equals(job.Status, PrintDispatchStatus.DeadLetter, StringComparison.Ordinal) ||
                               string.Equals(job.Status, PrintDispatchStatus.Expired, StringComparison.Ordinal);
                return new DispatchFailureResult(
                    terminal,
                    job.AttemptCount,
                    job.NextAttemptAtUtc);
            }

            job.AttemptCount += 1;
            job.LastError = string.IsNullOrWhiteSpace(error) ? "Unknown dispatch error." : error.Trim();
            job.UpdatedAtUtc = DateTime.UtcNow;

            var now = DateTime.UtcNow;
            if (job.AttemptCount >= job.MaxAttempts)
            {
                // 达到最大重试次数后进入死信，等待人工排查。
                await SetDeadLetterAsync(db, job, $"Dead-letter after {job.AttemptCount}/{job.MaxAttempts}: {job.LastError}", ct);
                return new DispatchFailureResult(true, job.AttemptCount, now);
            }

            var nextDelaySeconds = _options.RetryBaseDelaySeconds;
            if (nextDelaySeconds < 1) nextDelaySeconds = 1;

            var maxDelaySeconds = _options.RetryMaxDelaySeconds;
            if (maxDelaySeconds < nextDelaySeconds) maxDelaySeconds = nextDelaySeconds;

            var exponential = Math.Pow(2, Math.Max(0, job.AttemptCount - 1));
            var computedDelay = (int)Math.Round(nextDelaySeconds * exponential);
            if (computedDelay > maxDelaySeconds) computedDelay = maxDelaySeconds;

            var nextAt = now.AddSeconds(computedDelay);
            job.Status = PrintDispatchStatus.Queued;
            job.NextAttemptAtUtc = nextAt;
            job.ProcessingStartedAtUtc = null;
            await UpsertJobLogAsync(
                db,
                taskId: job.TaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: job.PayloadJson,
                status: "Retrying",
                message: $"Attempt {job.AttemptCount}/{job.MaxAttempts} failed: {job.LastError}. Next retry at {nextAt:O}");
            await db.SaveChangesAsync(ct);
            return new DispatchFailureResult(false, job.AttemptCount, nextAt);
        }

        public async Task<DispatchFailureResult> MarkDeadLetterAsync(
            string jobId,
            string error,
            CancellationToken ct)
        {
            // 非重试错误（参数/协议/语义错误）直接入死信，不走重试退避。
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null)
            {
                return new DispatchFailureResult(true, 0, DateTime.UtcNow);
            }

            if (!string.Equals(job.Status, PrintDispatchStatus.Processing, StringComparison.Ordinal))
            {
                var terminal = string.Equals(job.Status, PrintDispatchStatus.Success, StringComparison.Ordinal) ||
                               string.Equals(job.Status, PrintDispatchStatus.DeadLetter, StringComparison.Ordinal) ||
                               string.Equals(job.Status, PrintDispatchStatus.Expired, StringComparison.Ordinal);
                return new DispatchFailureResult(
                    terminal,
                    job.AttemptCount,
                    job.NextAttemptAtUtc);
            }

            job.AttemptCount += 1;
            job.LastError = string.IsNullOrWhiteSpace(error) ? "Unknown non-retryable dispatch error." : error.Trim();
            job.UpdatedAtUtc = DateTime.UtcNow;
            var now = DateTime.UtcNow;

            await SetDeadLetterAsync(
                db,
                job,
                $"Dead-letter (non-retryable): {job.LastError}",
                ct);

            return new DispatchFailureResult(true, job.AttemptCount, now);
        }

        public async Task<int> RecoverStaleProcessingJobsAsync(CancellationToken ct)
        {
            var timeoutSeconds = _options.ProcessingTimeoutSeconds;
            if (timeoutSeconds <= 0)
            {
                timeoutSeconds = 180;
            }

            var staleBefore = DateTime.UtcNow.AddSeconds(-timeoutSeconds);
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var staleJobs = await db.PrintDispatchJobs
                .Where(j => j.Status == PrintDispatchStatus.Processing &&
                            j.UpdatedAtUtc <= staleBefore)
                .Take(500)
                .ToListAsync(ct);
            if (staleJobs.Count == 0)
            {
                return 0;
            }

            var now = DateTime.UtcNow;
            foreach (var job in staleJobs)
            {
                if (job.ExpiresAtUtc != null && job.ExpiresAtUtc <= now)
                {
                    job.Status = PrintDispatchStatus.Expired;
                    job.CompletedAtUtc = now;
                    job.ProcessingStartedAtUtc = null;
                    job.UpdatedAtUtc = now;
                    job.LastError = "Recovered stale processing as expired.";
                    await UpsertJobLogAsync(
                        db,
                        taskId: job.TaskId,
                        jobType: job.JobType,
                        address: job.Address,
                        payload: job.PayloadJson,
                        status: "Expired",
                        message: "Recovered stale processing as expired.");
                    continue;
                }

                // 从 Processing 回收为 Queued，确保任务可被重新调度。
                job.Status = PrintDispatchStatus.Queued;
                job.NextAttemptAtUtc = now;
                job.UpdatedAtUtc = now;
                job.ProcessingStartedAtUtc = null;
                job.LastError = "Recovered from stale processing state.";
            }

            await db.SaveChangesAsync(ct);
            _logger.LogWarning("Recovered {Count} stale processing jobs.", staleJobs.Count);
            return staleJobs.Count;
        }

        public async Task<bool> ReleaseProcessingAsQueuedAsync(
            string jobId,
            DateTime nextAttemptAtUtc,
            string reason,
            CancellationToken ct)
        {
            // 由 worker 在“分组限速”场景下释放回队列，不计失败次数。
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();
            var job = await db.PrintDispatchJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job == null)
            {
                return false;
            }

            if (!string.Equals(job.Status, PrintDispatchStatus.Processing, StringComparison.Ordinal))
            {
                return false;
            }

            job.Status = PrintDispatchStatus.Queued;
            job.NextAttemptAtUtc = nextAttemptAtUtc;
            job.UpdatedAtUtc = DateTime.UtcNow;
            job.ProcessingStartedAtUtc = null;
            job.LastError = reason;
            await UpsertJobLogAsync(
                db,
                taskId: job.TaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: job.PayloadJson,
                status: "RateLimited",
                message: Truncate(reason, 1024) ?? "Rate limited");
            await db.SaveChangesAsync(ct);
            return true;
        }

        private static async Task UpsertJobLogAsync(
            PrintDbContext db,
            string taskId,
            string jobType,
            string address,
            string? payload,
            string status,
            string message)
        {
            // 与 PrintDispatchJobs 同步维护一份面向查询/排障的简化日志视图。
            var log = await db.PrintJobLogs.FindAsync(taskId);
            if (log == null)
            {
                log = new PrintJobLog
                {
                    Id = taskId,
                    JobType = string.IsNullOrWhiteSpace(jobType) ? "UNKNOWN" : jobType.ToUpperInvariant(),
                    PrinterAddress = address ?? string.Empty,
                    Payload = Truncate(payload, 2048),
                    Status = status,
                    Message = Truncate(message, 1024),
                    StartTime = DateTime.UtcNow
                };
                db.PrintJobLogs.Add(log);
                return;
            }

            log.Status = status;
            log.Message = Truncate(message, 1024);
            log.PrinterAddress = address ?? string.Empty;
            if (string.Equals(status, "Success", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Expired", StringComparison.OrdinalIgnoreCase))
            {
                log.EndTime = DateTime.UtcNow;
            }
        }

        private static async Task SetDeadLetterAsync(
            PrintDbContext db,
            PrintDispatchJob job,
            string message,
            CancellationToken ct)
        {
            // 统一死信落库逻辑，避免多个路径写法不一致。
            job.Status = PrintDispatchStatus.DeadLetter;
            job.CompletedAtUtc = DateTime.UtcNow;
            job.ProcessingStartedAtUtc = null;
            await UpsertJobLogAsync(
                db,
                taskId: job.TaskId,
                jobType: job.JobType,
                address: job.Address,
                payload: job.PayloadJson,
                status: "Error",
                message: message);
            await db.SaveChangesAsync(ct);
        }

        private static string? Truncate(string? value, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            if (value.Length <= maxLength)
            {
                return value;
            }

            return value.Substring(0, maxLength);
        }

        private static PrintDispatchEnqueueResult ToResult(PrintDispatchJob job, bool isDuplicate)
        {
            return new PrintDispatchEnqueueResult
            {
                TaskId = job.TaskId,
                JobId = job.Id,
                Priority = job.Priority,
                PartitionKey = job.PartitionKey,
                Status = job.Status,
                IsDuplicate = isDuplicate,
                AttemptCount = job.AttemptCount,
                MaxAttempts = job.MaxAttempts,
                CreatedAtUtc = job.CreatedAtUtc,
                NextAttemptAtUtc = job.NextAttemptAtUtc,
                CompletedAtUtc = job.CompletedAtUtc,
                ExpiresAtUtc = job.ExpiresAtUtc,
                LastError = job.LastError
            };
        }

        private static int GetCount(IReadOnlyDictionary<string, int> dict, string key)
        {
            if (dict.TryGetValue(key, out var value))
            {
                return value;
            }

            return 0;
        }

        private static long? GetAgeSeconds(DateTime? value, DateTime nowUtc)
        {
            if (!value.HasValue)
            {
                return null;
            }

            var age = nowUtc - value.Value;
            if (age.TotalSeconds < 0)
            {
                return 0;
            }

            return (long)Math.Floor(age.TotalSeconds);
        }

        private static int NormalizePriority(int priority)
        {
            if (priority > 100) return 100;
            if (priority < -100) return -100;
            return priority;
        }

        private static string BuildDefaultPartitionKey(string address, string type, string protocol)
        {
            var normalizedAddress = address?.Trim() ?? string.Empty;
            var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();
            var normalizedProtocol = string.IsNullOrWhiteSpace(protocol) ? "ZPL" : protocol.Trim().ToUpperInvariant();
            return $"{normalizedType}|{normalizedProtocol}|{normalizedAddress}";
        }
    }

    public readonly record struct DispatchFailureResult(bool IsDeadLetter, int AttemptCount, DateTime NextAttemptAtUtc);

    public class DispatchQueueOverview
    {
        public DateTime GeneratedAtUtc { get; set; }
        public int Total { get; set; }
        public int Queued { get; set; }
        public int Processing { get; set; }
        public int Success { get; set; }
        public int DeadLetter { get; set; }
        public int Expired { get; set; }
        public int DueQueued { get; set; }
        public int StaleProcessing { get; set; }
        public long? OldestQueuedAgeSeconds { get; set; }
        public long? OldestDeadLetterAgeSeconds { get; set; }
        public List<DispatchPartitionBacklog> TopQueuedPartitions { get; set; } = new();
    }

    public class DispatchPartitionBacklog
    {
        public string PartitionKey { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class DispatchDeadLetterReplayResult
    {
        public string RequestedTaskId { get; set; } = string.Empty;
        public int ReplayedCount { get; set; }
        public List<string> ReplayedTaskIds { get; set; } = new();
        public string Message { get; set; } = string.Empty;
    }
}
