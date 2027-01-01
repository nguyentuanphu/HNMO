// <copyright file="EscrowPublicBrowseView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Public browse snapshot returned by escrow read-only web endpoints (never cached; up to 100 open non-targeted contracts).</summary>
public sealed record EscrowPublicBrowseView
{
    /// <summary>Gets the maximum number of open non-targeted contracts returned.</summary>
    public const int MaxContracts = 100;

    /// <summary>Gets a value indicating whether escrow is enabled.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets the fee percentage (0..25).</summary>
    public double FeePercent { get; init; }

    /// <summary>Gets the minimum fee applied when percentage &gt; 0.</summary>
    public long MinFee { get; init; }

    /// <summary>Gets the optional maximum fee cap (0 = uncapped).</summary>
    public long MaxFee { get; init; }

    /// <summary>Gets the fee payer policy name.</summary>
    public string FeePayer { get; init; } = string.Empty;

    /// <summary>Gets the allowed currencies.</summary>
    public IReadOnlyList<string> AllowedCurrencies { get; init; } = [];

    /// <summary>Gets the post-completion trade/escrow holding cooldown in hours.</summary>
    public int CooldownHours { get; init; }

    /// <summary>Gets a value indicating whether direct real-money transfer is active (requires enabled + compliance ack).</summary>
    public bool DirectVndActive { get; init; }

    /// <summary>Gets a value indicating whether host-mediated real-money transfer is active (requires enabled + compliance ack).</summary>
    public bool HostVndActive { get; init; }

    /// <summary>Gets a value indicating whether convertible trade credit is active (requires enabled + compliance ack).</summary>
    public bool TradeCreditActive { get; init; }

    /// <summary>Gets aggregate fee totals across completed/released contracts.</summary>
    public long AggregateFees { get; init; }

    /// <summary>Gets the open non-targeted contracts ordered newest first (max 100).</summary>
    public IReadOnlyList<EscrowPublicContractView> Contracts { get; init; } = [];
}
