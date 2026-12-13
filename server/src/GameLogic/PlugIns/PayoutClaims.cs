// <copyright file="PayoutClaims.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;

/// <summary>
/// K3: the claims running in this process. A delivery or payout is marked with a claim id before anything is given, so
/// a bound check of the same sale meanwhile sees it as claimed. A mark whose claim isn't running here any more (the
/// server stopped between the mark and the give) is taken over by the next claim; the give itself is idempotent by its
/// receipt, so it is given once.
/// <para>
/// This assumes one process per state file: each season's server has its own escrow and market files, and its admin
/// panel runs in the same process. An admin panel hosted on its own against the same files is not supported: its claims
/// (none) and the game's wouldn't see each other's running set.
/// </para>
/// </summary>
public static class PayoutClaims
{
    private static readonly ConcurrentDictionary<string, byte> Running = new(StringComparer.Ordinal);

    /// <summary>Starts a claim.</summary>
    /// <returns>Its id; pass it to <see cref="End"/> when the claim is over.</returns>
    public static string Begin()
    {
        var id = Guid.NewGuid().ToString("N");
        Running[id] = 0;
        return id;
    }

    /// <summary>Ends a claim.</summary>
    /// <param name="claimId">The id from <see cref="Begin"/>.</param>
    public static void End(string claimId) => Running.TryRemove(claimId, out _);

    /// <summary>Whether a mark of <paramref name="claimId"/> belongs to a claim running now.</summary>
    /// <param name="claimId">The claim id of a mark; empty for none.</param>
    /// <returns><c>true</c>, if that claim is running.</returns>
    public static bool IsRunning(string? claimId) => !string.IsNullOrEmpty(claimId) && Running.ContainsKey(claimId);
}
