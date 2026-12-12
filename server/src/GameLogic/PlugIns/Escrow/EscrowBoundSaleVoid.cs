// <copyright file="EscrowBoundSaleVoid.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>What <see cref="EscrowEngine.ResolveBoundSale"/> did with a paid sale found bound (K3).</summary>
/// <param name="ContractId">The contract.</param>
/// <param name="BuyerLogin">The buyer.</param>
/// <param name="SellerLogin">The seller.</param>
/// <param name="Currency">The price's currency.</param>
/// <param name="Amount">The buyer's full debit.</param>
/// <param name="Refunded">Whether the sale was undone inside escrow and the buyer's refund queued.</param>
/// <param name="SellerPayoutTakenBack">Whether the seller's unclaimed payout was taken back.</param>
/// <param name="FrozenReason">When it wasn't undone, the alert code it was frozen with; empty otherwise.</param>
public sealed record EscrowBoundSaleVoid(string ContractId, string BuyerLogin, string SellerLogin, EscrowCurrency Currency, long Amount, bool Refunded, bool SellerPayoutTakenBack, string FrozenReason);
