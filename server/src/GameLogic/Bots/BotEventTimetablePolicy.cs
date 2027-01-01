// <copyright file="BotEventTimetablePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>
/// A single scheduled UTC hour window for bot event participation (Blood Castle, Devil Square, or boss hunt).
/// </summary>
/// <param name="EventType">Normalized event type (<c>BloodCastle</c>, <c>DevilSquare</c>, or <c>BossHunt</c>).</param>
/// <param name="StartHourUtc">Inclusive UTC start hour (0..23).</param>
/// <param name="EndHourUtc">Inclusive UTC end hour (0..23).</param>
/// <param name="MaxBotsInEvent">Maximum number of bots allowed in this event instance.</param>
public sealed record BotEventScheduleEntry(
    string EventType,
    int StartHourUtc,
    int EndHourUtc,
    int MaxBotsInEvent = 2)
{
    /// <summary>Returns <see langword="true"/> when <paramref name="hourUtc"/> falls inside this window.</summary>
    public bool IsActiveAtHour(int hourUtc)
    {
        int h = ((hourUtc % 24) + 24) % 24;
        int start = ((this.StartHourUtc % 24) + 24) % 24;
        int end = ((this.EndHourUtc % 24) + 24) % 24;
        return start <= end
            ? h >= start && h <= end
            : h >= start || h <= end;
    }
}

/// <summary>
/// Host settings controlling whether server-side bots may join Blood Castle, Devil Square, or boss hunts
/// on a timetable. <b>Disabled by default</b>.
/// </summary>
public sealed record BotEventTimetableSettings(
    bool Enabled = false,
    BotPopulationPresetId PresetId = BotPopulationPresetId.LivelyTownFarm,
    int ReservedSlotsForRealPlayers = 2,
    int RealmMaxPlayers = 100,
    bool IsHostLinked = true,
    IReadOnlyList<BotEventScheduleEntry>? Schedule = null)
{
    /// <summary>Default-safe disabled settings.</summary>
    public static BotEventTimetableSettings Disabled { get; } = new(Enabled: false);

    /// <summary>Default timetable covering Blood Castle, Devil Square, and boss hunts across UTC hours.</summary>
    public static IReadOnlyList<BotEventScheduleEntry> DefaultSchedule { get; } =
    [
        new("BloodCastle", 0, 23, MaxBotsInEvent: 2),
        new("DevilSquare", 0, 23, MaxBotsInEvent: 2),
        new("BossHunt", 12, 22, MaxBotsInEvent: 3),
    ];

    /// <summary>Gets the active schedule, falling back to <see cref="DefaultSchedule"/> when none is supplied.</summary>
    public IReadOnlyList<BotEventScheduleEntry> EffectiveSchedule => this.Schedule ?? DefaultSchedule;
}

/// <summary>
/// Evaluates whether a bot may join a scheduled event at a given UTC time while respecting
/// <see cref="BotPresetsAndAntiKsPolicy.EvaluatePresetForHour"/> and strictly reserving slots for real players.
/// </summary>
public static class BotEventTimetablePolicy
{
    /// <summary>
    /// Normalizes a <see cref="MiniGameType"/> into a timetable event key.
    /// </summary>
    public static string? ToEventKey(MiniGameType type) => type switch
    {
        MiniGameType.BloodCastle => "BloodCastle",
        MiniGameType.DevilSquare => "DevilSquare",
        _ => null,
    };

    /// <summary>
    /// Evaluates whether a bot may enter the given event instance right now.
    /// Never allows a bot to take a slot reserved for real players.
    /// </summary>
    public static bool CanBotEnterEvent(
        BotEventTimetableSettings settings,
        string? eventKey,
        DateTimeOffset utcNow,
        int currentPlayersInEvent,
        int currentBotsInEvent,
        int eventMaxPlayers,
        int totalActiveBotsOnRealm,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            reason = "bots do not participate in events";
            return false;
        }

        if (string.IsNullOrWhiteSpace(eventKey))
        {
            reason = "event type is not scheduled for bots";
            return false;
        }

        var entry = settings.EffectiveSchedule.FirstOrDefault(e =>
            string.Equals(e.EventType, eventKey, StringComparison.OrdinalIgnoreCase)
            && e.IsActiveAtHour(utcNow.Hour));
        if (entry is null)
        {
            reason = "event is outside the bot timetable";
            return false;
        }

        // Real reader for PeakHourMultiplier / OffPeakMultiplier on BotPresetsAndAntiKsPolicy.
        var preset = BotPresetsAndAntiKsPolicy.GetPreset(settings.PresetId);
        var (targetBotsAtHour, _) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(
            preset,
            utcNow.Hour,
            Math.Max(1, settings.RealmMaxPlayers),
            settings.IsHostLinked);

        if (targetBotsAtHour <= 0 || totalActiveBotsOnRealm >= targetBotsAtHour)
        {
            reason = "hourly bot target reached";
            return false;
        }

        if (currentBotsInEvent >= Math.Max(0, entry.MaxBotsInEvent))
        {
            reason = "event bot cap reached";
            return false;
        }

        int reserved = Math.Max(1, settings.ReservedSlotsForRealPlayers);
        if (eventMaxPlayers <= 0 || currentPlayersInEvent + reserved >= eventMaxPlayers)
        {
            reason = "slot reserved for real players";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
