using System;
using System.Collections.Generic;

namespace ZL.Print.WebAgent.Models
{
    /// <summary>
    /// 全局统一API响应包装器
    /// </summary>
    public class ApiResult<T>
    {
        public bool Success { get; set; } = true;
        public string Message { get; set; } = "操作成功";
        public string? ErrorCode { get; set; }
        // 服务端生成时间戳，便于前端区分重复点击与新响应。
        public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
        public T? Data { get; set; }

        public static ApiResult<T> Ok(T data) => new ApiResult<T>
        {
            Data = data,
            TimestampUtc = DateTimeOffset.UtcNow
        };

        public static ApiResult<T> Fail(string msg, string? errorCode = null)
            => new ApiResult<T>
            {
                Success = false,
                Message = msg,
                ErrorCode = errorCode,
                TimestampUtc = DateTimeOffset.UtcNow
            };
    }

    /// <summary>
    /// 统一分页数据包装器
    /// </summary>
    public class PagedData<T>
    {
        public int Total { get; set; }
        public IEnumerable<T> Items { get; set; } = new List<T>();
        public int Page { get; set; }
        public int PageSize { get; set; }
    }
}
