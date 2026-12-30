// <copyright file="OfflineParty.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.GameLogic.Bots;

/// <summary>Finds those whom a character without a client can help.</summary>
internal static class OfflineParty
{
    /// <summary>Maximum Chebyshev tile distance from a human party leader for party-bot re-anchoring and combat assist.</summary>
    internal const int PartyAssistMaxDistance = 14;

    /// <summary>Gets the other living members of the party on the same map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="range">The largest distance. It isn't raised if it's 0.</param>
    /// <returns>The members.</returns>
    public static IEnumerable<Player> GetMembersInRange(OfflinePlayer player, int range)
        => player.Party?.PartyList.OfType<Player>()
            .Where(x => x != player && x.IsAlive && x.CurrentMap is { } map && map == player.CurrentMap && MovementHandler.GetDistance(player.Position, x.Position) <= range) ?? [];

    /// <summary>Gets the living human party leader on the same map within <see cref="PartyAssistMaxDistance"/> tiles.</summary>
    /// <param name="player">The party member.</param>
    /// <returns>The human party leader when in range on the same map; otherwise <c>null</c>.</returns>
    public static Player? GetHumanPartyLeaderInRange(Player player)
        => player.Party?.PartyMaster is Player leader
            && leader != player
            && leader.IsAlive
            && !BotFairnessRules.IsBot(leader)
            && leader.CurrentMap is { } leaderMap
            && leaderMap == player.CurrentMap
            && MovementHandler.GetDistance(player.Position, leader.Position) <= PartyAssistMaxDistance
            ? leader
            : null;
}
