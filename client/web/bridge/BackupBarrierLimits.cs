// <copyright file="BackupBarrierLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;

namespace HNMO.Web;

/// <summary>
/// How long a backup may hold the shared coins. Players' coin changes give up after five seconds, so everything that
/// holds them together stays below that, even when the launcher freezes in the middle.
/// </summary>
internal sealed record BackupBarrierLimits
{
    /// <summary>Gets the longest wait for each table; coin changes that start meanwhile wait behind it.</summary>
    public TimeSpan LockWait { get; init; } = TimeSpan.FromMilliseconds(800);

    /// <summary>Gets the longest time all databases together may take to fix their state.</summary>
    public TimeSpan SnapshotWait { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Gets the time after which PostgreSQL itself ends the hold of a launcher which doesn't answer.</summary>
    public TimeSpan IdleLimit { get; init; } = TimeSpan.FromMilliseconds(3000);

    /// <summary>Gets the pause between two attempts, in which waiting coin changes go through.</summary>
    public TimeSpan RetryPause { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Gets the time after which no new attempt starts and the backup is made without the hold.</summary>
    public TimeSpan Total { get; init; } = TimeSpan.FromSeconds(15);
}
