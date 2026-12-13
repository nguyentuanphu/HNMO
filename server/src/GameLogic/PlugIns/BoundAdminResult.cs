// <copyright file="BoundAdminResult.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>K3: what an admin action on a frozen bound sale did (market and escrow admin pages).</summary>
public enum BoundAdminResult
{
    /// <summary>Done.</summary>
    Done,

    /// <summary>The alert, or what it froze, isn't there (gone, or never frozen).</summary>
    NotFound,

    /// <summary>Done before: nothing is left to return or release, or it is settled already.</summary>
    AlreadyDone,

    /// <summary>Refused: that account got the other half already (the payout, or the goods), and never gets both.</summary>
    WouldGetBoth,

    /// <summary>Refused: no account to give it to.</summary>
    NoRecipient,

    /// <summary>
    /// Refused while the alert is open: that account has the payout by its own claim (or the coins at the accept). Settle
    /// the money by hand and mark the alert settled first.
    /// </summary>
    ClaimedByThem,
}
