using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 打印作业日志辅助服务。
    /// 确保即便是 Raw 打印请求也能记录到数据库。
    /// </summary>
    public class JobLogService
    {
        public readonly record struct JobLogCreateResult(string LogId, bool Created);

        private static readonly ConcurrentDictionary<string, SemaphoreSlim> LogIdLocks = new(StringComparer.Ordinal);
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<JobLogService> _logger;

        public JobLogService(IServiceProvider serviceProvider, ILogger<JobLogService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        public async Task<string> CreateLogAsync(string type, string address, string jobType, string payload, string? templateName = null, string? logId = null)
        {
            var result = await CreateLogEntryAsync(type, address, jobType, payload, templateName, logId);
            return result.LogId;
        }

        public async Task<JobLogCreateResult> CreateLogEntryAsync(string type, string address, string jobType, string payload, string? templateName = null, string? logId = null)
        {
            var normalizedId = string.IsNullOrWhiteSpace(logId) ? string.Empty : logId.Trim();
            if (!string.IsNullOrWhiteSpace(normalizedId))
            {
                var lockHandle = LogIdLocks.GetOrAdd(normalizedId, _ => new SemaphoreSlim(1, 1));
                await lockHandle.WaitAsync();
                try
                {
                    return await CreateLogCoreAsync(type, address, jobType, payload, templateName, normalizedId);
                }
                finally
                {
                    lockHandle.Release();
                    if (lockHandle.CurrentCount == 1)
                    {
                        LogIdLocks.TryRemove(normalizedId, out _);
                    }
                }
            }

            return await CreateLogCoreAsync(type, address, jobType, payload, templateName, null);
        }

        private async Task<JobLogCreateResult> CreateLogCoreAsync(string type, string address, string jobType, string payload, string? templateName, string? logId)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

                // taskId 与日志主键一一对应；重复请求直接复用已有日志，避免唯一键异常刷屏。
                if (!string.IsNullOrWhiteSpace(logId))
                {
                    var normalizedId = logId.Trim();
                    var exists = await db.PrintJobLogs.AsNoTracking().AnyAsync(x => x.Id == normalizedId);
                    if (exists)
                    {
                        _logger.LogWarning("Print job log already exists, reusing id {LogId} for {Address}", normalizedId, address);
                        return new JobLogCreateResult(normalizedId, Created: false);
                    }
                }

                var log = new PrintJobLog
                {
                    Id = logId ?? Guid.NewGuid().ToString(),
                    PrinterAddress = address,
                    JobType = jobType,
                    Payload = payload,
                    TemplateName = templateName,
                    Status = "Processing",
                    StartTime = DateTime.UtcNow
                };

                db.PrintJobLogs.Add(log);
                await db.SaveChangesAsync();
                return new JobLogCreateResult(log.Id, Created: true);
            }
            catch (DbUpdateException ex) when (IsUniqueLogIdViolation(ex))
            {
                // 并发场景下仍可能出现竞争插入；此时将其视为重复 taskId，返回原 id 并继续上层幂等处理。
                var normalizedId = logId?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(normalizedId))
                {
                    _logger.LogWarning(ex, "Duplicate print job log id {LogId}, fallback to existing record.", normalizedId);
                    return new JobLogCreateResult(normalizedId, Created: false);
                }

                _logger.LogWarning(ex, "Duplicate print job log id detected for {Address}", address);
                return new JobLogCreateResult(string.Empty, Created: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create print job log for {Address}", address);
                return new JobLogCreateResult(string.Empty, Created: false);
            }
        }

        public async Task UpdateStatusAsync(string logId, string status, string? message = null, string? protocol = null, string? printerName = null, string? printerAddress = null)
        {
            if (string.IsNullOrEmpty(logId)) return;

            try
            {
                using var scope = _serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

                var log = await db.PrintJobLogs.FindAsync(logId);
                if (log != null)
                {
                    log.Status = status;
                    if (message != null) log.Message = message;
                    if (protocol != null) log.MergedProtocol = protocol;
                    if (printerName != null) log.PrinterName = printerName;
                    if (printerAddress != null) log.PrinterAddress = printerAddress;
                    if (status == "Success" || status == "Error") log.EndTime = DateTime.UtcNow;

                    await db.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update print job log {LogId}", logId);
            }
        }

        private static bool IsUniqueLogIdViolation(DbUpdateException ex)
        {
            if (ex.InnerException is SqliteException sqliteEx && sqliteEx.SqliteErrorCode == 19)
            {
                return true;
            }

            var message = ex.InnerException?.Message ?? ex.Message;
            return message.Contains("UNIQUE constraint failed: PrintJobLogs.Id", StringComparison.OrdinalIgnoreCase);
        }
    }
}
