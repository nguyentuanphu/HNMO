// <copyright file="BotEventTimetableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Bots;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BotEventTimetablePolicy"/> (N70).
/// </summary>
[TestFixture]
public sealed class BotEventTimetableTests
{
    [Test]
    public void DisabledByDefault_RefusesBotEntry()
    {
        var settings = BotEventTimetableSettings.Disabled;
        var allowed = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 0,
            out var reason);

        Assert.Multiple(() =>
        {
            Assert.That(allowed, Is.False);
            Assert.That(reason, Is.EqualTo("bots do not participate in events"));
        });
    }

    [Test]
    public void Enabled_NeverTakesRealPlayerReservedSlot()
    {
        var settings = new BotEventTimetableSettings(
            Enabled: true,
            PresetId: BotPopulationPresetId.LivelyTownFarm,
            ReservedSlotsForRealPlayers: 2,
            RealmMaxPlayers: 100,
            IsHostLinked: true);

        // 10 max, 2 reserved -> 8 players already means no room for a bot.
        var blocked = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 8,
            currentBotsInEvent: 0,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 0,
            out var blockedReason);

        // 10 max, 2 reserved, 1 bot inside -> 7 humans + 1 bot + 2 reserved = 10 -> no room for another bot.
        var blockedWithBots = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 7,
            currentBotsInEvent: 1,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 0,
            out var blockedWithBotsReason);

        var allowed = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 7,
            currentBotsInEvent: 0,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 0,
            out var allowedReason);

        Assert.Multiple(() =>
        {
            Assert.That(blocked, Is.False);
            Assert.That(blockedReason, Is.EqualTo("slot reserved for real players"));
            Assert.That(blockedWithBots, Is.False);
            Assert.That(blockedWithBotsReason, Is.EqualTo("slot reserved for real players"));
            Assert.That(allowed, Is.True);
            Assert.That(allowedReason, Is.Empty);
        });
    }

    [Test]
    public void Enabled_RespectsTimetableHostTimeZoneAndHourlyPeakOffPeakTarget()
    {
        var settings = new BotEventTimetableSettings(
            Enabled: true,
            PresetId: BotPopulationPresetId.LivelyTownFarm,
            ReservedSlotsForRealPlayers: 2,
            RealmMaxPlayers: 100,
            IsHostLinked: true,
            Schedule: [new BotEventScheduleEntry("BloodCastle", StartHour: 12, EndHour: 18, MaxBotsInEvent: 3)]);

        var outside = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            eventMaxPlayers: 20,
            totalActiveBotsOnRealm: 0,
            out var outsideReason,
            TimeZoneInfo.Utc);

        // 08:00 UTC is 18:00 in UTC+10 -> inside [12..18] in the host's own time zone.
        var plusTen = TimeZoneInfo.CreateCustomTimeZone("HostPlus10", TimeSpan.FromHours(10), "HostPlus10", "HostPlus10");
        var insideHostTz = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            eventMaxPlayers: 20,
            totalActiveBotsOnRealm: 0,
            out var insideHostTzReason,
            plusTen);

        var preset = BotPresetsAndAntiKsPolicy.GetPreset(BotPopulationPresetId.LivelyTownFarm);
        var (peakTarget, _) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(preset, 14, 100, true);
        var (offPeakTarget, _) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(preset, 3, 100, true);

        var atCap = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "BloodCastle",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            eventMaxPlayers: 20,
            totalActiveBotsOnRealm: peakTarget,
            out var capReason,
            TimeZoneInfo.Utc);

        Assert.Multiple(() =>
        {
            Assert.That(outside, Is.False);
            Assert.That(outsideReason, Is.EqualTo("event is outside the bot timetable"));
            Assert.That(insideHostTz, Is.True);
            Assert.That(insideHostTzReason, Is.Empty);
            Assert.That(peakTarget, Is.GreaterThanOrEqualTo(offPeakTarget));
            Assert.That(atCap, Is.True, "A server at its target bot count may still send existing bots into scheduled events.");
            Assert.That(capReason, Is.Empty);
        });
    }

    [Test]
    public void Enabled_EnforcesEventBotCapAndExcludesUnscheduledChaosCastle()
    {
        var settings = new BotEventTimetableSettings(Enabled: true);

        var botCapHit = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            "DevilSquare",
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 1,
            currentBotsInEvent: 2,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 1,
            out var botCapReason);

        var cc = BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            BotEventTimetablePolicy.ToEventKey(HNMO.DataModel.Configuration.MiniGameType.ChaosCastle),
            new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            currentPlayersInEvent: 0,
            currentBotsInEvent: 0,
            eventMaxPlayers: 10,
            totalActiveBotsOnRealm: 0,
            out var ccReason);

        Assert.Multiple(() =>
        {
            Assert.That(botCapHit, Is.False);
            Assert.That(botCapReason, Is.EqualTo("event bot cap reached"));
            Assert.That(cc, Is.False);
            Assert.That(ccReason, Is.EqualTo("event type is not scheduled for bots"));
        });
    }
}
