using System;
using System.Collections.Generic;
using ZL.Print.Contracts;

namespace ZL.Print.WebAgent.Models
{
    public static class PrintJobType
    {
        public const string Text = "text";
        public const string Pdf = "pdf";
        public const string Template = "template";
        public const string Image = "image";
    }

    public class BasePrintRequest
    {
        public string TaskId { get; set; } = string.Empty;
        public int Priority { get; set; }
        public string? PartitionKey { get; set; }
        public string Type { get; set; } = "tcp";
        public string Address { get; set; } = string.Empty;
        public string Protocol { get; set; } = "ZPL";
        public DitheringMode DitheringMode { get; set; } = DitheringMode.FloydSteinberg;
        public string DispatchMode { get; set; } = string.Empty; // inline | queued
        public int? ExpirySeconds { get; set; } // 任务过期秒数
    }

    public class PrintRequest : BasePrintRequest
    {
        public string Content { get; set; } = string.Empty;
    }

    public class PdfPrintRequest : BasePrintRequest
    {
        public string Base64Pdf { get; set; } = string.Empty;
        public int Dpi { get; set; } = 203;
    }

    public class TemplatePrintRequest : BasePrintRequest
    {
        public string TemplateContent { get; set; } = string.Empty;
        public Dictionary<string, string> Variables { get; set; } = new();
    }

    public class ImagePrintRequest : BasePrintRequest
    {
        public string Base64Image { get; set; } = string.Empty;
        public int X { get; set; }
        public int Y { get; set; }
    }

    public class PrintDispatchOptions
    {
        /// <summary>
        /// 默认分发模式：inline(同步执行) 或 queued(异步队列)。
        /// </summary>
        public string DispatchMode { get; set; } = "queued";
        /// <summary>
        /// 默认最大重试次数。
        /// </summary>
        public int DefaultMaxAttempts { get; set; } = 3;
        /// <summary>
        /// Worker 拉取队列的轮询间隔（毫秒）。
        /// </summary>
        public int PollIntervalMs { get; set; } = 300;
        /// <summary>
        /// 每轮最大拉取任务数。
        /// </summary>
        public int BatchSize { get; set; } = 20;
        /// <summary>
        /// 指数退避起始秒数。
        /// </summary>
        public int RetryBaseDelaySeconds { get; set; } = 2;
        /// <summary>
        /// 指数退避最大秒数上限。
        /// </summary>
        public int RetryMaxDelaySeconds { get; set; } = 30;
        /// <summary>
        /// Processing 状态超时阈值，超时后可回收为 Queued。
        /// </summary>
        public int ProcessingTimeoutSeconds { get; set; } = 180;
        /// <summary>
        /// 陈旧 Processing 回收检查周期（秒）。
        /// </summary>
        public int RecoveryIntervalSeconds { get; set; } = 30;
        /// <summary>
        /// 同一分组最小发送间隔（毫秒）。
        /// </summary>
        public int MinIntervalMsPerPartition { get; set; } = 60;
        /// <summary>
        /// 批次公平调度：单分组连续最多执行任务数。
        /// </summary>
        public int MaxConsecutiveJobsPerPartition { get; set; } = 2;
        /// <summary>
        /// 是否启用历史归档。
        /// </summary>
        public bool ArchiveEnabled { get; set; } = true;
        /// <summary>
        /// 归档扫描周期（秒）。
        /// </summary>
        public int ArchiveIntervalSeconds { get; set; } = 600;
        /// <summary>
        /// 完成任务保留天数（超过后归档压缩并清理主表）。
        /// </summary>
        public int ArchiveRetentionDays { get; set; } = 7;
        /// <summary>
        /// 单次归档批大小。
        /// </summary>
        public int ArchiveBatchSize { get; set; } = 200;
        /// <summary>
        /// 归档文件目录（相对路径时相对 WebAgent 运行目录）。
        /// </summary>
        public string ArchiveDirectory { get; set; } = "dispatch-archive";
        /// <summary>
        /// 默认任务过期秒数。0 表示永不过期。
        /// 工业场景建议设置（如 3600），防止长期积压任务由于过时而执行。
        /// </summary>
        public int DefaultExpirySeconds { get; set; } = 0;
    }

    public class PrintDispatchEnqueueResult
    {
        public string TaskId { get; set; } = string.Empty;
        public string JobId { get; set; } = string.Empty;
        public int Priority { get; set; }
        public string PartitionKey { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public bool IsDuplicate { get; set; }
        public int AttemptCount { get; set; }
        public int MaxAttempts { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? NextAttemptAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public string? LastError { get; set; }
    }
}
