// <copyright file="ArenaShopPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// The HNMO Arena points shop on the players' home servers (owner's choice 2026-11-20): arena points, earned in the
/// Arena's ranked duels and kept in the shared database, buy items which are made new here. Not in the Arena itself.
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.ArenaShopPlugIn_Name), Description = nameof(Properties.PlugInResources.ArenaShopPlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("2B6F9D41-7E83-4C25-A9D0-5F1C8E3B6A72")]
public sealed class ArenaShopPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ArenaShopConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ArenaShopConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets an optional test commit delegate replacing <see cref="AssetOperationCommitter.CommitAsync"/>.</summary>
    internal Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? CommitForTests { get; set; }

    /// <summary>Gets the active <see cref="ArenaShopPlugIn"/> of a game context.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The plug-in, or <c>null</c>.</returns>
    public static ArenaShopPlugIn? Get(IGameContext? gameContext) => gameContext?.FeaturePlugIns.GetPlugIn<ArenaShopPlugIn>();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ArenaShopConfiguration();

    /// <summary>The shop's part of the Arena window's state: the account's points and the items.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The values to put in the JSON, or <c>null</c> when there's no shop (the Arena, or no shared database).</returns>
    public object? StateOf(Player player)
    {
        if (ArenaRules.Active || ArenaShared.Current is not { } shared || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return null;
        }

        int points;
        try
        {
            points = shared.GetPoints(login);
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "Arena shop: the points couldn't be read.");
            return null;
        }

        var items = (this.Configuration ?? new ArenaShopConfiguration()).Items;
        return new
        {
            points,
            items = items
                .Select((item, index) => new { index, item.Category, item.NameEn, item.NameVi, item.Price, item.Group, item.Number, item.Level })
                .Where(item => FindItem(player, item.Group, item.Number) is not null)
                .ToList(),
        };
    }

    /// <summary>
    /// Reconciles any open Arena shop purchases recorded for <paramref name="player"/> after a crash or unknown save:
    /// completes ones whose <see cref="AssetOperation"/> proof exists in the character DB, and atomically refunds ones
    /// that were never committed.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask RecoverPendingPurchasesAsync(Player player)
    {
        if (ArenaRules.Active || ArenaShared.Current is not { } shared || player.Account?.LoginName is not { Length: > 0 } login || player.SelectedCharacter?.GetId() is not { } characterId || characterId == Guid.Empty)
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(
            () => RecoverPendingPurchasesCoreAsync(player, shared, login, characterId)).ConfigureAwait(false);
    }

    /// <summary>Buys an item: takes the points (in one step in the shared database with an open-purchase journal) and commits the new item with its <see cref="AssetOperation"/> proof.</summary>
    /// <param name="player">The player.</param>
    /// <param name="index">The item's index in the shop.</param>
    /// <returns>The EN and VI message.</returns>
    public async ValueTask<(string En, string Vi)> BuyAsync(Player player, int index)
    {
        var items = (this.Configuration ?? new ArenaShopConfiguration()).Items;
        if (ArenaRules.Active || ArenaShared.Current is not { } shared || player.Account?.LoginName is not { Length: > 0 } login || player.Inventory is not { } inventory)
        {
            return ("The Arena shop isn't available here.", "Cửa hàng Đấu trường không có ở đây.");
        }

        if (index < 0 || index >= items.Count)
        {
            return ("That item isn't in the shop.", "Cửa hàng không có món này.");
        }

        var entry = items[index];
        if (FindItem(player, entry.Group, entry.Number) is not { } definition)
        {
            return ("That item isn't in this server's game data.", "Server không có món này.");
        }

        var characterId = player.SelectedCharacter?.GetId() ?? Guid.Empty;
        var accountId = player.Account.GetId();

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (characterId != Guid.Empty)
            {
                await RecoverPendingPurchasesCoreAsync(player, shared, login, characterId).ConfigureAwait(false);
            }

            if (player.SavesDisabled || (accountId != Guid.Empty && AssetOperationCommitter.IsUncertain(accountId, player.Logger)))
            {
                return ("Saving is temporarily unavailable; try again in a moment.", "Tạm thời chưa lưu được; hãy thử lại sau ít phút.");
            }

            var temporary = GameMasterItemFactory.CreateItem(definition, new ItemSpecification(entry.Group, entry.Number, Math.Min(entry.Level, definition.MaximumItemLevel)));
            if (inventory.CheckInvSpace(temporary) is not { } slot)
            {
                return ("Free some bag space first.", "Hãy dọn chỗ trong túi đồ trước.");
            }

            var reference = $"{characterId:N}:{Guid.NewGuid():N}";
            var operationId = Escrow.EscrowContractsPlugIn.DeterministicOperationId($"arena-shop:{reference}");

            if (!player.IsEveryItemStored)
            {
                return ("Put the items from the other window back into your bag first.", "Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước.");
            }

            if (!shared.TryBeginPurchase(reference, login, characterId, entry.Price))
            {
                return ($"{entry.NameEn} costs {entry.Price} arena points.", $"{entry.NameVi} cần {entry.Price} điểm Đấu trường.");
            }

            var item = temporary.MakePersistent(player.PersistenceContext);
            if (!await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                player.PersistenceContext.Detach(item);
                shared.CancelPurchase(reference, login, entry.Price);
                return ("The bag changed; nothing was bought.", "Túi đồ vừa thay đổi; chưa mua gì.");
            }

            var payload = $"{reference}|{entry.Group}|{entry.Number}|{entry.Level}|{entry.Price}";
            var request = new AssetOperationRequest(
                operationId,
                accountId,
                "arena-shop",
                AssetOperationCommitter.PayloadHash(payload),
                "game",
                payload,
                []);
            var status = this.CommitForTests is not null
                ? await this.CommitForTests(player, request).ConfigureAwait(false)
                : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);

            if (status == AssetCommitStatus.Committed || status == AssetCommitStatus.AlreadyCommitted)
            {
                shared.CompletePurchase(reference);
                ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.ArenaShop, $"{entry.NameEn}; {entry.Price} arena points", player);
                await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
                player.Logger.LogInformation("Arena shop: {Name} bought {Item} for {Price} arena points.", player.Name, entry.NameEn, entry.Price);
                return ($"Bought {entry.NameEn} for {entry.Price} arena points.", $"Đã mua {entry.NameVi} với {entry.Price} điểm Đấu trường.");
            }

            if (status is null)
            {
                if (this.CommitForTests is not null)
                {
                    AssetOperationCommitter.MarkOutcomeLost(player, request);
                }

                player.Logger.LogWarning("Arena shop: save outcome unknown for {Reference} ({Name}); keeping pending purchase for recovery.", reference, player.Name);
                return ("The purchase outcome is being checked; please check again shortly.", "Giao dịch đang được kiểm tra; vui lòng kiểm tra lại sau.");
            }

            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            player.PersistenceContext.Detach(item);
            shared.CancelPurchase(reference, login, entry.Price);
            return ("The purchase couldn't be saved; your points are back.", "Không lưu được giao dịch; điểm đã được hoàn lại.");
        }).ConfigureAwait(false);
    }

    private static async ValueTask RecoverPendingPurchasesCoreAsync(Player player, IArenaShared shared, string login, Guid characterId)
    {
        var accountId = player.Account?.GetId() ?? Guid.Empty;
        if (player.SavesDisabled || (accountId != Guid.Empty && AssetOperationCommitter.IsUncertain(accountId, player.Logger)))
        {
            return;
        }

        IReadOnlyList<ArenaPendingPurchase> pending;
        try
        {
            pending = shared.PendingPurchases(login, characterId);
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "Arena shop: couldn't read pending purchases for {Name}.", player.Name);
            return;
        }

        foreach (var purchase in pending)
        {
            var operationId = Escrow.EscrowContractsPlugIn.DeterministicOperationId($"arena-shop:{purchase.Reference}");
            if (await player.PersistenceContext.GetAssetOperationAsync(operationId).ConfigureAwait(false) is not null)
            {
                shared.CompletePurchase(purchase.Reference);
                player.Logger.LogInformation("Arena shop: recovered committed purchase {Reference} for {Name}.", purchase.Reference, player.Name);
            }
            else
            {
                shared.CancelPurchase(purchase.Reference, purchase.Login, purchase.Points);
                player.Logger.LogInformation("Arena shop: refunded uncommitted purchase {Reference} ({Points} points) for {Name}.", purchase.Reference, purchase.Points, player.Name);
            }
        }
    }

    /// <summary>Finds the item of an entry, if this realm has it: an item which is switched off isn't sold.</summary>
    private static HNMO.DataModel.Configuration.Items.ItemDefinition? FindItem(Player player, int group, int number) =>
        player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == group && d.Number == number && d.IsActive);
}
