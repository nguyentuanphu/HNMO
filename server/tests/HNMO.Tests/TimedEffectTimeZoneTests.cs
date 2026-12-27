// <copyright file="TimedEffectTimeZoneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.GameLogic;

/// <summary>
/// The saved end of a kept timed effect (see <see cref="TimedEffectPersistence"/>) in the hour which comes twice when the
/// clocks go back. PostgreSQL gives it as JSON with an offset, and the JSON deserializer of the persistence makes it a
/// local time of the process. These tests run in Sydney's zone on every machine (<see cref="LocalTimeZoneScope"/>), also
/// on the CI runners, whose zone (UTC) has no daylight saving time; no database is needed.
/// </summary>
[TestFixture]
[NonParallelizable]
public class TimedEffectTimeZoneTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 7, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Both occurrences of a time in the repeated hour are read back as the instant which was saved: the local time which
    /// the deserializer makes of it keeps which occurrence it is.
    /// </summary>
    /// <param name="occurrence">0 for the first occurrence (daylight saving time), 1 for the second (standard time).</param>
    [TestCase(0)]
    [TestCase(1)]
    public void AnEndInTheRepeatedHourIsReadExactly(int occurrence)
    {
        var zone = LocalTimeZoneScope.Sydney();
        var end = RepeatedHour(zone, Now)[occurrence];
        using var scope = LocalTimeZoneScope.Use(zone);

        var read = ReadAsPersistenceDoes(end, zone);

        Assert.That(read.Kind, Is.EqualTo(DateTimeKind.Local), "the persistence reads it as local time");
        Assert.That(TimeZoneInfo.Local.IsAmbiguousTime(read), Is.True, "the end is in the repeated hour");
        Assert.That(TimedEffectPersistence.AsUtc(read), Is.EqualTo(end), "the saved instant, not one hour off");
        Assert.That(TimedEffectPersistence.AsUtc(read).Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(TimedEffectPersistence.AsUtc(ReadAsPersistenceDoes(end, TimeZoneInfo.Utc)), Is.EqualTo(end), "also from a database session in UTC (as on CI)");
    }

    /// <summary>
    /// The control: the same local time without the knowledge of its occurrence (the wall clock time alone) can't be read
    /// back exactly; .NET takes the ambiguous time as standard time, so the first occurrence comes out one hour later.
    /// This is what the conversion of <see cref="TimedEffectPersistence"/> must not do.
    /// </summary>
    [Test]
    public void TheWallClockTimeAloneIsOneHourOffForTheFirstOccurrence()
    {
        var zone = LocalTimeZoneScope.Sydney();
        var end = RepeatedHour(zone, Now)[0];
        using var scope = LocalTimeZoneScope.Use(zone);

        var read = ReadAsPersistenceDoes(end, zone);
        var wallClock = DateTime.SpecifyKind(read, DateTimeKind.Unspecified);

        Assert.That(TimeZoneInfo.ConvertTimeToUtc(wallClock, TimeZoneInfo.Local), Is.EqualTo(end + TimeSpan.FromHours(1)));
    }

    /// <summary>Times outside the repeated hour, saved as UTC or read as local time, keep their instant.</summary>
    [Test]
    public void OtherTimesKeepTheirInstant()
    {
        var zone = LocalTimeZoneScope.Sydney();
        using var scope = LocalTimeZoneScope.Use(zone);
        foreach (var end in new[] { Now, Now.AddDays(10), Now.AddDays(40), Now.AddDays(200) })
        {
            Assert.That(TimedEffectPersistence.AsUtc(end), Is.EqualTo(end));
            Assert.That(TimedEffectPersistence.AsUtc(ReadAsPersistenceDoes(end, zone)), Is.EqualTo(end));
            Assert.That(TimedEffectPersistence.AsUtc(DateTime.SpecifyKind(end, DateTimeKind.Unspecified)), Is.EqualTo(end), "a time without a kind is UTC");
        }
    }

    /// <summary>The scope really changes the local zone of the process, and puts the real one back.</summary>
    [Test]
    public void TheScopeSetsTheLocalZoneAndPutsTheRealOneBack()
    {
        var real = TimeZoneInfo.Local.Id;
        var zone = LocalTimeZoneScope.Sydney();
        using (LocalTimeZoneScope.Use(zone))
        {
            Assert.That(TimeZoneInfo.Local.Id, Is.EqualTo(zone.Id));
            Assert.That(TimeZoneInfo.Local.SupportsDaylightSavingTime, Is.True);
            Assert.That(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToLocalTime().Hour, Is.EqualTo(11), "+11:00 in January");
        }

        Assert.That(TimeZoneInfo.Local.Id, Is.EqualTo(real));
    }

    /// <summary>Background threads reading <see cref="TimeZoneInfo.Local"/> cannot overwrite the scoped zone.</summary>
    [Test]
    public void TheScopeHoldsWhenBackgroundThreadsReadLocalTime()
    {
        var zone = LocalTimeZoneScope.Sydney();
        using var cts = new System.Threading.CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                _ = DateTime.Now;
                _ = TimeZoneInfo.Local.Id;
            }
        });

        try
        {
            for (var i = 0; i < 50; i++)
            {
                using var scope = LocalTimeZoneScope.Use(zone);
                Assert.That(TimeZoneInfo.Local.Id, Is.EqualTo(zone.Id));
            }
        }
        finally
        {
            cts.Cancel();
            reader.GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// What PostgreSQL's JSON of the account gives for the end (the time with the offset of the database session) and
    /// what the persistence's JSON deserializer (System.Text.Json) makes of it.
    /// </summary>
    private static DateTime ReadAsPersistenceDoes(DateTime utc, TimeZoneInfo sessionZone)
    {
        var withOffset = TimeZoneInfo.ConvertTime(new DateTimeOffset(utc), sessionZone);
        var json = JsonSerializer.Serialize(withOffset.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFzzz", System.Globalization.CultureInfo.InvariantCulture));
        return JsonSerializer.Deserialize<DateTime>(json);
    }

    /// <summary>The middle of the next repeated local hour of the zone, as UTC: its first and its second occurrence.</summary>
    private static DateTime[] RepeatedHour(TimeZoneInfo zone, DateTime utcNow)
    {
        for (var instant = utcNow; instant < utcNow.AddYears(2); instant = instant.AddMinutes(30))
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(instant, zone);
            if (zone.IsAmbiguousTime(local) && zone.IsDaylightSavingTime(new DateTimeOffset(instant)) && zone.IsAmbiguousTime(local.AddMinutes(-30)))
            {
                return [instant, instant + TimeSpan.FromHours(1)];
            }
        }

        throw new InvalidOperationException($"{zone.Id} has no repeated hour within two years.");
    }
}
