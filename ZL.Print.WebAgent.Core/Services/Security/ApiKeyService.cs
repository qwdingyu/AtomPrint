using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ZL.Print.WebAgent.Services.Security
{
    public class ApiKeyService
    {
        private const string ApiKeysEnvVarName = "ATOMPRINT_API_KEYS";
        private const string DefaultRole = "Operator";

        private static readonly HashSet<string> PlaceholderKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "atom_default_key",
            "atom_mes_key",
            "change_me",
            "change_me_in_production",
            "your_api_key"
        };

        private readonly IConfiguration _config;
        private readonly ILogger<ApiKeyService> _logger;

        public ApiKeyService(IConfiguration config, ILogger<ApiKeyService> logger)
        {
            _config = config;
            _logger = logger;
        }

        public bool IsStrictModeEnabled()
        {
            return _config.GetValue("Security:StrictMode", true);
        }

        public bool HasAnyValidKey()
        {
            return GetConfiguredKeys().Count > 0;
        }

        public string? GetSigningFallbackKey()
        {
            return GetConfiguredKeys().Select(k => k.Key).FirstOrDefault();
        }

        public void ValidateStartupConfiguration()
        {
            if (!IsStrictModeEnabled())
            {
                _logger.LogWarning("Security.StrictMode=false. This should only be used for local debugging.");
                return;
            }

            if (!HasAnyValidKey())
            {
                throw new InvalidOperationException(
                    "StrictMode is enabled but no valid API keys were found. " +
                    "Configure Security:ApiKeys or environment variable ATOMPRINT_API_KEYS.");
            }
        }

        public bool TryAuthenticate(IHeaderDictionary headers, out ApiKeyIdentity identity)
        {
            identity = default!;
            if (!TryExtractApiKey(headers, out var apiKey))
            {
                return false;
            }

            return TryAuthenticate(apiKey, out identity);
        }

        public bool TryAuthenticate(string providedApiKey, out ApiKeyIdentity identity)
        {
            identity = default!;
            if (string.IsNullOrWhiteSpace(providedApiKey))
            {
                return false;
            }

            var keys = GetConfiguredKeys();
            foreach (var key in keys)
            {
                if (FixedTimeEquals(key.Key, providedApiKey))
                {
                    identity = new ApiKeyIdentity(key.Name, key.Role);
                    return true;
                }
            }

            return false;
        }

        private bool TryExtractApiKey(IHeaderDictionary headers, out string apiKey)
        {
            apiKey = headers["X-Atom-ApiKey"].ToString();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                return true;
            }

            apiKey = headers["X-API-KEY"].ToString();
            return !string.IsNullOrWhiteSpace(apiKey);
        }

        private IReadOnlyList<ApiKeyRecord> GetConfiguredKeys()
        {
            var result = new List<ApiKeyRecord>();
            var configured = _config.GetSection("Security:ApiKeys").Get<List<ApiKeyConfig>>() ?? new List<ApiKeyConfig>();

            foreach (var item in configured)
            {
                if (!item.Enabled)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(item.Key) || IsPlaceholderKey(item.Key))
                {
                    continue;
                }

                result.Add(new ApiKeyRecord(
                    string.IsNullOrWhiteSpace(item.Name) ? "ConfigClient" : item.Name,
                    item.Key.Trim(),
                    string.IsNullOrWhiteSpace(item.Role) ? DefaultRole : item.Role.Trim()));
            }

            var envRaw = Environment.GetEnvironmentVariable(ApiKeysEnvVarName);
            if (!string.IsNullOrWhiteSpace(envRaw))
            {
                result.AddRange(ParseFromEnvironment(envRaw));
            }

            return result
                .GroupBy(x => x.Key, StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();
        }

        private static IEnumerable<ApiKeyRecord> ParseFromEnvironment(string value)
        {
            var entries = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var index = 1;
            foreach (var entry in entries)
            {
                var parts = entry.Split(':', StringSplitOptions.TrimEntries);
                if (parts.Length == 0)
                {
                    continue;
                }

                if (parts.Length == 1)
                {
                    var onlyKey = parts[0];
                    if (!string.IsNullOrWhiteSpace(onlyKey) && !IsPlaceholderKey(onlyKey))
                    {
                        yield return new ApiKeyRecord($"EnvClient{index++}", onlyKey, DefaultRole);
                    }
                    continue;
                }

                var name = string.IsNullOrWhiteSpace(parts[0]) ? $"EnvClient{index}" : parts[0];
                var key = parts[1];
                var role = parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2] : DefaultRole;
                if (!string.IsNullOrWhiteSpace(key) && !IsPlaceholderKey(key))
                {
                    yield return new ApiKeyRecord(name, key, role);
                    index++;
                }
            }
        }

        public static bool IsPlaceholderKey(string key)
        {
            return PlaceholderKeys.Contains(key.Trim());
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
    }

    public class ApiKeyConfig
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Role { get; set; } = "Operator";
        public bool Enabled { get; set; } = true;
    }

    public readonly record struct ApiKeyIdentity(string Name, string Role);

    internal readonly record struct ApiKeyRecord(string Name, string Key, string Role);
}
