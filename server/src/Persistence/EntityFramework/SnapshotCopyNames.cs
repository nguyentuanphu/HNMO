// <copyright file="SnapshotCopyNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// The names of the copies which a snapshot restore makes of a database. The launcher compiles this file too, because it must
/// not create a database whose data still waits in such a copy.
/// </summary>
public static class SnapshotCopyNames
{
    /// <summary>
    /// Computes the deterministic, collision-resistant snapshot database prefix used for <c>_old_</c> and
    /// <c>_rst_</c> copies (<c>{short}_{hash8}</c>, max 26 ASCII bytes so <c>{prefix}_old_{32hex}</c> and
    /// <c>{prefix}_rst_{32hex}</c> always stay within PostgreSQL's 63-byte identifier limit).
    /// </summary>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns>The prefix; only ASCII letters, digits and underscores.</returns>
    public static string GetPrefix(string targetDatabase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDatabase);

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(targetDatabase));
        var hash8 = Convert.ToHexString(hashBytes.AsSpan(0, 4)).ToLowerInvariant();

        Span<char> sanitized = stackalloc char[17];
        var len = 0;
        foreach (var ch in targetDatabase)
        {
            if (len >= sanitized.Length)
            {
                break;
            }

            sanitized[len++] = char.IsAsciiLetterOrDigit(ch) || ch == '_' ? ch : '_';
        }

        var shortName = len > 0 ? new string(sanitized[..len]) : "db";
        return $"{shortName}_{hash8}";
    }

    /// <summary>Gets the regular expression (of .NET and PostgreSQL) of the copies which hold the data from before a restore.</summary>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns>The regular expression.</returns>
    public static string GetOldCopyPattern(string targetDatabase) => $"^{GetPrefix(targetDatabase)}_old_[0-9a-f]{{32}}$";
}
