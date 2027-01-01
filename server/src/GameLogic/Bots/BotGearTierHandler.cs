// <copyright file="BotGearTierHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Interfaces;

/// <summary>
/// Lets bots follow the gear tier which the host picked (<see cref="BotConfiguration.GearTier"/>): new ones get starter gear
/// of its item level, and existing ones change one worn piece at each of their regular equipment checks.
/// With <see cref="BotGearTierPresetId.Natural"/>, the default, nothing happens here.
/// </summary>
internal static class BotGearTierHandler
{
    private static readonly MoveItemAction MoveAction = new();

    /// <summary>
    /// Rolls the item level of the starter gear of a new bot.
    /// </summary>
    /// <param name="configuration">The settings of the host.</param>
    /// <param name="profileLevel">The level without a tier.</param>
    /// <returns>The level, or <c>null</c> when the host picked no tier.</returns>
    public static byte? RollStarterLevel(BotConfiguration? configuration, byte profileLevel)
    {
        if (GetTier(configuration) is not { } tier)
        {
            return null;
        }

        return tier.EffectiveMinItemLevel > 0
            ? (byte)Rand.NextInt(tier.EffectiveMinItemLevel, tier.EffectiveMaxItemLevel + 1)
            : (byte)Math.Min(profileLevel, tier.EffectiveMaxItemLevel);
    }

    /// <summary>
    /// Gets the item level which the item gets by the gear tier: lower when it's above the tier, and higher when it's
    /// below and the bot can still wear it then.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns>The level, or <c>null</c> when it stays as it is.</returns>
    public static byte? GetTierLevel(Player player, Item item)
    {
        if (GetTier(BotFeaturePlugIn.GetConfiguration(player.GameContext)) is not { } tier || item.Definition is not { } definition)
        {
            return null;
        }

        var isPlannedGear = BotGearPlanner.IsPlannedGear(definition, includeShields: true);
        if (!isPlannedGear && definition.ItemSlot?.ItemSlots.Contains(InventoryConstants.WingsSlot) != true)
        {
            return null;
        }

        if (item.Level > tier.EffectiveMaxItemLevel)
        {
            return (byte)tier.EffectiveMaxItemLevel;
        }

        if (!isPlannedGear)
        {
            // Wings get their level with the grant, see BotWingHandler.
            return null;
        }

        var target = Math.Min(tier.EffectiveMinItemLevel, (int)definition.MaximumItemLevel);
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        var level = item.Level;
        while (level < target)
        {
            copy.Level = (byte)(level + 1);
            if (!BotGearPlanner.MeetsRequirementsOnBaseStats(player, copy))
            {
                break;
            }

            level++;
        }

        return level == item.Level ? null : level;
    }

    /// <summary>
    /// Whether the worn item doesn't belong to the tier at all, so that any other piece is better.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="item">The worn item.</param>
    /// <returns><c>True</c>, if it's excellent and the tier has no excellent gear.</returns>
    public static bool IsUnwanted(Player player, Item item)
        => GetTier(BotFeaturePlugIn.GetConfiguration(player.GameContext)) is { EffectiveExcellentAllowed: false } && item.IsExcellent();

    /// <summary>
    /// Changes the level of one worn piece to the one of the tier. Like for a jewel, the bot takes the piece off and puts
    /// it on again, so its power-ups are right. The next regular save of the bot writes it.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="inventory">Its inventory.</param>
    /// <returns><c>True</c>, if a piece was changed.</returns>
    public static async ValueTask<bool> TryAdjustOneAsync(OfflinePlayer player, IStorage inventory)
    {
        if (GetTier(BotFeaturePlugIn.GetConfiguration(player.GameContext)) is null)
        {
            return false;
        }

        foreach (var item in inventory.Items.Where(i => i.ItemSlot < InventoryConstants.EquippableSlotsCount).ToList())
        {
            if (GetTierLevel(player, item) is not { } level
                || inventory.CheckInvSpace(item) is not { } freeSlot
                || freeSlot < InventoryConstants.EquippableSlotsCount)
            {
                continue;
            }

            var equipSlot = item.ItemSlot;
            await MoveAction.MoveItemAsync(player, equipSlot, Storages.Inventory, freeSlot, Storages.Inventory).ConfigureAwait(false);
            if (inventory.GetItem(freeSlot) != item)
            {
                continue;
            }

            var before = item.Level;
            item.Level = level;
            await MoveAction.MoveItemAsync(player, freeSlot, Storages.Inventory, equipSlot, Storages.Inventory).ConfigureAwait(false);
            if (inventory.GetItem(equipSlot) != item)
            {
                player.Logger.LogWarning("Bot '{Name}' could not put '{Item}' back on after following the gear tier.", player.Name, item);
            }

            player.Logger.LogDebug("Bot '{Name}' follows the gear tier with '{Item}': level {Before} -> {After}.", player.Name, item, before, level);
            return true;
        }

        return false;
    }

    private static BotGearCeilingResult? GetTier(BotConfiguration? configuration)
        => configuration?.GetGearCeiling() is { Preset.Id: not BotGearTierPresetId.Natural } ceiling ? ceiling : null;
}
