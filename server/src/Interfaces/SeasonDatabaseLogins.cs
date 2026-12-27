// <copyright file="SeasonDatabaseLogins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Canonical PostgreSQL login names, environment variables, password generation, and RFC 5802 <c>SCRAM-SHA-256</c>
/// verifier construction for per-season runtime logins (<c>hnmo_s6</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>,
/// <c>hnmo_classic</c>, <c>hnmo_shared</c>). Plaintext passwords never appear in SQL or logs.
/// </summary>
public static class SeasonDatabaseLogins
{
    /// <summary>Login used by Season 6.3 runtime programs.</summary>
    public const string SeasonSixRole = "hnmo_s6";

    /// <summary>Login used by Season 9 runtime programs.</summary>
    public const string SeasonNineRole = "hnmo_s9";

    /// <summary>Login used by Arena runtime programs.</summary>
    public const string ArenaRole = "hnmo_arena";

    /// <summary>Login used by Classic 0.97d runtime programs.</summary>
    public const string ClassicRole = "hnmo_classic";

    /// <summary>Login used by the standalone Shared Host program.</summary>
    public const string SharedHostRole = "hnmo_shared";

    /// <summary>Environment variable carrying the per-process runtime PostgreSQL login name.</summary>
    public const string SeasonUserVariableName = "DB_SEASON_USER";

    /// <summary>Environment variable carrying the per-process runtime PostgreSQL password.</summary>
    public const string SeasonPasswordVariableName = "DB_SEASON_PW";

    /// <summary>Environment variable indicating the launcher fell back to today's database logins for this launch.</summary>
    public const string FallbackNoticeVariableName = "HNMO_DB_LOGIN_FALLBACK";

    /// <summary>CLI flag instructing <c>HNMO.Startup</c> to apply owner bootstrap/migrations and exit cleanly.</summary>
    public const string PrepareDatabaseArgument = "--prepare-db";

    /// <summary>All runtime logins managed by the launcher.</summary>
    public static readonly IReadOnlyList<string> AllRoles =
    [
        SeasonSixRole,
        SeasonNineRole,
        ArenaRole,
        ClassicRole,
        SharedHostRole,
    ];

    /// <summary>The four season logins (never granted cross-season database access).</summary>
    public static readonly IReadOnlyList<string> SeasonRoles =
    [
        SeasonSixRole,
        SeasonNineRole,
        ArenaRole,
        ClassicRole,
    ];

    /// <summary>Returns the canonical PostgreSQL login name for <paramref name="season"/> or Shared Host mode.</summary>
    /// <param name="season">The season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="isSharedHost">Whether the process runs in <c>HNMO_HOST_MODE=shared</c>.</param>
    /// <returns>One of <see cref="AllRoles"/>.</returns>
    public static string RoleFor(string? season, bool isSharedHost)
    {
        if (isSharedHost)
        {
            return SharedHostRole;
        }

        return HnmoSeasonInstance.Parse(season) switch
        {
            HnmoSeasonInstance.SeasonNine => SeasonNineRole,
            HnmoSeasonInstance.Arena => ArenaRole,
            HnmoSeasonInstance.Classic => ClassicRole,
            _ => SeasonSixRole,
        };
    }

    /// <summary>Returns whether a season login override (<c>DB_SEASON_USER</c> + <c>DB_SEASON_PW</c>) is currently set.</summary>
    /// <returns><see langword="true"/> when both variables are populated.</returns>
    public static bool HasActiveProcessLoginOverride()
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SeasonUserVariableName))
           && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SeasonPasswordVariableName));

    /// <summary>Generates a 256-bit cryptographically random password containing only PostgreSQL-safe URL-safe characters.</summary>
    /// <returns>A 43-character random password string.</returns>
    public static string GenerateRandomPassword()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    /// <summary>
    /// Computes an RFC 5802 / PostgreSQL <c>SCRAM-SHA-256</c> password verifier so plaintext secrets are never sent
    /// in SQL statements or recorded in PostgreSQL query logs.
    /// </summary>
    /// <param name="password">The plaintext password.</param>
    /// <param name="iterations">PBKDF2 iteration count (PostgreSQL 16 default is 4096).</param>
    /// <returns>A verifier formatted as <c>SCRAM-SHA-256$&lt;iter&gt;:&lt;salt&gt;$&lt;storedKey&gt;:&lt;serverKey&gt;</c>.</returns>
    public static string BuildScramSha256Verifier(string password, int iterations = 4096)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (iterations < 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, "PostgreSQL SCRAM-SHA-256 requires at least 4096 iterations.");
        }

        Span<byte> salt = stackalloc byte[16];
        RandomNumberGenerator.Fill(salt);
        return BuildScramSha256VerifierWithSalt(password, salt, iterations);
    }

    /// <summary>Computes a deterministic <c>SCRAM-SHA-256</c> verifier for testing vector validation.</summary>
    /// <param name="password">The plaintext password.</param>
    /// <param name="salt">16-byte salt.</param>
    /// <param name="iterations">PBKDF2 iteration count.</param>
    /// <returns>The PostgreSQL SCRAM-SHA-256 verifier string.</returns>
    internal static string BuildScramSha256VerifierWithSalt(string password, ReadOnlySpan<byte> salt, int iterations = 4096)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var saltedPassword = Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, 32);
            try
            {
                var clientKey = HMACSHA256.HashData(saltedPassword, "Client Key"u8);
                var storedKey = SHA256.HashData(clientKey);
                var serverKey = HMACSHA256.HashData(saltedPassword, "Server Key"u8);
                try
                {
                    return $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(clientKey);
                    CryptographicOperations.ZeroMemory(storedKey);
                    CryptographicOperations.ZeroMemory(serverKey);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(saltedPassword);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}
