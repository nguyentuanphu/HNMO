// <copyright file="KillStreak.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.CompilerServices;

/// <summary>
/// The monsters which a player killed in quick succession, and the additional experience for it.
/// It's kept with the player, so it's gone when the player leaves the game.
/// </summary>
internal sealed class KillStreak
{
    /// <summary>The longest time between two kills of the same row.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    private static readonly (int Kills, int BonusPercent)[] Tiers = [(100, 25), (50, 15), (25, 10), (10, 5)];

    private static readonly ConditionalWeakTable<Player, KillStreak> Streaks = new();

    private readonly object _gate = new();
    private string? _characterName;
    private int _kills;
    private DateTime _lastKillUtc;

    /// <summary>Gets the row of kills of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The row of kills.</returns>
    public static KillStreak Of(Player player) => Streaks.GetOrCreateValue(player);

    /// <summary>Counts a kill.</summary>
    /// <param name="characterName">The name of the character; another character starts again.</param>
    /// <param name="utcNow">The time of the kill.</param>
    /// <returns>The kills in a row, the additional experience in percent, and whether this kill raised it.</returns>
    public (int Kills, int BonusPercent, bool IsNewTier) Add(string? characterName, DateTime utcNow)
    {
        lock (this._gate)
        {
            if (this._characterName != characterName || utcNow - this._lastKillUtc > Window)
            {
                this._kills = 0;
            }

            this._characterName = characterName;
            this._lastKillUtc = utcNow;
            if (this._kills < int.MaxValue)
            {
                this._kills++;
            }

            foreach (var (kills, bonusPercent) in Tiers)
            {
                if (this._kills >= kills)
                {
                    return (this._kills, bonusPercent, this._kills == kills);
                }
            }

            return (this._kills, 0, false);
        }
    }

    /// <summary>Ends the row, e.g. because the player died.</summary>
    public void End()
    {
        lock (this._gate)
        {
            this._kills = 0;
        }
    }
}
