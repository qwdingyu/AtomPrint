using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using ZL.Print.Contracts;

namespace ZL.Print.Core.Tracing
{
    public enum PhysicalState
    {
        Sent,           // 指令已发出
        Printing,       // 打印机正在消费缓冲区
        Success,        // 物理吐纸确认 (通过里程表或状态码)
        Failed,         // 物理失败 (缺纸、报错)
        IdempotentBlocked // 幂等性拦截 (重复请求)
    }

    public class PhysicalReceipt
    {
        public string TaskId { get; set; } = string.Empty;
        public PhysicalState State { get; set; }
        public DateTime Timestamp { get; set; }
        public long InitialOdometer { get; set; }
        public long FinalOdometer { get; set; }
        public int PaperConsumed { get; set; } // 单位：mm 或 dots
        public string ErrorDetail { get; set; } = string.Empty;
    }

    /// <summary>
    /// 物理确认闭环追踪器。
    /// 确保“打印收条”的落地，解决“发出去不知道印没印”的问题。
    /// </summary>
    public class JobTracker
    {
        // 幂等性内存表 (生产环境建议使用 Redis 或 DB)
        private static readonly ConcurrentDictionary<string, PhysicalReceipt> _registry = new ConcurrentDictionary<string, PhysicalReceipt>();

        /// <summary>
        /// 检查任务是否已经开始或处理完成 (幂等性校验)
        /// </summary>
        public bool TryBeginTask(string taskId, out PhysicalReceipt? existing)
        {
            if (string.IsNullOrEmpty(taskId))
            {
                existing = null;
                return true; // 匿名任务不拦截
            }

            if (_registry.TryGetValue(taskId, out existing))
            {
                return false; // 任务已存在，拦截请求
            }

            var receipt = new PhysicalReceipt
            {
                TaskId = taskId,
                State = PhysicalState.Sent,
                Timestamp = DateTime.UtcNow
            };
            
            return _registry.TryAdd(taskId, receipt);
        }

        /// <summary>
        /// 更新任务的物理状态并闭环
        /// </summary>
        public void UpdateState(string taskId, PhysicalState state, Action<PhysicalReceipt>? modifier = null)
        {
            if (string.IsNullOrEmpty(taskId)) return;

            if (_registry.TryGetValue(taskId, out var receipt))
            {
                receipt.State = state;
                modifier?.Invoke(receipt);
            }
        }

        public PhysicalReceipt? GetReceipt(string taskId)
        {
            _registry.TryGetValue(taskId, out var r);
            return r;
        }
    }
}
