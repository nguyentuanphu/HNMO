// <copyright file="SharedCoinCommitOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

/// <summary>The outcome of a coordinated two-phase shared-coin save.</summary>
public enum SharedCoinCommitOutcome
{
    /// <summary>No coins changed since the last known baseline, so only a normal local save ran.</summary>
    NoCoinChange = 0,

    /// <summary>Both the local receipt and the canonical prepared transaction committed.</summary>
    Committed = 1,

    /// <summary>The local operation was already committed before, so the redundant prepared transaction was rolled back.</summary>
    AlreadyCommitted = 2,

    /// <summary>The change was refused or conflicted safely before or at local save, leaving nothing committed.</summary>
    Refused = 3,

    /// <summary>Local or canonical commit status could not be confirmed; player saves were blocked and recovery will settle it.</summary>
    Indeterminate = 4,
}
