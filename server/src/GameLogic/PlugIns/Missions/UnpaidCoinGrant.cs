// <copyright file="UnpaidCoinGrant.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Missions;

/// <summary>A coin grant which couldn't be saved and is tried again.</summary>
public sealed class UnpaidCoinGrant
{
    /// <summary>Gets or sets the account.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the kind of coin.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the amount.</summary>
    public int Amount { get; set; }

    /// <summary>Gets or sets the reason in the coins history.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the reference, by which the grant counts once.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>Gets or sets the name in the coins history's "granted by" column.</summary>
    public string GrantedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets when it was written down (UTC).</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>Gets or sets when it is tried next (UTC).</summary>
    public DateTime NextAttemptUtc { get; set; }

    /// <summary>Gets or sets how often it was tried again.</summary>
    public int Attempts { get; set; }

    /// <summary>Gets or sets a value indicating whether the account wasn't there at the last attempt.</summary>
    public bool IsWithoutAccount { get; set; }

    /// <summary>Gets the grant.</summary>
    /// <returns>The grant.</returns>
    public CoinGrant ToGrant() => new(this.LoginName, this.CoinType, this.Amount, this.Reason, this.Reference);
}
