// <copyright file="HnmoTime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

/// <summary>
/// Shared timezone resolution helpers with cross-platform IANA/Windows mapping and a built-in
/// <c>Australia/Sydney</c> (AEST/AEDT) DST fallback when system <c>tzdata</c> is unavailable.
/// </summary>
public static class HnmoTime
{
    /// <summary>Warning logged once per process when system timezone data (<c>tzdata</c>) is missing.</summary>
    internal const string MissingTzdataWarning =
        "System timezone data (tzdata) is unavailable; using built-in Australia/Sydney (AEST/AEDT) DST fallback rule. / " +
        "Thiếu dữ liệu múi giờ hệ thống (tzdata); đang dùng quy tắc DST Australia/Sydney (AEST/AEDT) tích hợp sẵn.";

    private static readonly TimeZoneInfo.AdjustmentRule SydneyAdjustmentRule =
        TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            dateStart: DateTime.MinValue.Date,
            dateEnd: DateTime.MaxValue.Date,
            daylightDelta: TimeSpan.FromHours(1),
            daylightTransitionStart: TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                new DateTime(1, 1, 1, 2, 0, 0),
                month: 10,
                week: 1,
                dayOfWeek: DayOfWeek.Sunday),
            daylightTransitionEnd: TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
                new DateTime(1, 1, 1, 3, 0, 0),
                month: 4,
                week: 1,
                dayOfWeek: DayOfWeek.Sunday));

    private static int _fallbackWarningEmitted;
    private static Action<string> _warningWriter = WriteWarningToStderr;

    /// <summary>
    /// Gets the built-in custom <c>Australia/Sydney</c> timezone (<c>AEST</c> UTC+10 / <c>AEDT</c> UTC+11,
    /// first Sunday of October 02:00 to first Sunday of April 03:00).
    /// </summary>
    public static TimeZoneInfo BuiltInSydneyFallbackZone { get; } = TimeZoneInfo.CreateCustomTimeZone(
        id: "Australia/Sydney",
        baseUtcOffset: TimeSpan.FromHours(10),
        displayName: "Australia/Sydney",
        standardDisplayName: "AEST",
        daylightDisplayName: "AEDT",
        adjustmentRules: [SydneyAdjustmentRule]);

    /// <summary>Gets a value indicating whether the built-in Sydney DST fallback rule has been activated in this process.</summary>
    public static bool UsingBuiltInSydneyFallback => Volatile.Read(ref _fallbackWarningEmitted) != 0;

    /// <summary>
    /// Resolves <paramref name="configuredId"/> (direct, IANA/Windows conversion, and <see cref="HostSettings.CommonIanaToWindows"/>),
    /// falling back to <c>Australia/Sydney</c>, then <c>AUS Eastern Standard Time</c>, and finally
    /// <see cref="BuiltInSydneyFallbackZone"/> if system <c>tzdata</c> is unavailable. Never throws.
    /// </summary>
    /// <param name="configuredId">Optional configured timezone identifier.</param>
    /// <param name="findZone">Optional system lookup override (defaults to <see cref="TimeZoneInfo.FindSystemTimeZoneById(string)"/>).</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveZone(string? configuredId, Func<string, TimeZoneInfo>? findZone = null) =>
        ResolveZoneCore(configuredId, findZone, out _);

    /// <summary>
    /// Returns system time zones, or a single-element list containing <see cref="BuiltInSydneyFallbackZone"/>
    /// when system timezone data is missing or empty.
    /// </summary>
    /// <returns>Available system time zones.</returns>
    public static IReadOnlyCollection<TimeZoneInfo> GetSystemTimeZones()
    {
        try
        {
            var zones = TimeZoneInfo.GetSystemTimeZones();
            return zones.Count > 0 ? zones : [BuiltInSydneyFallbackZone];
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return [BuiltInSydneyFallbackZone];
        }
    }

    /// <summary>
    /// Resolves <paramref name="configuredId"/> and reports whether the built-in custom Sydney fallback was used.
    /// </summary>
    /// <param name="configuredId">Optional configured timezone identifier.</param>
    /// <param name="findZone">Optional system lookup override.</param>
    /// <param name="usedBuiltInFallback"><see langword="true"/> when both system Sydney IDs were unavailable.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    internal static TimeZoneInfo ResolveZoneCore(string? configuredId, Func<string, TimeZoneInfo>? findZone, out bool usedBuiltInFallback)
    {
        var lookup = findZone ?? TimeZoneInfo.FindSystemTimeZoneById;
        if (TryFindConfiguredZone(configuredId, lookup) is { } configured)
        {
            usedBuiltInFallback = false;
            return configured;
        }

        if (TryFind(lookup, "Australia/Sydney") is { } sydneyIana)
        {
            usedBuiltInFallback = false;
            return sydneyIana;
        }

        if (TryFind(lookup, "AUS Eastern Standard Time") is { } sydneyWindows)
        {
            usedBuiltInFallback = false;
            return sydneyWindows;
        }

        usedBuiltInFallback = true;
        if (Interlocked.CompareExchange(ref _fallbackWarningEmitted, 1, 0) == 0)
        {
            try
            {
                Volatile.Read(ref _warningWriter)(MissingTzdataWarning);
            }
            catch
            {
                // Logger and timezone initialization must never throw.
            }
        }

        return BuiltInSydneyFallbackZone;
    }

    /// <summary>
    /// Attempts to resolve an explicit configured timezone identifier using <paramref name="lookup"/>
    /// without falling back to Sydney.
    /// </summary>
    /// <param name="configuredId">Configured timezone identifier.</param>
    /// <param name="lookup">Lookup function.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>, or <see langword="null"/> if empty or unknown.</returns>
    internal static TimeZoneInfo? TryFindConfiguredZone(string? configuredId, Func<string, TimeZoneInfo> lookup)
    {
        if (string.IsNullOrWhiteSpace(configuredId))
        {
            return null;
        }

        var id = configuredId.Trim();
        if (TryFind(lookup, id) is { } direct)
        {
            return direct;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windowsId) && TryFind(lookup, windowsId) is { } fromIana)
        {
            return fromIana;
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId) && TryFind(lookup, ianaId) is { } fromWindows)
        {
            return fromWindows;
        }

        if (HostSettings.CommonIanaToWindows.TryGetValue(id, out var listed) && TryFind(lookup, listed) is { } fromList)
        {
            return fromList;
        }

        return null;
    }

    /// <summary>Resets the process-wide fallback warning flag and sink (unit tests only).</summary>
    /// <param name="warningWriter">Optional warning sink override.</param>
    internal static void ResetFallbackWarningForTests(Action<string>? warningWriter = null)
    {
        Volatile.Write(ref _warningWriter, warningWriter ?? WriteWarningToStderr);
        Interlocked.Exchange(ref _fallbackWarningEmitted, 0);
    }

    private static TimeZoneInfo? TryFind(Func<string, TimeZoneInfo> lookup, string id)
    {
        try
        {
            return lookup(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    private static void WriteWarningToStderr(string message)
    {
        try
        {
            Console.Error.WriteLine($"[Warning] {message}");
        }
        catch
        {
            // Never throw if stderr is unavailable.
        }
    }

    /// <summary>
    /// Formats a timezone for dropdown display. In Vietnamese, returns "<c>City (UTC+offset)</c>" instead of
    /// English Windows display names while preserving the underlying <see cref="TimeZoneInfo.Id"/> value.
    /// </summary>
    /// <param name="zone">The timezone.</param>
    /// <param name="culture">Optional UI culture (defaults to <see cref="CultureInfo.CurrentUICulture"/>).</param>
    /// <param name="utcNow">Optional UTC instant for offset calculation (defaults to <see cref="DateTime.UtcNow"/>).</param>
    /// <returns>The display label.</returns>
    public static string FormatDisplayLabel(TimeZoneInfo zone, CultureInfo? culture = null, DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var uiCulture = culture ?? CultureInfo.CurrentUICulture;
        if (!uiCulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase))
        {
            return zone.DisplayName;
        }

        var iana = zone.HasIanaId
            ? zone.Id
            : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var converted) ? converted! : zone.Id;
        var city = FormatCityFromIana(iana);
        var offset = FormatUtcOffset(zone.GetUtcOffset(utcNow ?? DateTime.UtcNow));
        return $"{city} ({offset})";
    }

    /// <summary>
    /// Formats a timezone identifier for dropdown display, returning "<c>City (UTC+offset)</c>" in Vietnamese.
    /// </summary>
    /// <param name="zoneId">The IANA or Windows timezone identifier.</param>
    /// <param name="culture">Optional UI culture (defaults to <see cref="CultureInfo.CurrentUICulture"/>).</param>
    /// <returns>The display label.</returns>
    public static string FormatDisplayLabel(string zoneId, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return "UTC";
        }

        var uiCulture = culture ?? CultureInfo.CurrentUICulture;
        if (!uiCulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase))
        {
            return zoneId.Replace('_', ' ');
        }

        var resolved = TryFind(TimeZoneInfo.FindSystemTimeZoneById, zoneId);
        if (resolved is not null)
        {
            return FormatDisplayLabel(resolved, uiCulture);
        }

        return FormatCityFromIana(zoneId);
    }

    private static string FormatCityFromIana(string id)
    {
        var slash = id.LastIndexOf('/');
        var raw = slash >= 0 ? id[(slash + 1)..] : id;
        return raw switch
        {
            "Ho_Chi_Minh" or "Saigon" => "TP. Hồ Chí Minh",
            _ => raw.Replace('_', ' '),
        };
    }

    private static string FormatUtcOffset(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero)
        {
            return "UTC";
        }

        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return abs.Minutes == 0
            ? $"UTC{sign}{abs.Hours:00}:00"
            : $"UTC{sign}{abs.Hours:00}:{abs.Minutes:00}";
    }
}
