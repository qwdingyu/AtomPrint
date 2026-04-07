using System;
using System.Security.Cryptography;

namespace ZL.Print.WebAgent.Services.Security
{
    public class PasswordHashService
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        private const int Iterations = 120000;
        private const string Prefix = "pbkdf2";

        public string HashPassword(string password)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                throw new ArgumentException("Password cannot be empty.", nameof(password));
            }

            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public bool VerifyHashedPassword(string storedHash, string password)
        {
            if (string.IsNullOrWhiteSpace(storedHash) || string.IsNullOrWhiteSpace(password))
            {
                return false;
            }

            var parts = storedHash.Split('$');
            if (parts.Length != 4 || !string.Equals(parts[0], Prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!int.TryParse(parts[1], out var iterations) || iterations <= 0)
            {
                return false;
            }

            byte[] salt;
            byte[] expectedHash;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                expectedHash = Convert.FromBase64String(parts[3]);
            }
            catch
            {
                return false;
            }

            var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }

        public bool VerifyLegacyPlainText(string storedValue, string password)
        {
            if (string.IsNullOrEmpty(storedValue) || string.IsNullOrEmpty(password))
            {
                return false;
            }

            return string.Equals(storedValue, password, StringComparison.Ordinal);
        }

        public bool NeedsUpgrade(string storedValue)
        {
            if (string.IsNullOrWhiteSpace(storedValue))
            {
                return true;
            }

            return !storedValue.StartsWith($"{Prefix}$", StringComparison.OrdinalIgnoreCase);
        }
    }
}
