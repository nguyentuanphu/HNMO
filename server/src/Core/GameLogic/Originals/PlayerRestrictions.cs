// <copyright file="PlayerRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>Stands in for the rules of the arena, of locked accounts and of bound items. It only knows what the arena forbids.</summary>
public sealed class PlayerRestrictions : IPlayerRestrictions
{
    /// <summary>Gets the instance.</summary>
    public static PlayerRestrictions Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<bool> RefuseInRealmAsync(Player player, RestrictedAction action, Action? showFailure = null)
    {
        var isRefused = player.GameContext.Realm == RealmKind.Arena && action != RestrictedAction.Craft;
        if (isRefused)
        {
            showFailure?.Invoke();
            var culture = PlayerMessage.Culture ?? CultureInfo.CurrentUICulture;
            var isVietnamese = culture.TwoLetterISOLanguageName == "vi";
            player.ShowMessage(action switch
            {
                RestrictedAction.Command => isVietnamese ? "Trong Đấu trường không thể dùng lệnh chat: mọi người dùng nhân vật đấu trường giống nhau." : "You can't use chat commands in the Arena: everyone plays the same arena characters.",
                RestrictedAction.CashShop => isVietnamese ? "Trong Đấu trường không thể dùng cửa hàng vật phẩm: mọi người dùng nhân vật đấu trường giống nhau." : "You can't use the cash shop in the Arena: everyone plays the same arena characters.",
                _ => isVietnamese ? "Không thể làm việc này trong Đấu trường." : "This isn't possible in the Arena.",
            });
        }

        return new(isRefused);
    }

    /// <inheritdoc />
    public ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item, Action? showFailure = null) => new(false);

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
    public bool IsWindowAllowed(RealmKind realm, NpcWindow window) => true;
}
