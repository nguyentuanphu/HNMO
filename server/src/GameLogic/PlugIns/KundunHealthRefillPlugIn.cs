// <copyright file="KundunHealthRefillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Kundun gets health back over time, as in the Season 6/9 server suites (KundunRefillHPSec, KundunRefillHP and
/// KundunRefillHPTime of their common server settings): an amount every second and a bigger amount at an interval.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.KundunHealthRefillPlugIn_Name), Description = nameof(PlugInResources.KundunHealthRefillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C0A28D0E-E3A3-4A7C-AF10-500F46982379")]
public class KundunHealthRefillPlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<KundunHealthRefillConfiguration>, ISupportDefaultCustomConfiguration
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>The time of the next refill of the second, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _secondSchedule = new();

    /// <summary>The time of the next refill of the interval, for each game server. The first one waits for a whole interval.</summary>
    private readonly ConditionalWeakTable<IGameContext, PerServerSchedule> _intervalSchedules = new();

    /// <inheritdoc />
    public KundunHealthRefillConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new KundunHealthRefillConfiguration();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var configuration = this.Configuration ??= new KundunHealthRefillConfiguration();
        var intervalSchedule = this._intervalSchedules.GetValue(gameContext, _ => new PerServerSchedule(configuration.Interval));
        var amount = 0;
        if (this._secondSchedule.TryStartRun(gameContext, Second))
        {
            amount += configuration.HealthPerSecond;
        }

        if (configuration.Interval > TimeSpan.Zero && intervalSchedule.TryStartRun(gameContext, configuration.Interval))
        {
            amount += configuration.HealthPerInterval;
        }

        if (amount <= 0)
        {
            return;
        }

        foreach (var map in await gameContext.GetMapsAsync().ConfigureAwait(false))
        {
            Refill(map, configuration.MonsterNumber, amount);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        this._secondSchedule.ForceStart();
    }

    /// <summary>
    /// Gives the monsters of the map with the number the amount of health back, up to their maximum health.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="monsterNumber">The monster number.</param>
    /// <param name="amount">The amount of health.</param>
    /// <returns>The health which was given back in total.</returns>
    internal static int Refill(GameMap map, short monsterNumber, int amount)
    {
        // A map which is torn down, or one without a spawn of the monster, is skipped: the task runs every second on every map.
        if (map.IsTornDown || map.Definition?.MonsterSpawns?.Any(spawn => spawn.MonsterDefinition?.Number == monsterNumber) != true)
        {
            return 0;
        }

        var restored = 0;
        foreach (var monster in map.GetAttackableNpcs().Where(npc => npc.Definition?.Number == monsterNumber && npc.IsAlive))
        {
            restored += monster.RestoreHealth(amount);
        }

        return restored;
    }
}
