// <copyright file="KundunHealthRefillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Lets Kundun recover while it lives.</summary>
/// <remarks>It gets the health of each second and in addition that of each interval. The intervals begin with the first call, and don't begin again when it returns.</remarks>
[Guid("C0A28D0E-E3A3-4A7C-AF10-500F46982379")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KundunHealthRefillPlugIn_Name), Description = nameof(PlugInResources.KundunHealthRefillPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class KundunHealthRefillPlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<KundunHealthRefillConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextIntervals = [];

    /// <inheritdoc />
    public KundunHealthRefillConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new KundunHealthRefillConfiguration();

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new KundunHealthRefillConfiguration();
        var now = gameContext.Clock.UtcNow;
        var next = this._nextIntervals.GetValue(gameContext, _ => new(now + settings.Interval));
        long health = Math.Max(settings.HealthPerSecond, 0);
        if (settings.Interval > TimeSpan.Zero && now >= next.Value)
        {
            next.Value = now + settings.Interval;
            health += Math.Max(settings.HealthPerInterval, 0);
        }

        foreach (var monster in gameContext.Maps.Where(HasMonster).SelectMany(x => x.GetObjects().OfType<Monster>()).Where(x => x.IsAlive && x.Definition.Number == settings.MonsterNumber))
        {
            monster.Heal((uint)health);
        }

        return default;

        bool HasMonster(GameMap map) => map.Definition.MonsterSpawns.Any(x => x.MonsterDefinition?.Number == settings.MonsterNumber);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // There is nothing to start.
    }
}
