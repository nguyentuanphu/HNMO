// <copyright file="SnowmanInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Lets snowmen, cursed goblins, and cursed santa appear in one of three towns on a schedule.</summary>
[Guid("9E3B61C4-12D7-4F8A-8B53-41C7D0E29A15")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SnowmanInvasionPlugIn_Name), Description = nameof(PlugInResources.SnowmanInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SnowmanInvasionPlugIn : SimpleInvasionPlugIn, IDisabledByDefault
{
    private const ushort SnowmanNumber = 477;
    private const ushort GoblinNumber = 466;
    private const ushort SantaNumber = 476;

    /// <summary>Initializes a new instance of the <see cref="SnowmanInvasionPlugIn"/> class.</summary>
    public SnowmanInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SnowmanInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public SnowmanInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => SantaNumber;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => InvasionConfigurationDefaults.Snowman;

    /// <inheritdoc />
    protected override MonsterDefinition? ResolveMonsterDefinition(IGameContext context, ushort monsterId)
    {
        var baseDefinition = base.ResolveMonsterDefinition(context, monsterId);
        if (baseDefinition is null)
        {
            return null;
        }

        if (baseDefinition.Attributes.Any(a => a.AttributeDefinition == Stats.MaximumHealth && a.Value > 0))
        {
            return baseDefinition;
        }

        return monsterId switch
        {
            SantaNumber => SynthesizeDefinition(context, baseDefinition, level: 55, maxHealth: 12_000, minDmg: 120, maxDmg: 165, def: 80, attackRate: 180, defenseRate: 75, maxDrops: Math.Max(2, baseDefinition.NumberOfMaximumItemDrops)),
            GoblinNumber => SynthesizeDefinition(context, baseDefinition, level: 70, maxHealth: 12_000, minDmg: 220, maxDmg: 260, def: 190, attackRate: 440, defenseRate: 130, maxDrops: baseDefinition.NumberOfMaximumItemDrops, moveDelayMs: 400, attackDelayMs: 1800),
            SnowmanNumber => SynthesizeDefinition(context, baseDefinition, level: 35, maxHealth: 3_500, minDmg: 55, maxDmg: 80, def: 40, attackRate: 90, defenseRate: 35, maxDrops: baseDefinition.NumberOfMaximumItemDrops),
            _ => baseDefinition,
        };
    }

    private static Model.MonsterDefinition SynthesizeDefinition(
        IGameContext context,
        MonsterDefinition source,
        float level,
        float maxHealth,
        float minDmg,
        float maxDmg,
        float def,
        float attackRate,
        float defenseRate,
        int maxDrops,
        int moveDelayMs = 600,
        int attackDelayMs = 1600)
    {
        var copy = new Model.MonsterDefinition
        {
            Id = source.GetId(),
            Number = source.Number,
            Designation = source.Designation,
            IsActive = source.IsActive,
            IntroducedIn = source.IntroducedIn,
            ObjectKind = NpcObjectKind.Monster,
            MoveRange = source.MoveRange > 0 ? source.MoveRange : (byte)3,
            AttackRange = source.AttackRange > 0 ? source.AttackRange : (byte)1,
            ViewRange = source.ViewRange > 0 ? source.ViewRange : (short)5,
            MoveDelay = source.MoveDelay > TimeSpan.Zero ? source.MoveDelay : TimeSpan.FromMilliseconds(moveDelayMs),
            AttackDelay = source.AttackDelay > TimeSpan.Zero ? source.AttackDelay : TimeSpan.FromMilliseconds(attackDelayMs),
            RespawnDelay = source.RespawnDelay,
            Attribute = source.Attribute,
            NumberOfMaximumItemDrops = maxDrops,
            AttackSkill = source.AttackSkill,
            IntelligenceTypeName = source.IntelligenceTypeName,
        };

        foreach (var group in source.DropItemGroups)
        {
            copy.DropItemGroups.Add(group);
        }

        AddStat(copy, context, Stats.Level, level);
        AddStat(copy, context, Stats.MaximumHealth, maxHealth);
        AddStat(copy, context, Stats.MinimumPhysBaseDmg, minDmg);
        AddStat(copy, context, Stats.MaximumPhysBaseDmg, maxDmg);
        AddStat(copy, context, Stats.DefenseBase, def);
        AddStat(copy, context, Stats.AttackRatePvm, attackRate);
        AddStat(copy, context, Stats.DefenseRatePvm, defenseRate);
        return copy;
    }

    private static void AddStat(Model.MonsterDefinition target, IGameContext context, AttributeDefinition stat, float value)
    {
        var def = context.Configuration.Attributes.FirstOrDefault(a => a.Id == stat.Id) ?? stat;
        target.Attributes.Add(new Model.MonsterAttribute
        {
            Id = Guid.NewGuid(),
            AttributeDefinition = def,
            Value = value,
        });
    }
}
