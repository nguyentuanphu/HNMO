// <copyright file="CashShopReceipts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>What the receipts of the cash shop have in common. A receipt is a grant which is already applied.</summary>
internal static class CashShopReceipts
{
    private const int MaximumLength = 16384;

    /// <summary>Gets the id of an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The id.</returns>
    public static Guid GetAccountId(this Account account) => (account as IIdentifiable)?.Id ?? Guid.Empty;

    /// <summary>Creates a receipt, or a grant which still waits.</summary>
    /// <param name="context">The context.</param>
    /// <param name="account">The account.</param>
    /// <param name="change">The type of the coins, and how many are added.</param>
    /// <param name="referencePrefix">What is written before the new id in the reference.</param>
    /// <param name="reason">The details.</param>
    /// <param name="createdAt">The time.</param>
    /// <param name="isApplied">If set to <c>false</c>, the change waits until there is room for it.</param>
    /// <returns>The receipt.</returns>
    public static CashShopCoinGrant Create(IContext context, Account account, (CashShopCoinType Type, int Amount) change, string referencePrefix, string reason, DateTime createdAt, bool isApplied = true)
    {
        var result = context.CreateNew<CashShopCoinGrant>();
        (result.AccountId, result.CoinType, result.Amount, result.Reason) = (account.GetAccountId(), change.Type, change.Amount, reason);
        (result.Reference, result.CreatedAt, result.AppliedAt) = ($"{referencePrefix}{Guid.NewGuid():N}", createdAt, isApplied ? createdAt : null);
        return result;
    }

    /// <summary>Reads the details of a receipt.</summary>
    /// <typeparam name="T">The type of the details.</typeparam>
    /// <param name="reason">The text.</param>
    /// <returns>The details; <c>null</c> if the text has none, like the older ones.</returns>
    public static T? Read<T>(string? reason)
        where T : class
    {
        if (reason is not ['{', ..] || reason.Length > MaximumLength)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(reason);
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
}
