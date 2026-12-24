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
            utcNow);
        backend.UpsertBatch([new(Feature, monthKey, JsonSerializer.Serialize(entry, JsonOptions), utcNow)], []);
        return true;
    }

    /// <summary>Reads all recorded monthly champions, newest first, with cumulative win counts.</summary>
    /// <param name="showNames">Whether character names may be shown publicly.</param>
    /// <returns>The ordered Hall of Fame rows.</returns>
    public IReadOnlyList<HallOfFameRow> ReadAll(bool showNames)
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

        if (entries.Count == 0)
        {
            return [];
        }

        var winsByName = entries
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        return entries
            .OrderByDescending(e => e.Month, StringComparer.Ordinal)
            .Select(e => new HallOfFameRow(
                e.Month,
                showNames ? e.Name : null,
                e.ClassName,
                e.Level,
                e.MasterLevel,
                e.Resets,
                winsByName.GetValueOrDefault(e.Name, 1)))
            .ToList();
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

    internal static IReadOnlyList<HallOfFameRow> ReadAllSafely(bool showNames)
    {
        try
        {
            return Open().ReadAll(showNames);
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
    public sealed record HallOfFameCandidate(string Name, string ClassName, int Level, int MasterLevel, int Resets);

    /// <summary>Persisted monthly champion record.</summary>
    public sealed record HallOfFameEntry(string Month, string Name, string ClassName, int Level, int MasterLevel, int Resets, DateTime RecordedAtUtc);

    /// <summary>Public Hall of Fame row with cumulative win count.</summary>
    public sealed record HallOfFameRow(string Month, string? Name, string ClassName, int Level, int MasterLevel, int Resets, int Wins);
}
