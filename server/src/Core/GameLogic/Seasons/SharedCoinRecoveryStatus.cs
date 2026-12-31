// <copyright file="SharedCoinRecoveryStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>Holds the latest shared-coin recovery and shutdown save-failure status so the host admin panel can surface operator alerts.</summary>
public static class SharedCoinRecoveryStatus
{
    private const int PreparedTxUnknown = int.MinValue;

    private static readonly ConcurrentDictionary<string, SharedCoinRecoverySnapshot> Snapshots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> ShutdownFailures = new(StringComparer.OrdinalIgnoreCase);
    private static int _maxPreparedTransactions = PreparedTxUnknown;

    /// <summary>Gets the highest number of waiting prepared transactions belonging to other realms reported across all realms.</summary>
    public static int WaitingFromOtherRealmsCount
        => Snapshots.IsEmpty ? 0 : Snapshots.Values.Max(static x => x.OtherRealmFoundCount);

    /// <summary>Gets the last observed PostgreSQL <c>max_prepared_transactions</c> value, or <c>null</c> if not yet checked.</summary>
    public static int? MaxPreparedTransactions
    {
        get
        {
            var value = Volatile.Read(ref _maxPreparedTransactions);
            return value == PreparedTxUnknown ? null : value;
        }
    }

    /// <summary>Gets a value indicating whether PostgreSQL reported <c>max_prepared_transactions = 0</c>.</summary>
    public static bool IsPreparedTransactionsDisabled => Volatile.Read(ref _maxPreparedTransactions) == 0;

    /// <summary>Records the latest recovery pass report for <paramref name="realmId"/>.</summary>
    /// <param name="realmId">The realm identifier.</param>
    /// <param name="report">The recovery report.</param>
    /// <param name="recordedAtUtc">The UTC timestamp of the pass.</param>
    public static void Record(string realmId, SharedCoinRecoveryReport report, DateTime recordedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(realmId) || !report.LockAcquired)
        {
            return;
        }

        Snapshots[realmId.Trim()] = new SharedCoinRecoverySnapshot(
            realmId.Trim(),
            report.FoundCount,
            report.OtherRealmFoundCount,
            report.IndeterminateCount,
            recordedAtUtc.ToUniversalTime());
    }

    /// <summary>Records the result of checking PostgreSQL <c>max_prepared_transactions</c>.</summary>
    /// <param name="maxPreparedTransactions">The parsed value, or <c>null</c> if unavailable.</param>
    public static void RecordPreparedTransactionsCheck(int? maxPreparedTransactions)
        => Volatile.Write(ref _maxPreparedTransactions, maxPreparedTransactions ?? PreparedTxUnknown);

    /// <summary>Records player names whose final save failed or was skipped during shutdown of <paramref name="serverName"/>.</summary>
    /// <param name="serverName">The game server identifier or description.</param>
    /// <param name="failedPlayers">The names of affected players.</param>
    public static void RecordShutdownFailures(string serverName, IReadOnlyList<string> failedPlayers)
    {
        if (string.IsNullOrWhiteSpace(serverName))
        {
            return;
        }

        var key = serverName.Trim();
        if (failedPlayers.Count == 0)
        {
            ShutdownFailures.TryRemove(key, out _);
            return;
        }

        ShutdownFailures[key] = [.. failedPlayers];
    }

    /// <summary>Gets all recorded realm recovery snapshots ordered by realm identifier.</summary>
    /// <returns>The ordered snapshots.</returns>
    public static IReadOnlyList<SharedCoinRecoverySnapshot> GetSnapshots()
        => [.. Snapshots.Values.OrderBy(static x => x.RealmId, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Gets all recorded shutdown save failures ordered by server name.</summary>
    /// <returns>Server names paired with their affected players.</returns>
    public static IReadOnlyList<(string ServerName, IReadOnlyList<string> FailedPlayers)> GetShutdownFailures()
        => [.. ShutdownFailures.OrderBy(static x => x.Key, StringComparer.OrdinalIgnoreCase).Select(static x => (x.Key, x.Value))];

    /// <summary>Builds localized English and Vietnamese warning text when PostgreSQL has <c>max_prepared_transactions = 0</c>.</summary>
    /// <returns>The EN/VI messages when disabled; otherwise <c>null</c>.</returns>
    public static (string TextEn, string TextVi)? BuildPreparedTransactionsWarning()
    {
        if (!IsPreparedTransactionsDisabled)
        {
            return null;
        }

        return (
            "PostgreSQL two-phase commit is disabled (max_prepared_transactions = 0). Cross-database shared-coin saves cannot recover safely until max_prepared_transactions is set above 0 and PostgreSQL is restarted.",
            "Giao dịch hai pha của PostgreSQL đang bị tắt (max_prepared_transactions = 0). Lưu xu dùng chung giữa các cơ sở dữ liệu không thể khôi phục an toàn cho đến khi đặt max_prepared_transactions lớn hơn 0 và khởi động lại PostgreSQL.");
    }

    /// <summary>Builds localized English and Vietnamese warning text when another season has waiting prepared transactions.</summary>
    /// <returns>The EN/VI messages when waiting other-realm transactions exist; otherwise <c>null</c>.</returns>
    public static (string TextEn, string TextVi)? BuildOtherRealmWarning()
    {
        var count = WaitingFromOtherRealmsCount;
        if (count <= 0)
        {
            return null;
        }

        return (
            $"Waiting prepared transactions from another season: {count} (left untouched for that season to settle).",
            $"Giao dịch đang chờ từ máy chủ mùa khác: {count} (được giữ nguyên để mùa đó tự xử lý).");
    }

    /// <summary>Builds localized English and Vietnamese warning text when one or more players failed to save during shutdown.</summary>
    /// <returns>The EN/VI messages when shutdown save failures exist; otherwise <c>null</c>.</returns>
    public static (string TextEn, string TextVi)? BuildShutdownFailureWarning()
    {
        var entries = GetShutdownFailures();
        if (entries.Count == 0)
        {
            return null;
        }

        var detail = string.Join("; ", entries.Select(static e => $"{e.ServerName}: {string.Join(", ", e.FailedPlayers)}"));
        var total = entries.Sum(static e => e.FailedPlayers.Count);
        return (
            $"Shutdown completed with {total} player save failure(s): {detail}",
            $"Quá trình tắt máy chủ có {total} lỗi lưu dữ liệu người chơi: {detail}");
    }

    /// <summary>Clears all recorded status entries (used by tests).</summary>
    public static void ResetForTests()
    {
        Snapshots.Clear();
        ShutdownFailures.Clear();
        Volatile.Write(ref _maxPreparedTransactions, PreparedTxUnknown);
    }
}
