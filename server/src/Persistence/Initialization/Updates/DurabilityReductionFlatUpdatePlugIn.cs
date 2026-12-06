// <copyright file="DurabilityReductionFlatUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Durability Reduction (1) and (2) (300/305, Fist Master 578/583) as in the Season 6 and Season 9 server suites
/// (STID 17, 12.04 to 90.16): the value is added to the hits (or damage, or wear) which take one durability point,
/// instead of multiplying them by 1.12 to 1.90. The constant base value 1 of both stats, which was the neutral
/// multiplier, is removed from the character classes.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("A2568830-6AE1-4465-B249-CD63C03C8028")]
public class DurabilityReductionFlatUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Master tree: Durability Reduction (1)/(2) flat";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Durability Reduction (1) and (2) add 12 to 90 to the hits per durability point, as in the Season 6/9 server suites, instead of multiplying them by 1.12 to 1.90.";

    /// <summary>The formula the four skills had.</summary>
    internal static readonly string OldFormula = $"{SkillsInitializer.Formula1204} / 100";

    private static readonly SkillNumber[] Skills =
    [
        SkillNumber.DurabilityReduction1,
        SkillNumber.DurabilityReduction2,
        SkillNumber.DurabilityReduction1FistMaster,
        SkillNumber.DurabilityReduction2FistMaster,
    ];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 4, 12, 10, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var number in Skills)
        {
            if (gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.MasterDefinition is not { } definition)
            {
                continue;
            }

            if (definition.ValueFormula == OldFormula)
            {
                definition.ValueFormula = SkillsInitializer.Formula1204;
            }

            if (definition.DisplayValueFormula == OldFormula)
            {
                definition.DisplayValueFormula = SkillsInitializer.Formula1204;
            }
        }

        foreach (var characterClass in gameConfiguration.CharacterClasses)
        {
            var neutralValues = characterClass.BaseAttributeValues
                .Where(value => (value.Definition?.Id == Stats.WeaponAndArmorDurationIncrease.Id || value.Definition?.Id == Stats.JewelryAndWingsDurationIncrease.Id)
                                && Math.Abs(value.Value - 1) < 0.0001f)
                .ToList();
            foreach (var value in neutralValues)
            {
                characterClass.BaseAttributeValues.Remove(value);
            }
        }

        return ValueTask.CompletedTask;
    }
}
