// <copyright file="GameplayQoLPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GameplayQoL;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Hooks kill events to maintain the persistent PvP kill counter and reset
/// monster kill-streak EXP timers on player death.
/// </summary>
[Guid("6C82B4B2-5E1B-4C7A-9F2A-3D4E5F607182")]
[PlugIn]
public sealed class GameplayQoLPlugIn : IAttackableGotKilledPlugIn
{
    private readonly PlayerKillCounterService _killCounter;
    private readonly KillStreakExpTracker _killStreak;

    /// <summary>Initializes a new instance of the <see cref="GameplayQoLPlugIn"/> class.</summary>
    public GameplayQoLPlugIn()
        : this(PlayerKillCounterService.Shared, KillStreakExpTracker.Shared)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GameplayQoLPlugIn"/> class for tests.</summary>
    /// <param name="killCounter">Kill counter service.</param>
    /// <param name="killStreak">Kill streak tracker.</param>
    internal GameplayQoLPlugIn(PlayerKillCounterService killCounter, KillStreakExpTracker killStreak)
    {
        this._killCounter = killCounter;
        this._killStreak = killStreak;
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is not Player victim)
        {
            return;
        }

        this._killStreak.Reset(victim);

        if (killer is Player killerPlayer && killerPlayer != victim)
        {
            var stats = this._killCounter.RecordPvpKill(killerPlayer, victim);
            if (stats is not null)
            {
                await killerPlayer.ShowLocalizedBlueMessageAsync(
                    $"PvP Kills: {stats.TotalKills} (Streak: {stats.CurrentStreak}, Best: {stats.BestStreak}).",
                    $"Hạ gục PvP: {stats.TotalKills} (Chuỗi: {stats.CurrentStreak}, Cao nhất: {stats.BestStreak}).").ConfigureAwait(false);
            }
        }
    }
}
