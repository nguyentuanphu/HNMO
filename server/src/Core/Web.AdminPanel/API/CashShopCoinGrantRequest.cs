// <copyright file="CashShopCoinGrantRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;

/// <summary>DTO for granting Cash Shop coins to an account (§3).</summary>
public sealed class CashShopCoinGrantRequest
{
    /// <summary>Gets or sets the coin type.</summary>
    [Required]
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the coin amount.</summary>
    [Range(1, int.MaxValue)]
    public int Amount { get; set; }

    /// <summary>Gets or sets the optional grant reason (max 200 chars).</summary>
    [StringLength(200)]
    public string? Reason { get; set; }

    /// <summary>Gets or sets the optional idempotency reference (max 100 chars).</summary>
    [StringLength(100)]
    public string? Reference { get; set; }
}
