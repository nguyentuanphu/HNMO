// <copyright file="OfflineParty.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

/// <summary>Finds those whom a character without a client can help.</summary>
internal static class OfflineParty
{
    /// <summary>Gets the other living members of the party on the same map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="range">The largest distance. It isn't raised if it's 0.</param>
    /// <returns>The members.</returns>
    public static IEnumerable<Player> GetMembersInRange(OfflinePlayer player, int range)
        => player.Party?.PartyList.OfType<Player>()
            .Where(x => x != player && x.IsAlive && x.CurrentMap is { } map && map == player.CurrentMap && MovementHandler.GetDistance(player.Position, x.Position) <= range) ?? [];
}
