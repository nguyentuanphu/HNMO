// <copyright file="MarketPurchasePayment.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>What a buyer paid for a market purchase (K3: refunded when the item turns out bound).</summary>
/// <param name="ListingId">The listing.</param>
/// <param name="BuyerLogin">The buyer.</param>
/// <param name="SellerLogin">The seller.</param>
/// <param name="Currency">The currency paid.</param>
/// <param name="Amount">The amount paid (the price).</param>
public sealed record MarketPurchasePayment(string ListingId, string BuyerLogin, string SellerLogin, MarketCurrency Currency, long Amount);
