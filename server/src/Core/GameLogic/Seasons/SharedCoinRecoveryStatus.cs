// <copyright file="SharedCoinRecoveryStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Collections.Concurrent;

/// <summary>Holds the latest shared-coin recovery status per realm so the host admin panel can surface waiting transactions from other seasons.</summary>
public static class SharedCoinRecoveryStatus
{
    private static readonly ConcurrentDictionary<string, SharedCoinRecoverySnapshot> Snapshots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the highest number of waiting prepared transactions belonging to other realms reported across all realms.</summary>
    public static int WaitingFromOtherRealmsCount
        => Snapshots.IsEmpty ? 0 : Snapshots.Values.Max(static x => x.OtherRealmFoundCount);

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

    /// <summary>Gets all recorded realm recovery snapshots ordered by realm identifier.</summary>
    /// <returns>The ordered snapshots.</returns>
    public static IReadOnlyList<SharedCoinRecoverySnapshot> GetSnapshots()
        => [.. Snapshots.Values.OrderBy(static x => x.RealmId, StringComparer.OrdinalIgnoreCase)];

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

    /// <summary>Clears all recorded snapshots (used by tests).</summary>
    public static void ResetForTests() => Snapshots.Clear();
}
