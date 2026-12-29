// <copyright file="VaultPinSecurity.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.Security.Cryptography;
using System.Text;

/// <summary>Unified vault/account-safety PIN hashing, verification (BCrypt + legacy SHA-256 + legacy plaintext), and format checks.</summary>
public static class VaultPinSecurity
{
    /// <summary>BCrypt cost factor used for newly stored vault/account-safety PIN hashes.</summary>
    public const int WorkFactor = 10;

    /// <summary>Hashes a PIN with BCrypt.</summary>
    /// <param name="pin">The plaintext PIN.</param>
    /// <returns>The BCrypt hash string.</returns>
    public static string HashPin(string pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        return BCrypt.Net.BCrypt.HashPassword(pin, WorkFactor);
    }

    /// <summary>Determines whether <paramref name="stored"/> is a BCrypt hash.</summary>
    /// <param name="stored">The stored password/PIN value.</param>
    /// <returns><c>true</c> if formatted as a BCrypt hash.</returns>
    public static bool IsBcryptHash(string? stored)
        => stored is { Length: >= 50 }
            && (stored.StartsWith("$2a$", StringComparison.Ordinal)
                || stored.StartsWith("$2b$", StringComparison.Ordinal)
                || stored.StartsWith("$2y$", StringComparison.Ordinal));

    /// <summary>Determines whether <paramref name="stored"/> matches the legacy 64-char hex SHA-256 format.</summary>
    /// <param name="stored">The stored password/PIN value.</param>
    /// <returns><c>true</c> if formatted as a 64-char hexadecimal SHA-256 digest.</returns>
    public static bool IsLegacySha256Hash(string? stored)
        => stored is { Length: 64 } && stored.All(Uri.IsHexDigit);

    /// <summary>Verifies <paramref name="pin"/> against a BCrypt, legacy SHA-256, or legacy plaintext value.</summary>
    /// <param name="pin">The supplied PIN.</param>
    /// <param name="stored">The stored PIN/hash value.</param>
    /// <returns><c>true</c> if the PIN matches.</returns>
    public static bool VerifyPin(string? pin, string? stored)
    {
        if (string.IsNullOrEmpty(pin) || string.IsNullOrEmpty(stored))
        {
            return false;
        }

        if (IsBcryptHash(stored))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(pin, stored);
            }
            catch (Exception ex) when (ex is BCrypt.Net.SaltParseException or ArgumentException)
            {
                return false;
            }
        }

        if (IsLegacySha256Hash(stored))
        {
            var expectedHex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("hnmo-pin:" + pin)));
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expectedHex),
                Encoding.ASCII.GetBytes(stored.ToLowerInvariant()));
        }

        var pinBytes = Encoding.UTF8.GetBytes(pin);
        var storedBytes = Encoding.UTF8.GetBytes(stored);
        return pinBytes.Length == storedBytes.Length
            && CryptographicOperations.FixedTimeEquals(pinBytes, storedBytes);
    }
}
