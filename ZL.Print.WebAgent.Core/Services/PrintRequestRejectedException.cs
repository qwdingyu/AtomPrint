using System;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 可预期且不可重试的请求错误（参数/协议/载荷等）。
    /// 队列 worker 捕获后应直接进入 DeadLetter，避免无效重试。
    /// </summary>
    public sealed class PrintRequestRejectedException : InvalidOperationException
    {
        public string ErrorCode { get; }

        public PrintRequestRejectedException(string message, string errorCode = "REQUEST_REJECTED")
            : base(message)
        {
            ErrorCode = string.IsNullOrWhiteSpace(errorCode) ? "REQUEST_REJECTED" : errorCode.Trim().ToUpperInvariant();
        }
    }
}
