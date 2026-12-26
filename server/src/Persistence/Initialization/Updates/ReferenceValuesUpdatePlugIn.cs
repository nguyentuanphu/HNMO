// <copyright file="ReferenceValuesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.PlugIns;

/// <summary>
/// Updates Rage Fighter dual-wield damage multipliers (60% min / 65% max), Medusa (561) level and
/// ice/poison resistances, and the "Secret of the Dark Stone" quest minimum monster level (72) on
/// existing Season 6.3 / Season 9 / Arena databases while preserving host-customized values.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("7F2B4C8A-9E13-4D5A-B621-4A8C3E9D7F10")]
public class ReferenceValuesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Reference values: Rage Fighter dual wield, Medusa, Secret of the Dark Stone";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Sets Rage Fighter dual-wield multipliers to 60% min / 65% max, Medusa (561) to level 175 with 254/255 ice and poison resistance, and Secret of the Dark Stone minimum monster level to 72.";

    private const float OldDoubleWieldOperand = 0.55f;
    private const float RageFighterMinOperand = 0.60f;
    private const float RageFighterMaxRatio = 0.65f / 0.60f;

    private static readonly MonsterValueChange[] MedusaChanges =
    [
        new(561, MonsterValue.Level, 148, 175),
        new(561, MonsterValue.IceResistance, 150, 254),
        new(561, MonsterValue.PoisonResistance, 250, 254),
    ];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 4, 50, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ApplyRageFighterDoubleWield(context, gameConfiguration);

        foreach (var change in MedusaChanges)
        {
            change.ApplyTo(context, gameConfiguration);
        }

        ApplySecretOfTheDarkStone(gameConfiguration);

        return ValueTask.CompletedTask;
    }

    private static void ApplyRageFighterDoubleWield(IContext context, GameConfiguration gameConfiguration)
    {
        var physicalBaseDmgIncrease = Stats.PhysicalBaseDmgIncrease.GetPersistent(gameConfiguration);
        var hasDoubleWield = Stats.HasDoubleWield.GetPersistent(gameConfiguration);
        var maximumPhysBaseDmg = Stats.MaximumPhysBaseDmg.GetPersistent(gameConfiguration);

        foreach (var characterClass in gameConfiguration.CharacterClasses.Where(c =>
                     c.Number is (byte)CharacterClassNumber.RageFighter or (byte)CharacterClassNumber.FistMaster))
        {
            var minRel = characterClass.AttributeCombinations.FirstOrDefault(r =>
                r.TargetAttribute == physicalBaseDmgIncrease
                && r.InputAttribute == hasDoubleWield
                && r.AggregateType == AggregateType.Multiplicate
                && Math.Abs(r.InputOperand - OldDoubleWieldOperand) < 0.0001f);

            if (minRel is not null)
            {
                minRel.InputOperand = RageFighterMinOperand;
            }

            var hasMaxRel = characterClass.AttributeCombinations.Any(r =>
                r.TargetAttribute == maximumPhysBaseDmg
                && r.InputAttribute == hasDoubleWield
                && r.AggregateType == AggregateType.Multiplicate);

            if (!hasMaxRel && minRel is not null)
            {
                var maxRel = context.CreateNew<AttributeRelationship>();
                maxRel.TargetAttribute = maximumPhysBaseDmg;
                maxRel.InputAttribute = hasDoubleWield;
                maxRel.InputOperator = InputOperator.ExponentiateByAttribute;
                maxRel.AggregateType = AggregateType.Multiplicate;
                maxRel.InputOperand = RageFighterMaxRatio;
                characterClass.AttributeCombinations.Add(maxRel);
            }
        }
    }

    /// <summary>Lowers the level from which monsters drop the Dark Stone, unless the host changed it.</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void ApplySecretOfTheDarkStone(GameConfiguration gameConfiguration)
    {
        var quest = gameConfiguration.Monsters
            .SelectMany(m => m.Quests)
            .FirstOrDefault(q =>
                q.Group == 0
                && q.Number == 3
                && q.QualifiedCharacter?.Number == (byte)CharacterClassNumber.BladeKnight);

        if (quest is null)
        {
            return;
        }

        foreach (var req in quest.RequiredItems)
        {
            if (req.DropItemGroup is { MinimumMonsterLevel: 78, MaximumMonsterLevel: 108 } group)
            {
                group.MinimumMonsterLevel = 72;
            }
        }
    }
}
