// <copyright file="EscrowAccountView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Authenticated account-scoped escrow view (max 60 contracts, 100 ledger entries, 50 payout requests).</summary>
public sealed record EscrowAccountView
{
    /// <summary>Maximum number of contracts returned in an account view.</summary>
    public const int MaxContracts = 60;

    /// <summary>Maximum number of trade-credit ledger entries returned in an account view.</summary>
    public const int MaxLedgerEntries = 100;

    /// <summary>Maximum number of payout requests returned in an account view.</summary>
    public const int MaxPayoutRequests = 50;

    /// <summary>Gets the viewer's own login name.</summary>
    public string ViewerLogin { get; init; } = string.Empty;

    /// <summary>Gets the viewer's contracts ordered newest first (max 60).</summary>
    public IReadOnlyList<EscrowAccountContractView> Contracts { get; init; } = [];

    /// <summary>Gets the viewer's owed deliveries waiting to be claimed in game.</summary>
    public IReadOnlyList<EscrowOwedDelivery> OwedDeliveries { get; init; } = [];

    /// <summary>Gets the viewer's reputation summary.</summary>
    public EscrowReputationEntry Reputation { get; init; } = new();

    /// <summary>Gets the viewer's trade-credit ledger entries (max 100).</summary>
    public IReadOnlyList<EscrowTradeCreditEntry> TradeCreditLedger { get; init; } = [];

    /// <summary>Gets the viewer's payout requests (max 50).</summary>
    public IReadOnlyList<EscrowPayoutRequest> PayoutRequests { get; init; } = [];
}
