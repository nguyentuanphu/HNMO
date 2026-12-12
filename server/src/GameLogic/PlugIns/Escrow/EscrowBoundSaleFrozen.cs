// <copyright file="EscrowBoundSaleFrozen.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>A paid sale frozen by <see cref="EscrowEngine.ResolveBoundSale"/> because an item was found bound (K3).</summary>
/// <param name="ContractId">The contract.</param>
/// <param name="BuyerLogin">The buyer.</param>
/// <param name="SellerLogin">The seller.</param>
/// <param name="Currency">The price's currency.</param>
/// <param name="Amount">The buyer's full debit.</param>
/// <param name="ReasonCode">The alert code it was frozen with.</param>
public sealed record EscrowBoundSaleFrozen(string ContractId, string BuyerLogin, string SellerLogin, EscrowCurrency Currency, long Amount, string ReasonCode);
