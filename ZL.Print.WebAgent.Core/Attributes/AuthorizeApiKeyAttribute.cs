using System;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services.Security;

namespace ZL.Print.WebAgent.Attributes
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public class AuthorizeApiKeyAttribute : Attribute, IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var apiKeyService = context.HttpContext.RequestServices.GetRequiredService<ApiKeyService>();
            var tokenService = context.HttpContext.RequestServices.GetRequiredService<AuthTokenService>();
            if (!apiKeyService.IsStrictModeEnabled())
            {
                return;
            }

            if (apiKeyService.TryAuthenticate(context.HttpContext.Request.Headers, out var identity))
            {
                context.HttpContext.Items["CurrentApiClient"] = identity.Name;
                context.HttpContext.Items["CurrentRole"] = identity.Role;
                return;
            }

            var authHeader = context.HttpContext.Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrWhiteSpace(authHeader) &&
                authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authHeader.Substring("Bearer ".Length).Trim();
                if (tokenService.TryValidateToken(token, out var tokenIdentity))
                {
                    context.HttpContext.Items["CurrentApiClient"] = tokenIdentity.Username;
                    context.HttpContext.Items["CurrentRole"] = tokenIdentity.Role;
                    return;
                }
            }

            context.Result = new ObjectResult(
                ApiResult<object>.Fail(
                    "Access Denied: Valid API key or Bearer token is required.",
                    "AUTH_REQUIRED"))
            {
                StatusCode = 401
            };
        }
    }
}
