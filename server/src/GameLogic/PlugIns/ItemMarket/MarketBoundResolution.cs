// <copyright file="MarketBoundResolution.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>K3: a paid sale found bound and frozen by <see cref="MarketEngine.ResolveBoundPurchase"/> for an admin.</summary>
/// <param name="ReasonCode">What was found (see <see cref="MarketBoundAlert.ReasonCode"/>).</param>
/// <param name="BuyerLogin">The buyer.</param>
/// <param name="SellerLogin">The seller; empty when not known.</param>
/// <param name="Currency">The price's currency; <c>null</c> when not known.</param>
/// <param name="Amount">What the buyer paid; 0 when not known.</param>
public sealed record MarketBoundResolution(string ReasonCode, string BuyerLogin, string SellerLogin, MarketCurrency? Currency, long Amount);
