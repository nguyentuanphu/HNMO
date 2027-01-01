// <copyright file="ArenaRanking.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.Globalization;
using HNMO.Interfaces;

/// <summary>
/// The HNMO Arena's ranked 1v1 (pure, no game): Elo ratings, the Sydney week, the results and the leaderboards.
/// </summary>
public static class ArenaRanking
{
    /// <summary>The rating every account starts with.</summary>
    public const int StartRating = 1000;

    /// <summary>How much one duel can move a rating (Elo's K).</summary>
    public const int K = 32;

    private static readonly TimeZoneInfo Sydney = ResolveSydney();

    /// <summary>Gets Sydney's time zone (the Arena's schedules and days).</summary>
    public static TimeZoneInfo SydneyTime => Sydney;

    /// <summary>The new ratings after a duel (Elo).</summary>
    /// <param name="winner">The winner's rating.</param>
    /// <param name="loser">The loser's rating.</param>
    /// <returns>Both new ratings.</returns>
    public static (int Winner, int Loser) Rate(int winner, int loser)
    {
        var expected = 1.0 / (1.0 + Math.Pow(10, (loser - winner) / 400.0));
        var change = Math.Max(1, (int)Math.Round(K * (1 - expected), MidpointRounding.AwayFromZero));
        return (winner + change, Math.Max(0, loser - change));
    }

    /// <summary>The ISO week of a time (e.g. "2026-W47"; weeks start on Monday in <paramref name="timeZone"/>, defaulting to Sydney).</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>The week key.</returns>
    public static string WeekKey(DateTime utc, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? Sydney;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return $"{ISOWeek.GetYear(local)}-W{ISOWeek.GetWeekOfYear(local):00}";
    }

    /// <summary>
    /// Returns the immediately preceding ISO week key in <paramref name="timeZone"/> by subtracting 7 local calendar
    /// days (DST-safe even at Monday 00:00–00:59 after a 23-hour spring-forward or 25-hour fall-back day).
    /// </summary>
    /// <param name="utc">The time (UTC).</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>The previous week key.</returns>
    public static string PreviousWeekKey(DateTime utc, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? Sydney;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var prevDate = local.Date.AddDays(-7);
        return $"{ISOWeek.GetYear(prevDate)}-W{ISOWeek.GetWeekOfYear(prevDate):00}";
    }

    /// <summary>The local calendar day of a time, e.g. "2026-11-20" (defaults to Sydney).</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>The day.</returns>
    public static string DayKey(DateTime utc, TimeZoneInfo? timeZone = null) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), timeZone ?? Sydney).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The Sydney day of a time, e.g. "2026-11-20" (the daily points cap counts these).</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>The day.</returns>
    public static string SydneyDay(DateTime utc) => DayKey(utc, Sydney);

    /// <summary>The widest rating gap two queued players are matched over: 100, and 50 more for every 10 s waited.</summary>
    /// <param name="waited">How long the one waiting longer has waited.</param>
    /// <returns>The gap.</returns>
    public static int MatchGap(TimeSpan waited) => (int)Math.Min(1000, 100 + (50 * Math.Floor(Math.Max(0, waited.TotalSeconds) / 10)));

    /// <summary>Records a duel's result for both accounts.</summary>
    /// <param name="data">The stored data (changed).</param>
    /// <param name="winner">The winner (login, character, class).</param>
    /// <param name="loser">The loser (login, character, class).</param>
    /// <param name="utcNow">The time.</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>Both records after the duel.</returns>
    public static (ArenaPlayerRecord Winner, ArenaPlayerRecord Loser) Record(
        ArenaStoreData data,
        (string Login, string Character, string ClassName) winner,
        (string Login, string Character, string ClassName) loser,
        DateTime utcNow,
        TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var week = WeekKey(utcNow, timeZone);
        var w = Get(data, winner.Login, week);
        var l = Get(data, loser.Login, week);
        (w.Rating, l.Rating) = Rate(w.Rating, l.Rating);
        w.Wins++;
        w.WeekWins++;
        l.Losses++;
        l.WeekLosses++;
        (w.CharacterName, w.ClassName, w.LastMatchUtc) = (winner.Character, winner.ClassName, utcNow);
        (l.CharacterName, l.ClassName, l.LastMatchUtc) = (loser.Character, loser.ClassName, utcNow);
        return (w, l);
    }

    /// <summary>The record of an account, as it stands (a new one isn't stored).</summary>
    /// <param name="data">The stored data.</param>
    /// <param name="login">The login name.</param>
    /// <param name="utcNow">The time (the week's counts of an older week read as 0).</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>The record.</returns>
    public static ArenaPlayerRecord Of(ArenaStoreData data, string login, DateTime utcNow, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var week = WeekKey(utcNow, timeZone);
        if (!data.Players.TryGetValue(login.ToLowerInvariant(), out var record))
        {
            return new ArenaPlayerRecord { Login = login, WeekKey = week };
        }

        return record.WeekKey == week ? record : new ArenaPlayerRecord
        {
            Login = record.Login, CharacterName = record.CharacterName, ClassName = record.ClassName, Rating = record.Rating,
            Wins = record.Wins, Losses = record.Losses, WeekKey = week, LastMatchUtc = record.LastMatchUtc,
        };
    }

    /// <summary>The leaderboards: all time by rating, this week by wins (then rating).</summary>
    /// <param name="data">The stored data.</param>
    /// <param name="utcNow">The time.</param>
    /// <param name="count">How many of each.</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>Both lists.</returns>
    public static (IReadOnlyList<ArenaPlayerRecord> AllTime, IReadOnlyList<ArenaPlayerRecord> Week) Leaderboards(ArenaStoreData data, DateTime utcNow, int count = 20, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var played = data.Players.Values.Where(p => p.Wins + p.Losses > 0).ToList();
        var allTime = played.OrderByDescending(p => p.Rating).ThenByDescending(p => p.Wins).ThenBy(p => p.CharacterName, StringComparer.Ordinal).Take(count).ToList();
        var week = WeekKey(utcNow, timeZone);
        var thisWeek = played.Where(p => p.WeekKey == week && p.WeekWins + p.WeekLosses > 0)
            .OrderByDescending(p => p.WeekWins).ThenByDescending(p => p.Rating).ThenBy(p => p.CharacterName, StringComparer.Ordinal).Take(count).ToList();
        return (allTime, thisWeek);
    }

    /// <summary>Summarizes the week's stored Arena matches (from Monday 00:00 in <paramref name="timeZone"/>) without player names.</summary>
    /// <param name="data">The stored data.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <param name="timeZone">Optional host time zone; defaults to <see cref="SydneyTime"/>.</param>
    /// <returns>The week key and aggregate counts.</returns>
    public static (string WeekKey, int Matches, int Wins, int Draws, int Score) SummarizeWeek(ArenaStoreData data, DateTime utcNow, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var week = WeekKey(utcNow, timeZone);
        var weekPlayers = data.Players.Values.Where(p => p.WeekKey == week && p.WeekWins + p.WeekLosses > 0).ToList();
        var wins = weekPlayers.Sum(p => p.WeekWins);
        var losses = weekPlayers.Sum(p => p.WeekLosses);
        var matches = Math.Max(wins, (wins + losses) / 2);
        return (week, matches, wins, 0, wins * 3);
    }

    private static ArenaPlayerRecord Get(ArenaStoreData data, string login, string week)
    {
        var key = login.ToLowerInvariant();
        if (!data.Players.TryGetValue(key, out var record))
        {
            record = new ArenaPlayerRecord { Login = login, WeekKey = week };
            data.Players[key] = record;
        }

        if (record.WeekKey != week)
        {
            (record.WeekKey, record.WeekWins, record.WeekLosses) = (week, 0, 0);
        }

        return record;
    }

    private static TimeZoneInfo ResolveSydney() => HnmoTime.ResolveZone(null);
}
