// <copyright file="WebsiteHallOfFameStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;

/// <summary>
/// Persists the monthly #1 champion on the first snapshot of each Sydney calendar month,
/// kept permanently so the website Hall of Fame shows historical champions and total win counts.
/// </summary>
/// <param name="backend">The host's row backend.</param>
public sealed class WebsiteHallOfFameStore(IHnmoPlayerStateRowBackend backend)
{
    private const string Feature = "websiteHallOfFame.month";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Opens the Hall of Fame store using the host's shared state backend.</summary>
    /// <returns>The store.</returns>
    internal static WebsiteHallOfFameStore Open() => new(HnmoPlayerStateRowStoreRegistry.GetBackend(
        HnmoStateStore.ResolveStateFilePath(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName))!));

    /// <summary>Gets the Sydney calendar month key (<c>yyyy-MM</c>) for <paramref name="utcNow"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <returns>The month key.</returns>
    public static string GetMonthKey(DateTime utcNow)
    {
        var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var sydney = TimeZoneInfo.ConvertTimeFromUtc(utc, ResolveSydneyTimeZone());
        return sydney.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Records <paramref name="candidate"/> as the champion for the current Sydney month if no
    /// champion has been recorded for that month yet. Existing months are never overwritten.
    /// </summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="candidate">The top eligible character, if any.</param>
    /// <returns><c>true</c> if a new monthly record was written; otherwise <c>false</c>.</returns>
    public bool TryRecordMonth(DateTime utcNow, HallOfFameCandidate? candidate)
    {
        if (candidate is null || string.IsNullOrWhiteSpace(candidate.Name))
        {
            return false;
        }

        var monthKey = GetMonthKey(utcNow);
        if (backend is IHnmoPlayerStateRowQueryBackend exact)
        {
            if (exact.FindRow(Feature, monthKey) is not null)
            {
                return false;
            }
        }
        else if (backend.LoadAll(Feature).Any(row => string.Equals(row.ScopeId, monthKey, StringComparison.Ordinal)))
        {
            return false;
        }

        var entry = new HallOfFameEntry(
            monthKey,
            candidate.Name,
            candidate.ClassName,
            candidate.Level,
            candidate.MasterLevel,
            candidate.Resets,
            utcNow,
            candidate.CharacterId);
        backend.UpsertBatch([new(Feature, monthKey, JsonSerializer.Serialize(entry, JsonOptions), utcNow)], []);
        return true;
    }

    /// <summary>Reads all recorded monthly champions, newest first, with cumulative win counts.</summary>
    /// <param name="showNames">Whether character names may be shown publicly.</param>
    /// <param name="currentNamesById">Optional map of character ID to current character name after renames.</param>
    /// <param name="isNameVisible">Optional per-character visibility filter (for example, privacy opt-out).</param>
    /// <returns>The ordered Hall of Fame rows.</returns>
    public IReadOnlyList<HallOfFameRow> ReadAll(
        bool showNames,
        IReadOnlyDictionary<Guid, string>? currentNamesById = null,
        Func<string, bool>? isNameVisible = null)
    {
        var entries = this.ReadEntries();
        if (entries.Count == 0)
        {
            return [];
        }

        var resolved = entries
            .Select(e => (
                Entry: e,
                CurrentName: e.CharacterId is { } id && currentNamesById is not null && currentNamesById.TryGetValue(id, out var currentName)
                    ? currentName
                    : e.Name))
            .ToList();

        var winsByName = resolved
            .GroupBy(x => x.CurrentName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        return resolved
            .OrderByDescending(x => x.Entry.Month, StringComparer.Ordinal)
            .Select(x => new HallOfFameRow(
                x.Entry.Month,
                showNames && (isNameVisible is null || isNameVisible(x.CurrentName)) ? x.CurrentName : null,
                x.Entry.ClassName,
                x.Entry.Level,
                x.Entry.MasterLevel,
                x.Entry.Resets,
                winsByName.GetValueOrDefault(x.CurrentName, 1)))
            .ToList();
    }

    /// <summary>Reads all stored monthly champion entries.</summary>
    /// <returns>The stored entries.</returns>
    public IReadOnlyList<HallOfFameEntry> ReadEntries()
    {
        var entries = new List<HallOfFameEntry>();
        foreach (var row in backend.LoadAll(Feature))
        {
            if (string.IsNullOrWhiteSpace(row.PayloadJson))
            {
                continue;
            }

            try
            {
                if (JsonSerializer.Deserialize<HallOfFameEntry>(row.PayloadJson, JsonOptions) is { Name.Length: > 0 } entry)
                {
                    entries.Add(entry);
                }
            }
            catch (JsonException)
            {
                // Ignore malformed historical rows without breaking the website feed.
            }
        }

        return entries;
    }

    internal static void TryRecordCurrentMonthSafely(DateTime utcNow, HallOfFameCandidate candidate)
    {
        try
        {
            Open().TryRecordMonth(utcNow, candidate);
        }
        catch
        {
            // Keep public details resilient if the state store is read-only.
        }
    }

    internal static IReadOnlyList<HallOfFameEntry> ReadEntriesSafely()
    {
        try
        {
            return Open().ReadEntries();
        }
        catch
        {
            return [];
        }
    }

    internal static IReadOnlyList<HallOfFameRow> ReadAllSafely(
        bool showNames,
        IReadOnlyDictionary<Guid, string>? currentNamesById = null,
        Func<string, bool>? isNameVisible = null)
    {
        try
        {
            return Open().ReadAll(showNames, currentNamesById, isNameVisible);
        }
        catch
        {
            return [];
        }
    }

    private static TimeZoneInfo ResolveSydneyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("AUS Eastern Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }

    /// <summary>Candidate champion for a monthly Hall of Fame snapshot.</summary>
    public sealed record HallOfFameCandidate(string Name, string ClassName, int Level, int MasterLevel, int Resets, Guid? CharacterId = null);

    /// <summary>Persisted monthly champion record.</summary>
    public sealed record HallOfFameEntry(string Month, string Name, string ClassName, int Level, int MasterLevel, int Resets, DateTime RecordedAtUtc, Guid? CharacterId = null);

    /// <summary>Public Hall of Fame row with cumulative win count.</summary>
    public sealed record HallOfFameRow(string Month, string? Name, string ClassName, int Level, int MasterLevel, int Resets, int Wins);
}
