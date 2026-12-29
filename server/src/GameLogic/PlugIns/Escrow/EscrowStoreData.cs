// <copyright file="EscrowStoreData.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;

/// <summary>
/// Serialized root state of <see cref="EscrowStore"/> (<c>escrow</c> section).
/// </summary>
public sealed class EscrowStoreData
{
    /// <summary>Gets or sets the payments from the Shared Host which were carried out (<see cref="EscrowHostPayments"/>).</summary>
    public List<string> CarriedOutHostPayments { get; set; } = [];

    /// <summary>Gets or sets all escrow contracts (open and historical).</summary>
    public List<EscrowContract> Contracts { get; set; } = [];

    /// <summary>Gets or sets pending owed item/Zen/Jewel deliveries.</summary>
    public List<EscrowOwedDelivery> OwedDeliveries { get; set; } = [];

    /// <summary>Gets or sets per-account trade reputation records keyed by login.</summary>
    public Dictionary<string, EscrowReputationEntry> Reputations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets active post-escrow item trade cooldown locks.</summary>
    public List<EscrowTradeCooldownEntry> ItemTradeCooldowns { get; set; } = [];

    /// <summary>Gets or sets collected host fee records (newest first).</summary>
    public List<EscrowFeeLedgerEntry> FeeLedger { get; set; } = [];

    /// <summary>Gets or sets consumed signed webhook nonces for replay protection.</summary>
    public List<EscrowWebhookNonceEntry> UsedWebhookNonces { get; set; } = [];

    /// <summary>Gets or sets Trade Credit per-account balances and proceed lots keyed by login.</summary>
    public Dictionary<string, TradeCreditAccountState> TradeCreditAccounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets Trade Credit double-entry ledger entries (newest first).</summary>
    public List<TradeCreditLedgerEntry> TradeCreditLedger { get; set; } = [];

    /// <summary>Gets or sets Trade Credit cash-out payout queue.</summary>
    public List<TradeCreditCashOutRequest> TradeCreditCashOuts { get; set; } = [];

    /// <summary>Gets or sets latest Trade Credit circulation reconciliation report.</summary>
    public TradeCreditReconciliationReport? LastTradeCreditReconciliation { get; set; }

    /// <summary>Gets or sets a value indicating whether cumulative Trade Credit totals have been seeded from historical ledger entries.</summary>
    public bool TradeCreditTotalsInitialized { get; set; }

    /// <summary>Gets or sets cumulative Trade Credit units topped up across all time (unaffected by FIFO ledger pruning).</summary>
    public long TradeCreditTotalTopUpUnits { get; set; }

    /// <summary>Gets or sets cumulative Trade Credit units converted one-way into coins.</summary>
    public long TradeCreditTotalConvertedToCoinsUnits { get; set; }

    /// <summary>Gets or sets cumulative Trade Credit units paid out via cash-out requests.</summary>
    public long TradeCreditTotalCashOutPaidUnits { get; set; }

    /// <summary>Gets or sets cumulative Trade Credit fee units collected.</summary>
    public long TradeCreditTotalFeeUnits { get; set; }

    /// <summary>Gets or sets consumed Trade Credit top-up payment references for idempotency.</summary>
    public HashSet<string> ProcessedTradeCreditTopUpReferences { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets a value indicating whether cumulative fee totals have been seeded from <see cref="FeeLedger"/>.</summary>
    public bool FeeTotalsInitialized { get; set; }

    /// <summary>Gets or sets cumulative host fee totals keyed by currency across all time.</summary>
    public Dictionary<string, long> CumulativeFeeTotals { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets held items found bound with nobody to give them back to (K3: no holder recorded, entries made
    /// before). They block nothing; an admin returns them to the account which held them (escrow admin page).
    /// </summary>
    public List<EscrowOwedDelivery> StuckBoundItems { get; set; } = [];

    /// <summary>
    /// Gets or sets the deliveries of paid sales frozen because an item was bound and the sale couldn't be undone inside
    /// escrow (K3): the buyer's goods and the seller's unclaimed payout, kept as they are for an admin.
    /// </summary>
    public List<EscrowOwedDelivery> FrozenBoundDeliveries { get; set; } = [];

    /// <summary>Gets or sets the payments of buyers which are being taken, see <see cref="EscrowPayments"/>.</summary>
    public List<EscrowPendingPayment> PendingPayments { get; set; } = [];
}
