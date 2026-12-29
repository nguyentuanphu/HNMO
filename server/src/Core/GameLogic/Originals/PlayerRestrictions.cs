// <copyright file="PlayerRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.Persistence;

/// <summary>Rules of the arena, locked accounts, locked items, pending sales, and bound items.</summary>
/// <param name="testAccounts">The test accounts; <c>null</c> if there are none.</param>
public sealed class PlayerRestrictions(TestAccountList? testAccounts = null) : IPlayerRestrictions
{
    private static readonly HashSet<NpcWindow> NonClassicWindows =
    [
        NpcWindow.ElphisRefinery,
        NpcWindow.PetTrainer,
        NpcWindow.RefineStoneMaking,
        NpcWindow.RemoveJohOption,
        NpcWindow.IllusionTemple,
        NpcWindow.ChaosCardCombination,
        NpcWindow.CherryBlossomBranchesAssembly,
        NpcWindow.CombineLuckyItem,
        NpcWindow.CastleSeniorNPC,
        NpcWindow.CastleSiegeGateNpc,
        NpcWindow.CastleSiegeLeverNpc,
        NpcWindow.CastleSiegeGuardsman,
        NpcWindow.DelgadoLuckyCoinRegistration,
        NpcWindow.DoorkeeperTitusDuelWatch,
        NpcWindow.LugardDoppelgangerEntry,
        NpcWindow.JerintGaionEvententry,
        NpcWindow.JuliaWarpMarketServer,
        NpcWindow.SeedMaster,
        NpcWindow.SeedResearcher,
        NpcWindow.Lahap,
    ];

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<byte, byte>> _pendingSales = new();

    /// <summary>Gets the rules of a server without test accounts.</summary>
    public static PlayerRestrictions Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<bool> RefuseInRealmAsync(Player player, RestrictedAction action, Action? showFailure = null)
    {
        var isRefused = player.GameContext.Realm == RealmKind.Arena && action != RestrictedAction.Craft;
        if (isRefused)
        {
            showFailure?.Invoke();
            player.ShowMessage(() => action switch
            {
                RestrictedAction.Command => player.GetText("You can't use chat commands in the Arena: everyone plays the same arena characters.", "Trong Đấu trường không thể dùng lệnh chat: mọi người dùng nhân vật đấu trường giống nhau."),
                RestrictedAction.CashShop => player.GetText("You can't use the cash shop in the Arena: everyone plays the same arena characters.", "Trong Đấu trường không thể dùng cửa hàng vật phẩm: mọi người dùng nhân vật đấu trường giống nhau."),
                _ => player.GetText("This isn't possible in the Arena.", "Không thể làm việc này trong Đấu trường."),
            });
        }

        return new(isRefused);
    }

    /// <inheritdoc />
    public ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item, Action? showFailure = null)
    {
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        if (safety is null)
        {
            return new(false);
        }

        if (item is not null && safety.IsItemLocked(player, item))
        {
            showFailure?.Invoke();
            player.ShowMessage(() => player.GetText("This item is locked. Unlock it first.", "Vật phẩm này đang bị khóa. Hãy mở khóa trước."));
            return new(true);
        }

        if (this.IsLocked(player, action, item))
        {
            showFailure?.Invoke();
            player.ShowMessage(() => player.GetText("Your account is locked. Use /unlock <pin> first.", "Tài khoản đang bị khóa. Hãy dùng /unlock <pin> trước."));
            return new(true);
        }

        return new(false);
    }

    /// <inheritdoc />
    public bool IsLocked(Player player, RestrictedAction action) => this.IsLocked(player, action, null);

    /// <summary>Checks whether <paramref name="action"/> is blocked by the locked account session, respecting <c>RequireForValuableItems</c> level threshold when an item is provided.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">The attempted action.</param>
    /// <param name="item">The item involved, if any.</param>
    /// <returns><c>true</c> if blocked; otherwise <c>false</c>.</returns>
    public bool IsLocked(Player player, RestrictedAction action, Item? item)
    {
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        if (safety is null || safety.IsSessionUnlocked(player))
        {
            return false;
        }

        var cfg = safety.Configuration ?? new AccountSafetyConfiguration();
        return action switch
        {
            RestrictedAction.Vault => cfg.RequireForVault,
            RestrictedAction.Trade => cfg.RequireForTrade,
            RestrictedAction.Store => cfg.RequireForPersonalStore,
            RestrictedAction.Craft or RestrictedAction.Drop or RestrictedAction.Sell or RestrictedAction.Upgrade
                => cfg.RequireForValuableItems && (item is null || item.Level >= cfg.ValuableMinimumLevel),
            RestrictedAction.DeleteCharacter => cfg.RequireForValuableItems,
            _ => false,
        };
    }

    /// <inheritdoc />
    public bool IsTestAccount(Account? account) => account is not null && testAccounts?.Contains(account.LoginName) is true;

    /// <inheritdoc />
    public bool IsBound(Item item) => ItemExpiration.IsBoundToOwner(item);

    /// <inheritdoc />
    public void Bind(Item item) => Administration.GiftItemRegistry.Instance.Bind(item);

    /// <inheritdoc />
    /// <remarks>Missing: what the plan of a season leaves out.</remarks>
    public bool IsCraftingAllowed(RealmKind realm, ItemCrafting crafting) => realm != RealmKind.Classic || crafting.Number is (>= 1 and <= 8) or 11;

    /// <summary>Marks a personal-store slot as having a pending sale so it cannot be moved or deleted until settled.</summary>
    /// <param name="character">The selling character.</param>
    /// <param name="slot">The store slot.</param>
    public void MarkSalePending(Character character, byte slot)
    {
        ArgumentNullException.ThrowIfNull(character);
        var slots = this._pendingSales.GetOrAdd(character.GetId(), static _ => new());
        slots[slot] = 0;
    }

    /// <summary>Clears a pending-sale marker for a personal-store slot.</summary>
    /// <param name="character">The selling character.</param>
    /// <param name="slot">The store slot.</param>
    public void ClearPendingSale(Character character, byte slot)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (this._pendingSales.TryGetValue(character.GetId(), out var slots))
        {
            slots.TryRemove(slot, out _);
            if (slots.IsEmpty)
            {
                this._pendingSales.TryRemove(character.GetId(), out _);
            }
        }
    }

    /// <inheritdoc />
    public bool IsSalePending(Player player, byte slot)
        => player.SelectedCharacter is { } character
            && this._pendingSales.TryGetValue(character.GetId(), out var slots)
            && slots.ContainsKey(slot);

    /// <inheritdoc />
    public bool HasPendingSale(Character character)
        => this._pendingSales.TryGetValue(character.GetId(), out var slots) && !slots.IsEmpty;

    /// <inheritdoc />
    public ValueTask SettlePendingSalesAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character
            || !this._pendingSales.TryGetValue(character.GetId(), out var slots))
        {
            return default;
        }

        foreach (var slot in slots.Keys.ToList())
        {
            if (player.ShopStorage?.GetItem(slot) is null)
            {
                this.ClearPendingSale(character, slot);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public bool IsWindowAllowed(RealmKind realm, NpcWindow window)
        => realm != RealmKind.Classic || !NonClassicWindows.Contains(window);
}
