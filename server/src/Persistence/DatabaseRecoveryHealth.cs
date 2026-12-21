// <copyright file="DatabaseRecoveryHealth.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Records an automatic startup recovery from an interrupted snapshot swap (<c>_old_</c> renamed back to live).</summary>
/// <param name="TargetDatabase">The live database name that was recovered.</param>
/// <param name="RecoveredFromDatabase">The <c>_old_</c> backup database name that was renamed back.</param>
/// <param name="RecoveredAtUtc">The UTC timestamp of recovery.</param>
public sealed record DatabaseCrashRecoveryNotice(
    string TargetDatabase,
    string RecoveredFromDatabase,
    DateTime RecoveredAtUtc);

/// <summary>Records a leftover <c>_old_</c> database copy whose drop failed after a committed snapshot swap.</summary>
/// <param name="TargetDatabase">The live database name that was restored.</param>
/// <param name="BackupDatabase">The leftover <c>_old_</c> database name pending cleanup.</param>
/// <param name="Reason">The failure summary from the drop attempt.</param>
/// <param name="OccurredAtUtc">The UTC timestamp when the drop failed.</param>
public sealed record PendingDatabaseCleanupNotice(
    string TargetDatabase,
    string BackupDatabase,
    string Reason,
    DateTime OccurredAtUtc);

/// <summary>Tracks snapshot swap recovery and pending <c>_old_</c> cleanup notices for Admin Panel alerting.</summary>
public static class DatabaseRecoveryHealth
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, DatabaseCrashRecoveryNotice> CrashRecoveries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, PendingDatabaseCleanupNotice> PendingCleanups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets all recorded startup crash-recovery notices.</summary>
    public static IReadOnlyList<DatabaseCrashRecoveryNotice> CurrentCrashRecoveries
    {
        get
        {
            lock (Sync)
            {
                return CrashRecoveries.Values.ToArray();
            }
        }
    }

    /// <summary>Gets all pending <c>_old_</c> database cleanup notices.</summary>
    public static IReadOnlyList<PendingDatabaseCleanupNotice> CurrentPendingCleanups
    {
        get
        {
            lock (Sync)
            {
                return PendingCleanups.Values.ToArray();
            }
        }
    }

    /// <summary>Records that an interrupted snapshot swap was recovered at startup by renaming <paramref name="recoveredFromDatabase"/> back to <paramref name="targetDatabase"/>.</summary>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <param name="recoveredFromDatabase">The <c>_old_</c> database name.</param>
    public static void RecordCrashRecovery(string targetDatabase, string recoveredFromDatabase)
    {
        if (string.IsNullOrWhiteSpace(targetDatabase) || string.IsNullOrWhiteSpace(recoveredFromDatabase))
        {
            return;
        }

        lock (Sync)
        {
            CrashRecoveries[targetDatabase] = new DatabaseCrashRecoveryNotice(targetDatabase, recoveredFromDatabase, DateTime.UtcNow);
        }
    }

    /// <summary>Records that dropping <paramref name="backupDatabase"/> failed after a committed snapshot swap.</summary>
    /// <param name="targetDatabase">The restored live database name.</param>
    /// <param name="backupDatabase">The leftover <c>_old_</c> database name.</param>
    /// <param name="reason">The failure reason.</param>
    public static void RecordPendingOldDatabaseCleanup(string targetDatabase, string backupDatabase, string reason)
    {
        if (string.IsNullOrWhiteSpace(targetDatabase) || string.IsNullOrWhiteSpace(backupDatabase))
        {
            return;
        }

        lock (Sync)
        {
            PendingCleanups[backupDatabase] = new PendingDatabaseCleanupNotice(
                targetDatabase,
                backupDatabase,
                string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason,
                DateTime.UtcNow);
        }
    }

    /// <summary>Clears a pending <c>_old_</c> cleanup notice after the database copy has been dropped.</summary>
    /// <param name="backupDatabase">The <c>_old_</c> database name.</param>
    public static void ClearPendingOldDatabaseCleanup(string backupDatabase)
    {
        if (string.IsNullOrWhiteSpace(backupDatabase))
        {
            return;
        }

        lock (Sync)
        {
            PendingCleanups.Remove(backupDatabase);
        }
    }

    /// <summary>Clears all recorded recovery and cleanup notices (used by tests).</summary>
    public static void ClearAll()
    {
        lock (Sync)
        {
            CrashRecoveries.Clear();
            PendingCleanups.Clear();
        }
    }
}
