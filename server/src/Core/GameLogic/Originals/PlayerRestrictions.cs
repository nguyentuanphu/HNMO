// <copyright file="PlayerRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;

/// <summary>Stands in for the rules of the arena, of locked accounts and of bound items. It only knows what the arena forbids.</summary>
public sealed class PlayerRestrictions : IPlayerRestrictions
{
    /// <summary>Unconfirmed: these are the accounts of the first data, and those which the specification names.</summary>
    private static readonly HashSet<string> TestAccounts = new(
        [
            .. Enumerable.Range(0, 10).SelectMany(x => new[] { $"test{x}", $"arena{x}" }),
            "test300", "test400", "gm", "testgm", "testgm2", "testunlock", "quest1", "quest2", "quest3", "ancient", "socket",
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the instance.</summary>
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
    public ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item, Action? showFailure = null) => new(false);

    /// <inheritdoc />
    public bool IsLocked(Player player, RestrictedAction action) => false;

    /// <inheritdoc />
    public bool IsTestAccount(Account? account) => account is not null && TestAccounts.Contains(account.LoginName);

    /// <inheritdoc />
    public bool IsBound(Item item) => false;

    /// <inheritdoc />
    public void Bind(Item item)
    {
        // Nothing is bound here.
    }

    /// <inheritdoc />
    /// <remarks>Missing: what the plan of a season leaves out.</remarks>
    public bool IsCraftingAllowed(RealmKind realm, ItemCrafting crafting) => realm != RealmKind.Classic || crafting.Number is (>= 1 and <= 8) or 11;

    /// <inheritdoc />
    public bool IsSalePending(Player player, byte slot) => false;

    /// <inheritdoc />
    public bool HasPendingSale(Character character) => false;

    /// <inheritdoc />
    public ValueTask SettlePendingSalesAsync(Player player) => default;

    /// <inheritdoc />
    public bool IsWindowAllowed(RealmKind realm, NpcWindow window) => true;
}
