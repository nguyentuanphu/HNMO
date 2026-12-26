// <copyright file="SnowmanInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.PlugIns;

/// <summary>
/// Enables the Snowman Invasion feature (OFF by default).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SnowmanInvasionPlugIn_Name), Description = nameof(PlugInResources.SnowmanInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9E3B61C4-12D7-4F8A-8B53-41C7D0E29A15")]
public sealed class SnowmanInvasionPlugIn : BaseInvasionPlugIn<PeriodicInvasionConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => InvasionMonsters.CursedSanta;

    /// <inheritdoc />
    public object CreateDefaultConfig() => InvasionConfigurationDefaults.Snowmen;

    /// <inheritdoc />
    protected override MonsterDefinition? ResolveMonsterDefinition(IGameContext gameContext, ushort monsterId)
    {
        var existing = base.ResolveMonsterDefinition(gameContext, monsterId);
        if (existing is null)
        {
            return null;
        }

        if (existing.ObjectKind == NpcObjectKind.Monster && existing.Attributes.Count > 0)
        {
            return existing;
        }

        var isBoss = monsterId == InvasionMonsters.CursedSanta;
        var isGoblin = monsterId == InvasionMonsters.CursedGoblin;
        var clone = new EventMonsterDefinition
        {
            Number = existing.Number,
            Designation = existing.Designation,
            ObjectKind = NpcObjectKind.Monster,
            MoveRange = isGoblin ? (byte)3 : (byte)4,
            AttackRange = 2,
            ViewRange = isGoblin ? (byte)5 : (byte)6,
            MoveDelay = TimeSpan.FromMilliseconds(isBoss ? 400 : isGoblin ? 400 : 450),
            AttackDelay = TimeSpan.FromMilliseconds(isBoss ? 2200 : isGoblin ? 1800 : 1500),
            RespawnDelay = TimeSpan.FromSeconds(10),
            Attribute = 2,
            NumberOfMaximumItemDrops = isBoss ? (byte)2 : (byte)1,
        };

        var pairs = isBoss
            ? new (AttributeDefinition Stat, float Value)[]
            {
                (Stats.Level, 149f),
                (Stats.MaximumHealth, 26_000f),
                (Stats.MinimumPhysBaseDmg, 370f),
                (Stats.MaximumPhysBaseDmg, 410f),
                (Stats.DefenseBase, 400f),
                (Stats.AttackRatePvm, 550f),
                (Stats.DefenseRatePvm, 200f),
                (Stats.IceResistance, 15f / 255f),
                (Stats.PoisonResistance, 15f / 255f),
                (Stats.LightningResistance, 20f / 255f),
                (Stats.FireResistance, 15f / 255f),
            }
            : new (AttributeDefinition Stat, float Value)[]
            {
                (Stats.Level, isGoblin ? 70f : 35f),
                (Stats.MaximumHealth, isGoblin ? 12000f : 3500f),
                (Stats.MinimumPhysBaseDmg, isGoblin ? 220f : 55f),
                (Stats.MaximumPhysBaseDmg, isGoblin ? 260f : 80f),
                (Stats.DefenseBase, isGoblin ? 190f : 40f),
                (Stats.AttackRatePvm, isGoblin ? 440f : 90f),
                (Stats.DefenseRatePvm, isGoblin ? 130f : 35f),
            };

        foreach (var (stat, value) in pairs)
        {
            clone.Attributes.Add(new MonsterAttribute
            {
                AttributeDefinition = stat,
                Value = value,
            });
        }

        foreach (var group in existing.DropItemGroups)
        {
            clone.DropItemGroups.Add(group);
        }

        return clone;
    }

    /// <summary>A monster which exists only for the event. The lists of the plain class are only made by the database.</summary>
    private sealed class EventMonsterDefinition : MonsterDefinition
    {
        public EventMonsterDefinition()
        {
            this.Attributes = [];
            this.DropItemGroups = [];
            this.ItemCraftings = [];
        }
    }
}
