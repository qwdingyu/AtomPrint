using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;
using ZL.Print.WebAgent.Services.Security;

namespace ZL.Print.WebAgent.Attributes
{
    /// <summary>
    /// 基于角色的访问权限拦截器。
    /// 支持 Bearer Token 与 API Key 两种鉴权方式：
    /// 1) Bearer Token 适合后台登录会话
    /// 2) API Key 适合工业现场的长期稳定机器调用
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class AuthorizeRoleAttribute : Attribute, IAuthorizationFilter
    {
        private readonly string[] _roles;

        public AuthorizeRoleAttribute(params string[] roles)
        {
            _roles = roles;
        }

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            string userRole = "Visitor";
            string userName = "Anonymous";

            var tokenService = context.HttpContext.RequestServices.GetRequiredService<AuthTokenService>();
            var apiKeyService = context.HttpContext.RequestServices.GetRequiredService<ApiKeyService>();

            // 优先尝试 Bearer Token
            var authHeader = context.HttpContext.Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrWhiteSpace(authHeader) &&
                authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authHeader.Substring("Bearer ".Length).Trim();
                if (tokenService.TryValidateToken(token, out var identity))
                {
                    userRole = identity.Role;
                    userName = identity.Username;
                }
            }

            // 如果没有有效 Token，则尝试 API Key
            if (userRole == "Visitor" && apiKeyService.TryAuthenticate(context.HttpContext.Request.Headers, out var apiIdentity))
            {
                userRole = apiIdentity.Role;
                userName = apiIdentity.Name;
            }

            context.HttpContext.Items["CurrentRole"] = userRole;
            context.HttpContext.Items["CurrentUser"] = userName;

            // 检查权限
            // Admin 始终具备所有权限
            if (string.Equals(userRole, "Admin", StringComparison.OrdinalIgnoreCase)) return;

            // 匹配角色
            if (_roles.Length > 0)
            {
                bool hasAccess = false;
                foreach (var role in _roles)
                {
                    if (string.Equals(userRole, role, StringComparison.OrdinalIgnoreCase))
                    {
                        hasAccess = true;
                        break;
                    }
                }

                if (!hasAccess)
                {
                    context.Result = new ObjectResult(
                        ApiResult<object>.Fail(
                            I18n.T("AccessDenied", string.Join("/", _roles), userRole),
                            "ACCESS_DENIED"))
                    {
                        StatusCode = 403
                    };
                }
            }
        }
    }
}
