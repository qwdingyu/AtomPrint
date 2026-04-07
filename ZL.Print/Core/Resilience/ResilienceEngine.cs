using System;
using System.Threading.Tasks;
using ZL.Print.Contracts;

namespace ZL.Print.Core.Resilience
{
    /// <summary>
    /// 韌性策略 - 定义如何处理连接和协议层面的异常。
    /// </summary>
    public interface IResiliencePolicy
    {
        int MaxRetries { get; }
        TimeSpan RetryInterval { get; }
        bool AutoReconnect { get; }
        
        /// <summary>
        /// 协议自动修正位 - 针对特定老旧机型的方言补丁。
        /// </summary>
        bool EnableProtocolPatching { get; }

        /// <summary>
        /// 数据包注入延时 (毫秒) - 解决打印机主控处理不过来丢包的问题。
        /// </summary>
        int PacketInterleavingDelayMs { get; }
    }

    /// <summary>
    /// 韌性引擎 - 核心自愈逻辑执行器。
    /// </summary>
    public class ResilienceEngine
    {
        private readonly IResiliencePolicy _policy;

        public ResilienceEngine(IResiliencePolicy policy)
        {
            _policy = policy ?? new DefaultResiliencePolicy();
        }

        public async Task ExecuteAsync(Func<Task> action, IConnection connection)
        {
            int attempts = 0;
            while (true)
            {
                try
                {
                    attempts++;
                    await action();
                    return; // 成功
                }
                catch (Exception ex)
                {
                    if (attempts >= _policy.MaxRetries)
                    {
                        throw new ResilienceException($"韧性引擎：重试 {attempts} 次后依然失败。", ex);
                    }

                    // 1. 连接自愈逻辑
                    if (_policy.AutoReconnect && IsConnectionError(ex))
                    {
                        await TryRecoverConnectionAsync(connection);
                    }

                    await Task.Delay(_policy.RetryInterval);
                }
            }
        }

        private bool IsConnectionError(Exception ex)
        {
            // 细化异常码识别逻辑 (如 SocketException, Win32Exception)
            string msg = ex.Message.ToLower();
            return msg.Contains("disconnected") || msg.Contains("timeout") || msg.Contains("network") || msg.Contains("device");
        }

        private async Task TryRecoverConnectionAsync(IConnection connection)
        {
            try
            {
                if (connection.IsOpen) connection.Close();
                await Task.Delay(500); // 静默等待放电或系统重枚举
                connection.Open();
            }
            catch
            {
                // 忽略恢复过程中的二次错误
            }
        }
    }

    public class DefaultResiliencePolicy : IResiliencePolicy
    {
        public int MaxRetries => 3;
        public TimeSpan RetryInterval => TimeSpan.FromSeconds(2);
        public bool AutoReconnect => true;
        public bool EnableProtocolPatching => false;
        public int PacketInterleavingDelayMs => 0;
    }

    public class ResilienceException : Exception
    {
        public ResilienceException(string message, Exception inner) : base(message, inner) { }
    }
}
