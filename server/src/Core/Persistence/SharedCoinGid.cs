// <copyright file="SharedCoinGid.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Formats, validates, and hashes cross-realm prepared transaction identifiers (<c>hnmo:&lt;realm&gt;:&lt;op&gt;</c>).</summary>
public static partial class SharedCoinGid
{
    private const string Prefix = "hnmo:";

    /// <summary>Creates a canonical prepared transaction identifier for an operation in a realm.</summary>
    /// <param name="operationId">The unique operation identifier.</param>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <returns>A GID formatted as <c>hnmo:{resolvedRealm}:{operationId:N}</c>.</returns>
    public static string Create(Guid operationId, string? realmId = null)
        => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{SharedCoinRealm.Resolve(realmId)}:{operationId:N}");

    /// <summary>Validates whether a string matches the canonical prepared transaction GID format.</summary>
    /// <param name="gid">The candidate GID.</param>
    /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
    public static bool IsValid(string? gid) => gid is not null && GidRegex().IsMatch(gid);

    /// <summary>Tries to parse a canonical prepared transaction GID into its realm identifier and operation GUID.</summary>
    /// <param name="gid">The candidate GID.</param>
    /// <param name="realmId">When successful, receives the resolved realm portion.</param>
    /// <param name="operationId">When successful, receives the parsed operation identifier.</param>
    /// <returns><c>true</c> if <paramref name="gid"/> is valid and parsed cleanly; otherwise, <c>false</c>.</returns>
    public static bool TryParse(string? gid, out string realmId, out Guid operationId)
    {
        if (gid is not null && GidRegex().Match(gid) is { Success: true } match
            && Guid.TryParseExact(match.Groups[2].ValueSpan, "N", out operationId))
        {
            realmId = match.Groups[1].Value;
            return true;
        }

        realmId = string.Empty;
        operationId = Guid.Empty;
        return false;
    }

    /// <summary>Builds a SQL <c>LIKE</c> pattern matching all prepared transactions of a realm, escaped with <c>'!'</c>.</summary>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <returns>A SQL <c>LIKE</c> pattern with <c>!</c>, <c>%</c>, and <c>_</c> escaped.</returns>
    public static string LikePatternForRealm(string? realmId = null)
    {
        var escaped = SharedCoinRealm.Resolve(realmId)
            .Replace("!", "!!", StringComparison.Ordinal)
            .Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal);
        return $"{Prefix}{escaped}:%";
    }

    /// <summary>Computes the 64-bit PostgreSQL advisory lock key for an operation GID using little-endian SHA-256 bytes.</summary>
    /// <param name="gid">The prepared transaction GID.</param>
    /// <returns>The signed 64-bit advisory lock key.</returns>
    public static long OperationLockKey(string gid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gid);
        return ComputeLockKey($"op:{gid}");
    }

    /// <summary>Computes the 64-bit PostgreSQL advisory lock key for realm recovery using little-endian SHA-256 bytes.</summary>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <returns>The signed 64-bit advisory lock key.</returns>
    public static long RecoveryLockKey(string? realmId = null)
        => ComputeLockKey($"recover:{SharedCoinRealm.Resolve(realmId)}");

    private static long ComputeLockKey(string input)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), digest);
        return BinaryPrimitives.ReadInt64LittleEndian(digest);
    }

    [GeneratedRegex("^hnmo:([a-z0-9_-]{1,48}):([0-9a-f]{32})$", RegexOptions.CultureInvariant)]
    private static partial Regex GidRegex();
}
