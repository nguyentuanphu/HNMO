// <copyright file="MonsterAttributeScaler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.PlugIns;

/// <summary>
/// A feature plugin which scales monster base stats by a configurable percentage, for all maps and, optionally, with
/// one percentage per map (owner decision 6 Dec 2026: "Monster strength per map"). A map in the per-map list uses its
/// own percentage for all five stats instead of the global values. Every map has its own shared multiplicative
/// <see cref="IElement"/> set, so configuration changes take effect immediately, also for monsters already on a map.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MonsterAttributeScaler_Name), Description = nameof(PlugInResources.MonsterAttributeScaler_Description), ResourceType = typeof(PlugInResources))]
[Guid("59E5B45F-0A3D-4BAF-8B6C-9E1D2F3A4B5C")]
public class MonsterAttributeScaler : IFeaturePlugIn, IObjectAddedToMapPlugIn, IObjectRemovedFromMapPlugIn,
    ISupportCustomConfiguration<MonsterAttributeScalerConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private readonly ConcurrentDictionary<short, Multipliers> _byMap = new();
    private readonly object _lock = new();

    private MonsterAttributeScalerConfiguration? _configuration;

    /// <inheritdoc />
    public MonsterAttributeScalerConfiguration? Configuration
    {
        get => this._configuration;
        set
        {
            lock (this._lock)
            {
                this._configuration = value;
                foreach (var (mapNumber, multipliers) in this._byMap)
                {
                    multipliers.Apply(value, mapNumber);
                }
            }
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig()
    {
        return new MonsterAttributeScalerConfiguration();
    }

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is AttackableNpcBase monster)
        {
            this.For(map.Definition.Number).AddTo(monster.Attributes);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject)
    {
        if (removedObject is AttackableNpcBase monster)
        {
            this.For(map.Definition.Number).RemoveFrom(monster.Attributes);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>The multiplier of a stat for monsters on a map, e.g. 1.25 for 25 % more.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="stat">The stat.</param>
    /// <returns>The multiplier.</returns>
    internal float MultiplierOf(short mapNumber, AttributeDefinition stat) => this.For(mapNumber).Of(stat);

    private Multipliers For(short mapNumber)
    {
        if (this._byMap.TryGetValue(mapNumber, out var existing))
        {
            return existing;
        }

        lock (this._lock)
        {
            return this._byMap.GetOrAdd(mapNumber, number =>
            {
                var created = new Multipliers();
                created.Apply(this._configuration, number);
                return created;
            });
        }
    }

    /// <summary>The shared elements of one map, one per scaled stat.</summary>
    private sealed class Multipliers
    {
        private readonly SimpleElement _damage = new(1.0f, AggregateType.Multiplicate);
        private readonly SimpleElement _attackRate = new(1.0f, AggregateType.Multiplicate);
        private readonly SimpleElement _defenseRate = new(1.0f, AggregateType.Multiplicate);
        private readonly SimpleElement _defense = new(1.0f, AggregateType.Multiplicate);
        private readonly SimpleElement _health = new(1.0f, AggregateType.Multiplicate);

        public void Apply(MonsterAttributeScalerConfiguration? configuration, short mapNumber)
        {
            if (configuration is null)
            {
                this._damage.Value = this._attackRate.Value = this._defenseRate.Value = this._defense.Value = this._health.Value = 1.0f;
                return;
            }

            if (configuration.PercentageForMap(mapNumber) is { } mapPercentage)
            {
                this._damage.Value = this._attackRate.Value = this._defenseRate.Value = this._defense.Value = this._health.Value = Factor(mapPercentage);
                return;
            }

            this._damage.Value = Factor(configuration.Effective(configuration.DamagePercentage));
            this._attackRate.Value = Factor(configuration.Effective(configuration.AttackRatePercentage));
            this._defenseRate.Value = Factor(configuration.Effective(configuration.DefenseRatePercentage));
            this._defense.Value = Factor(configuration.Effective(configuration.DefensePercentage));
            this._health.Value = Factor(configuration.Effective(configuration.HealthPercentage));
        }

        public float Of(AttributeDefinition stat)
        {
            if (stat == Stats.MinimumPhysBaseDmg || stat == Stats.MaximumPhysBaseDmg)
            {
                return this._damage.Value;
            }

            if (stat == Stats.AttackRatePvm)
            {
                return this._attackRate.Value;
            }

            if (stat == Stats.DefenseRatePvm)
            {
                return this._defenseRate.Value;
            }

            if (stat == Stats.DefenseBase)
            {
                return this._defense.Value;
            }

            return stat == Stats.MaximumHealth ? this._health.Value : 1.0f;
        }

        public void AddTo(IAttributeSystem attributes)
        {
            attributes.AddElement(this._damage, Stats.MinimumPhysBaseDmg);
            attributes.AddElement(this._damage, Stats.MaximumPhysBaseDmg);
            attributes.AddElement(this._attackRate, Stats.AttackRatePvm);
            attributes.AddElement(this._defenseRate, Stats.DefenseRatePvm);
            attributes.AddElement(this._defense, Stats.DefenseBase);
            attributes.AddElement(this._health, Stats.MaximumHealth);
        }

        public void RemoveFrom(IAttributeSystem attributes)
        {
            attributes.RemoveElement(this._damage, Stats.MinimumPhysBaseDmg);
            attributes.RemoveElement(this._damage, Stats.MaximumPhysBaseDmg);
            attributes.RemoveElement(this._attackRate, Stats.AttackRatePvm);
            attributes.RemoveElement(this._defenseRate, Stats.DefenseRatePvm);
            attributes.RemoveElement(this._defense, Stats.DefenseBase);
            attributes.RemoveElement(this._health, Stats.MaximumHealth);
        }

        // Only increases, as before: 0 or less keeps the base value.
        private static float Factor(float percentage) => percentage > 0 ? 1.0f + (percentage / 100.0f) : 1.0f;
    }
}
