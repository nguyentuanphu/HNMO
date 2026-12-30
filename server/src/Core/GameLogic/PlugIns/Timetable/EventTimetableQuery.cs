// <copyright file="EventTimetableQuery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.GameLogic.Seasons;

/// <summary>Provides read-only, UTC-normalized upcoming event timetable queries with Classic 0.97d filtering.</summary>
public static class EventTimetableQuery
{
    private static readonly HashSet<MiniGameType> ClassicMiniGames =
    [
        MiniGameType.BloodCastle,
        MiniGameType.DevilSquare,
    ];

    private static readonly HashSet<Type> ClassicInvasions =
    [
        typeof(GoldenInvasionPlugIn),
        typeof(RedDragonInvasionPlugIn),
    ];

    /// <summary>Determines whether a mini-game type is part of Classic 0.97d.</summary>
    /// <param name="type">The mini-game type.</param>
    /// <returns><c>true</c> for Blood Castle and Devil Square; otherwise <c>false</c>.</returns>
    public static bool IsMiniGameAllowedInClassic097d(MiniGameType type) => ClassicMiniGames.Contains(type);

    /// <summary>Determines whether a scheduled plug-in is allowed on Classic 0.97d.</summary>
    /// <param name="plugIn">The plug-in instance.</param>
    /// <returns><c>true</c> only for Blood Castle, Devil Square, Golden Invasion, and Red Dragon Invasion.</returns>
    public static bool IsAllowedInClassic097d(object plugIn)
    {
        ArgumentNullException.ThrowIfNull(plugIn);
        if (plugIn is IPeriodicMiniGameStartPlugIn miniGame)
        {
            return IsMiniGameAllowedInClassic097d(miniGame.Key);
        }

        return ClassicInvasions.Contains(plugIn.GetType());
    }

    /// <summary>Returns upcoming and currently active scheduled events in server UTC time, ordered by <see cref="UpcomingEventEntry.NextStartUtc"/> ascending.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="utcNow">Optional UTC timestamp override (defaults to <see cref="IGameContext.Clock"/>).</param>
    /// <param name="serverTimeZone">Optional timetable time zone override (defaults to server time zone or UTC).</param>
    /// <param name="culture">Optional display-name culture override (defaults to <see cref="CultureInfo.InvariantCulture"/>).</param>
    /// <returns>Sorted upcoming/active event entries filtered for Classic 0.97d when applicable.</returns>
    public static IReadOnlyList<UpcomingEventEntry> GetUpcomingEvents(
        IGameContext context,
        DateTime? utcNow = null,
        TimeZoneInfo? serverTimeZone = null,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var nowUtc = DateTime.SpecifyKind((utcNow ?? context.Clock.UtcNow).ToUniversalTime(), DateTimeKind.Utc);
        var timeZone = serverTimeZone ?? (context as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Utc;
        var displayCulture = culture ?? CultureInfo.InvariantCulture;
        var isClassic = SeasonRegistry.Get(context.Realm).IsClassic;

        var results = new List<UpcomingEventEntry>();
        foreach (var plugIn in context.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<IScheduledPlugIn>())
        {
            if (isClassic && !IsAllowedInClassic097d(plugIn))
            {
                continue;
            }

            if (plugIn is IPeriodicMiniGameStartPlugIn miniGame && !miniGame.IsEnabledOn(context))
            {
                continue;
            }

            var isActive = IsEventActive(context, plugIn);
            var rawNext = plugIn.GetNextStartUtc(nowUtc, timeZone);
            if (!isActive && rawNext is null)
            {
                continue;
            }

            var nextStartUtc = isActive
                ? nowUtc
                : DateTime.SpecifyKind(rawNext!.Value.ToUniversalTime(), DateTimeKind.Utc);
            var secondsUntilStart = isActive
                ? 0L
                : (long)Math.Max(0, (nextStartUtc - nowUtc).TotalSeconds);

            var (key, kind) = DescribeEvent(plugIn);
            var displayName = PlugInNames.Get(plugIn.GetType(), displayCulture);
            results.Add(new UpcomingEventEntry(
                key,
                kind,
                displayName,
                nextStartUtc,
                secondsUntilStart,
                isActive,
                plugIn.GetType().FullName ?? plugIn.GetType().Name));
        }

        return [.. results
            .OrderBy(e => e.NextStartUtc)
            .ThenByDescending(e => e.IsActive)
            .ThenBy(e => e.Key, StringComparer.Ordinal)];
    }

    private static bool IsEventActive(IGameContext context, IScheduledPlugIn plugIn) => plugIn switch
    {
        IPeriodicMiniGameStartPlugIn miniGame => miniGame.IsEventActive(context),
        CastleSiegePlugIn => CastleSiegePlugIn.GetContext(context)?.IsEventRunning is true,
        CrywolfPlugIn => CrywolfPlugIn.GetContext(context)?.IsEventRunning is true,
        _ => false,
    };

    private static (string Key, string Kind) DescribeEvent(IScheduledPlugIn plugIn) => plugIn switch
    {
        IPeriodicMiniGameStartPlugIn miniGame => (miniGame.Key.ToString(), "minigame"),
        CastleSiegePlugIn => ("CastleSiege", "siege"),
        CrywolfPlugIn => ("Crywolf", "crywolf"),
        IInvasionScheduleSpawns => (plugIn.GetType().Name, "invasion"),
        HappyHourPlugIn => ("HappyHour", "bonus"),
        WanderingMerchantsPlugIn => ("WanderingMerchants", "scheduled"),
        _ => (plugIn.GetType().Name, "scheduled"),
    };
}
