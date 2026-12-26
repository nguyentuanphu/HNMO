// <copyright file="CapeOfLordAbsorptionUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// The Cape of Lord absorbs 10 % of the damage and 1 % more per item level. It had the level table of the wings with 2 %
/// per level. That table is used by all wings and other capes, so the cape gets a table of its own.
/// Values which the host changed are kept.
/// </summary>
public abstract class CapeOfLordAbsorptionUpdatePlugInBase : UpdatePlugInBase
{
    private const float BaseValue = 0.9f;
    private const float FormerValuePerLevel = -0.02f;
    private const float ValuePerLevel = -0.01f;
    private const float Tolerance = 0.0001f;

    /// <inheritdoc />
    public override string Name => PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.CapeOfLordAbsorptionUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 0, 50, 0, DateTimeKind.Utc);

    /// <summary>Gives the Cape of Lord its own absorption per item level, if it still has the one of the wings.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void Apply(IContext context, GameConfiguration gameConfiguration)
    {
        var absorption = gameConfiguration.Items.FirstOrDefault(item => item is { Group: 13, Number: 30 })
            ?.BasePowerUpAttributes.FirstOrDefault(powerUp => powerUp.TargetAttribute == Stats.DamageReceiveDecrement);
        if (absorption?.BonusPerLevelTable is not { BonusPerLevel.Count: > 0 } formerTable
            || Math.Abs(absorption.BaseValue - BaseValue) > Tolerance
            || formerTable.BonusPerLevel.Any(bonus => Math.Abs(bonus.AdditionalValue - (FormerValuePerLevel * bonus.Level)) > Tolerance))
        {
            return;
        }

        var table = context.CreateNew<ItemLevelBonusTable>();
        table.Name = LocalizedString.FromResource(() => LevelBonusNames.CapeOfLordAbsorb);
        table.Description = LocalizedString.FromResource(() => LevelBonusDescriptions.CapeOfLordDamageAbsorb);
        foreach (var level in formerTable.BonusPerLevel.Select(bonus => bonus.Level).Order())
        {
            var bonus = context.CreateNew<LevelBonus>();
            bonus.Level = level;
            bonus.AdditionalValue = ValuePerLevel * level;
            table.BonusPerLevel.Add(bonus);
        }

        gameConfiguration.ItemLevelBonusTables.Add(table);
        absorption.BonusPerLevelTable = table;
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        Apply(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
