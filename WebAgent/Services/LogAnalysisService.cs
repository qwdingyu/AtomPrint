using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZL.Print.WebAgent.Data;

namespace ZL.Print.WebAgent.Services
{
    public class LogAnalysisService
    {
        private readonly IServiceProvider _serviceProvider;

        public LogAnalysisService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public async Task<object> GetDailyStatisticsAsync(int days = 7)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var cutoff = DateTime.UtcNow.AddDays(-days);
            var logs = await db.PrintJobLogs
                .Where(l => l.StartTime >= cutoff)
                .Select(l => new { l.StartTime, l.Status })
                .ToListAsync();

            var stats = logs
                .GroupBy(l => l.StartTime.Date)
                .Select(g => new
                {
                    Date = g.Key.ToString("yyyy-MM-dd"),
                    Total = g.Count(),
                    Success = g.Count(l => l.Status == "Success"),
                    Error = g.Count(l => l.Status == "Error")
                })
                .OrderBy(s => s.Date)
                .ToList();

            return stats;
        }

        public async Task<object> GetErrorAnalysisAsync()
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var errors = await db.PrintJobLogs
                .Where(l => l.Status == "Error" && !string.IsNullOrEmpty(l.Message))
                .GroupBy(l => l.Message)
                .Select(g => new { ErrorMessage = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .Take(10)
                .ToListAsync();

            var badPrinters = await db.PrintJobLogs
                .Where(l => l.Status == "Error")
                .GroupBy(l => l.PrinterAddress)
                .Select(g => new { Address = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .Take(5)
                .ToListAsync();

            return new { TopErrors = errors, ProblematicPrinters = badPrinters };
        }

        public async Task<object> GetPerformanceMetricsAsync()
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrintDbContext>();

            var metrics = await db.PrintJobLogs
                .Where(l => l.EndTime != null && l.Status == "Success")
                .ToListAsync();

            var avgByJobType = metrics
                .GroupBy(l => l.JobType)
                .Select(g => new
                {
                    JobType = g.Key,
                    AvgDurationMs = g.Average(l => (l.EndTime!.Value - l.StartTime).TotalMilliseconds)
                })
                .ToList();

            return new { AvgDurationByJobType = avgByJobType };
        }
    }
}
