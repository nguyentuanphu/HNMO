// <copyright file="BCryptPasswordHasher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>BCrypt password hashing and verification helper for admin users.</summary>
public static class BCryptPasswordHasher
{
    /// <summary>Hashes <paramref name="password"/> using BCrypt.</summary>
    /// <param name="password">The plaintext password.</param>
    /// <returns>The BCrypt hash.</returns>
    public static string HashPassword(string password)
        => BCrypt.Net.BCrypt.HashPassword(password);

    /// <summary>Verifies <paramref name="password"/> against <paramref name="hash"/>.</summary>
    /// <param name="password">The candidate plaintext password.</param>
    /// <param name="hash">The stored BCrypt hash.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool VerifyHashedPassword(string password, string? hash)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(hash))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch
        {
            return false;
        }
    }
}
