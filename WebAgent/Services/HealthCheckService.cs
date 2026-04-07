using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR;
using ZL.Print.WebAgent.Data;
using ZL.Print.Services;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 设备健康监控服务。
    /// 定期检查所有已配置打印机的物理连接状态，并记录健康日志。
    /// 确保“设备健康记录”面板拥有持续的数据更新。
    /// </summary>
    public class HealthCheckService : BackgroundService
    {
        private readonly ILogger<HealthCheckService> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly PrinterManager _printerManager;
        private readonly Microsoft.AspNetCore.SignalR.IHubContext<Hubs.MonitoringHub> _hubContext;
        private readonly ConcurrentDictionary<string, StatusSnapshot> _statusSnapshotCache = new();
        private readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(20); // 后台静默检查频率
        private readonly TimeSpan _statusHeartbeatLogInterval = TimeSpan.FromMinutes(5);
        private readonly TimeSpan _retentionCleanupInterval = TimeSpan.FromMinutes(10);
        private DateTime _lastRetentionCleanupUtc = DateTime.MinValue;

        private static string BuildDeviceKey(string address, string type, string protocol)
        {
            var normalizedAddress = address?.Trim() ?? string.Empty;
            var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();
            var normalizedProtocol = string.IsNullOrWhiteSpace(protocol) ? "ZPL" : protocol.Trim().ToUpperInvariant();
            return $"{normalizedType}|{normalizedProtocol}|{normalizedAddress}";
        }

        public HealthCheckService(
            ILogger<HealthCheckService> logger, 
            IServiceProvider serviceProvider,
            PrinterManager printerManager,
            Microsoft.AspNetCore.SignalR.IHubContext<Hubs.MonitoringHub> hubContext)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _printerManager = printerManager;
            _hubContext = hubContext;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("设备健康监控服务已启动...");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // 仅在系统相对空闲或指定间隔内进行物理探测
                    await PerformHealthCheckAsync(stoppingToken);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "执行设备健康检查时发生错误。");
                }

                await Task.Delay(_checkInterval, stoppingToken);
            }
        }

        private async Task PerformHealthCheckAsync(CancellationToken ct)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var nowUtc = DateTime.UtcNow;
            var persistedEventCount = 0;

            var printers = await db.PrinterConfigs.AsNoTracking().ToListAsync(ct);
            _logger.LogInformation("正在检查 {Count} 台设备的连接健康状况...", printers.Count);

            foreach (var p in printers)
            {
                if (ct.IsCancellationRequested) break;

                var status = await _printerManager.QueryStatusAsync(p.Address, p.Type, p.Protocol);

                if (ShouldPersistHeartbeat(p.Id, status.ToString(), nowUtc, out var reason))
                {
                    // 仅在状态变化或周期心跳时写库，减少高频写压
                    db.PrinterEventLogs.Add(new PrinterEventLog
                    {
                        Id = Guid.NewGuid().ToString(),
                        PrinterId = p.Id,
                        PrinterName = p.Name,
                        EventType = "HEARTBEAT",
                        Status = status.ToString(),
                        Timestamp = nowUtc,
                        Details = $"Automatic health check ({reason}). Device is {status}."
                    });
                    persistedEventCount++;
                }
                
                _logger.LogDebug("设备 [{Name}] 状态: {Status}", p.Name, status);
            }

            if (ShouldCleanupHistory(nowUtc))
            {
                // 过期日志清理改为间隔执行，避免每个轮询都全表操作
                var cutoff = nowUtc.AddDays(-7);
                var oldLogs = db.PrinterEventLogs.Where(l => l.Timestamp < cutoff);
                db.PrinterEventLogs.RemoveRange(oldLogs);
                _lastRetentionCleanupUtc = nowUtc;
            }

            if (db.ChangeTracker.HasChanges())
            {
                await db.SaveChangesAsync(ct);
            }

            _logger.LogInformation("健康检查完成。设备数: {PrinterCount}, 新增事件数: {EventCount}", printers.Count, persistedEventCount);

            // 联动资源回收：清理闲置超过 10 分钟的物理连接，保障 OS 句柄池稳定
            _printerManager.CleanupIdleConnections(TimeSpan.FromMinutes(10));

            // 核心改进：通过 WebSocket 广播全量状态更新，替代前端轮询
            var pool = _printerManager.GetPoolInfo();
            var activeTasks = _printerManager.ActiveTasks.ToList();
            var poolLookup = pool.ToDictionary(
                item => BuildDeviceKey(item.Address, item.Type, item.Protocol),
                item => item,
                StringComparer.Ordinal);
            var activeTaskLookup = activeTasks
                .GroupBy(task => BuildDeviceKey(task.address, task.type, task.protocol), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            var statusSnapshot = printers.Select(p => {
                var key = BuildDeviceKey(p.Address, p.Type, p.Protocol);
                poolLookup.TryGetValue(key, out var cached);
                activeTaskLookup.TryGetValue(key, out var activeJobs);
                return new {
                    p.Id,
                    p.Name,
                    p.Address,
                    Status = cached?.Status.ToString() ?? "Idle",
                    IsOffline = cached != null && (cached.Status == ZL.Print.Contracts.PrinterStatus.Offline),
                    ActiveJobs = activeJobs,
                    LastUsed = cached?.LastUsed
                };
            });
            await _hubContext.Clients.All.SendAsync("ReceiveStatusUpdate", statusSnapshot);
        }

        private bool ShouldPersistHeartbeat(string printerId, string currentStatus, DateTime nowUtc, out string reason)
        {
            reason = "periodic";
            if (!_statusSnapshotCache.TryGetValue(printerId, out var previous))
            {
                _statusSnapshotCache[printerId] = new StatusSnapshot(currentStatus, nowUtc);
                reason = "initial";
                return true;
            }

            if (!string.Equals(previous.Status, currentStatus, StringComparison.OrdinalIgnoreCase))
            {
                _statusSnapshotCache[printerId] = new StatusSnapshot(currentStatus, nowUtc);
                reason = "status_changed";
                return true;
            }

            if (nowUtc - previous.TimestampUtc >= _statusHeartbeatLogInterval)
            {
                _statusSnapshotCache[printerId] = new StatusSnapshot(currentStatus, nowUtc);
                reason = "periodic";
                return true;
            }

            return false;
        }

        private bool ShouldCleanupHistory(DateTime nowUtc)
        {
            if (_lastRetentionCleanupUtc == DateTime.MinValue)
            {
                return true;
            }

            return nowUtc - _lastRetentionCleanupUtc >= _retentionCleanupInterval;
        }

        private readonly record struct StatusSnapshot(string Status, DateTime TimestampUtc);
    }
}
