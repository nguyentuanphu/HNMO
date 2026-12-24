// <copyright file="SoulJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Jewel of Soul. It raises an item up to +9, or takes one level, or all of them from +7 on.</summary>
[Guid("A76CDA49-1C56-401A-96D1-294D9A68A7B9")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SoulJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.SoulJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SoulJewelConsumeHandlerPlugIn : UpgradeItemLevelJewelConsumeHandlerPlugIn<UpgradeItemLevelConfiguration>
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(14, 14);

    /// <inheritdoc />
    public override object CreateDefaultConfig() => new UpgradeItemLevelConfiguration
    {
        SuccessRatePercentage = 50,
        SuccessRateBonusWithLuckPercentage = 25,
        MaximumLevel = 8,
        ResetToLevel0WhenFailMinLevel = 7,
    };

    /// <inheritdoc />
    protected override (int Success, int LuckBonus) GetRates(Player player, UpgradeItemLevelConfiguration settings)
        => player.GameContext.RateTuning.GetEffectiveSoulRates(player, settings.SuccessRatePercentage, settings.SuccessRateBonusWithLuckPercentage);
}
