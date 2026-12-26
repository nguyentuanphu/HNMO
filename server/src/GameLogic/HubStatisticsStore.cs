// <copyright file="HubStatisticsStore.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;

/// <summary>
/// Keeps the counted numbers of the statistics report in <c>save/statistics/&lt;season&gt;.json</c>. Each season's program
/// writes only its own file; the program which reports reads all of them, so one call to the hub carries every season.
/// Days older than <see cref="KeptDays"/> are dropped.
/// </summary>
public static class HubStatisticsStore
{
    /// <summary>The days kept, today included. The hub refuses older ones.</summary>
    public const int KeptDays = 14;

    private const int KeptStarts = 200;
    private const string DayFormat = "yyyy-MM-dd";

    /// <summary>The seasons in the order of the report.</summary>
    private static readonly string[] Seasons = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

    /// <summary>The numbers of one season.</summary>
    public sealed class SeasonFile
    {
        /// <summary>Gets or sets when the season's program started (UTC), newest last.</summary>
        public List<DateTime> Starts { get; set; } = [];

        /// <summary>Gets or sets the numbers per Sydney day (<c>yyyy-MM-dd</c>).</summary>
        public Dictionary<string, HubStatisticsCount> Days { get; set; } = [];
    }

    /// <summary>Notes that the season's program started.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="season">The season's key.</param>
    /// <param name="nowUtc">The time now.</param>
    public static void NoteStart(string saveDirectory, string season, DateTime nowUtc)
    {
        var file = Read(saveDirectory, season);
        file.Starts.Add(nowUtc);
        if (file.Starts.Count > KeptStarts)
        {
            file.Starts.RemoveRange(0, file.Starts.Count - KeptStarts);
        }

        Write(saveDirectory, season, file, nowUtc);
    }

    /// <summary>Adds what was counted to the season's days.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="season">The season's key.</param>
    /// <param name="counted">The numbers per Sydney day.</param>
    /// <param name="nowUtc">The time now.</param>
    public static void Add(string saveDirectory, string season, IReadOnlyDictionary<DateOnly, HubStatisticsCount> counted, DateTime nowUtc)
    {
        if (counted.Count == 0)
        {
            return;
        }

        var file = Read(saveDirectory, season);
        foreach (var (day, count) in counted)
        {
            var key = day.ToString(DayFormat, CultureInfo.InvariantCulture);
            if (!file.Days.TryGetValue(key, out var kept))
            {
                file.Days.Add(key, kept = new HubStatisticsCount());
            }

            kept.Add(count);
        }

        Write(saveDirectory, season, file, nowUtc);
    }

    /// <summary>Builds the report's seasons: every day from the one of the last report on, because that day wasn't over.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="lastReportUtc">When the hub took the last report; none: all kept days.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The seasons which have numbers; empty: there is nothing to report.</returns>
    public static JsonObject BuildSeasons(string saveDirectory, DateTime? lastReportUtc, DateTime nowUtc)
    {
        var today = HubStatistics.SydneyTimeOf(nowUtc).Day;
        var first = today.AddDays(1 - KeptDays);
        if (lastReportUtc is { } last && HubStatistics.SydneyTimeOf(last).Day is var lastDay && lastDay > first)
        {
            first = lastDay;
        }

        var seasons = new JsonObject();
        foreach (var season in Seasons)
        {
            var days = new JsonObject();
            foreach (var (key, count) in Read(saveDirectory, season).Days.OrderBy(day => day.Key, StringComparer.Ordinal))
            {
                if (!TryDay(key, out var day) || day < first || day > today)
                {
                    continue;
                }

                days[key] = new JsonObject
                {
                    ["hours"] = new JsonArray(count.Hours.Select(hour => (JsonNode?)hour).ToArray()),
                    ["logins"] = count.Logins,
                    ["newCharacters"] = count.NewCharacters,
                    ["folderPeak"] = count.FolderPeak,
                };
            }

            if (days.Count > 0)
            {
                seasons[season] = new JsonObject { ["days"] = days };
            }
        }

        return seasons;
    }

    /// <summary>Counts how often a season's program was started again since the last report.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="season">The season's key.</param>
    /// <param name="lastReportUtc">When the hub took the last report; none: the first start isn't counted.</param>
    /// <returns>The number.</returns>
    public static int CountRestarts(string saveDirectory, string season, DateTime? lastReportUtc)
    {
        var starts = Read(saveDirectory, season).Starts;
        return lastReportUtc is { } last ? starts.Count(start => start > last) : Math.Max(0, starts.Count - 1);
    }

    /// <summary>Reads a season's numbers; a missing or damaged file counts as empty, because only statistics are lost.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="season">The season's key.</param>
    /// <returns>The numbers.</returns>
    internal static SeasonFile Read(string saveDirectory, string season)
    {
        try
        {
            var path = PathOf(saveDirectory, season);
            var file = File.Exists(path) ? JsonSerializer.Deserialize<SeasonFile>(File.ReadAllText(path)) : null;
            if (file is { Days: not null, Starts: not null } && file.Days.Values.All(count => count?.Hours is { Length: 24 }))
            {
                return file;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // empty, see above
        }

        return new SeasonFile();
    }

    private static void Write(string saveDirectory, string season, SeasonFile file, DateTime nowUtc)
    {
        var first = HubStatistics.SydneyTimeOf(nowUtc).Day.AddDays(1 - KeptDays);
        foreach (var key in file.Days.Keys.Where(key => !TryDay(key, out var day) || day < first).ToList())
        {
            file.Days.Remove(key);
        }

        SharedStateFile.Replace(PathOf(saveDirectory, season), JsonSerializer.Serialize(file));
    }

    private static string PathOf(string saveDirectory, string season) => Path.Combine(saveDirectory, "statistics", season + ".json");

    private static bool TryDay(string key, out DateOnly day)
        => DateOnly.TryParseExact(key, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
}
