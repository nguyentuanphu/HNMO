// <copyright file="SharedCoinRecoveryReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

/// <summary>Summary of one recovery pass for dangling two-phase shared-coin transactions.</summary>
/// <param name="LockAcquired">Whether the realm recovery lock was acquired (always <c>false</c> when another recovery holds it).</param>
/// <param name="FoundCount">The number of prepared transactions listed for the realm.</param>
/// <param name="CommittedCount">The number committed because a local <c>AssetOperation</c> receipt existed.</param>
/// <param name="RolledBackCount">The number rolled back because no local <c>AssetOperation</c> receipt existed.</param>
/// <param name="SkippedActiveCount">The number skipped because their operation lock was still held or their GID belonged elsewhere.</param>
/// <param name="IndeterminateCount">The number left prepared because the local database could not be checked or settlement failed.</param>
/// <param name="OtherRealmFoundCount">The number of open prepared transactions belonging to other realms detected and left untouched.</param>
public readonly record struct SharedCoinRecoveryReport(
    bool LockAcquired,
    int FoundCount,
    int CommittedCount,
    int RolledBackCount,
    int SkippedActiveCount,
    int IndeterminateCount,
    int OtherRealmFoundCount)
{
    /// <summary>Initializes a new instance of the <see cref="SharedCoinRecoveryReport"/> struct with zero other-realm transactions.</summary>
    /// <param name="lockAcquired">Whether the realm recovery lock was acquired.</param>
    /// <param name="foundCount">The number of prepared transactions listed for the realm.</param>
    /// <param name="committedCount">The number committed because a local receipt existed.</param>
    /// <param name="rolledBackCount">The number rolled back because no local receipt existed.</param>
    /// <param name="skippedActiveCount">The number skipped because their lock was still held or GID belonged elsewhere.</param>
    /// <param name="indeterminateCount">The number left prepared because settlement failed or could not be verified.</param>
    public SharedCoinRecoveryReport(
        bool lockAcquired,
        int foundCount,
        int committedCount,
        int rolledBackCount,
        int skippedActiveCount,
        int indeterminateCount)
        : this(lockAcquired, foundCount, committedCount, rolledBackCount, skippedActiveCount, indeterminateCount, 0)
    {
    }
}
