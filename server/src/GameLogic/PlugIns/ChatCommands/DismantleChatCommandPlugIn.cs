// <copyright file="DismantleChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Views.Inventory;
using HNMO.PlugIns;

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
[ChatCommandHelp(Command, typeof(DismantleChatCommandArgs), CharacterStatus.Normal)]
public sealed class DismantleChatCommandPlugIn : ChatCommandPlugInBase<DismantleChatCommandArgs>
{
    private const string Command = "/dismantle";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>Computes dismantle rewards (Zen and optional Jewel number in group 14/12) for <paramref name="item"/>.</summary>
    /// <param name="item">The item to dismantle.</param>
    /// <returns>Zen reward and jewel (Group, Number) pairs.</returns>
    public static (int Zen, IReadOnlyList<(byte Group, short Number)> Jewels) CalculateYield(Item item)
    {
        var zen = 5_000 + (item.Level * 2_500);
        var jewels = new List<(byte Group, short Number)>();

        var hasExcellent = item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false;
        var hasAncient = (item.ItemSetGroups?.Count ?? 0) > 0;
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

        return (zen, jewels);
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
                || (item.ItemSetGroups?.Count ?? 0) > 0
                || (item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false);
        }

        return def.Group == 12
            && def.Name.ValueInNeutralLanguageAsSpan.Contains("Wing", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, DismantleChatCommandArgs arguments)
    {
        if (Arena.ArenaRules.Active)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Item dismantling is disabled in Arena.",
                "Tách vật phẩm bị tắt tại Arena.").ConfigureAwait(false);
            return;
        }

        if (player.Inventory is null || player.ShopStorage?.StoreOpen is true)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Close your Personal Store before dismantling items.",
                "Hãy đóng Cửa hàng cá nhân trước khi tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        if (arguments.Slot < InventoryConstants.EquippableSlotsCount || arguments.Slot > byte.MaxValue)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Specify an inventory slot (>= 12) to dismantle.",
                "Hãy nhập ô hành trang (>= 12) để tách vật phẩm.").ConfigureAwait(false);
            return;
        }

        var slot = (byte)arguments.Slot;
        var item = player.Inventory.Items.FirstOrDefault(i => i.ItemSlot == slot);
        if (item is null)
        {
            await player.ShowLocalizedBlueMessageAsync(
                $"No item found in slot {slot}.",
                $"Không tìm thấy vật phẩm ở ô {slot}.").ConfigureAwait(false);
            return;
        }

        if (HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleStore.IsItemOrSlotLocked(player, item, slot) || item.StorePrice is > 0)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Remove the Personal Store price or lock before dismantling this item.",
                "Hãy gỡ giá cửa hàng hoặc khóa trước khi tách vật phẩm này.").ConfigureAwait(false);
            return;
        }

        if (!IsDismantleableEquipment(item))
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Only equipment or wings can be dismantled.",
                "Chỉ trang bị hoặc cánh mới có thể tách.").ConfigureAwait(false);
            return;
        }

        var (zen, jewels) = CalculateYield(item);
        var config = player.GameContext.Configuration;
        if (zen > 0 && player.Money + zen > config.MaximumInventoryMoney)
        {
            await player.ShowLocalizedBlueMessageAsync(
                "Not enough Zen capacity in inventory to dismantle this item.",
                "Túi đồ không đủ chỗ chứa thêm Zen để tách vật phẩm này.").ConfigureAwait(false);
            return;
        }

        var itemDefs = jewels
            .Select(j => config.Items.FirstOrDefault(d => d.Group == j.Group && d.Number == j.Number))
            .Where(d => d is not null)
            .Cast<ItemDefinition>()
            .ToList();

        await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);

        var createdJewels = new List<Item>();
        var grantedNames = new List<string>();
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

            await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(
                "Not enough inventory space to hold all dismantled jewels.",
                "Túi đồ không đủ chỗ trống để nhận ngọc tách ra.").ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);

        if (zen > 0)
        {
            player.TryAddMoney(zen);
        }

        var summary = grantedNames.Count > 0
            ? $"{zen:N0} Zen + {string.Join(", ", grantedNames)}"
            : $"{zen:N0} Zen";
        await player.ShowLocalizedBlueMessageAsync(
            $"Dismantled item in slot {slot}: +{summary}.",
            $"Đã tách vật phẩm ở ô {slot}: +{summary}.").ConfigureAwait(false);
    }
}
