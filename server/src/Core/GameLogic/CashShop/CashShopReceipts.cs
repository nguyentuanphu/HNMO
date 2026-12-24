// <copyright file="CashShopReceipts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Saves what the cash shop does together with a receipt.</summary>
internal static class CashShopReceipts
{
    /// <summary>Something was bought.</summary>
    public const string Purchase = "cashshop-purchase";

    /// <summary>A gift was bought.</summary>
    public const string Gift = "cashshop-gift";

    /// <summary>Coins were granted.</summary>
    public const string Grant = "cashshop-grant";

    /// <summary>There were points for the time in the game.</summary>
    public const string PlayTime = "cashshop-playtime";

    /// <summary>Gets the id of an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The id.</returns>
    public static Guid GetAccountId(this Account account) => (account as Persistence.IIdentifiable)?.Id ?? Guid.Empty;

    /// <summary>Saves a player together with a receipt. If it's unknown whether that worked, the player leaves without being saved again.</summary>
    /// <typeparam name="T">The type of the receipt.</typeparam>
    /// <param name="player">The player. The caller has its turn.</param>
    /// <param name="kind">The kind of the operation.</param>
    /// <param name="receipt">The receipt.</param>
    /// <param name="id">The id of the operation; by default a new one.</param>
    /// <returns><c>false</c> if nothing was saved; <c>null</c> if it's unknown.</returns>
    /// <remarks>Unconfirmed: the source, the text of the details and their hash.</remarks>
    public static async ValueTask<bool?> SaveWithReceiptAsync<T>(this Player player, string kind, T receipt, Guid? id = null)
    {
        var detail = JsonSerializer.Serialize(receipt);
        var result = await player.TrySaveProgressAsync(new()
        {
            OperationId = id ?? Guid.CreateVersion7(),
            AccountId = player.Account!.GetAccountId(),
            Kind = kind,
            Source = "cashshop",
            Detail = detail,
            PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(detail))),
        }).ConfigureAwait(false);
        return await player.LeaveIfUnknownAsync(result).ConfigureAwait(false);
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
