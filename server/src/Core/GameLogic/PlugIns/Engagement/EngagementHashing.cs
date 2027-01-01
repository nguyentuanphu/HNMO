// <copyright file="EngagementHashing.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using System.Security.Cryptography;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Seasons;

/// <summary>Account-hash, integrity-seal, and key helpers for the engagement suite.</summary>
public static class EngagementHashing
{
    /// <summary>Computes a deterministic lowercase SHA-256 hex hash for an account login name.</summary>
    /// <param name="accountLogin">The account login name.</param>
    /// <param name="salt">Optional host salt.</param>
    /// <returns>A 64-character lowercase hex string.</returns>
    public static string HashAccount(string accountLogin, string? salt = null)
    {
        var normalized = (accountLogin ?? string.Empty).Trim().ToUpperInvariant();
        var input = string.IsNullOrEmpty(salt) ? normalized : $"{salt}:{normalized}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    /// <summary>Validates that <paramref name="accountHash"/> is a 64-character hex SHA-256 hash.</summary>
    /// <param name="accountHash">The candidate account hash.</param>
    /// <returns><c>true</c> when valid; otherwise <c>false</c>.</returns>
    public static bool IsValidAccountHash(string? accountHash)
    {
        if (string.IsNullOrWhiteSpace(accountHash) || accountHash.Length != 64)
        {
            return false;
        }

        foreach (var ch in accountHash)
        {
            var isHex = ch is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Computes a deterministic SHA-256 integrity seal over ordered <c>(rank, accountHash, score)</c> winner rows.</summary>
    /// <param name="winners">The ordered winner list.</param>
    /// <returns>A 64-character lowercase hex seal.</returns>
    public static string ComputeSnapshotIntegrityHash(IEnumerable<EngagementSnapshotWinner> winners)
    {
        var sb = new StringBuilder();
        foreach (var winner in winners.OrderBy(w => w.Rank))
        {
            sb.Append(winner.Rank);
            sb.Append('|');
            sb.Append(winner.AccountHash.ToLowerInvariant());
            sb.Append('|');
            sb.Append(winner.Score);
            sb.Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>Builds the permanent free-pass claim marker key scoped by realm, season, hashed account, and tier.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="seasonKey">The season key.</param>
    /// <param name="accountHash">The hashed account identifier.</param>
    /// <param name="tier">The milestone tier.</param>
    /// <returns>The permanent claim marker key.</returns>
    public static string BuildClaimMarkerKey(RealmKind realm, string seasonKey, string accountHash, int tier)
        => $"{SeasonRegistry.ToFeatureSeasonKey(realm)}:{seasonKey.Trim()}:{accountHash.Trim().ToLowerInvariant()}:{tier}";

    /// <summary>Builds the immutable weekly snapshot key scoped by realm, category, and ISO week.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="category">The ranking category.</param>
    /// <param name="weekKey">The ISO week key.</param>
    /// <returns>The snapshot key.</returns>
    public static string BuildSnapshotKey(RealmKind realm, EngagementRankingCategory category, string weekKey)
        => $"{SeasonRegistry.ToFeatureSeasonKey(realm)}:{category}:{weekKey}";
}
