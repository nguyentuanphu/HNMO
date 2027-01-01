// <copyright file="EngagementTime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using System.Globalization;

/// <summary>DST-safe host-timezone date and ISO-week cutover helpers for the engagement suite.</summary>
public static class EngagementTime
{
    /// <summary>Resolves an IANA or Windows time zone ID, falling back to <see cref="TimeZoneInfo.Local"/> when empty or invalid.</summary>
    /// <param name="timeZoneId">The configured time zone identifier.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Local;
    }

    /// <summary>Converts a UTC instant to a host-local calendar date in <paramref name="timeZoneId"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional time zone ID; empty uses <see cref="TimeZoneInfo.Local"/>.</param>
    /// <returns>The local <see cref="DateOnly"/>.</returns>
    public static DateOnly GetLocalDate(DateTime utcNow, string? timeZoneId)
    {
        var utc = utcNow.Kind == DateTimeKind.Utc
            ? utcNow
            : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, ResolveTimeZone(timeZoneId)));
    }

    /// <summary>Formats the host-local calendar day key (<c>yyyy-MM-dd</c>).</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional time zone ID; empty uses <see cref="TimeZoneInfo.Local"/>.</param>
    /// <returns>The day key string.</returns>
    public static string GetLocalDayKey(DateTime utcNow, string? timeZoneId)
        => GetLocalDate(utcNow, timeZoneId).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Computes the ISO-8601 week key (<c>yyyy-Www</c>) for <paramref name="localDate"/>.</summary>
    /// <param name="localDate">The host-local calendar date.</param>
    /// <returns>The ISO week key.</returns>
    public static string GetIsoWeekKey(DateOnly localDate)
    {
        var dateTime = localDate.ToDateTime(TimeOnly.MinValue);
        var year = ISOWeek.GetYear(dateTime);
        var week = ISOWeek.GetWeekOfYear(dateTime);
        return $"{year:D4}-W{week:D2}";
    }

    /// <summary>Computes the ISO-8601 week key for the host-local week containing <paramref name="utcNow"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional time zone ID; empty uses <see cref="TimeZoneInfo.Local"/>.</param>
    /// <returns>The current ISO week key.</returns>
    public static string GetIsoWeekKey(DateTime utcNow, string? timeZoneId)
        => GetIsoWeekKey(GetLocalDate(utcNow, timeZoneId));

    /// <summary>Computes the ISO-8601 week key immediately preceding the current host-local week (past Sunday 23:59 cutover).</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional time zone ID; empty uses <see cref="TimeZoneInfo.Local"/>.</param>
    /// <returns>The completed prior ISO week key.</returns>
    public static string GetLastCompletedIsoWeekKey(DateTime utcNow, string? timeZoneId)
    {
        var localToday = GetLocalDate(utcNow, timeZoneId);
        return GetIsoWeekKey(localToday.AddDays(-7));
    }

    /// <summary>Determines whether <paramref name="utcNow"/> is strictly past the Sunday 23:59 cutover for <paramref name="targetWeekKey"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional time zone ID; empty uses <see cref="TimeZoneInfo.Local"/>.</param>
    /// <param name="targetWeekKey">The ISO week key (<c>yyyy-Www</c>).</param>
    /// <returns><c>true</c> if the target week has ended in the host's time zone.</returns>
    public static bool IsPastWeekCutover(DateTime utcNow, string? timeZoneId, string targetWeekKey)
    {
        if (!TryParseIsoWeekKey(targetWeekKey, out var targetYear, out var targetWeek))
        {
            return false;
        }

        var localToday = GetLocalDate(utcNow, timeZoneId);
        var currentDateTime = localToday.ToDateTime(TimeOnly.MinValue);
        var currentYear = ISOWeek.GetYear(currentDateTime);
        var currentWeek = ISOWeek.GetWeekOfYear(currentDateTime);
        return targetYear < currentYear || (targetYear == currentYear && targetWeek < currentWeek);
    }

    /// <summary>Parses an ISO-8601 week key (<c>yyyy-Www</c>).</summary>
    /// <param name="weekKey">The week key string.</param>
    /// <param name="year">Parsed ISO week-year.</param>
    /// <param name="week">Parsed ISO week number (1..53).</param>
    /// <returns><c>true</c> when valid; otherwise <c>false</c>.</returns>
    public static bool TryParseIsoWeekKey(string? weekKey, out int year, out int week)
    {
        year = 0;
        week = 0;
        if (string.IsNullOrWhiteSpace(weekKey) || weekKey.Length != 8 || weekKey[4] != '-' || (weekKey[5] != 'W' && weekKey[5] != 'w'))
        {
            return false;
        }

        return int.TryParse(weekKey.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out year)
            && int.TryParse(weekKey.AsSpan(6, 2), NumberStyles.None, CultureInfo.InvariantCulture, out week)
            && year is >= 1970 and <= 9999
            && week is >= 1 and <= 53
            && week <= ISOWeek.GetWeeksInYear(year);
    }
}
