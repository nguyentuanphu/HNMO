// <copyright file="CashShopBalanceReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>The receipts of all changes of coins which aren't purchases in the cash shop.</summary>
public static class CashShopBalanceReceipt
{
    /// <summary>Creates the receipt of a change. It changes no balance, and isn't saved here.</summary>
    /// <param name="context">The context.</param>
    /// <param name="account">The account.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The change.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="otherCharacter">The other character, if there is one.</param>
    /// <returns>The receipt; <c>null</c> if nothing changes.</returns>
    public static CashShopCoinGrant? Record(IContext context, Account account, CashShopCoinType coinType, int amount, CashShopBalanceReason reason, string? otherCharacter = null)
        => Record(context, account, (coinType, amount), reason, otherCharacter, DateTime.UtcNow);

    /// <summary>Describes a change as JSON.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="otherCharacter">The other character, if there is one.</param>
    /// <returns>The text for the reason of the receipt.</returns>
    public static string Describe(CashShopBalanceReason reason, string? otherCharacter = null)
        => Enum.IsDefined(reason)
            ? JsonSerializer.Serialize(new CashShopBalanceDetails(CashShopBalanceDetails.CurrentKind, reason.ToString(), otherCharacter))
            : throw new ArgumentOutOfRangeException(nameof(reason), reason, "There is no such reason.");

    /// <summary>Takes a receipt away which wasn't saved.</summary>
    /// <param name="context">The context.</param>
    /// <param name="receipt">The receipt, if there is one.</param>
    /// <returns>The task.</returns>
    public static async ValueTask RemoveAsync(IContext context, CashShopCoinGrant? receipt)
    {
        if (receipt is not null)
        {
            await context.DeleteAsync(receipt).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the details of a change.</summary>
    /// <param name="reason">The reason of the receipt.</param>
    /// <returns>The details; <c>null</c> if the text is something else, or if its action is unknown.</returns>
    public static CashShopBalanceDetails? Read(string? reason)
        => CashShopReceipts.Read<CashShopBalanceDetails>(reason) is { Kind: CashShopBalanceDetails.CurrentKind } details
            && Enum.GetNames<CashShopBalanceReason>().Contains(details.Action)
                ? details
                : null;

    /// <summary>Creates the receipt of a change, or a grant which still waits.</summary>
    /// <param name="context">The context.</param>
    /// <param name="account">The account.</param>
    /// <param name="change">The type of the coins, and the change.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="otherCharacter">The other character, if there is one.</param>
    /// <param name="time">The time of the change.</param>
    /// <param name="isApplied">If set to <c>false</c>, the change waits until there is room for it.</param>
    /// <returns>The receipt; <c>null</c> if nothing changes.</returns>
    internal static CashShopCoinGrant? Record(IContext context, Account account, (CashShopCoinType Type, int Amount) change, CashShopBalanceReason reason, string? otherCharacter, DateTime time, bool isApplied = true)
    {
        if (!Enum.IsDefined(change.Type))
        {
            throw new ArgumentOutOfRangeException(nameof(change), change.Type, "There is no such type of coins.");
        }

        var description = Describe(reason, otherCharacter);
        var prefix = reason == CashShopBalanceReason.PlayTime ? $"playtime:{account.GetAccountId():N}:" : "balance:";
        return change.Amount == 0 ? null : CashShopReceipts.Create(context, account, change, prefix, description, time, isApplied);
    }
}
