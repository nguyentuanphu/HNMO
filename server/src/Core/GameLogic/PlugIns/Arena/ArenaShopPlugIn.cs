// <copyright file="ArenaShopPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Arena Honor Points shop (active on home realms only, disabled inside Arena realm).</summary>
[Guid("2B6F9D41-7E83-4C25-A9D0-5F1C8E3B6A72")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ArenaShopPlugIn_Name), Description = nameof(PlugInResources.ArenaShopPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ArenaShopPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ArenaShopConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ArenaShopConfiguration? Configuration { get; set; }

    /// <summary>Returns the shop configuration when on a home realm, or <c>null</c> inside the Arena realm.</summary>
    public ArenaShopConfiguration? StateOf(IGameContext context)
        => context.Realm == RealmKind.Arena ? null : (this.Configuration ?? new ArenaShopConfiguration());

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ArenaShopConfiguration();

    /// <summary>Buys an Arena shop item using <paramref name="rankingStore"/> with durable reservation and recovery on stop/failure.</summary>
    public ValueTask<(bool Ok, string Error)> BuyWithStoreAsync(
        Player player,
        string itemKey,
        ArenaRankingStore rankingStore)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(rankingStore);
        return player.RunPersistenceExclusiveAsync(() => this.BuyCoreWithStoreAsync(player, itemKey, index: null, rankingStore));
    }

    /// <summary>Buys an Arena shop item by configuration array index using <paramref name="rankingStore"/> with durable reservation and recovery on stop/failure.</summary>
    public ValueTask<(bool Ok, string Error)> BuyByIndexWithStoreAsync(
        Player player,
        int index,
        ArenaRankingStore rankingStore)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(rankingStore);
        return player.RunPersistenceExclusiveAsync(() => this.BuyCoreWithStoreAsync(player, itemKey: null, index, rankingStore));
    }

    /// <summary>Buys an Arena shop item using <paramref name="trySpendPoints"/> and refunds on inventory or save failure.</summary>
    public ValueTask<(bool Ok, string Error)> BuyAsync(
        Player player,
        string itemKey,
        Func<string, int, bool> trySpendPoints,
        Action<string, int>? refundPoints = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(trySpendPoints);

        return player.RunPersistenceExclusiveAsync(() =>
        {
            if (this.StateOf(player.GameContext) is not { } cfg || player.Account is null || player.Inventory is null)
            {
                return ValueTask.FromResult((false, "disabled"));
            }

            if (string.IsNullOrWhiteSpace(itemKey))
            {
                return ValueTask.FromResult((false, "unknownItem"));
            }

            var shopItem = cfg.Items.FirstOrDefault(i => string.Equals(i.Key, itemKey, StringComparison.OrdinalIgnoreCase));
            if (shopItem is null)
            {
                return ValueTask.FromResult((false, "unknownItem"));
            }

            return BuyItemWithCallbacksAsync(player, shopItem, trySpendPoints, refundPoints);
        });
    }

    /// <summary>Buys an Arena shop item by configuration array index using <paramref name="trySpendPoints"/> and refunds on inventory or save failure.</summary>
    public ValueTask<(bool Ok, string Error)> BuyByIndexAsync(
        Player player,
        int index,
        Func<string, int, bool> trySpendPoints,
        Action<string, int>? refundPoints = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(trySpendPoints);

        return player.RunPersistenceExclusiveAsync(() =>
        {
            if (this.StateOf(player.GameContext) is not { } cfg || player.Account is null || player.Inventory is null)
            {
                return ValueTask.FromResult((false, "disabled"));
            }

            if (index < 0 || index >= cfg.Items.Count)
            {
                return ValueTask.FromResult((false, "unknownItem"));
            }

            return BuyItemWithCallbacksAsync(player, cfg.Items[index], trySpendPoints, refundPoints);
        });
    }

    private static bool TryRefuseIfBusy(Player player, out string error)
    {
        if (player.SavesDisabled)
        {
            player.ShowMessage(() => player.GetText("Your progress cannot be saved right now. Please reconnect before buying.", "Hiện không thể lưu tiến trình. Vui lòng đăng nhập lại trước khi mua."));
            error = "savesDisabled";
            return true;
        }

        if (player.HasOfferedItems || player.BackupInventory is not null)
        {
            player.ShowMessage(() => player.GetText("Close trade or crafting before buying from the Arena shop.", "Hãy đóng giao dịch hoặc ghép đồ trước khi mua tại cửa hàng Arena."));
            error = "busy";
            return true;
        }

        error = string.Empty;
        return false;
    }

    private static HNMO.DataModel.Entities.Item CreateItem(Player player, ArenaShopItem shopItem, HNMO.DataModel.Configuration.Items.ItemDefinition def)
    {
        var created = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        created.Definition = def;
        created.Durability = Math.Max((byte)1, def.Durability);
        if (shopItem.Level > 0)
        {
            created.Level = Math.Min((byte)15, shopItem.Level);
        }

        return created;
    }

    private static async ValueTask<(bool Ok, string Error)> BuyItemWithCallbacksAsync(
        Player player,
        ArenaShopItem shopItem,
        Func<string, int, bool> trySpendPoints,
        Action<string, int>? refundPoints)
    {
        if (player.Account is not { } account || player.Inventory is null)
        {
            return (false, "disabled");
        }

        if (TryRefuseIfBusy(player, out var busyError))
        {
            return (false, busyError);
        }

        var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == shopItem.Group && i.Number == shopItem.Number);
        if (def is null)
        {
            return (false, "missingDefinition");
        }

        var price = shopItem.EffectivePrice;
        if (!trySpendPoints(account.LoginName, price))
        {
            player.ShowMessage(() => player.GetText("You do not have enough Honor Points.", "Bạn không đủ điểm Vinh Dự."));
            return (false, "notEnoughPoints");
        }

        var created = CreateItem(player, shopItem, def);
        if (!await player.Inventory.AddItemAsync(created).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            refundPoints?.Invoke(account.LoginName, price);
            player.ShowMessage(() => player.GetText("Not enough inventory space. Your Honor Points were refunded.", "Hành trang không đủ chỗ. Điểm Vinh Dự đã được hoàn lại."));
            return (false, "noSpace");
        }

        var saved = await HNMO.GameLogic.CashShop.CashShopReceipts.LeaveIfUnknownAsync(player, await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is not true)
        {
            if (saved is false)
            {
                await player.Inventory.RemoveItemAsync(created).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
                refundPoints?.Invoke(account.LoginName, price);
                player.ShowMessage(() => player.GetText("Could not save the item. Your Honor Points were refunded.", "Không thể lưu vật phẩm. Điểm Vinh Dự đã được hoàn lại."));
                return (false, "saveFailed");
            }

            player.ShowMessage(() => player.GetText("Could not confirm the item save. Please relog to check.", "Chưa thể xác nhận việc lưu vật phẩm. Vui lòng đăng nhập lại để kiểm tra."));
            return (false, "savePending");
        }

        await player.InvokeViewPlugInAsync<HNMO.GameLogic.Views.Inventory.IItemAppearPlugIn>(v => v.ItemAppearAsync(created)).ConfigureAwait(false);
        return (true, string.Empty);
    }

    private async ValueTask<(bool Ok, string Error)> BuyCoreWithStoreAsync(
        Player player,
        string? itemKey,
        int? index,
        ArenaRankingStore rankingStore)
    {
        if (this.StateOf(player.GameContext) is not { } cfg || player.Account is not { } account || player.Inventory is null)
        {
            return (false, "disabled");
        }

        if (TryRefuseIfBusy(player, out var busyError))
        {
            return (false, busyError);
        }

        ArenaShopItem? shopItem;
        string ledgerKey;
        if (index is { } idx)
        {
            if (idx < 0 || idx >= cfg.Items.Count)
            {
                return (false, "unknownItem");
            }

            shopItem = cfg.Items[idx];
            ledgerKey = !string.IsNullOrWhiteSpace(shopItem.Key) ? shopItem.Key : $"index:{idx}";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(itemKey))
            {
                return (false, "unknownItem");
            }

            shopItem = cfg.Items.FirstOrDefault(i => string.Equals(i.Key, itemKey, StringComparison.OrdinalIgnoreCase));
            ledgerKey = itemKey;
        }

        if (shopItem is null)
        {
            return (false, "unknownItem");
        }

        var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == shopItem.Group && i.Number == shopItem.Number);
        if (def is null)
        {
            return (false, "missingDefinition");
        }

        var now = player.GameContext.Clock.UtcNow;
        var price = shopItem.EffectivePrice;
        if (!rankingStore.TryReservePurchase(account.LoginName, price, ledgerKey, now, out var referenceId))
        {
            player.ShowMessage(() => player.GetText("You do not have enough Honor Points.", "Bạn không đủ điểm Vinh Dự."));
            return (false, "notEnoughPoints");
        }

        var created = CreateItem(player, shopItem, def);
        if (!await player.Inventory.AddItemAsync(created).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            rankingStore.RefundPendingPurchase(referenceId, now);
            player.ShowMessage(() => player.GetText("Not enough inventory space. Your Honor Points were refunded.", "Hành trang không đủ chỗ. Điểm Vinh Dự đã được hoàn lại."));
            return (false, "noSpace");
        }

        bool? saved;
        try
        {
            saved = await HNMO.GameLogic.CashShop.CashShopReceipts.LeaveIfUnknownAsync(player, await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Unknown save state leaves the pending purchase durable for recovery refund.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Arena shop purchase {ReferenceId} failed during player save; leaving pending record for recovery refund.", referenceId);
            if (player.Inventory is not null)
            {
                await player.Inventory.RemoveItemAsync(created).ConfigureAwait(false);
            }

            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            player.ShowMessage(() => player.GetText("Could not save the item. Your Honor Points are held for automatic refund.", "Không thể lưu vật phẩm. Điểm Vinh Dự đang được giữ để hoàn lại tự động."));
            return (false, "savePending");
        }

        if (saved is not true)
        {
            if (saved is null)
            {
                // Unknown outcome: keep pending purchase durable for recovery reconciliation.
                player.ShowMessage(() => player.GetText("Could not confirm the item save. Your Honor Points are held until confirmed.", "Chưa thể xác nhận lưu vật phẩm. Điểm Vinh Dự được giữ lại chờ xác nhận."));
                return (false, "savePending");
            }

            await player.Inventory.RemoveItemAsync(created).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            var refunded = false;
            try
            {
                refunded = rankingStore.RefundPendingPurchase(referenceId, now);
            }
#pragma warning disable CA1031 // Leaving pending record durable for recovery refund if refund write fails.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                player.Logger.LogError(ex, "Arena shop purchase {ReferenceId} save failed and immediate refund failed; leaving pending record for recovery refund.", referenceId);
            }

            if (refunded)
            {
                player.ShowMessage(() => player.GetText("Could not save the item. Your Honor Points were refunded.", "Không thể lưu vật phẩm. Điểm Vinh Dự đã được hoàn lại."));
                return (false, "saveFailed");
            }

            player.ShowMessage(() => player.GetText("Could not save the item. Your Honor Points are held for automatic refund.", "Không thể lưu vật phẩm. Điểm Vinh Dự đang được giữ để hoàn lại tự động."));
            return (false, "savePending");
        }

        rankingStore.CompletePurchase(referenceId);
        await player.InvokeViewPlugInAsync<HNMO.GameLogic.Views.Inventory.IItemAppearPlugIn>(v => v.ItemAppearAsync(created)).ConfigureAwait(false);
        return (true, string.Empty);
    }
}
