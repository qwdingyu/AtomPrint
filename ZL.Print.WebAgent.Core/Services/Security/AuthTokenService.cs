using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace ZL.Print.WebAgent.Services.Security
{
    public class AuthTokenService
    {
        private const string TokenVersion = "v1";
        private const int DefaultSessionDays = 3650;

        private readonly IConfiguration _config;
        private readonly ApiKeyService _apiKeyService;

        public AuthTokenService(IConfiguration config, ApiKeyService apiKeyService)
        {
            _config = config;
            _apiKeyService = apiKeyService;
        }

        public string GenerateToken(string username, string role)
        {
            var now = DateTimeOffset.UtcNow;
            var sessionDays = _config.GetValue<int?>("Security:SessionTokenDays") ?? DefaultSessionDays;
            var exp = sessionDays <= 0 ? 0L : now.AddDays(sessionDays).ToUnixTimeSeconds();
            var payload = new TokenPayload
            {
                Subject = username,
                Role = role,
                IssuedAt = now.ToUnixTimeSeconds(),
                ExpiresAt = exp,
                Issuer = _config["Security:TokenIssuer"] ?? "AtomPrint.WebAgent"
            };

            var payloadJson = JsonSerializer.Serialize(payload);
            var payloadEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            var signingInput = $"{TokenVersion}.{payloadEncoded}";
            var signature = Sign(signingInput);
            return $"{signingInput}.{signature}";
        }

        public bool TryValidateToken(string token, out AuthTokenIdentity identity)
        {
            identity = default!;
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return false;
            }

            if (!string.Equals(parts[0], TokenVersion, StringComparison.Ordinal))
            {
                return false;
            }

            var signingInput = $"{parts[0]}.{parts[1]}";
            var expectedSignature = Sign(signingInput);
            if (!FixedTimeEquals(expectedSignature, parts[2]))
            {
                return false;
            }

            TokenPayload? payload;
            try
            {
                var payloadBytes = Base64UrlDecode(parts[1]);
                payload = JsonSerializer.Deserialize<TokenPayload>(payloadBytes);
            }
            catch
            {
                return false;
            }

            if (payload == null || string.IsNullOrWhiteSpace(payload.Subject) || string.IsNullOrWhiteSpace(payload.Role))
            {
                return false;
            }

            if (payload.ExpiresAt > 0)
            {
                var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (nowUnix >= payload.ExpiresAt)
                {
                    return false;
                }
            }

            identity = new AuthTokenIdentity(payload.Subject, payload.Role, payload.ExpiresAt);
            return true;
        }

        private string Sign(string signingInput)
        {
            var signingKey = ResolveSigningKey();
            if (string.IsNullOrWhiteSpace(signingKey))
            {
                throw new InvalidOperationException(
                    "Token signing key is missing. Configure Security:TokenSigningKey or at least one valid API key.");
            }

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingKey));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
            return Base64UrlEncode(hash);
        }

        private string? ResolveSigningKey()
        {
            var configured = _config["Security:TokenSigningKey"];
            if (!string.IsNullOrWhiteSpace(configured) && !ApiKeyService.IsPlaceholderKey(configured))
            {
                return configured.Trim();
            }

            return _apiKeyService.GetSigningFallbackKey();
        }

        private static bool FixedTimeEquals(string left, string right)
        {
            var leftBytes = Encoding.UTF8.GetBytes(left);
            var rightBytes = Encoding.UTF8.GetBytes(right);
            if (leftBytes.Length != rightBytes.Length)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
        }

        private static string Base64UrlEncode(byte[] input)
        {
            return Convert.ToBase64String(input)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string input)
        {
            var padded = input
                .Replace('-', '+')
                .Replace('_', '/');

            var remainder = padded.Length % 4;
            if (remainder > 0)
            {
                padded = padded.PadRight(padded.Length + (4 - remainder), '=');
            }

            return Convert.FromBase64String(padded);
        }

        private class TokenPayload
        {
            [JsonPropertyName("sub")]
            public string Subject { get; set; } = string.Empty;

            [JsonPropertyName("role")]
            public string Role { get; set; } = string.Empty;

            [JsonPropertyName("iat")]
            public long IssuedAt { get; set; }

            [JsonPropertyName("exp")]
            public long ExpiresAt { get; set; }

            [JsonPropertyName("iss")]
            public string Issuer { get; set; } = string.Empty;
        }
    }

    public readonly record struct AuthTokenIdentity(string Username, string Role, long ExpiresAt);
}
