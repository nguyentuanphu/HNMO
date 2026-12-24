// <copyright file="PlayerTimes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;

/// <summary>Knows since when something is so for each player. A player who is gone isn't kept.</summary>
internal sealed class PlayerTimes
{
    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _times = [];

    /// <summary>Determines whether enough time is over since the first call for a player, or since the last one which was answered with <c>true</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="interval">The time.</param>
    /// <returns><c>true</c>, if it's over. Then it begins again.</returns>
    public bool IsOver(Player player, TimeSpan interval)
    {
        var now = player.GameContext.Clock.UtcNow;
        var begin = this._times.GetValue(player, _ => new(now));
        if (now - begin.Value < interval || now == begin.Value)
        {
            return false;
        }

        begin.Value = now;
        return true;
    }

    /// <summary>Forgets a player, because it isn't so any more.</summary>
    /// <param name="player">The player.</param>
    public void Forget(Player player) => this._times.Remove(player);
}
