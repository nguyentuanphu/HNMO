// <copyright file="CashShopReceipts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Writes down what happens to the coins. A receipt is a grant which is already applied, and is saved together with the change.</summary>
internal static class CashShopReceipts
{
    /// <summary>Gets the id of an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The id.</returns>
    public static Guid GetAccountId(this Account account) => (account as Persistence.IIdentifiable)?.Id ?? Guid.Empty;

    /// <summary>Adds the receipt of a purchase.</summary>
    /// <param name="player">The player.</param>
    /// <param name="package">The package.</param>
    /// <param name="price">The price.</param>
    /// <param name="recipientName">The name of the character which gets it, if it's a gift.</param>
    /// <returns>The receipt.</returns>
    public static CashShopCoinGrant AddPurchaseReceipt(this Player player, CashShopPackage package, int price, string? recipientName)
    {
        var details = new CashShopPurchaseDetails(
            CashShopPurchaseDetails.CurrentKind,
            package.Name.GetTranslation(CultureInfo.InvariantCulture) ?? string.Empty,
            package.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? string.Empty,
            recipientName);
        return Add(player, package.CoinType, -price, "cashshop:", JsonSerializer.Serialize(details), true);
    }

    /// <summary>Adds the receipt of another change.</summary>
    /// <param name="player">The player.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="change">The change.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="otherCharacter">The other character, if there is one.</param>
    /// <param name="isApplied">If set to <c>false</c>, the change waits until there is room for it.</param>
    /// <returns>The receipt.</returns>
    /// <remarks>Unconfirmed: how the id of the account is written in the reference of the points for playing.</remarks>
    public static CashShopCoinGrant AddBalanceReceipt(this Player player, CashShopCoinType coinType, int change, CashShopBalanceReason reason, string? otherCharacter = null, bool isApplied = true)
    {
        var prefix = reason == CashShopBalanceReason.PlayTime ? $"playtime:{player.Account!.GetAccountId()}:" : "balance:";
        return Add(player, coinType, change, prefix, JsonSerializer.Serialize(new CashShopBalanceDetails(CashShopBalanceDetails.CurrentKind, reason.ToString(), otherCharacter)), isApplied);
    }

    /// <summary>Reads the details of a receipt.</summary>
    /// <typeparam name="T">The type of the details.</typeparam>
    /// <param name="reason">The text.</param>
    /// <returns>The details; <c>null</c> if the text has none.</returns>
    public static T? Read<T>(string? reason)
        where T : class
    {
        try
        {
            return reason is null ? null : JsonSerializer.Deserialize<T>(reason);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Lets a player leave without being saved again, if it's unknown what the database has kept.</summary>
    /// <param name="player">The player.</param>
    /// <param name="saved">The result of the save.</param>
    /// <returns>The same result.</returns>
    public static async ValueTask<bool?> LeaveIfUnknownAsync(this Player player, bool? saved)
    {
        if (saved is null)
        {
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
        }

        return saved;
    }

    private static CashShopCoinGrant Add(Player player, CashShopCoinType coinType, int amount, string prefix, string reason, bool isApplied)
    {
        var now = player.GameContext.Clock.UtcNow;
        var result = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
        (result.AccountId, result.CoinType, result.Amount, result.Reason) = (player.Account!.GetAccountId(), coinType, amount, reason);
        (result.Reference, result.CreatedAt, result.AppliedAt) = ($"{prefix}{Guid.NewGuid():N}", now, isApplied ? now : null);
        return result;
    }
}
