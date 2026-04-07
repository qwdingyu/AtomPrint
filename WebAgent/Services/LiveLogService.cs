using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.SignalR;

namespace ZL.Print.WebAgent.Services
{
    public class LiveLogEntry
    {
        public long Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Address { get; set; } = string.Empty;
        public string Level { get; set; } = string.Empty; // INFO, WARN, ERROR, TRACE
        public string Message { get; set; } = string.Empty;
        public string TaskId { get; set; } = string.Empty;
    }

    /// <summary>
    /// 实时日志中转站 - 采用内存环形缓冲区设计。
    /// 解决“黑盒打印”痛点，支持前台实时观察工业流水线活动。
    /// </summary>
    public class LiveLogService
    {
        private static long _nextId = 1;
        private readonly ConcurrentQueue<LiveLogEntry> _logs = new();
        private const int MaxEntries = 100; // 仅保留最近100条用于调试
        private readonly Microsoft.AspNetCore.SignalR.IHubContext<Hubs.MonitoringHub>? _hubContext;

        public LiveLogService(Microsoft.AspNetCore.SignalR.IHubContext<Hubs.MonitoringHub>? hubContext = null)
        {
            _hubContext = hubContext;
        }

        public void Log(string address, string level, string message, string? taskId = null)
        {
            var entry = new LiveLogEntry
            {
                Id = System.Threading.Interlocked.Increment(ref _nextId),
                Timestamp = DateTime.Now,
                Address = address ?? string.Empty,
                Level = level ?? string.Empty,
                Message = message ?? string.Empty,
                TaskId = taskId ?? string.Empty
            };

            _logs.Enqueue(entry);

            // 实时推送至全量监控频道和特定设备频道
            if (_hubContext != null)
            {
                _hubContext.Clients.All.SendAsync("ReceiveLog", entry);
                if (!string.IsNullOrEmpty(address))
                {
                    _hubContext.Clients.Group($"Printer_{address}").SendAsync("ReceiveLog", entry);
                }
            }

            while (_logs.Count > MaxEntries)
            {
                _logs.TryDequeue(out _);
            }
        }

        public List<LiveLogEntry> GetLogsSince(long lastId, string? address = null)
        {
            var query = _logs.Where(l => l.Id > lastId);
            if (!string.IsNullOrEmpty(address))
            {
                query = query.Where(l => l.Address == address);
            }
            return query.OrderBy(l => l.Id).ToList();
        }
    }
}
