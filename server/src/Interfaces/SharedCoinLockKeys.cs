// <copyright file="SharedCoinLockKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Deterministic 64-bit PostgreSQL advisory lock keys shared between game servers and the launcher bridge
/// so both coordinate cleanly over <c>pg_prepared_xacts</c> leftovers.
/// </summary>
public static class SharedCoinLockKeys
{
    /// <summary>Computes a deterministic 64-bit advisory lock key for one prepared coin operation.</summary>
    /// <param name="gid">The validated prepared transaction identifier.</param>
    /// <returns>The 64-bit lock key.</returns>
    public static long Operation(string gid) => HashToInt64($"op:{gid}");

    /// <summary>Computes a deterministic 64-bit advisory lock key for realm recovery.</summary>
    /// <param name="normalizedRealm">The normalized lowercase realm identifier.</param>
    /// <returns>The 64-bit lock key.</returns>
    public static long Recovery(string normalizedRealm) => HashToInt64($"recover:{normalizedRealm}");

    /// <summary>Computes the shared/exclusive running lock key for a realm.</summary>
    /// <param name="normalizedRealm">The normalized lowercase realm identifier.</param>
    /// <returns>The 64-bit lock key.</returns>
    public static long Running(string normalizedRealm) => HashToInt64($"running:{normalizedRealm}");

    private static long HashToInt64(string text)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        return BitConverter.ToInt64(hash[..8]);
    }
}
