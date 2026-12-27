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
/// <c>TimeZoneInfo.s_cachedData._localTimeZone</c>. Rather than calling <see cref="TimeZoneInfo.ClearCachedData"/> (which
/// leaves <c>_localTimeZone</c> null until another thread computes the OS zone and can overwrite our test zone), the
/// scope ensures the cache is already populated, swaps <c>_localTimeZone</c> under <c>lock (cache)</c>, and restores
/// the previous zone on <see cref="Dispose"/>. If a .NET version renames the private fields, <see cref="Use"/> throws,
/// and the test fails instead of passing without a daylight saving zone.
/// </remarks>
internal sealed class LocalTimeZoneScope : IDisposable
{
    private readonly object _cache;
    private readonly FieldInfo _localField;
    private readonly TimeZoneInfo _previous;

    private LocalTimeZoneScope(object cache, FieldInfo localField, TimeZoneInfo previous)
    {
        this._cache = cache;
        this._localField = localField;
        this._previous = previous;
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
        var previous = TimeZoneInfo.Local;
        var cacheField = typeof(TimeZoneInfo).GetField("s_cachedData", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("TimeZoneInfo.s_cachedData wasn't found; the local zone can't be set for the test.");
        var cache = cacheField.GetValue(null) ?? throw new InvalidOperationException("TimeZoneInfo has no cache.");
        var localField = cache.GetType().GetField("_localTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("TimeZoneInfo's cache has no _localTimeZone; the local zone can't be set for the test.");

        lock (cache)
        {
            localField.SetValue(cache, zone);
        }

        var scope = new LocalTimeZoneScope(cache, localField, previous);
        if (TimeZoneInfo.Local.Id != zone.Id)
        {
            scope.Dispose();
            throw new InvalidOperationException($"The local zone is {TimeZoneInfo.Local.Id}, not {zone.Id}.");
        }

        return scope;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._cache)
        {
            this._localField.SetValue(this._cache, this._previous);
        }
    }
}
