// <copyright file="PickupItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>
/// Action to pick up an item from the floor.
/// </summary>
public class PickupItemAction
{
    /// <summary>
    /// The maximum distance in tiles between the player and a drop which can be picked up.
    /// </summary>
    internal const int MaximumPickupDistance = 3;

    private static readonly TimeSpan RefusalLogInterval = TimeSpan.FromSeconds(10);

    private static readonly ConditionalWeakTable<Player, StrongBox<long>> LastRefusalLogs = new();

    private static readonly ConditionalWeakTable<Player, StrongBox<long>> LastMoneyLimitMessages = new();

    /// <summary>
    /// Pickups the item.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="dropId">The drop identifier.</param>
    public async ValueTask PickupItemAsync(Player player, ushort dropId)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.PickUp).ConfigureAwait(false))
        {
            return;
        }

        if (player.BackupInventory is not null)
        {
            // A trade or a crafting window is open: when it's cancelled (or the player disconnects), the
            // inventory is rolled back to the backup, and the picked up item or zen would be lost.
            await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.General)).ConfigureAwait(false);
            return;
        }

        var droppedLocateable = player.CurrentMap?.GetDrop(dropId);
        if (droppedLocateable is DroppedItem { IsFromTestSpeedUp: true } or DroppedMoney { IsFromTestSpeedUp: true }
            && !TestModeGameSpeed.MayTake(player))
        {
            await TestModeGameSpeed.ShowExchangeRefusedAsync(player).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.General)).ConfigureAwait(false);
            return;
        }

        switch (droppedLocateable)
        {
            case DroppedMoney droppedMoney:
                if (!await TryPickupMoneyAsync(player, droppedMoney).ConfigureAwait(false))
                {
                    var canPickup = CanPickup(player, droppedMoney);
                    var moneyLimitReached = canPickup && MoneyDistribution.IsInventoryMoneyLimitReached(player, droppedMoney.Amount);
                    LogRefusal(
                        player,
                        droppedMoney,
                        moneyLimitReached ? $"the inventory money limit is reached ({player.Money} of {player.GameContext.Configuration.MaximumInventoryMoney})"
                            : canPickup ? "nobody could take the money (no eligible party member)"
                            : GetDistanceOrDeathReason(player));

                    // The reply is always the general failure: the client expects the new amount of money after the code of
                    // MaximumInventoryMoneyReached. So a message tells the reason.
                    await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.General)).ConfigureAwait(false);
                    if (moneyLimitReached && TryStartInterval(LastMoneyLimitMessages, player))
                    {
                        await player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi" ? "Bạn không thể mang thêm Zen." : "You can't carry more zen.").ConfigureAwait(false);
                    }
                }

                break;
            case DroppedItem droppedItem:
                {
                    var (success, stackTarget) = await TryPickupItemAsync(player, droppedItem).ConfigureAwait(false);
                    if (success)
                    {
                        if (stackTarget != null)
                        {
                            await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.ItemStacked)).ConfigureAwait(false);
                            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(stackTarget, false)).ConfigureAwait(false);
                        }
                        else
                        {
                            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(droppedItem.Item)).ConfigureAwait(false);
                        }

                        PlugIns.LiveView.LiveViewPlugIn.Get(player.GameContext)?.ItemPickedUp(player, droppedItem.Item);
                        PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordPickup(player, droppedItem.Item, player.CurrentMap?.Definition?.Name.ValueInNeutralLanguage ?? string.Empty, stackTarget);
                        ItemTraceHelper.OnPickedUp(stackTarget is null ? droppedItem.Item : stackTarget, player, player.CurrentMap?.Definition?.Name.ValueInNeutralLanguage ?? string.Empty);
                        ItemTrail.PublicItemTrailWriter.RecordEvent(player, stackTarget ?? droppedItem.Item, "pickup", player.CurrentMap?.Definition?.Name.ValueInNeutralLanguage ?? string.Empty);
                    }
                    else
                    {
                        await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.General)).ConfigureAwait(false);
                    }

                    break;
                }

            default:
                player.Logger.Log(GetLogLevel(player), "Pickup refused: {Player} at {Map} ({Position}) requested drop {DropId}, which doesn't exist (anymore).", player, player.CurrentMap?.Definition.Name, player.Position, dropId);
                await player.InvokeViewPlugInAsync<IItemPickUpFailedPlugIn>(p => p.ItemPickUpFailedAsync(ItemPickFailReason.General)).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Server-side bots and offline levelers retry far away drops several times per second, which
    /// would flood the log; their refusals are only of interest when debugging them.
    /// A connected client can also send an unlimited amount of pick up requests, e.g. with ids of
    /// drops which don't exist, so a player gets at most one refusal per <see cref="RefusalLogInterval"/>
    /// logged as information; the others are logged for debugging.
    /// </summary>
    /// <param name="player">The player who picks up.</param>
    /// <returns>The level of the pick-up log entry.</returns>
    internal static LogLevel GetLogLevel(Player player)
    {
        if (player is OfflinePlayer)
        {
            return LogLevel.Debug;
        }

        return TryStartInterval(LastRefusalLogs, player) ? LogLevel.Information : LogLevel.Debug;
    }

    /// <summary>
    /// Starts the next <see cref="RefusalLogInterval"/> of the player, if the last one is over.
    /// </summary>
    private static bool TryStartInterval(ConditionalWeakTable<Player, StrongBox<long>> lastTimes, Player player)
    {
        var now = Environment.TickCount64;
        var lastTime = lastTimes.GetValue(player, _ => new StrongBox<long>(now - (long)RefusalLogInterval.TotalMilliseconds));
        lock (lastTime)
        {
            if (now - lastTime.Value < RefusalLogInterval.TotalMilliseconds)
            {
                return false;
            }

            lastTime.Value = now;
            return true;
        }
    }

    private static async ValueTask<(bool Success, Item? StackTarget)> RejectAsync(Player player, DroppedItem droppedItem, string messageKey)
    {
        LogRefusal(player, droppedItem, messageKey);
        await player.ShowLocalizedBlueMessageAsync(messageKey).ConfigureAwait(false);
        return (false, null);
    }

    private static bool CanPickup(Player player, ILocateable droppedLocateable)
    {
        if (!player.IsAlive)
        {
            return false;
        }

        var dist = (int)player.GetDistanceTo(droppedLocateable);
        if (dist > MaximumPickupDistance)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Logs why a pick up request was refused. The client only gets a generic failure, so this is the
    /// only place where the actual reason can be seen - e.g. when the position of the player on the
    /// server differs from the one the client shows.
    /// </summary>
    private static void LogRefusal(Player player, ILocateable drop, string reason)
    {
        player.Logger.Log(
            GetLogLevel(player),
            "Pickup refused: {Player} at {Map} ({Position}) could not pick up {Drop}, distance {Distance}: {Reason}",
            player,
            player.CurrentMap?.Definition.Name,
            player.Position,
            drop,
            (int)player.GetDistanceTo(drop),
            reason);
    }

    private static string GetDistanceOrDeathReason(Player player)
    {
        return player.IsAlive ? $"too far away (maximum {MaximumPickupDistance})" : "player is dead";
    }

    internal static bool IsLimitReached(Player player, ItemDefinition? itemDefinition, byte? itemLevel = null)
    {
        if (itemDefinition is null)
        {
            return true;
        }

        if (itemDefinition.StorageLimitPerCharacter == 0)
        {
            return false;
        }

        return player.Inventory?.Items
            .Where(item => item.Definition == itemDefinition && (!itemLevel.HasValue || item.Level == itemLevel.Value))
            .Sum(ItemCosts.PiecesOf) >= itemDefinition.StorageLimitPerCharacter;
    }

    private static bool PlayerHasActiveQuestForItem(Player player, Item item)
    {
        var questStates = player.SelectedCharacter?.QuestStates;
        if (questStates is null)
        {
            return false;
        }

        return questStates
            .Select(q => q.ActiveQuest)
            .OfType<QuestDefinition>()
            .SelectMany(q => q.RequiredItems)
            .Any(r => r.MatchesItem(item));
    }

    private static async ValueTask<(bool Success, Item? StackTarget)> TryPickupItemAsync(Player player, DroppedItem droppedItem)
    {
        if (!CanPickup(player, droppedItem))
        {
            LogRefusal(player, droppedItem, GetDistanceOrDeathReason(player));
            return (false, null);
        }

        if (IsLimitReached(player, droppedItem.Item.Definition, droppedItem.Item.Level))
        {
            var itemName = string.Empty;
            using (CultureHelper.SetTemporaryCulture(player.Culture))
            {
                itemName = droppedItem.Item.Level > 0
                    ? $"{droppedItem.Item.Definition?.Name.ToString()} +{droppedItem.Item.Level.ToString()}"
                    : droppedItem.Item.Definition?.Name.ToString();
            }

            LogRefusal(player, droppedItem, nameof(PlayerMessage.PickupLimitReached));
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PickupLimitReached), itemName).ConfigureAwait(false);
            return (false, null);
        }

        var slot = player.Inventory?.CheckInvSpace(droppedItem.Item);
        if (slot < InventoryConstants.EquippableSlotsCount)
        {
            LogRefusal(player, droppedItem, "no free inventory space");
            return (false, null);
        }

        if (droppedItem.Item.Definition?.IsQuestItem == true
            && !PlayerHasActiveQuestForItem(player, droppedItem.Item))
        {
            return await RejectAsync(player, droppedItem, nameof(PlayerMessage.ItemDoesNotBelongToYou)).ConfigureAwait(false);
        }

        if (droppedItem.Item.Definition?.IsBoundToCharacter == true
            && !droppedItem.IsPlayerAnOwner(player))
        {
            return await RejectAsync(player, droppedItem, nameof(PlayerMessage.ItemDoesNotBelongToYou)).ConfigureAwait(false);
        }

        if (!droppedItem.IsPlayerAnOwner(player) && droppedItem.IsOwnerPickupPriorityActive)
        {
            return await RejectAsync(player, droppedItem, nameof(PlayerMessage.ItemDoesNotBelongToYou)).ConfigureAwait(false);
        }

        var result = await droppedItem.TryPickUpByAsync(player).ConfigureAwait(false);
        if (result.Success)
        {
            await player.OnPickedUpItemAsync(droppedItem).ConfigureAwait(false);
        }
        else
        {
            LogRefusal(player, droppedItem, result.StackTarget is null ? "already picked up, not an owner yet or no free inventory space" : "could not be stacked");
        }

        return result;
    }

    private static async ValueTask<bool> TryPickupMoneyAsync(Player player, DroppedMoney droppedMoney)
    {
        if (!CanPickup(player, droppedMoney) || !await droppedMoney.TryPickUpByAsync(player).ConfigureAwait(false))
        {
            return false;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IMoneyPickedUpPlugIn>() is { } plugIns)
        {
            await plugIns.MoneyPickedUpAsync(player, droppedMoney.Amount).ConfigureAwait(false);
        }

        return true;
    }
}
