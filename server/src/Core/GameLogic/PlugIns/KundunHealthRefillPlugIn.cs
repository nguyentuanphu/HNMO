// <copyright file="KundunHealthRefillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Lets Kundun recover while it lives.</summary>
/// <remarks>Unconfirmed: it gets the health of each second and in addition that of each interval, which begins when it's seen first.</remarks>
[Guid("C0A28D0E-E3A3-4A7C-AF10-500F46982379")]
[PlugIn]
public class KundunHealthRefillPlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<KundunHealthRefillConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<Monster, StrongBox<DateTime>> _nextIntervals = [];

    /// <inheritdoc />
    public KundunHealthRefillConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new KundunHealthRefillConfiguration();

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= new KundunHealthRefillConfiguration();
        var now = gameContext.Clock.UtcNow;
        foreach (var monster in gameContext.Maps.Where(HasMonster).SelectMany(x => x.GetObjects().OfType<Monster>()).Where(x => x.Definition.Number == settings.MonsterNumber))
        {
            if (!monster.IsAlive)
            {
                this._nextIntervals.Remove(monster);
                continue;
            }

            monster.Heal((uint)Math.Max(settings.HealthPerSecond, 0));
            var next = this._nextIntervals.GetValue(monster, _ => new(now + settings.Interval));
            if (settings.Interval > TimeSpan.Zero && now >= next.Value)
            {
                next.Value = now + settings.Interval;
                monster.Heal((uint)Math.Max(settings.HealthPerInterval, 0));
            }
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
