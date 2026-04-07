using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace ZL.Print.Sentinel.Licensing
{
    /// <summary>
    /// License Manager for Premium Features.
    /// Controls access to advanced diagnostics, cloud sync, and Sentinel AI analysis.
    /// </summary>
    public class LicenseManager
    {
        private const string TrialFeature = "Diagnostics";
        private const string LicenseSecretEnvName = "ATOMPRINT_LICENSE_SECRET";
        private const string DefaultLicenseSecret = "atomprint_sentinel_license_v1_change_me";

        private readonly ILogger<LicenseManager> _logger;
        private string _licenseKey = string.Empty;
        private bool _isTrialMode = true;

        public LicenseManager(ILogger<LicenseManager> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Registers a license key.
        /// </summary>
        public void RegisterLicense(string key)
        {
            _licenseKey = key?.Trim() ?? string.Empty;
            _isTrialMode = string.IsNullOrWhiteSpace(_licenseKey);
            _logger.LogInformation("License registered. Trial Mode: {Trial}", _isTrialMode);
        }

        /// <summary>
        /// Checks if a specific advanced feature is allowed.
        /// </summary>
        /// <param name="featureName">Diagnostic, Cloud, etc.</param>
        public async Task<bool> IsFeatureAllowedAsync(string featureName)
        {
            await Task.Yield();

            if (_isTrialMode)
            {
                var allowed = string.Equals(featureName, TrialFeature, StringComparison.OrdinalIgnoreCase);
                _logger.LogDebug("Accessing feature {Feature} in TRIAL mode. Allowed: {Allowed}", featureName, allowed);
                return allowed;
            }

            if (!TryValidateLicense(_licenseKey, out var license))
            {
                _logger.LogWarning("License validation failed.");
                return false;
            }

            if (DateTime.UtcNow > license.ExpiresAtUtc)
            {
                _logger.LogWarning("License expired at {ExpiresAtUtc}", license.ExpiresAtUtc);
                return false;
            }

            return license.Features.Contains("*") ||
                   license.Features.Contains(featureName, StringComparer.OrdinalIgnoreCase);
        }

        private bool TryValidateLicense(string rawLicense, out LicensePayload payload)
        {
            payload = default!;
            if (string.IsNullOrWhiteSpace(rawLicense))
            {
                return false;
            }

            var parts = rawLicense.Split('.');
            if (parts.Length != 3 || !string.Equals(parts[0], "v1", StringComparison.Ordinal))
            {
                return false;
            }

            var expected = Sign(parts[1]);
            if (!FixedTimeEquals(expected, parts[2]))
            {
                return false;
            }

            try
            {
                var json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
                var license = JsonConvert.DeserializeObject<LicensePayload>(json);
                if (license == null || license.Features == null || license.Features.Length == 0)
                {
                    return false;
                }

                payload = license;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private string Sign(string payloadSegment)
        {
            var secret = Environment.GetEnvironmentVariable(LicenseSecretEnvName);
            if (string.IsNullOrWhiteSpace(secret))
            {
                secret = DefaultLicenseSecret;
            }

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadSegment));
            return Base64UrlEncode(hash);
        }

        private static bool FixedTimeEquals(string left, string right)
        {
            var leftBytes = Encoding.UTF8.GetBytes(left);
            var rightBytes = Encoding.UTF8.GetBytes(right);
            if (leftBytes.Length != rightBytes.Length)
            {
                return false;
            }

            var diff = 0;
            for (var i = 0; i < leftBytes.Length; i++)
            {
                diff |= leftBytes[i] ^ rightBytes[i];
            }

            return diff == 0;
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
            var padded = input.Replace('-', '+').Replace('_', '/');
            var remainder = padded.Length % 4;
            if (remainder > 0)
            {
                padded = padded.PadRight(padded.Length + (4 - remainder), '=');
            }

            return Convert.FromBase64String(padded);
        }

        private class LicensePayload
        {
            public DateTime ExpiresAtUtc { get; set; }
            public string[] Features { get; set; } = Array.Empty<string>();
        }
    }
}
