// <copyright file="UpgradeItemLevelJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Consumption;

/// <summary>Uses a jewel which raises the level of an item.</summary>
/// <typeparam name="TConfig">The type of the settings.</typeparam>
/// <remarks>Unconfirmed: a level which would be higher than the kind of item allows is lowered to the highest allowed one.</remarks>
public abstract class UpgradeItemLevelJewelConsumeHandlerPlugIn<TConfig> : ItemModifyConsumeHandlerPlugIn, ISupportCustomConfiguration<TConfig>, ISupportDefaultCustomConfiguration
    where TConfig : UpgradeItemLevelConfiguration
{
    /// <inheritdoc />
    public TConfig? Configuration { get; set; }

    /// <inheritdoc />
    public abstract object CreateDefaultConfig();

    /// <summary>Gets the settings, or the normal ones if the host has none.</summary>
    /// <returns>The settings.</returns>
    protected TConfig GetSettings() => this.Configuration ?? (TConfig)this.CreateDefaultConfig();

    /// <summary>Gets the chances for a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>The chance and what luck adds, both in percent.</returns>
    protected virtual (int Success, int LuckBonus) GetRates(Player player, TConfig settings)
        => (settings.SuccessRatePercentage, settings.SuccessRateBonusWithLuckPercentage);

    /// <inheritdoc />
    protected override ValueTask<bool> ModifyAsync(Player player, Item targetItem)
    {
        var settings = this.GetSettings();
        var definition = targetItem.Definition!;
        if (!targetItem.CanLevelBeUpgraded()
            || (settings.AllowedItems.Count > 0 && !settings.AllowedItems.Contains(definition))
            || settings.DisallowedItems.Contains(definition))
        {
            return new(false);
        }

        var (success, luckBonus) = this.GetRates(player, settings);
        var rule = new ItemLevelUpgrade(success, luckBonus, settings.MaximumLevel, settings.ResetToLevel0WhenFailMinLevel)
        {
            MinimumLevel = settings.MinimumLevel,
            LevelAmount = settings.LevelAmount,
        };
        var facts = new ItemFacts(targetItem, player.GameContext.ItemStatSettings);
        var (outcome, level) = rule.Apply(targetItem.Level, facts.IsAncient, facts.HasLuck, player.Random);
        if (outcome == ConsumeOutcome.Rejected)
        {
            return new(false);
        }

        targetItem.Level = (byte)Math.Min(level, definition.MaximumItemLevel);
        return new(true);
    }
}
