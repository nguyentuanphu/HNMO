// <copyright file="ClientUpdateState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Crash-recovery state machine stages for client self-updates and pak repairs.
/// </summary>
public enum ClientUpdateState
{
    /// <summary>Update plan created.</summary>
    Planned,

    /// <summary>Downloading payload files with Range resume.</summary>
    Downloading,

    /// <summary>All staged payloads verified against SHA-256 and Ed25519 signature.</summary>
    Verified,

    /// <summary>Backing up overwritten target files and version markers.</summary>
    BackingUp,

    /// <summary>Waiting for helper updater runner after launcher exit.</summary>
    RestartPending,

    /// <summary>Replacing live client files from verified staging directory.</summary>
    Applying,

    /// <summary>All target files and version markers replaced.</summary>
    Applied,

    /// <summary>Transaction succeeded and cleanup completed.</summary>
    Committed,

    /// <summary>Rolling back partially applied files from backup.</summary>
    RollingBack,

    /// <summary>Rollback restored prior client state.</summary>
    RolledBack,

    /// <summary>Update failed before or after rollback.</summary>
    Failed,
}
