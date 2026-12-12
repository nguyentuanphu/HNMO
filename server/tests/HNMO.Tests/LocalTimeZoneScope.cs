// <copyright file="LocalTimeZoneScope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;

/// <summary>
/// Makes <see cref="TimeZoneInfo.Local"/> another zone until it is disposed, so that a test of local times in a daylight
/// saving zone runs on every machine (the CI runners' zone is UTC, which has no daylight saving time). Everything which
/// uses the local zone of the process sees it: <see cref="DateTime.ToLocalTime"/>, <see cref="DateTime.ToUniversalTime"/>
/// and the JSON deserializer which reads a time with an offset as local time.
/// </summary>
/// <remarks>
/// .NET has no public way to change the local zone of a running process. The zone is cached in the private
/// <c>TimeZoneInfo.s_cachedData._localTimeZone</c>; <see cref="TimeZoneInfo.ClearCachedData"/> starts a new cache (also
/// of the offsets of the current year), and the scope sets the zone of that new cache. Disposing clears the cache again,
/// so the real local zone is read anew. The tests of this assembly don't run in parallel (no Parallelizable attribute).
/// If a .NET version renames the private fields, <see cref="Use"/> throws, and the test fails instead of passing
/// without a daylight saving zone.
/// </remarks>
internal sealed class LocalTimeZoneScope : IDisposable
{
    private LocalTimeZoneScope()
    {
    }

    /// <summary>Gets a zone with daylight saving time like Sydney's: +10:00, +11:00 from the first Sunday of October
    /// at 2:00 to the first Sunday of April at 3:00 (the clocks go back to 2:00, so 2:00 to 3:00 comes twice).</summary>
    /// <returns>The zone of Sydney from the system's time zone data, or a zone built with the same rules.</returns>
    public static TimeZoneInfo Sydney()
    {
        foreach (var id in new[] { "Australia/Sydney", "AUS Eastern Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // The next id, or the zone built below.
            }
        }

        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 1, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 4, 1, DayOfWeek.Sunday));
        return TimeZoneInfo.CreateCustomTimeZone("HNMO test Sydney", TimeSpan.FromHours(10), "HNMO test Sydney", "AEST", "AEDT", [rule]);
    }

    /// <summary>Makes the zone the local zone of the process until the returned scope is disposed.</summary>
    /// <param name="zone">The zone.</param>
    /// <returns>The scope.</returns>
    public static IDisposable Use(TimeZoneInfo zone)
    {
        TimeZoneInfo.ClearCachedData();
        var cacheField = typeof(TimeZoneInfo).GetField("s_cachedData", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("TimeZoneInfo.s_cachedData wasn't found; the local zone can't be set for the test.");
        var cache = cacheField.GetValue(null) ?? throw new InvalidOperationException("TimeZoneInfo has no cache.");
        var localField = cache.GetType().GetField("_localTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("TimeZoneInfo's cache has no _localTimeZone; the local zone can't be set for the test.");
        localField.SetValue(cache, zone);
        var scope = new LocalTimeZoneScope();
        if (TimeZoneInfo.Local.Id != zone.Id)
        {
            scope.Dispose();
            throw new InvalidOperationException($"The local zone is {TimeZoneInfo.Local.Id}, not {zone.Id}.");
        }

        return scope;
    }

    /// <inheritdoc />
    public void Dispose() => TimeZoneInfo.ClearCachedData();
}
