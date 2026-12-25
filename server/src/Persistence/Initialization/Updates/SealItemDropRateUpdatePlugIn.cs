// <copyright file="SealItemDropRateUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.PlugIns;

/// <summary>
/// Adds the 50 % higher item drop rate, which the client shows in their tooltips, to the effects of the Seal of Wealth,
/// the Seal of Divinity and the Master Seal of Wealth.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.SealItemDropRateUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.SealItemDropRateUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("B7E4C0D2-51F9-4B0A-8C36-2F1D7A9E5B22")]
public class SealItemDropRateUpdatePlugIn : UpdatePlugInBase
{
    private static readonly MagicEffectNumber[] SealEffects =
    [
        MagicEffectNumber.SealWealth,
        MagicEffectNumber.SealOfDivinity,
        MagicEffectNumber.MasterSealOfWealth,
    ];

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.SealItemDropRateUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.SealItemDropRateUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    /// <remarks>The seals and their effects are added by the <see cref="AddBuffItemsUpdatePlugIn"/>.</remarks>
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(AddBuffItemsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.AddStatIfNotExists(context, gameConfiguration, Stats.BonusItemDropRate);
        var dropRate = Stats.BonusItemDropRate.GetPersistent(gameConfiguration);
        foreach (var effectNumber in SealEffects)
        {
            if (gameConfiguration.MagicEffects.FirstOrDefault(e => e.Number == (short)effectNumber) is not { } effect
                || effect.PowerUpDefinitions.Any(p => p.TargetAttribute == dropRate))
            {
                continue;
            }

            var powerUp = context.CreateNew<PowerUpDefinition>();
            powerUp.TargetAttribute = dropRate;
            powerUp.Boost = context.CreateNew<PowerUpDefinitionValue>();
            powerUp.Boost.ConstantValue.AggregateType = AggregateType.AddRaw;
            powerUp.Boost.ConstantValue.Value = BuffItems.SealItemDropRateBonus;
            effect.PowerUpDefinitions.Add(powerUp);
        }

        return ValueTask.CompletedTask;
    }
}
