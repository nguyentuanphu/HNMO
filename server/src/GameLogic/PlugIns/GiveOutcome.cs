// <copyright file="GiveOutcome.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>K3 (MF-D): how the give of a delivery or payout ended.</summary>
public enum GiveOutcome
{
    /// <summary>It was given (now, or before by its receipt).</summary>
    Given,

    /// <summary>It is certain nothing was given (no room, refused before anything was saved).</summary>
    NotGiven,

    /// <summary>
    /// Not known: the commit lost its answer, an error came after the give, or the account's operations wait. The mark
    /// of the claim stays, so the payout counts as claimed until a later claim settles it by its receipt.
    /// </summary>
    Unknown,
}
