using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ZL.Print.WebAgent.Data;
using ZL.Print.WebAgent.Models;
using ZL.Print.WebAgent.Services;
using ZL.Print.WebAgent.Services.Security;

namespace ZL.Print.WebAgent.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly PrintDbContext _db;
        private readonly AuthTokenService _tokenService;
        private readonly PasswordHashService _passwordHashService;
        private readonly ApiKeyService _apiKeyService;
        private readonly ILogger<AuthController> _logger;

        public AuthController(
            PrintDbContext db,
            AuthTokenService tokenService,
            PasswordHashService passwordHashService,
            ApiKeyService apiKeyService,
            ILogger<AuthController> logger)
        {
            _db = db;
            _tokenService = tokenService;
            _passwordHashService = passwordHashService;
            _apiKeyService = apiKeyService;
            _logger = logger;
        }

        /// <summary>
        /// 登录接口：
        /// - 支持 PBKDF2 哈希验证
        /// - 兼容旧明文（登录成功后自动升级为哈希）
        /// </summary>
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var user = await _db.SystemUsers.FirstOrDefaultAsync(u => u.Username == request.Username);

            if (user == null)
            {
                return BadRequest(ApiResult<object>.Fail(I18n.T("InvalidCredentials")));
            }

            bool verified = _passwordHashService.VerifyHashedPassword(user.PasswordHash, request.Password);
            if (!verified && _passwordHashService.VerifyLegacyPlainText(user.PasswordHash, request.Password))
            {
                // 兼容历史明文账号并自动升级
                user.PasswordHash = _passwordHashService.HashPassword(request.Password);
                await _db.SaveChangesAsync();
                verified = true;
                _logger.LogWarning("Legacy plaintext password upgraded for user {Username}", user.Username);
            }

            if (!verified)
            {
                return BadRequest(ApiResult<object>.Fail(I18n.T("InvalidCredentials")));
            }

            string token;
            try
            {
                token = _tokenService.GenerateToken(user.Username, user.Role);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate auth token for user {Username}", user.Username);
                return StatusCode(500, ApiResult<object>.Fail("Token generation failed."));
            }

            var sessionDays = HttpContext.RequestServices
                .GetRequiredService<IConfiguration>()
                .GetValue<int?>("Security:SessionTokenDays") ?? 3650;

            DateTime? tokenExpiresAtUtc = sessionDays <= 0
                ? null
                : DateTime.UtcNow.AddDays(sessionDays);

            return Ok(ApiResult<LoginResponse>.Ok(new LoginResponse
            {
                Username = user.Username,
                Role = user.Role,
                Token = token,
                TokenExpiresAtUtc = tokenExpiresAtUtc
            }));
        }

        /// <summary>
        /// 获取当前身份预览 (前端用于 UI 状态切换)。
        /// 支持：
        /// - Authorization: Bearer {token}
        /// - X-Atom-ApiKey / X-API-KEY
        /// </summary>
        [HttpGet("me")]
        public IActionResult GetMe()
        {
            var authHeader = Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrWhiteSpace(authHeader) &&
                authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authHeader.Substring("Bearer ".Length).Trim();
                if (_tokenService.TryValidateToken(token, out var identity))
                {
                    return Ok(ApiResult<object>.Ok(new
                    {
                        Username = identity.Username,
                        Role = identity.Role
                    }));
                }
            }

            if (_apiKeyService.TryAuthenticate(Request.Headers, out var apiIdentity))
            {
                return Ok(ApiResult<object>.Ok(new
                {
                    Username = apiIdentity.Name,
                    Role = apiIdentity.Role
                }));
            }

            return Ok(ApiResult<object>.Ok(new { Role = "Visitor" }));
        }
    }
}
