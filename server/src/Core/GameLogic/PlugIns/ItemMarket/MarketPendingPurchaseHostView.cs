// <copyright file="MarketPendingPurchaseHostView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Host-facing diagnostic view of an unresolved <see cref="MarketPendingPurchase"/>.</summary>
/// <param name="ReferenceId">Unique purchase operation reference.</param>
/// <param name="ListingId">Reserved listing identifier.</param>
/// <param name="BuyerLogin">Buyer account login name.</param>
/// <param name="SellerLogin">Seller account login name.</param>
/// <param name="Currency">Canonical currency name.</param>
/// <param name="Price">Gross buyer price.</param>
/// <param name="CreatedAtUtc">UTC timestamp when reserved.</param>
/// <param name="NextCheckAtUtc">Earliest UTC timestamp for the next receipt re-check.</param>
/// <param name="NeedsHostAttention"><c>true</c> when open longer than 10 minutes.</param>
public sealed record MarketPendingPurchaseHostView(
    string ReferenceId,
    string ListingId,
    string BuyerLogin,
    string SellerLogin,
    string Currency,
    long Price,
    DateTime CreatedAtUtc,
    DateTime? NextCheckAtUtc,
    bool NeedsHostAttention);
