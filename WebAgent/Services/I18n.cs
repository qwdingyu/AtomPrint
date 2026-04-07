using System.Collections.Generic;
using System.Globalization;

namespace ZL.Print.WebAgent.Services
{
    /// <summary>
    /// 后端极简多语言支持工具 (Swiss Army Knife Style)
    /// </summary>
    public static class I18n
    {
        private static readonly Dictionary<string, Dictionary<string, string>> _messages = new Dictionary<string, Dictionary<string, string>>
        {
            ["zh"] = new Dictionary<string, string>
            {
                ["AccessDenied"] = "权限不足：需要 {0} 权限，当前为 {1}",
                ["InvalidCredentials"] = "用户名或密码错误",
                ["Success"] = "操作成功",
                ["Error"] = "操作失败: {0}"
            },
            ["en"] = new Dictionary<string, string>
            {
                ["AccessDenied"] = "Access Denied: Requires {0} role, current is {1}",
                ["InvalidCredentials"] = "Invalid username or password",
                ["Success"] = "Operation successful",
                ["Error"] = "Operation failed: {0}"
            }
        };

        public static string T(string key, params object[] args)
        {
            var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (!_messages.ContainsKey(culture)) culture = "zh"; // 默认中文

            if (_messages[culture].TryGetValue(key, out var template))
            {
                return string.Format(template, args);
            }

            return key; // 找不到 key 则返回 key 本身
        }
    }
}
