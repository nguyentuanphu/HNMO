// <copyright file="MarketPendingCoinClaim.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Durable coin claim record tracking Claiming/Paid state for crash recovery.</summary>
public sealed class MarketPendingCoinClaim
{
    /// <summary>Gets or sets the unique claim/receipt reference identifier.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the account login name claiming the coins.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the WCoinC amount being claimed.</summary>
    public long WCoinC { get; set; }

    /// <summary>Gets or sets the WCoinP amount being claimed.</summary>
    public long WCoinP { get; set; }

    /// <summary>Gets or sets the GoblinPoints amount being claimed.</summary>
    public long GoblinPoints { get; set; }

    /// <summary>Gets or sets a value indicating whether the claim is currently in flight.</summary>
    public bool Claiming { get; set; }

    /// <summary>Gets or sets a value indicating whether the durable payment receipt confirmed this claim was paid.</summary>
    public bool Paid { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
