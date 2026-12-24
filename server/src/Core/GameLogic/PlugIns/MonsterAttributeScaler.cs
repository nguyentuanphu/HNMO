// <copyright file="MonsterAttributeScaler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Makes the monsters stronger when they come to their map.</summary>
/// <remarks>Unconfirmed: a percentage for all values counts instead of the single ones; monsters of events are changed too, but no summoned ones, traps, gates and statues.</remarks>
[Guid("59E5B45F-0A3D-4BAF-8B6C-9E1D2F3A4B5C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MonsterAttributeScaler_Name), Description = nameof(PlugInResources.MonsterAttributeScaler_Description), ResourceType = typeof(PlugInResources))]
public class MonsterAttributeScaler : IObjectAddedToMapPlugIn, ISupportCustomConfiguration<MonsterAttributeScalerConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    // A monster comes back to its map after each death, but it's only changed once.
    private static readonly ConditionalWeakTable<Monster, object> Changed = [];

    /// <inheritdoc />
    public MonsterAttributeScalerConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterAttributeScalerConfiguration();

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is not Monster { SummonedBy: null } monster || !Changed.TryAdd(monster, this))
        {
            return default;
        }

        var settings = this.Configuration ?? new MonsterAttributeScalerConfiguration();
        var whole = settings.PerMap.FirstOrDefault(x => x.Map == map.Definition.Number)?.Percentage ?? (settings.ScaleAllPercentage > 0 ? settings.ScaleAllPercentage : null);
        foreach (var (attribute, percentage) in new[]
                 {
                     (Stats.MinimumPhysBaseDmg, settings.DamagePercentage),
                     (Stats.MaximumPhysBaseDmg, settings.DamagePercentage),
                     (Stats.AttackRatePvm, settings.AttackRatePercentage),
                     (Stats.DefenseRatePvm, settings.DefenseRatePercentage),
                     (Stats.DefenseBase, settings.DefensePercentage),
                     (Stats.MaximumHealth, settings.HealthPercentage),
                 })
        {
            if ((whole ?? percentage) is > 0 and var added)
            {
                monster.Attributes.AddElement(new SimpleElement(1 + (added / 100), AggregateType.Multiplicate), attribute);
            }
        }

        return default;
    }
}
