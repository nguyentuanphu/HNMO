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
}
