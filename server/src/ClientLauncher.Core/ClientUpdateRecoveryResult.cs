// <copyright file="ClientUpdateRecoveryResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Result of startup update-journal inspection and recovery.
/// </summary>
/// <param name="State">Recovered or active transaction state.</param>
/// <param name="RecoveryRequired">Whether rollback or cleanup was executed.</param>
/// <param name="WasRolledBack">Whether prior files were restored from backup.</param>
/// <param name="ErrorMessage">Optional failure summary.</param>
public sealed record ClientUpdateRecoveryResult(
    ClientUpdateState State,
    bool RecoveryRequired,
    bool WasRolledBack,
    string? ErrorMessage = null);
