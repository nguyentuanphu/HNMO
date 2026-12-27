// <copyright file="BankTopUpPendingStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Lifecycle status of a pending bank top-up intent.</summary>
public enum BankTopUpPendingStatus
{
    /// <summary>Waiting for transfer matching or administrator approval.</summary>
    Pending = 0,

    /// <summary>Terminal status after coins have been credited to the account.</summary>
    Credited = 1,

    /// <summary>Rejected by an administrator (can still transition to <see cref="Credited"/> if a delayed webhook arrives).</summary>
    Rejected = 2,

    /// <summary>Expired past the 24-hour pending lifetime.</summary>
    Expired = 3,
}
