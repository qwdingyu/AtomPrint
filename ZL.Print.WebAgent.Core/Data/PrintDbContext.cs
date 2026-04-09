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
        public const string Expired = "Expired";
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

    /// <summary>
    /// 系统用户表：用于 WebAgent 管理后台登录认证。
    /// </summary>
    public class SystemUser
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Username { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string Role { get; set; } = "Operator";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// 系统参数表：用于存储全局配置项（如诊断开关、遥测端点等）。
    /// </summary>
    public class SystemParameter
    {
        [Key]
        public string Key { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Category { get; set; } = "General";
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// IO 触发器配置：用于 Modbus IO 信号触发打印。
    /// </summary>
    public class IoTriggerConfig
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public bool IsEnabled { get; set; } = true;
        public string RemoteIp { get; set; } = "127.0.0.1";
        public int RemotePort { get; set; } = 502;
        public int SlaveId { get; set; } = 1;
        public string IoType { get; set; } = "Coil";
        public int Address { get; set; } = 0;
        public int TriggerValue { get; set; } = 1;
        public string TemplateName { get; set; } = string.Empty;
        public string? TargetPrinterId { get; set; }
        public DateTime? LastTriggerTime { get; set; }
        public DateTime? LastPolledAt { get; set; }
        public int? LastSignalValue { get; set; }
        public string LastResult { get; set; } = string.Empty;
        public string LastError { get; set; } = string.Empty;
    }

    public class TelemetryOutboxItem
    {
        [Key]
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Source { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public string PayloadJson { get; set; } = string.Empty;
        public string Endpoint { get; set; } = string.Empty;
        public string Status { get; set; } = "Queued";
        public int AttemptCount { get; set; }
        public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAtUtc { get; set; }
        public string LastError { get; set; } = string.Empty;
    }

    public class CloudBridgeState
    {
        [Key]
        public string AgentId { get; set; } = string.Empty;
        public bool Enabled { get; set; }
        public string ServerUrl { get; set; } = string.Empty;
        public DateTime? LastPollAtUtc { get; set; }
        public DateTime? LastSuccessAtUtc { get; set; }
        public int PollCount { get; set; }
        public int AcceptedJobs { get; set; }
        public int DuplicateJobs { get; set; }
        public string LastError { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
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
        public DbSet<SystemUser> SystemUsers => Set<SystemUser>();
        public DbSet<SystemParameter> SystemParameters => Set<SystemParameter>();
        public DbSet<IoTriggerConfig> IoTriggerConfigs => Set<IoTriggerConfig>();
        public DbSet<TelemetryOutboxItem> TelemetryOutboxItems => Set<TelemetryOutboxItem>();
        public DbSet<CloudBridgeState> CloudBridgeStates => Set<CloudBridgeState>();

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
