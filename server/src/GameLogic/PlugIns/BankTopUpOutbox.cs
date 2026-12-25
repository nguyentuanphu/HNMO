// <copyright file="BankTopUpOutbox.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// What the Shared Host writes down for a season when a bank transfer arrived: the season reads it as soon as it needs it,
/// at the latest after its next start, so a payment counts also when the season was off. The season remembers by the
/// reference what it has done, so nothing counts twice.
/// </summary>
public static class BankTopUpOutbox
{
    /// <summary>The season of a top-up whose page didn't say one while Season 6.3 is off: the host picks it.</summary>
    public const string UnknownSeason = "?";

    private const int MaxEntries = 20000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Writes an entry down, once for each reference.</summary>
    /// <param name="section"><see cref="HnmoStateOwnership.PaidTopUpsSection"/> or <see cref="HnmoStateOwnership.PaidEscrowSection"/>.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="filePath">The state file; <c>null</c> for the default.</param>
    /// <returns><c>false</c>, when it's there already.</returns>
    public static bool Add(string section, BankPaidEntry entry, string? filePath = null)
    {
        var store = HnmoStateStore.OpenShared(filePath ?? HnmoStateStore.StateFileName)!;
        lock (store.SyncRoot)
        {
            var entries = store.ReadSection<List<BankPaidEntry>>(section, JsonOptions) ?? [];
            if (entries.Any(e => string.Equals(e.Reference, entry.Reference, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            entries.Add(entry);
            if (entries.Count > MaxEntries)
            {
                entries.RemoveRange(0, entries.Count - MaxEntries);
            }

            store.WriteSection(section, entries, JsonOptions);
            return true;
        }
    }

    /// <summary>Reads the entries of a season, the oldest first.</summary>
    /// <param name="section">The section.</param>
    /// <param name="season">The season; <c>null</c> for this program's.</param>
    /// <param name="filePath">The state file; <c>null</c> for the default.</param>
    /// <returns>The entries.</returns>
    public static IReadOnlyList<BankPaidEntry> For(string section, string? season = null, string? filePath = null)
    {
        var store = HnmoStateStore.OpenShared(filePath ?? HnmoStateStore.StateFileName)!;
        lock (store.SyncRoot)
        {
            var wanted = season ?? HnmoSeasonInstance.Current;
            return (store.ReadSection<List<BankPaidEntry>>(section, JsonOptions) ?? [])
                .Where(e => string.Equals(SeasonOf(e.Season), wanted, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    /// <summary>Gets the season of an entry or a top-up; without one it is Season 6.3.</summary>
    /// <param name="season">The season, or empty.</param>
    /// <returns>The season.</returns>
    public static string SeasonOf(string? season) => string.IsNullOrWhiteSpace(season) ? HnmoSeasonInstance.SeasonSix : season;
}
