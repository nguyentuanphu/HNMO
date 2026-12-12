// <copyright file="MarketBoundResolution.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>K3: what <see cref="MarketEngine.ResolveBoundPurchase"/> did with a paid sale found bound.</summary>
/// <param name="Voided">The sale was undone inside the market: the buyer gets the Zen price back, the seller's unclaimed payout is gone, the item goes back.</param>
/// <param name="ReasonCode">When it wasn't undone, why it is frozen for an admin (see <see cref="MarketBoundAlert.ReasonCode"/>).</param>
/// <param name="BuyerLogin">The buyer.</param>
/// <param name="SellerLogin">The seller; empty when not known.</param>
/// <param name="Currency">The price's currency; <c>null</c> when not known.</param>
/// <param name="Amount">What the buyer paid; 0 when not known.</param>
public sealed record MarketBoundResolution(bool Voided, string ReasonCode, string BuyerLogin, string SellerLogin, MarketCurrency? Currency, long Amount);
