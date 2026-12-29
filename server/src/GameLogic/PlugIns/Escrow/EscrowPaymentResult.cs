// <copyright file="EscrowPaymentResult.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>What became of a payment.</summary>
internal enum EscrowPaymentResult
{
    /// <summary>It was taken and is saved in the database, now or before.</summary>
    Paid,

    /// <summary>Nothing was taken.</summary>
    NotPaid,

    /// <summary>Nobody could read whether it was saved; it is settled at the next login of the buyer.</summary>
    Unknown,
}
