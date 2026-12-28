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

    /// <summary>Returns the canonical base PostgreSQL login name for <paramref name="season"/> or Shared Host mode.</summary>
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

    /// <summary>
    /// Returns the folder-scoped PostgreSQL login name for <paramref name="season"/> or Shared Host mode
    /// under <paramref name="saveDirectory"/> so multiple HNMO folders on one PostgreSQL cluster never share or overwrite roles.
    /// </summary>
    /// <param name="season">The season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="isSharedHost">Whether the process runs in <c>HNMO_HOST_MODE=shared</c>.</param>
    /// <param name="saveDirectory">Host <c>save/</c> directory, or <see langword="null"/> for canonical base names.</param>
    /// <returns>Role name scoped to <paramref name="saveDirectory"/>.</returns>
    public static string RoleFor(string? season, bool isSharedHost, string? saveDirectory)
    {
        var baseRole = RoleFor(season, isSharedHost);
        return string.IsNullOrWhiteSpace(saveDirectory)
            ? baseRole
            : $"{baseRole}_{FolderRoleSuffix(saveDirectory)}";
    }

    /// <summary>Returns the folder-scoped Shared Host role for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save/</c> directory.</param>
    /// <returns>Folder-scoped <c>hnmo_shared_*</c> role name.</returns>
    public static string SharedHostRoleFor(string saveDirectory)
        => RoleFor(null, isSharedHost: true, saveDirectory);

    /// <summary>Returns the folder-scoped Season 6.3 role for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save/</c> directory.</param>
    /// <returns>Folder-scoped <c>hnmo_s6_*</c> role name.</returns>
    public static string SeasonSixRoleFor(string saveDirectory)
        => RoleFor(HnmoSeasonInstance.SeasonSix, isSharedHost: false, saveDirectory);

    /// <summary>Returns all five folder-scoped runtime logins managed for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save/</c> directory.</param>
    /// <returns>All five role names for <paramref name="saveDirectory"/>.</returns>
    public static IReadOnlyList<string> AllRolesFor(string saveDirectory)
    {
        var suffix = FolderRoleSuffix(saveDirectory);
        return
        [
            $"{SeasonSixRole}_{suffix}",
            $"{SeasonNineRole}_{suffix}",
            $"{ArenaRole}_{suffix}",
            $"{ClassicRole}_{suffix}",
            $"{SharedHostRole}_{suffix}",
        ];
    }

    /// <summary>Returns the four folder-scoped season logins (never granted cross-season database access).</summary>
    /// <param name="saveDirectory">Host <c>save/</c> directory.</param>
    /// <returns>The four season role names for <paramref name="saveDirectory"/>.</returns>
    public static IReadOnlyList<string> SeasonRolesFor(string saveDirectory)
    {
        var suffix = FolderRoleSuffix(saveDirectory);
        return
        [
            $"{SeasonSixRole}_{suffix}",
            $"{SeasonNineRole}_{suffix}",
            $"{ArenaRole}_{suffix}",
            $"{ClassicRole}_{suffix}",
        ];
    }

    /// <summary>Computes the short 8-character lowercase hex identifier bound to normalized <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save/</c> directory.</param>
    /// <returns>8 lowercase hex characters.</returns>
    public static string FolderRoleSuffix(string saveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        var normalized = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(saveDirectory));
        if (OperatingSystem.IsWindows())
        {
            normalized = normalized.ToLowerInvariant();
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..8];
    }

    /// <summary>Returns whether <paramref name="roleName"/> represents a Shared Host login (base or folder-scoped).</summary>
    /// <param name="roleName">PostgreSQL role name.</param>
    /// <returns><see langword="true"/> when Shared Host role.</returns>
    public static bool IsSharedHostRoleName(string? roleName)
        => string.Equals(roleName, SharedHostRole, StringComparison.Ordinal)
           || (roleName?.StartsWith(SharedHostRole + "_", StringComparison.Ordinal) ?? false);

    /// <summary>Returns whether <paramref name="roleName"/> represents a Season 6.3 login (base or folder-scoped).</summary>
    /// <param name="roleName">PostgreSQL role name.</param>
    /// <returns><see langword="true"/> when Season 6.3 role.</returns>
    public static bool IsSeasonSixRoleName(string? roleName)
        => string.Equals(roleName, SeasonSixRole, StringComparison.Ordinal)
           || (roleName?.StartsWith(SeasonSixRole + "_", StringComparison.Ordinal) ?? false);

    /// <summary>Extracts the 8-character folder suffix from a folder-scoped role name, or <see langword="null"/> for base names.</summary>
    /// <param name="roleName">PostgreSQL role name.</param>
    /// <returns>Folder suffix if present; otherwise <see langword="null"/>.</returns>
    public static string? ExtractFolderSuffix(string? roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return null;
        }

        foreach (var baseRole in AllRoles)
        {
            var prefix = baseRole + "_";
            if (roleName.StartsWith(prefix, StringComparison.Ordinal) && roleName.Length > prefix.Length)
            {
                return roleName[prefix.Length..];
            }
        }

        return null;
    }

    /// <summary>Returns the human-readable season/host display name for a scope key or role name.</summary>
    /// <param name="seasonOrRole">Season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>, <c>shared</c>) or role name.</param>
    /// <returns>Friendly name (same in English and Vietnamese).</returns>
    public static string DisplaySeasonName(string? seasonOrRole)
    {
        var value = (seasonOrRole ?? string.Empty).Trim();
        if (value.Equals("shared", StringComparison.OrdinalIgnoreCase) || IsSharedHostRoleName(value))
        {
            return "Shared Host";
        }

        if (value.Equals(HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
            || value.Equals(SeasonNineRole, StringComparison.Ordinal)
            || value.StartsWith(SeasonNineRole + "_", StringComparison.Ordinal))
        {
            return "Season 9";
        }

        if (value.Equals(HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)
            || value.Equals(ArenaRole, StringComparison.Ordinal)
            || value.StartsWith(ArenaRole + "_", StringComparison.Ordinal))
        {
            return "Arena";
        }

        if (value.Equals(HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase)
            || value.Equals(ClassicRole, StringComparison.Ordinal)
            || value.StartsWith(ClassicRole + "_", StringComparison.Ordinal))
        {
            return "Classic";
        }

        return "Season 6.3";
    }

    /// <summary>
    /// Returns whether a limited per-season login override (<c>DB_SEASON_USER</c> + <c>DB_SEASON_PW</c>) is active.
    /// Returns <see langword="false"/> during host-login fallback (<c>HNMO_DB_LOGIN_FALLBACK=1</c>), where
    /// <c>DB_SEASON_USER</c>/<c>DB_SEASON_PW</c> carry the owner login so schema creation and migrations remain allowed.
    /// </summary>
    /// <returns><see langword="true"/> when a limited per-season login override is active.</returns>
    public static bool HasActiveProcessLoginOverride()
        => !string.Equals(Environment.GetEnvironmentVariable(FallbackNoticeVariableName)?.Trim(), "1", StringComparison.Ordinal)
           && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SeasonUserVariableName))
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
