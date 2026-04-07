using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace ZL.Print.WebAgent.Data
{
    public class PrinterConfig
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp"; 
        public string Address { get; set; } = string.Empty;
        public string Protocol { get; set; } = "ZPL";
        public string? GroupName { get; set; }
        public int Priority { get; set; } = 0;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class LabelCounter
    {
        [Key]
        public string Key { get; set; } = string.Empty; 
        public long CurrentValue { get; set; }
        public string ResetMode { get; set; } = "Never";
        public DateTime LastReset { get; set; } = DateTime.UtcNow;
    }

    public class PrintWebhook
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string? Url { get; set; }
        public string? EventType { get; set; } 
        public bool IsEnabled { get; set; } = true;
    }

    public class LabelTemplate
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty; // Template string with {{Key}}
        public string? Description { get; set; }
        public string? DefaultPrinterId { get; set; }
        public string Protocol { get; set; } = "ZPL";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class PrintJobLog
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string? PrinterName { get; set; }
        public string PrinterAddress { get; set; } = string.Empty;
        public string? TemplateName { get; set; }
        public string JobType { get; set; } = "UNKNOWN"; 
        public string Status { get; set; } = "Pending"; 
        public string? Message { get; set; }
        public string? Payload { get; set; } // The JSON data received
        public string? MergedProtocol { get; set; } // The final ZPL/TSPL
        public string? ClientIp { get; set; }
        public DateTime StartTime { get; set; } = DateTime.UtcNow;
        public DateTime? EndTime { get; set; }
    }

    /// <summary>
    /// 持久化打印分发表（轻量队列）。
    /// 用于实现“请求已接收但可异步重试”的工业可靠投递。
    /// </summary>
    public class PrintDispatchJob
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string TaskId { get; set; } = Guid.NewGuid().ToString();
        public string JobType { get; set; } = "text";
        public int Priority { get; set; }
        public string PartitionKey { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Protocol { get; set; } = "ZPL";
        public string PayloadJson { get; set; } = string.Empty;
        public string Status { get; set; } = PrintDispatchStatus.Queued;
        public int AttemptCount { get; set; }
        public int MaxAttempts { get; set; } = 3;
        public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ProcessingStartedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; } // 任务过期时间，防止积压任务在系统重启后由于过时仍被执行
        public string? LastError { get; set; }
        public string? Source { get; set; }
    }

    public static class PrintDispatchStatus
    {
        public const string Queued = "Queued";
        public const string Processing = "Processing";
        public const string Success = "Success";
        public const string DeadLetter = "DeadLetter";
    }

    /// <summary>
    /// 硬件状态事件日志：记录缺纸、碳带用尽、打印头开启等底层故障。
    /// </summary>
    public class PrinterEventLog
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string PrinterId { get; set; } = string.Empty;
        public string PrinterName { get; set; } = string.Empty;
        public string EventType { get; set; } = "STATUS_CHANGE"; // FAULT, WARNING, INFO, DIAGNOSTIC
        public string Status { get; set; } = string.Empty;
        public string? Details { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    public class ModbusPointMapping
    {
        // 采用复合主键 (TemplateName, VariableName)
        public string TemplateName { get; set; } = "Global";
        public string VariableName { get; set; } = string.Empty;
        public int RegisterAddress { get; set; } = 40001;
        public int Length { get; set; } = 1;
        public string DataType { get; set; } = "String";
        public bool IsEnabled { get; set; } = true;
        public float? Scale { get; set; }
        public float? Offset { get; set; }
    }

    public class PrintDbContext : DbContext
    {
        public PrintDbContext(DbContextOptions<PrintDbContext> options) : base(options) { }

        public DbSet<PrinterConfig> PrinterConfigs => Set<PrinterConfig>();
        public DbSet<LabelCounter> LabelCounters => Set<LabelCounter>();
        public DbSet<PrintWebhook> PrintWebhooks => Set<PrintWebhook>();
        public DbSet<LabelTemplate> LabelTemplates => Set<LabelTemplate>();
        public DbSet<PrintJobLog> PrintJobLogs => Set<PrintJobLog>();
        public DbSet<PrintDispatchJob> PrintDispatchJobs => Set<PrintDispatchJob>();
        public DbSet<PrinterEventLog> PrinterEventLogs => Set<PrinterEventLog>();
        public DbSet<ModbusPointMapping> ModbusPointMappings => Set<ModbusPointMapping>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PrintDispatchJob>()
                .HasIndex(j => j.TaskId).IsUnique();
            modelBuilder.Entity<PrintDispatchJob>()
                .HasIndex(j => j.Status);
            modelBuilder.Entity<PrintDispatchJob>()
                .HasIndex(j => j.NextAttemptAtUtc);

            // ModbusPointMapping 复合主键配置
            modelBuilder.Entity<ModbusPointMapping>()
                .HasKey(m => new { m.TemplateName, m.VariableName });
        }
    }
}
