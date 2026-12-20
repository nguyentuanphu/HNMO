// <copyright file="SecurityCodeComparer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Constant-time comparison helper for account security codes.
/// </summary>
public static class SecurityCodeComparer
{
    /// <summary>
    /// Compares two security code strings in constant time by hashing both UTF-8 values with SHA-256
    /// before calling <see cref="CryptographicOperations.FixedTimeEquals"/>.
    /// Returns <see langword="false"/> when either value is <see langword="null"/> or empty.
    /// </summary>
    /// <param name="provided">The code supplied by the caller.</param>
    /// <param name="expected">The expected stored code.</param>
    /// <returns><see langword="true"/> when both are non-empty and equal.</returns>
    public static bool FixedTimeEquals(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}
