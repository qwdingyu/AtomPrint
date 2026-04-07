using Microsoft.EntityFrameworkCore;

using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// Sentinel 诊断参数热同步监视器。
    /// 作用：在不重启服务的前提下，定时检测 SystemParameters 中 Diagnostic.* 变更并刷新策略。
    /// </summary>
    public class DiagnosticSettingsWatcherService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<DiagnosticSettingsWatcherService> _logger;
        private readonly DiagnosticOrchestrator _diagnostics;
        private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(20);
        private DateTime _lastObservedUtc = DateTime.MinValue;

        public DiagnosticSettingsWatcherService(
            IServiceProvider serviceProvider,
            ILogger<DiagnosticSettingsWatcherService> logger,
            DiagnosticOrchestrator diagnostics)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _diagnostics = diagnostics;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Diagnostic settings watcher started. PollInterval={IntervalSeconds}s", _pollInterval.TotalSeconds);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _serviceProvider.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

                    var latestUpdated = await db.SystemParameters
                        .AsNoTracking()
                        .Where(p => p.Key.StartsWith("Diagnostic."))
                        .OrderByDescending(p => p.UpdatedAt)
                        .Select(p => (DateTime?)p.UpdatedAt)
                        .FirstOrDefaultAsync(stoppingToken);

                    if (!latestUpdated.HasValue)
                    {
                        await Task.Delay(_pollInterval, stoppingToken);
                        continue;
                    }

                    if (_lastObservedUtc == DateTime.MinValue || latestUpdated.Value > _lastObservedUtc)
                    {
                        await _diagnostics.SyncSettingsAsync(db);
                        _lastObservedUtc = latestUpdated.Value;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Diagnostic settings watcher iteration failed.");
                }

                await Task.Delay(_pollInterval, stoppingToken);
            }
        }
    }
}
