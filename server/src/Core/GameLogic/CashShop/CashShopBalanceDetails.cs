// <copyright file="CashShopBalanceDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>What the receipt of another change of the coins tells, as JSON with exactly these names.</summary>
/// <param name="Kind">The kind of the details.</param>
/// <param name="Action">The name of the reason.</param>
/// <param name="OtherCharacter">The other character, if there is one.</param>
/// <seealso cref="CashShopBalanceReason"/>
public sealed record CashShopBalanceDetails(string Kind, string Action, string? OtherCharacter)
{
    /// <summary>The kind of these details.</summary>
    public const string CurrentKind = "account-balance-v1";

    /// <summary>Reads the details of a receipt.</summary>
    /// <param name="reason">The reason of the receipt.</param>
    /// <returns>The details; <c>null</c> if it has others or, like the older ones, a plain text.</returns>
    public static CashShopBalanceDetails? Read(string? reason)
        => CashShopReceipts.Read<CashShopBalanceDetails>(reason) is { Kind: CurrentKind, Action: not null } details ? details : null;
}
