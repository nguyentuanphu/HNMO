// <copyright file="BotTeamPlay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Threading;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;

/// <summary>
/// How a bot helps the player who leads its party (see <see cref="BotConfiguration.TeamPlay"/>): it fights the monster the
/// player fights, and when the player dies, it holds the place until the player is back.
/// </summary>
/// <param name="bot">The bot.</param>
/// <param name="timeProvider">The time provider.</param>
internal sealed class BotTeamPlay(OfflinePlayer bot, TimeProvider timeProvider)
{
    /// <summary>
    /// How long a bot waits for a player who died. After that it follows the player like before.
    /// </summary>
    internal static readonly TimeSpan WaitDuration = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long ago the last hit of a player may be, so that the monster is still the one the player fights.
    /// </summary>
    private static readonly TimeSpan TargetMemory = TimeSpan.FromSeconds(4);

    private Player? _leader;

    private GameMap? _map;

    private Point _place;

    private DateTimeOffset? _waitUntil;

    /// <summary>
    /// Gets the monster which the players in the party of a bot fight: the one of the leader first.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The living monster; <c>null</c>, if there is none.</returns>
    public static Monster? GetSharedTarget(OfflinePlayer bot)
    {
        if (bot.Party is not { } party || !IsEnabled(bot))
        {
            return null;
        }

        Monster? target = null;
        foreach (var member in party.PartyList.OfType<Player>())
        {
            if (member is OfflinePlayer
                || !ReferenceEquals(member.CurrentMap, bot.CurrentMap)
                || member.GetRecentlyAttackedMonster(TargetMemory) is not { } monster
                || !ReferenceEquals(monster.CurrentMap, bot.CurrentMap))
            {
                continue;
            }

            if (ReferenceEquals(party.PartyMaster, member))
            {
                return monster;
            }

            target ??= monster;
        }

        return target;
    }

    /// <summary>
    /// Gets the place where the bot waits for the dead leader of its party. Has to be called at every decision, because the
    /// bot remembers where the leader was.
    /// </summary>
    /// <param name="map">The map of the bot.</param>
    /// <returns>The place; <c>null</c>, if the bot doesn't wait.</returns>
    public Point? GetWaitingPlace(GameMap map)
    {
        if (bot.Party?.PartyMaster is not Player leader
            || leader is OfflinePlayer
            || leader.CurrentMiniGame is not null
            || !IsEnabled(bot))
        {
            this._leader = null;
            this._waitUntil = null;
            return null;
        }

        if (leader.IsAlive && leader.CurrentMap is { } leaderMap && !leader.IsAtSafezone())
        {
            // The leader fights, here or somewhere else: there is nothing to wait for.
            this._leader = leader;
            this._map = leaderMap;
            this._place = leader.Position;
            this._waitUntil = null;
            return null;
        }

        if (!ReferenceEquals(this._leader, leader) || !ReferenceEquals(this._map, map) || bot.IsAtSafezone())
        {
            // The bot wasn't with the leader, or it died as well.
            this._waitUntil = null;
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (!leader.IsAlive && this._waitUntil is null)
        {
            this._waitUntil = now + WaitDuration;
            this.TellLeader(leader);
        }

        return now < this._waitUntil ? this._place : null;
    }

    private static bool IsEnabled(OfflinePlayer bot)
        => BotFairnessRules.IsBot(bot) && BotFeaturePlugIn.GetConfiguration(bot.GameContext) is not { TeamPlay: false };

    // Only one bot of the party writes.
    private void TellLeader(Player leader)
    {
        if (ReferenceEquals(bot.Party?.PartyList.OfType<OfflinePlayer>().FirstOrDefault(member => ReferenceEquals(member.CurrentMap, this._map)), bot))
        {
            _ = BotReplies.DeclineAsync(leader, bot, BotReplies.Topic.Waiting);
        }
    }
}
