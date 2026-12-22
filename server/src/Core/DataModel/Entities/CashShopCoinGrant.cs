// <copyright file="CashShopCoinGrant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration;

/// <summary>
/// A grant of coins for the cash shop.
/// </summary>
[AggregateRoot]
public class CashShopCoinGrant
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the type of the coins.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the amount.</summary>
    public int Amount { get; set; }

    /// <summary>Gets or sets the reason, if there is one.</summary>
    public string? Reason { get; set; }

    /// <summary>Gets or sets who granted the coins, if it is known.</summary>
    public string? GrantedBy { get; set; }

    /// <summary>Gets or sets the reference, if there is one.</summary>
    public string? Reference { get; set; }

    /// <summary>Gets or sets the time of the creation.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Gets or sets the time at which the grant was applied, if it was.</summary>
    public DateTime? AppliedAt { get; set; }
}
