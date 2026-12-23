// <copyright file="TimetableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns.PeriodicTasks;

using System.Globalization;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>Tests for the timetables.</summary>
[TestFixture]
internal class TimetableTests
{
    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");

    /// <summary>The usual timetables with the next time.</summary>
    [TestCase("BloodCastle", true, "2026-12-21 00:15:00", "2026-12-21 01:00:00")]
    [TestCase("DevilSquare", false, "2026-12-21 03:59:58", "2026-12-21 04:00:00")]
    [TestCase("DevilSquare", false, "2026-12-21 04:00:00", "2026-12-21 04:00:00")]
    [TestCase("ChaosCastle", false, "2026-12-21 02:00:04", "2026-12-21 06:00:00")]
    [TestCase("ChaosCastle", false, "2026-12-21 22:30:00", "2026-12-22 02:00:00")]
    [TestCase("IllusionTemple", false, "2026-12-21 13:01:00", "2026-12-21 14:00:00")]
    public void NextStart(string type, bool isSydney, string now, string expected)
    {
        MiniGameStartConfiguration configuration = type switch
        {
            "BloodCastle" => BloodCastleStartConfiguration.Default,
            "DevilSquare" => DevilSquareStartConfiguration.Default,
            "ChaosCastle" => ChaosCastleStartConfiguration.Default,
            _ => IllusionTempleStartConfiguration.Default,
        };
        var zone = isSydney ? Sydney : TimeZoneInfo.Utc;
        var next = configuration.GetNextStartUtc(TimeZoneInfo.ConvertTimeToUtc(Parse(now), zone), zone)!.Value;
        Assert.That(next.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(TimeZoneInfo.ConvertTimeFromUtc(next, zone), Is.EqualTo(Parse(expected)));
    }

    /// <summary>The usual settings.</summary>
    [Test]
    public void Defaults()
    {
        MiniGameStartConfiguration[] all = [BloodCastleStartConfiguration.Default, DevilSquareStartConfiguration.Default, ChaosCastleStartConfiguration.Default, IllusionTempleStartConfiguration.Default];
        Assert.That(
            all.Select(x => $"{x.PreStartMessageDelay.TotalSeconds} {x.TaskDuration.TotalMinutes} {string.Join(' ', x.Timetable.Select(y => y.Hour))}"),
            Is.EqualTo(new[] { "0 20 1 5 9 13 17 21", "0 25 0 4 8 12 16 20", "0 15 2 6 10 14 18 22", "0 15 0 2 4 6 8 10 12 14 16 18 20 22" }));
    }

    /// <summary>The task begins up to five seconds after the entry, also over midnight.</summary>
    [TestCase("02:00:00", "02:00:00", true)]
    [TestCase("02:00:00", "02:00:05", true)]
    [TestCase("02:00:00", "02:00:06", false)]
    [TestCase("02:00:00", "01:59:59", false)]
    [TestCase("23:59:58", "00:00:02", true)]
    public void Window(string entry, string now, bool isTime)
    {
        var configuration = new PeriodicTaskConfiguration { Timetable = [TimeOnly.Parse(entry, CultureInfo.InvariantCulture)] };
        Assert.That(configuration.IsItTimeToStart(DateTime.SpecifyKind(Parse($"2026-12-21 {now}"), DateTimeKind.Utc), TimeZoneInfo.Utc), Is.EqualTo(isTime));
    }

    /// <summary>In Sydney the hour from two to three is missing on the 4th of October 2026, and comes twice on the 5th of April.</summary>
    [TestCase("2026-10-03 15:00:00", "2026-10-04 15:30:00")]
    [TestCase("2026-04-04 15:00:00", "2026-04-04 15:30:00")]
    [TestCase("2026-04-04 15:31:00", "2026-04-04 16:30:00")]
    [TestCase("2026-04-04 16:31:00", "2026-04-05 16:30:00")]
    public void DaylightSaving(string utcNow, string expected)
    {
        var configuration = new PeriodicTaskConfiguration { Timetable = [new(2, 30)] };
        Assert.That(configuration.GetNextStartUtc(DateTime.SpecifyKind(Parse(utcNow), DateTimeKind.Utc), Sydney), Is.EqualTo(Parse(expected)));
    }

    /// <summary>Without a timetable nothing begins.</summary>
    [Test]
    public void NoTimetable()
    {
        var configuration = new PeriodicTaskConfiguration();
        Assert.That((configuration.GetNextStartUtc(DateTime.UtcNow, Sydney), configuration.IsItTimeToStart(DateTime.UtcNow, Sydney)), Is.EqualTo(((DateTime?)null, false)));
    }

    private static DateTime Parse(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture);
}
