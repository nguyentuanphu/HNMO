// <copyright file="DismantleChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Arguments for the <c>/dismantle</c> chat command.
/// </summary>
public class DismantleChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the inventory slot index (>= 12) of the item to dismantle.</summary>
    [Argument("slot", true)]
    public int Slot { get; set; }
}

/// <summary>
/// Lets players dismantle eligible equipment items in their inventory into Zen and Jewels
/// (Bless/Soul/Chaos depending on item tier and realm catalog). Disabled in Arena.
/// </summary>
[Guid("7F3D19A4-2B8C-4D5E-A1F0-8B9C7D6E5F41")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DismantleChatCommandPlugIn_Name), Description = nameof(PlugInResources.DismantleChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DismantleChatCommandArgs), CharacterStatus.Normal)]
public sealed class DismantleChatCommandPlugIn : ChatCommandPlugInBase<DismantleChatCommandArgs>
{
    private const string Command = "/dismantle";
    private static readonly TimeSpan ConfirmWindow = TimeSpan.FromSeconds(15);
    private static readonly ConcurrentDictionary<(Guid CharacterId, byte Slot, Guid ItemId), DateTimeOffset> PendingConfirmations = new();

    /// <summary>Gets or sets the clock delegate (tests).</summary>
    internal static Func<DateTimeOffset> UtcNow { get; set; } = static () => DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>Computes dismantle rewards (Zen and optional Jewel number in group 14/12) for <paramref name="item"/>.</summary>
    /// <param name="item">The item to dismantle.</param>
    /// <param name="config">Optional game configuration used to suppress jewel rewards for items sold by merchants.</param>
    /// <returns>Zen reward and jewel (Group, Number) pairs.</returns>
    public static (int Zen, IReadOnlyList<(byte Group, short Number)> Jewels) CalculateYield(Item item, HNMO.DataModel.Configuration.GameConfiguration? config = null)
    {
        var zen = 5_000 + (item.Level * 2_500);
        var jewels = new List<(byte Group, short Number)>();

        var hasExcellent = item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false;
        var hasAncient = HasAncientSet(item);
        var hasSocket = item.SocketCount > 0;

        if (hasAncient || hasSocket)
        {
            jewels.Add((14, 13)); // Jewel of Bless
            jewels.Add((14, 14)); // Jewel of Soul
            zen += 25_000;
        }
        else if (hasExcellent || item.Level >= 9)
        {
            jewels.Add((14, 14)); // Jewel of Soul
            zen += 10_000;
        }
        else if (item.Level >= 6)
        {
            jewels.Add((12, 15)); // Jewel of Chaos
        }

        var sellingPrice = new ItemPriceCalculator().CalculateSellingPrice(item);
        if (sellingPrice >= 0 && zen > sellingPrice)
        {
            zen = (int)sellingPrice;
        }

        if ((config is not null && !hasExcellent && !hasAncient && !hasSocket && IsSoldByMerchant(item, config))
            || Bots.BotStore.IsBotSoldItem(item))
        {
            jewels.Clear();
        }

        return (zen, jewels);
    }

    private static bool HasAncientSet(Item item)
        => item.ItemSetGroups?.Any(g => g.AncientSetDiscriminator != 0) ?? false;

    private static bool IsSoldByMerchant(Item item, HNMO.DataModel.Configuration.GameConfiguration config)
    {
        if (item.Definition is not { } def)
        {
            return false;
        }

        foreach (var npc in config.Monsters)
        {
            if (npc.NpcWindow != HNMO.DataModel.Configuration.NpcWindow.Merchant || npc.MerchantStore?.Items is null)
            {
                continue;
            }

            foreach (var storeItem in npc.MerchantStore.Items)
            {
                if (ReferenceEquals(storeItem.Definition, def) && storeItem.Level >= item.Level)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Checks whether <paramref name="item"/> is eligible to be dismantled.</summary>
    /// <param name="item">The item.</param>
    /// <returns><see langword="true"/> if eligible.</returns>
    public static bool IsDismantleableEquipment(Item item)
    {
        if (item.Definition is not { } def)
        {
            return false;
        }

        if (def.Group <= 11)
        {
            return item.Level >= 1
                || item.SocketCount > 0
                || HasAncientSet(item)
                || (item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false);
        }

        return def.ItemSlot?.ItemSlots.Contains(InventoryConstants.WingsSlot) == true
            && (item.Level >= 1
                || item.SocketCount > 0
                || HasAncientSet(item)
                || (item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false)
                || def.Group == 12);
    }

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, DismantleChatCommandArgs arguments)
        => ExecuteAsync(player, arguments.Slot);

    /// <summary>Executes <c>/dismantle</c> for <paramref name="player"/> and <paramref name="rawSlot"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="rawSlot">The inventory slot.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask ExecuteAsync(Player player, int rawSlot)
    {
        if (!PlayerRulesPlugIn.For(player.GameContext).DismantleCommandEnabled)
        {
            await ShowEnViBlueAsync(player, 
                "Item dismantling is turned off.",
                "Tách đồ đang tắt.").ConfigureAwait(false);
            return;
        }

        if (Arena.ArenaRules.Active)
        {
            await ShowEnViBlueAsync(player, 
                "Item dismantling is disabled in Arena.",
                "Tách vật phẩm bị tắt tại Arena.").ConfigureAwait(false);
            return;
        }

        if (IsTradeOrDialogOpen(player))
        {
            await ShowEnViBlueAsync(player, 
                "Close all trade, NPC, or crafting windows before dismantling items.",
                "Hãy đóng mọi cửa sổ giao dịch, NPC hoặc ép đồ trước khi tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        if (player.Inventory is null || player.ShopStorage?.StoreOpen is true)
        {
            await ShowEnViBlueAsync(player, 
                "Close your Personal Store before dismantling items.",
                "Hãy đóng Cửa hàng cá nhân trước khi tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        if (rawSlot < InventoryConstants.EquippableSlotsCount || rawSlot > byte.MaxValue)
        {
            await ShowEnViBlueAsync(player, 
                "Specify an inventory slot (>= 12) to dismantle.",
                "Hãy nhập ô hành trang (>= 12) để tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        var slot = (byte)rawSlot;
        var item = player.Inventory.Items.FirstOrDefault(i => i.ItemSlot == slot);
        if (item is null)
        {
            await ShowEnViBlueAsync(player, 
                $"No item found in slot {slot}.",
                $"Không tìm thấy vật phẩm ở ô {slot}.").ConfigureAwait(false);
            return;
        }

        if (item.ExpiresAtUtc is not null)
        {
            await ShowEnViBlueAsync(player, 
                "Items with an expiration date cannot be dismantled.",
                "Không thể tách vật phẩm có thời hạn.").ConfigureAwait(false);
            return;
        }

        if (item.Definition?.IsBoundToCharacter == true)
        {
            await ShowEnViBlueAsync(player, 
                "Character-bound quest items cannot be dismantled.",
                "Không thể tách vật phẩm nhiệm vụ khóa theo nhân vật.").ConfigureAwait(false);
            return;
        }

        if (GiftItemRegistry.GetTag(item.Serial) is { IsGift: true, IsBound: false })
        {
            await ShowEnViBlueAsync(player, 
                "Host gift items cannot be dismantled.",
                "Không thể tách vật phẩm quà tặng từ quản trị.").ConfigureAwait(false);
            return;
        }

        if (HNMO.GameLogic.FunMode.FunCloneTag.IsFunClone(item))
        {
            await ShowEnViBlueAsync(player, 
                "Fun mode clone items cannot be dismantled.",
                "Vật phẩm nhân bản từ chế độ Vui không thể tách.").ConfigureAwait(false);
            return;
        }

        if (IsBoundOrNonDismantleableBound(item))
        {
            await ShowEnViBlueAsync(player,
                "Bound items cannot be dismantled.",
                "Không thể tách vật phẩm đã khóa.").ConfigureAwait(false);
            return;
        }

        if (HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleStore.IsItemOrSlotLocked(player, item, slot) || item.StorePrice is > 0)
        {
            await ShowEnViBlueAsync(player, 
                "Remove the Personal Store price or lock before dismantling this item.",
                "Hãy gỡ giá cửa hàng hoặc khóa trước khi tách vật phẩm này.").ConfigureAwait(false);
            return;
        }

        if (!IsDismantleableEquipment(item))
        {
            await ShowEnViBlueAsync(player, 
                "Only equipment, wings, or capes can be dismantled.",
                "Chỉ trang bị, cánh hoặc áo choàng mới có thể tách.").ConfigureAwait(false);
            return;
        }

        var config = player.GameContext.Configuration;
        var (zen, jewels) = CalculateYield(item, config);
        var itemDefs = jewels
            .Select(j => config.Items.FirstOrDefault(d => d.Group == j.Group && d.Number == j.Number))
            .Where(d => d is not null)
            .Cast<ItemDefinition>()
            .ToList();
        if (itemDefs.Count != jewels.Count)
        {
            await ShowEnViBlueAsync(player, 
                "Cannot dismantle this item because a reward jewel is not configured.",
                "Không thể tách vật phẩm vì ngọc thưởng chưa được cấu hình.").ConfigureAwait(false);
            return;
        }

        var now = UtcNow();
        var charId = player.SelectedCharacter?.Id ?? Guid.Empty;
        var confirmKey = (charId, slot, HNMO.Persistence.ObjectExtensions.GetId(item));
        if (!PendingConfirmations.TryGetValue(confirmKey, out var expiresAt) || now > expiresAt)
        {
            foreach (var stale in PendingConfirmations.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList())
            {
                PendingConfirmations.TryRemove(stale, out _);
            }

            PendingConfirmations[confirmKey] = now + ConfirmWindow;
            var itemName = item.Definition?.Name.ToString() ?? "Item";
            var optParts = new List<string>();
            if (item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) == true)
            {
                optParts.Add("Exc");
            }

            if (HasAncientSet(item))
            {
                optParts.Add("Ancient");
            }

            if (item.SocketCount > 0)
            {
                optParts.Add($"{item.SocketCount} Socket");
            }

            var optSuffix = optParts.Count > 0 ? $" [{string.Join(", ", optParts)}]" : string.Empty;
            var expectedJewels = itemDefs.Count > 0
                ? $" + {string.Join(", ", itemDefs.Select(d => d.Name.ToString()))}"
                : string.Empty;
            var noJewelsEn = Bots.BotStore.IsBotSoldItem(item) ? " This item cannot be dismantled into jewels." : string.Empty;
            var noJewelsVi = Bots.BotStore.IsBotSoldItem(item) ? " Món này không phân giải ra ngọc được." : string.Empty;
            await ShowEnViBlueAsync(player, 
                $"Confirm dismantle slot {slot}: {itemName} +{item.Level}{optSuffix} -> {zen:N0} Zen{expectedJewels}.{noJewelsEn} Run /dismantle {slot} again within 15s.",
                $"Xác nhận tách ô {slot}: {itemName} +{item.Level}{optSuffix} -> {zen:N0} Zen{expectedJewels}.{noJewelsVi} Nhập lại /dismantle {slot} trong 15 giây.").ConfigureAwait(false);
            return;
        }

        PendingConfirmations.TryRemove(confirmKey, out _);

        if (zen > 0 && (long)player.Money + zen > config.MaximumInventoryMoney)
        {
            await ShowEnViBlueAsync(player, 
                "Not enough Zen capacity in inventory to dismantle this item.",
                "Túi đồ không đủ chỗ chứa thêm Zen để tách vật phẩm này.").ConfigureAwait(false);
            return;
        }

        var freedCells = (item.Definition?.Width ?? 1) * (item.Definition?.Height ?? 1);
        var freeAfterRemove = player.Inventory.FreeSlots.Count() + freedCells;
        if (freeAfterRemove < itemDefs.Count)
        {
            await ShowEnViBlueAsync(player, 
                "Not enough inventory space to hold all dismantled jewels.",
                "Túi đồ không đủ chỗ trống để nhận ngọc tách ra.").ConfigureAwait(false);
            return;
        }

        var grantedNames = new List<string>();
        var rolledBack = false;
        var blockedByConcurrentState = false;
        var blockedByBound = false;
        var blockedByZenCapacity = false;
        var saveConflict = false;
        var uncertainSaveDisconnect = false;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            // Re-verify trade/dialog/store state, StorePrice, bound state, and item presence under the persistence lock
            // so an open trade or concurrent move can never double the item.
            if (IsTradeOrDialogOpen(player)
                || player.Inventory is null
                || player.ShopStorage?.StoreOpen is true
                || !ReferenceEquals(player.Inventory.Items.FirstOrDefault(i => i.ItemSlot == slot), item)
                || HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleStore.IsItemOrSlotLocked(player, item, slot)
                || item.StorePrice is > 0)
            {
                blockedByConcurrentState = true;
                return;
            }

            if (HNMO.GameLogic.FunMode.FunCloneTag.IsFunClone(item) || IsBoundOrNonDismantleableBound(item))
            {
                blockedByBound = true;
                return;
            }

            if (zen > 0 && (long)player.Money + zen > config.MaximumInventoryMoney)
            {
                blockedByZenCapacity = true;
                return;
            }

            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);

            var createdJewels = new List<Item>();
            var allJewelsFit = true;
            foreach (var jewelDef in itemDefs)
            {
                var jewel = player.PersistenceContext.CreateNew<Item>();
                jewel.Definition = jewelDef;
                jewel.Durability = 1;
                if (await player.Inventory.AddItemAsync(jewel).ConfigureAwait(false))
                {
                    createdJewels.Add(jewel);
                    grantedNames.Add(jewelDef.Name.ToString() ?? string.Empty);
                }
                else
                {
                    await player.PersistenceContext.DeleteAsync(jewel).ConfigureAwait(false);
                    allJewelsFit = false;
                    break;
                }
            }

            if (!allJewelsFit)
            {
                foreach (var added in createdJewels)
                {
                    await player.Inventory.RemoveItemAsync(added).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(added).ConfigureAwait(false);
                }

                await RestoreItemWithFallbackAsync(player, slot, item).ConfigureAwait(false);
                rolledBack = true;
                return;
            }

            if (zen > 0 && !player.TryAddMoney(zen))
            {
                foreach (var added in createdJewels)
                {
                    await player.Inventory.RemoveItemAsync(added).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(added).ConfigureAwait(false);
                }

                await RestoreItemWithFallbackAsync(player, slot, item).ConfigureAwait(false);
                blockedByZenCapacity = true;
                return;
            }

            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);

            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Persistence conflict saving dismantle for {Player}.", player);
                if (zen > 0)
                {
                    player.TryRemoveMoney(zen);
                }

                foreach (var added in createdJewels)
                {
                    await player.Inventory.RemoveItemAsync(added).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(added).ConfigureAwait(false);
                }

                await RestoreItemWithFallbackAsync(player, slot, item).ConfigureAwait(false);
                saveConflict = true;
                return;
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Uncertain failure saving dismantle for {Player}; disconnecting without save.", player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                uncertainSaveDisconnect = true;
                if (ex is OperationCanceledException)
                {
                    throw;
                }

                return;
            }

            if (!saved)
            {
                player.Logger.LogError("Saving dismantle returned false for {Player}; disconnecting without save.", player);
                player.DisconnectWithoutSave(player.Account?.GetId() ?? Guid.Empty, Guid.NewGuid());
                uncertainSaveDisconnect = true;
                return;
            }

            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
            foreach (var jewel in createdJewels)
            {
                await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(jewel)).ConfigureAwait(false);
            }

            Bots.BotStore.ClearBotSoldItem(item);
        }).ConfigureAwait(false);

        if (uncertainSaveDisconnect)
        {
            return;
        }

        if (blockedByBound)
        {
            await ShowEnViBlueAsync(player,
                "Bound items cannot be dismantled.",
                "Không thể tách vật phẩm đã khóa.").ConfigureAwait(false);
            return;
        }

        if (blockedByZenCapacity)
        {
            await ShowEnViBlueAsync(player,
                "Not enough Zen capacity in inventory to dismantle this item.",
                "Túi đồ không đủ chỗ chứa thêm Zen để tách vật phẩm này.").ConfigureAwait(false);
            return;
        }

        if (saveConflict)
        {
            await ShowEnViBlueAsync(player,
                "Dismantle could not be saved; please try again.",
                "Không thể lưu tách vật phẩm; vui lòng thử lại.").ConfigureAwait(false);
            return;
        }

        if (blockedByConcurrentState)
        {
            await ShowEnViBlueAsync(player, 
                "Close all trade, NPC, or crafting windows before dismantling items.",
                "Hãy đóng mọi cửa sổ giao dịch, NPC hoặc ép đồ trước khi tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        if (rolledBack)
        {
            await ShowEnViBlueAsync(player, 
                "Not enough inventory space to hold all dismantled jewels.",
                "Túi đồ không đủ chỗ trống để nhận ngọc tách ra.").ConfigureAwait(false);
            return;
        }

        var summary = grantedNames.Count > 0
            ? $"{zen:N0} Zen + {string.Join(", ", grantedNames)}"
            : $"{zen:N0} Zen";
        await ShowEnViBlueAsync(player, 
            $"Dismantled item in slot {slot}: +{summary}.",
            $"Đã tách vật phẩm ở ô {slot}: +{summary}.").ConfigureAwait(false);
    }

    private static ValueTask ShowEnViBlueAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        return player.ShowBlueMessageAsync(isVi ? vi : en);
    }

    private static bool IsTradeOrDialogOpen(Player player)
        => player.PlayerState.CurrentState != PlayerState.EnteredWorld
           || player.BackupInventory is not null
           || (player.TemporaryStorage?.Items.Any() ?? false);

    private static bool IsBoundOrNonDismantleableBound(Item item)
        => item.IsBoundToOwner() || BoundItemInheritance.FindBound([item]) is not null;

    private static async ValueTask RestoreItemWithFallbackAsync(Player player, byte slot, Item item)
    {
        if (player.Inventory is null)
        {
            return;
        }

        if (!await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false)
            && !await player.Inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            player.Logger.LogError("Failed to restore item {Item} into slot {Slot} or any free slot during dismantle rollback for {Player}.", item, slot, player);
        }
    }
}
