// <copyright file="MasterSkillDisplayValuesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;

/// <summary>
/// Shows the percentage in the tooltips of the master skills Mace, Spear, Fire Tome, Wind Tome and Lightning Tome Mastery and
/// Summoned Monster Strengthener: they showed the fraction, e.g. 0.09 instead of 9. Their effect doesn't change.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.MasterSkillDisplayValuesUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.MasterSkillDisplayValuesUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("5F2D9A64-7C18-4E3B-A0D5-94B1E6C3F733")]
public class MasterSkillDisplayValuesUpdatePlugIn : UpdatePlugInBase
{
    /// <remarks>
    /// Defense Success Rate Increase isn't included: the client uses its display value as a multiplier in the character window.
    /// </remarks>
    private static readonly (SkillNumber Skill, string Formula)[] PercentageFormulas =
    [
        (SkillNumber.MaceMastery, SkillsInitializer.Formula120),
        (SkillNumber.SpearMastery, SkillsInitializer.Formula120),
        (SkillNumber.WindTomeMastery, SkillsInitializer.Formula120),
        (SkillNumber.FireTomeMastery, SkillsInitializer.Formula181),
        (SkillNumber.LightningTomeMastery, SkillsInitializer.Formula181),
        (SkillNumber.SummonedMonsterStr1, SkillsInitializer.Formula6020),
        (SkillNumber.SummonedMonsterStr2, SkillsInitializer.Formula6020),
    ];

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.MasterSkillDisplayValuesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.MasterSkillDisplayValuesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 3, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, formula) in PercentageFormulas)
        {
            var definition = gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.MasterDefinition;
            if (definition is not null
                && (definition.DisplayValueFormula == $"{formula} / 100"))
            {
                definition.DisplayValueFormula = formula;
            }
        }

        return ValueTask.CompletedTask;
    }
}
