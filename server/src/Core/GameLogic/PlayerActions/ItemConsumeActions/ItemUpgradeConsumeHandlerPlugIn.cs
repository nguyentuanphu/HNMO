// <copyright file="ItemUpgradeConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;

/// <summary>Uses something which adds an option to an item or raises it.</summary>
/// <param name="defaultConfiguration">The settings without changes by the host.</param>
public abstract class ItemUpgradeConsumeHandlerPlugIn(ItemUpgradeConfiguration defaultConfiguration)
    : ItemModifyConsumeHandlerPlugIn, ISupportCustomConfiguration<ItemUpgradeConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ItemUpgradeConfiguration _defaultConfiguration = defaultConfiguration;

    /// <summary>What a failure does to an option which should be raised.</summary>
    /// <remarks>The settings have the numbers. Unconfirmed: the name of the first one.</remarks>
    public enum ItemFailResult
    {
        /// <summary>The option stays as it is.</summary>
        None,

        /// <summary>The option falls to its lowest level.</summary>
        SetOptionToBaseLevel,

        /// <summary>The item loses the option.</summary>
        RemoveOption,
    }

    /// <inheritdoc />
    public ItemUpgradeConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => this._defaultConfiguration.Clone();

    /// <summary>Gets the limits for a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="chance">The chance of the settings, from 0 to 1.</param>
    /// <returns>The chance and the highest level of the option; <c>null</c> if only the option itself limits it.</returns>
    protected virtual (double Chance, int? MaximumLevel) GetLimits(Player player, double chance) => (chance, null);

    /// <summary>Selects the option which an item gets. The first draw decides about the success, the second one about the option.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetItem">The item.</param>
    /// <param name="options">The options of the type which this kind of item can have.</param>
    /// <param name="chance">The chance, from 0 to 1.</param>
    /// <returns>The outcome and the option.</returns>
    protected virtual (ConsumeOutcome Outcome, IncreasableItemOption? Option) SelectOption(Player player, Item targetItem, IReadOnlyList<IncreasableItemOption> options, double chance)
        => options.Count == 0 ? (ConsumeOutcome.Rejected, null) : new OptionUpgrade(chance, null).Add(options, player.Random);

    /// <inheritdoc />
    protected override async ValueTask<bool> ModifyAsync(Player player, Item targetItem)
    {
        var settings = this.Configuration ?? this._defaultConfiguration;
        if (settings.OptionType is not { } type
            || (type == ItemOptionTypes.HarmonyOption && !Seasons.SeasonRegistry.Get(player.GameContext.Realm).SupportsHarmony))
        {
            return false;
        }

        var boost = settings.BoostOptionType is { } boostType && FindOption(targetItem, boostType) is not null ? settings.SuccessChanceBoost : 0;
        var (chance, maximumLevel) = this.GetLimits(player, settings.SuccessChance + boost);
        if (FindOption(targetItem, type) is { ItemOption: { } option } link)
        {
            return settings.IncreasesOption && await RaiseAsync(player, targetItem, link, option, new(chance), maximumLevel, settings.FailResult).ConfigureAwait(false);
        }

        return settings.AddsOption && this.Add(player, targetItem, type, chance);
    }

    private static ItemOptionLink? FindOption(Item item, ItemOptionType type) => item.ItemOptions.FirstOrDefault(x => x.ItemOption?.OptionType?.Id == type.Id);

    private static async ValueTask<bool> RaiseAsync(Player player, Item item, ItemOptionLink link, IncreasableItemOption option, RefineStone rule, int? maximumLevel, ItemFailResult failResult)
    {
        var levels = option.LevelDependentOptions.Select(x => x.Level).Where(x => x <= (maximumLevel ?? int.MaxValue)).ToList();
        var (outcome, level) = rule.Apply(link.Level, levels, player.Random);
        if (outcome == ConsumeOutcome.Succeeded || (outcome == ConsumeOutcome.Failed && failResult == ItemFailResult.SetOptionToBaseLevel))
        {
            link.Level = level!.Value;
        }
        else if (outcome == ConsumeOutcome.Failed && failResult == ItemFailResult.RemoveOption)
        {
            item.ItemOptions.Remove(link);
            await player.PersistenceContext.DeleteAsync(link).ConfigureAwait(false);
        }

        return outcome != ConsumeOutcome.Rejected;
    }

    private bool Add(Player player, Item item, ItemOptionType type, double chance)
    {
        var options = item.Definition!.PossibleItemOptions.SelectMany(x => x.PossibleOptions).Where(x => x.OptionType?.Id == type.Id).ToList();
        var (outcome, option) = this.SelectOption(player, item, options, chance);
        if (option is not null)
        {
            var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = option;
            link.Level = option.LevelDependentOptions.Select(x => x.Level).DefaultIfEmpty(1).Min();
            item.ItemOptions.Add(link);
        }

        return outcome != ConsumeOutcome.Rejected;
    }
}
