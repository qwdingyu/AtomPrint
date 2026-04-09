using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using ZL.Print.WebAgent.Services;
using ZL.Print.Services;
using ZL.Print.WebAgent.Attributes;
using Microsoft.Extensions.Logging;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/monitoring")]
    [AuthorizeRole("Operator", "Admin")]
    public class MonitoringController : ControllerBase
    {
        private readonly LiveLogService _liveLog;
        private readonly PrinterManager _printerManager;
        private readonly ZL.Print.WebAgent.Data.PrintDbContext _db;
        private readonly ILogger<MonitoringController> _logger;

        private static string BuildDeviceKey(string address, string type, string protocol)
        {
            var normalizedAddress = address?.Trim() ?? string.Empty;
            var normalizedType = string.IsNullOrWhiteSpace(type) ? "tcp" : type.Trim().ToLowerInvariant();
            var normalizedProtocol = string.IsNullOrWhiteSpace(protocol) ? "ZPL" : protocol.Trim().ToUpperInvariant();
            return $"{normalizedType}|{normalizedProtocol}|{normalizedAddress}";
        }

        public MonitoringController(
            LiveLogService liveLog,
            PrinterManager printerManager,
            ZL.Print.WebAgent.Data.PrintDbContext db,
            ILogger<MonitoringController> logger)
        {
            _liveLog = liveLog;
            _printerManager = printerManager;
            _db = db;
            _logger = logger;
        }

        [HttpGet("printers-status")]
        public async Task<IActionResult> GetPrintersStatus()
        {
            var printers = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(_db.PrinterConfigs);
            var activeTasks = _printerManager.ActiveTasks.ToList();
            var pool = _printerManager.GetPoolInfo();
            var poolLookup = pool.ToDictionary(
                item => BuildDeviceKey(item.Address, item.Type, item.Protocol),
                item => item,
                StringComparer.Ordinal);
            var activeTaskLookup = activeTasks
                .GroupBy(task => BuildDeviceKey(task.address, task.type, task.protocol), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            var result = printers.Select(p => 
            {
                var key = BuildDeviceKey(p.Address, p.Type, p.Protocol);
                poolLookup.TryGetValue(key, out var cached);
                activeTaskLookup.TryGetValue(key, out var activeJobs);
                return new 
                {
                    p.Id,
                    p.Name,
                    p.Address,
                    Status = cached?.Status.ToString() ?? "Idle",
                    IsOffline = cached != null && cached.Status == ZL.Print.Contracts.PrinterStatus.Offline,
                    ActiveJobs = activeJobs,
                    LastUsed = cached?.LastUsed,
                    HealthSummary = cached?.HealthSummary ?? "",
                    ReconnectCount = cached?.ReconnectCount ?? 0,
                    TransportFailureCount = cached?.TransportFailureCount ?? 0,
                    ConsecutiveTransportFailures = cached?.ConsecutiveTransportFailures ?? 0,
                    LastTransportFailureAtUtc = cached?.LastTransportFailureAtUtc
                };
            });

            return Ok(new { success = true, data = result });
        }

        /// <summary>
        /// 获取实时增量日志
        /// </summary>
        /// <param name="lastId">前端最后一条日志的 ID</param>
        /// <param name="address">可选：按打印机 IP 过滤</param>
        [HttpGet("live")]
        public IActionResult GetLiveLogs([FromQuery] long lastId = 0, [FromQuery] string? address = null)
        {
            var logs = _liveLog.GetLogsSince(lastId, address);
            return Ok(new { success = true, data = logs });
        }

        /// <summary>
        /// 获取当前所有活跃打印机及其工作状态摘要
        /// </summary>
        [HttpGet("active-printers")]
        public IActionResult GetActivePrinters()
        {
            var pool = _printerManager.GetPoolInfo();
            var activeTasks = _printerManager.ActiveTasks.ToList();
            var activeTaskLookup = activeTasks
                .GroupBy(task => BuildDeviceKey(task.address, task.type, task.protocol), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            var result = pool.Select(p => new {
                p.Address,
                p.Type,
                p.Protocol,
                p.IsOpen,
                p.LastUsed,
                ActiveJobs = activeTaskLookup.TryGetValue(BuildDeviceKey(p.Address, p.Type, p.Protocol), out var activeJobs)
                    ? activeJobs
                    : 0,
                p.TotalJobs,
                p.ReconnectCount,
                p.TransportFailureCount,
                p.ConsecutiveTransportFailures,
                p.LastConnectedAtUtc,
                p.LastTransportFailureAtUtc
            });

            return Ok(new { success = true, data = result });
        }

        /// <summary>
        /// 查询历史生产日志 (分页 & 筛选)
        /// </summary>
        [HttpGet("logs")]
        public async Task<IActionResult> GetLogs(
            [FromQuery] int page = 1, 
            [FromQuery] int pageSize = 20,
            [FromQuery] string? template = null,
            [FromQuery] string? printer = null,
            [FromQuery] string? status = null,
            [FromQuery] string? keyword = null)
        {
            try 
            {
                page = Math.Max(1, page);
                pageSize = Math.Clamp(pageSize, 1, 200);

                var query = _db.PrintJobLogs.AsQueryable();

                if (!string.IsNullOrEmpty(template))
                    query = query.Where(l => l.TemplateName != null && l.TemplateName.Contains(template));
                
                if (!string.IsNullOrEmpty(printer))
                    query = query.Where(l => (l.PrinterName != null && l.PrinterName.Contains(printer)) || l.PrinterAddress.Contains(printer));
                
                if (!string.IsNullOrEmpty(status))
                    query = query.Where(l => l.Status == status);

                if (!string.IsNullOrEmpty(keyword))
                    query = query.Where(l => (l.Payload != null && l.Payload.Contains(keyword)) || (l.Message != null && l.Message.Contains(keyword)));

                var total = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(query);
                
                var items = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    query.OrderByDescending(l => l.StartTime)
                         .Skip((page - 1) * pageSize)
                         .Take(pageSize)
                );

                return Ok(new { 
                    success = true, 
                    data = new { 
                        total, 
                        page, 
                        pageSize, 
                        items 
                    } 
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Query logs failed. page={Page}, pageSize={PageSize}, template={Template}, printer={Printer}, status={Status}",
                    page, pageSize, template, printer, status);
                return StatusCode(500, new { success = false, message = "Query failed." });
            }
        }

        /// <summary>
        /// 获取连接池详细状态
        /// </summary>
        [HttpGet("pool")]
        public IActionResult GetPool()
        {
            var pool = _printerManager.GetPoolInfo();
            return Ok(new { success = true, data = pool });
        }
    }
}
