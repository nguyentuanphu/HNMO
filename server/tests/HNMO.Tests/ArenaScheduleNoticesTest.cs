// <copyright file="ArenaScheduleNoticesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Persistence;

/// <summary>The Arena's battles on the home servers: the notices, the events timetable and the web push category.</summary>
[TestFixture]
public sealed class ArenaScheduleNoticesTest
{
    private static readonly ArenaScheduleEntry GuildWar = new("guildwar", "Sat, Sun", "21:00", new DateTime(2026, 11, 21, 10, 0, 0, DateTimeKind.Utc), DateTime.UtcNow);

    /// <summary>The notice names the host server time, the map and how to get there, in English and Vietnamese.</summary>
    [Test]
    public void TheNoticeSaysWhenAndWhere()
    {
        var (en, vi) = ArenaScheduleNoticesPlugIn.NoticeOf(GuildWar, starting: false, ArenaRanking.SydneyTime);
        Assert.That(en, Does.Contain("Guild war at 21:00 (server time)").And.Contain("Valley of Loren").And.Contain("Arena Herald"));
        Assert.That(vi, Does.Contain("Bang chiến lúc 21:00 (giờ server)"));

        var hcm = HNMO.Interfaces.HnmoTime.ResolveZone("Asia/Ho_Chi_Minh");
        var (enHcm, viHcm) = ArenaScheduleNoticesPlugIn.NoticeOf(GuildWar, starting: false, hcm);
        Assert.That(enHcm, Does.Contain("Guild war at 17:00 (server time)"));
        Assert.That(viHcm, Does.Contain("Bang chiến lúc 17:00 (giờ server)"));

        var royale = GuildWar with { Kind = "royale" };
        Assert.That(ArenaScheduleNoticesPlugIn.NoticeOf(royale, starting: true, ArenaRanking.SydneyTime).En, Does.Contain("battle royale starts now"));
        Assert.That(ArenaScheduleNoticesPlugIn.NoticeOf(royale, starting: false, hcm).En, Does.Contain("Battle royale at 17:00 (server time)"));
    }

    /// <summary>Sydney keeps the same times and handles DST transitions; another host zone uses its own offset.</summary>
    [Test]
    public void NextStartAndNotices_FollowHostTimeZone_AndDstChange()
    {
        var sydney = ArenaRanking.SydneyTime;
        var hcm = HNMO.Interfaces.HnmoTime.ResolveZone("Asia/Ho_Chi_Minh");

        // 2026-04-05 is Sydney DST fall-back (03:00 AEDT +11 -> 02:00 AEST +10).
        // 2026-04-04 16:30 UTC is 2026-04-05 03:30 AEDT (+11) / 02:30 AEST (+10): 21:00 Sydney is 11:00 UTC (+10).
        var dstDay = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc); // 10:00 AEST in Sydney
        var sydneyWar = ArenaGuildWarEngine.NextStart([DayOfWeek.Sunday], [new TimeOnly(21, 0)], sydney, dstDay);
        Assert.That(sydneyWar, Is.EqualTo(new DateTime(2026, 4, 5, 11, 0, 0, DateTimeKind.Utc)));

        var hcmWar = ArenaGuildWarEngine.NextStart([DayOfWeek.Sunday], [new TimeOnly(21, 0)], hcm, dstDay);
        Assert.That(hcmWar, Is.EqualTo(new DateTime(2026, 4, 5, 14, 0, 0, DateTimeKind.Utc)));

        var sydneyRoyale = ArenaRoyaleEngine.NextStart([new TimeOnly(20, 0)], sydney, dstDay);
        Assert.That(sydneyRoyale, Is.EqualTo(new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc)));

        var hcmRoyale = ArenaRoyaleEngine.NextStart([new TimeOnly(20, 0)], hcm, dstDay);
        Assert.That(hcmRoyale, Is.EqualTo(new DateTime(2026, 4, 5, 13, 0, 0, DateTimeKind.Utc)));
    }

    /// <summary>A published battle becomes a timetable entry with its days, times and next start.</summary>
    [Test]
    public void ABattleIsATimetableEntry()
    {
        var item = TimetableSourceCollector.FromArena(GuildWar);
        Assert.That(item.Id, Is.EqualTo("arena-guildwar"));
        Assert.That(item.AllowedDays, Is.EqualTo(new[] { DayOfWeek.Saturday, DayOfWeek.Sunday }));
        Assert.That(item.DailyTimes, Is.EqualTo(new[] { new TimeOnly(21, 0) }));
        Assert.That(item.ExplicitNextStartUtc, Is.EqualTo(GuildWar.NextStartUtc));
        Assert.That(item.NameVi, Is.EqualTo("Đấu trường: bang chiến"));
    }

    /// <summary>The web push alerts file the Arena's battles under their own category, offered by default.</summary>
    [Test]
    public void WebPushHasAnArenaCategory()
    {
        var entry = new TimetableComputedEntry { Id = "arena-royale", Category = "event", NameEn = "", NameVi = "", MapsEn = "", MapsVi = "", DropsEn = "", DropsVi = "", ScheduleText = "" };
        Assert.That(EventAlertsEngine.ClassifyCategoryKey(entry), Is.EqualTo("arena"));
        Assert.That(new EventAlertsConfiguration().AvailableCategories, Does.Contain("arena"));
    }
}
