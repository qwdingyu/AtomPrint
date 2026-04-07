using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 轻量归档服务：将过期完成任务压缩为 .jsonl.gz 并从主表删除。
    /// </summary>
    public class PrintDispatchArchiveService : BackgroundService
    {
        private static readonly JsonSerializerOptions ArchiveJsonOptions = new()
        {
            WriteIndented = false
        };

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<PrintDispatchArchiveService> _logger;
        private readonly PrintDispatchOptions _options;

        public PrintDispatchArchiveService(
            IServiceScopeFactory scopeFactory,
            IOptions<PrintDispatchOptions> options,
            ILogger<PrintDispatchArchiveService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value ?? new PrintDispatchOptions();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var intervalSeconds = _options.ArchiveIntervalSeconds <= 0 ? 600 : _options.ArchiveIntervalSeconds;
            _logger.LogInformation(
                "Print dispatch archive service started. Enabled={Enabled}, IntervalSeconds={IntervalSeconds}",
                _options.ArchiveEnabled,
                intervalSeconds);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (_options.ArchiveEnabled)
                    {
                        await RunArchiveCycleAsync(stoppingToken);
                    }

                    await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Print dispatch archive cycle failed.");
                    await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
                }
            }

            _logger.LogInformation("Print dispatch archive service stopped.");
        }

        private async Task RunArchiveCycleAsync(CancellationToken ct)
        {
            var retentionDays = _options.ArchiveRetentionDays <= 0 ? 7 : _options.ArchiveRetentionDays;
            var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
            var batchSize = _options.ArchiveBatchSize <= 0 ? 200 : Math.Min(_options.ArchiveBatchSize, 2000);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var archiveCandidates = await db.PrintDispatchJobs
                .Where(j =>
                    (j.Status == PrintDispatchStatus.Success || j.Status == PrintDispatchStatus.DeadLetter) &&
                    ((j.CompletedAtUtc.HasValue && j.CompletedAtUtc.Value <= cutoff) ||
                     (!j.CompletedAtUtc.HasValue && j.UpdatedAtUtc <= cutoff)))
                .OrderBy(j => j.CompletedAtUtc ?? j.UpdatedAtUtc)
                .Take(batchSize)
                .ToListAsync(ct);
            if (archiveCandidates.Count == 0)
            {
                return;
            }

            var archiveDirectory = ResolveArchiveDirectory();
            Directory.CreateDirectory(archiveDirectory);
            var archiveFileName = $"dispatch_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.jsonl.gz";
            var archiveFilePath = Path.Combine(archiveDirectory, archiveFileName);

            await WriteArchiveFileAsync(archiveFilePath, archiveCandidates, ct);

            db.PrintDispatchJobs.RemoveRange(archiveCandidates);
            await db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Archived {Count} dispatch jobs to {ArchiveFile}.",
                archiveCandidates.Count,
                archiveFilePath);
        }

        private string ResolveArchiveDirectory()
        {
            var configured = _options.ArchiveDirectory?.Trim();
            if (string.IsNullOrWhiteSpace(configured))
            {
                configured = "dispatch-archive";
            }

            if (Path.IsPathRooted(configured))
            {
                return configured;
            }

            return Path.Combine(AppContext.BaseDirectory, configured);
        }

        private static async Task WriteArchiveFileAsync(
            string archiveFilePath,
            IReadOnlyList<PrintDispatchJob> jobs,
            CancellationToken ct)
        {
            await using var file = new FileStream(archiveFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using var gzip = new GZipStream(file, CompressionLevel.SmallestSize);
            await using var writer = new StreamWriter(gzip, new UTF8Encoding(false));

            foreach (var job in jobs)
            {
                ct.ThrowIfCancellationRequested();
                var line = JsonSerializer.Serialize(new
                {
                    job.Id,
                    job.TaskId,
                    job.JobType,
                    job.Priority,
                    job.PartitionKey,
                    job.Address,
                    job.Type,
                    job.Protocol,
                    job.Status,
                    job.AttemptCount,
                    job.MaxAttempts,
                    job.NextAttemptAtUtc,
                    job.CreatedAtUtc,
                    job.UpdatedAtUtc,
                    job.ProcessingStartedAtUtc,
                    job.CompletedAtUtc,
                    job.LastError,
                    job.Source,
                    PayloadJson = job.PayloadJson
                }, ArchiveJsonOptions);
                await writer.WriteLineAsync(line);
            }

            await writer.FlushAsync(ct);
        }
    }
}
