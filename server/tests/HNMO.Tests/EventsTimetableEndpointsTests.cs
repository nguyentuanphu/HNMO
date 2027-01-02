// <copyright file="EventsTimetableEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Deterministic tests for <see cref="EventsTimetableEndpoints"/> covering <c>EV-T01..T02</c>.
/// </summary>
[TestFixture]
public sealed class EventsTimetableEndpointsTests
{
    /// <summary>EV-T01: Default OFF returns 403 feature_disabled; ON returns live timetable with ETag/304 and revision bump.</summary>
    [Test]
    public async Task DefaultOffReturns403AndOnSupportsETag304AndRevisionBump()
    {
        var missing = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Missing,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 0,
            IssuedAt: null,
            ExpiresAt: null,
            Message: "missing");
        Assert.That(
            PlayerInspectService.IsHubSwitchEnabled(EventsTimetableEndpoints.FeatureSwitchKey, missing),
            Is.False);

        var provider = new FakeScheduleProvider { Enabled = false };
        var ctxOff = CreateContext();
        var offResult = await EventsTimetableEndpoints.HandleGetAsync(ctxOff, provider, "s6");
        await offResult.ExecuteAsync(ctxOff);
        Assert.Multiple(() =>
        {
            Assert.That(ctxOff.Response.StatusCode, Is.EqualTo(403));
            Assert.That(ctxOff.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        });

        provider.Enabled = true;
        provider.Revision = 5;
        var ctxOn = CreateContext();
        var onResult = await EventsTimetableEndpoints.HandleGetAsync(ctxOn, provider, "s6");
        await onResult.ExecuteAsync(ctxOn);

        ctxOn.Response.Body.Position = 0;
        var dto = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctxOn.Response.Body);
        var etag1 = ctxOn.Response.Headers.ETag.ToString();

        Assert.Multiple(() =>
        {
            Assert.That(ctxOn.Response.StatusCode, Is.EqualTo(200));
            Assert.That(ctxOn.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, max-age=60"));
            Assert.That(etag1, Is.Not.Empty);
            Assert.That(dto?.ScheduleRevision, Is.EqualTo(5));
            Assert.That(dto?.RealmKey, Is.EqualTo("s6"));
            Assert.That(dto?.ServerTimeZoneId, Is.EqualTo("Australia/Sydney"));
            Assert.That(dto?.Events.Count, Is.EqualTo(4));
        });

        // Matching If-None-Match -> 304 Not Modified
        var ctx304 = CreateContext(ifNoneMatch: etag1);
        var notModifiedResult = await EventsTimetableEndpoints.HandleGetAsync(ctx304, provider, "s6");
        await notModifiedResult.ExecuteAsync(ctx304);
        Assert.Multiple(() =>
        {
            Assert.That(ctx304.Response.StatusCode, Is.EqualTo(304));
            Assert.That(ctx304.Response.Headers.ETag.ToString(), Is.EqualTo(etag1));
        });

        // Hot-Reload revision bump invalidates ETag and returns 200
        provider.Revision = 6;
        var ctxBump = CreateContext(ifNoneMatch: etag1);
        var bumpResult = await EventsTimetableEndpoints.HandleGetAsync(ctxBump, provider, "s6");
        await bumpResult.ExecuteAsync(ctxBump);
        Assert.Multiple(() =>
        {
            Assert.That(ctxBump.Response.StatusCode, Is.EqualTo(200));
            Assert.That(ctxBump.Response.Headers.ETag.ToString(), Is.Not.EqualTo(etag1));
        });
    }

    /// <summary>EV-T02: ServerNowUtc clock-skew alignment, status transitions, and Classic 0.97d filtering.</summary>
    [Test]
    public async Task ServerNowUtcStatusesAndClassicFilterWorkAccurately()
    {
        var provider = new FakeScheduleProvider { Enabled = true, Revision = 1 };

        var ctxS6 = CreateContext();
        await (await EventsTimetableEndpoints.HandleGetAsync(ctxS6, provider, "s6")).ExecuteAsync(ctxS6);
        ctxS6.Response.Body.Position = 0;
        var s6Dto = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctxS6.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(s6Dto?.ServerNowUtc, Is.EqualTo("2026-12-30T11:05:00Z"));
            Assert.That(s6Dto?.Events.First(e => e.EventId == "blood_castle").Status, Is.EqualTo("starting_soon"));
            Assert.That(s6Dto?.Events.First(e => e.EventId == "devil_square").Status, Is.EqualTo("open_now"));
            Assert.That(s6Dto?.Events.First(e => e.EventId == "golden_invasion").Status, Is.EqualTo("upcoming"));
            Assert.That(s6Dto?.Events.Any(e => e.EventId == "chaos_castle"), Is.True);
        });

        var ctxClassic = CreateContext();
        await (await EventsTimetableEndpoints.HandleGetAsync(ctxClassic, provider, "classic")).ExecuteAsync(ctxClassic);
        ctxClassic.Response.Body.Position = 0;
        var classicDto = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctxClassic.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(classicDto?.Events.Any(e => e.EventId == "chaos_castle"), Is.False);
            Assert.That(classicDto?.Events.Any(e => e.EventId == "blood_castle"), Is.True);
            Assert.That(classicDto?.Events.Any(e => e.EventId == "devil_square"), Is.True);
            Assert.That(classicDto?.Events.Any(e => e.EventId == "golden_invasion"), Is.True);
            Assert.That(classicDto?.Events.All(e => e.EntryLevelMax <= 350), Is.True);
        });
    }

    /// <summary>All four realms (s6, s9, arena, classic) are served with valid RealmKey and Classic filtering.</summary>
    [TestCase("s6", true)]
    [TestCase("s9", true)]
    [TestCase("arena", true)]
    [TestCase("classic", false)]
    public async Task AllFourRealmsReturnExpectedTimetableAsync(string realm, bool expectsChaosCastle)
    {
        var provider = new FakeScheduleProvider { Enabled = true, Revision = 1 };
        var ctx = CreateContext();
        await (await EventsTimetableEndpoints.HandleGetAsync(ctx, provider, realm)).ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        var dto = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctx.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(dto?.RealmKey, Is.EqualTo(realm));
            Assert.That(dto?.Events.Any(e => e.EventId == "chaos_castle"), Is.EqualTo(expectsChaosCastle));
            Assert.That(dto?.Events.Any(e => e.EventId == "blood_castle"), Is.True);
            Assert.That(dto?.Events.Any(e => e.EventId == "devil_square"), Is.True);
        });
    }

    /// <summary>Midnight rollover keeps late-night events active past 00:00 and picks next-day times accurately.</summary>
    [Test]
    public void TimetableEngineHandlesMidnightRolloverCorrectly()
    {
        var sydney = TimetableEngine.ResolveTimeZone("Australia/Sydney");
        var cfg = new TimetableConfiguration { TimeZoneId = "Australia/Sydney" };

        // 2026-12-30 23:50 AEDT (+11) = 2026-12-30T12:50:00Z
        var beforeMidnightUtc = new DateTime(2026, 12, 30, 12, 50, 0, DateTimeKind.Utc);
        var sources = new[]
        {
            new TimetableSourceItem
            {
                Id = "blood_castle",
                Category = "classic_instance",
                NameEn = "Blood Castle",
                DailyTimes = [new TimeOnly(0, 15), new TimeOnly(23, 55)],
                Duration = TimeSpan.FromMinutes(15),
            },
        };

        var snapBefore = TimetableEngine.BuildSnapshot(cfg, enabled: true, beforeMidnightUtc, sources, [], sydney);
        var expected2355Utc = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 30, 23, 55, 0), sydney);
        Assert.That(snapBefore.Entries[0].NextStartUtc, Is.EqualTo(expected2355Utc));

        // 2026-12-31 00:05 AEDT (+11) = 2026-12-30T13:05:00Z -> 23:55 event is active, next start is 00:15.
        var afterMidnightUtc = new DateTime(2026, 12, 30, 13, 5, 0, DateTimeKind.Utc);
        var snapAfter = TimetableEngine.BuildSnapshot(cfg, enabled: true, afterMidnightUtc, sources, [], sydney);
        var expected0015Utc = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 31, 0, 15, 0), sydney);
        Assert.Multiple(() =>
        {
            Assert.That(snapAfter.Entries[0].IsActive, Is.True);
            Assert.That(snapAfter.Entries[0].NextStartUtc, Is.EqualTo(expected0015Utc));
        });
    }

    /// <summary>DST spring-forward and fall-back transitions align between TimetableEngine and PeriodicTaskConfiguration.</summary>
    [Test]
    public void TimetableAndPeriodicTaskAlignAcrossSydneyDstFallBackAndSpringForward()
    {
        var sydney = TimetableEngine.ResolveTimeZone("Australia/Sydney");
        var cfg = new TimetableConfiguration { TimeZoneId = "Australia/Sydney" };

        // Fall-back: Sunday 2027-04-04 02:30 occurs twice (AEDT +11 = 15:30Z, AEST +10 = 16:30Z).
        var beforeFallBackUtc = new DateTime(2027, 4, 3, 14, 0, 0, DateTimeKind.Utc);
        var expectedFirstOccurrenceUtc = new DateTime(2027, 4, 3, 15, 30, 0, DateTimeKind.Utc);

        var sourceFallBack = new TimetableSourceItem
        {
            Id = "devil_square",
            Category = "classic_instance",
            NameEn = "Devil Square",
            DailyTimes = [new TimeOnly(2, 30)],
            Duration = TimeSpan.FromMinutes(15),
        };
        var taskFallBack = new HNMO.GameLogic.PlugIns.PeriodicTasks.PeriodicTaskConfiguration
        {
            Timetable = [new TimeOnly(2, 30)],
        };

        var snapFallBack = TimetableEngine.BuildSnapshot(cfg, enabled: true, beforeFallBackUtc, [sourceFallBack], [], sydney);
        var taskNextFallBack = taskFallBack.GetNextStartUtc(beforeFallBackUtc, sydney);
        Assert.Multiple(() =>
        {
            Assert.That(snapFallBack.Entries[0].NextStartUtc, Is.EqualTo(expectedFirstOccurrenceUtc));
            Assert.That(taskNextFallBack, Is.EqualTo(expectedFirstOccurrenceUtc));
        });

        // Spring-forward: Sunday 2026-10-04 02:30 does not exist (jumps 02:00 AEST -> 03:00 AEDT).
        var beforeSpringUtc = new DateTime(2026, 10, 3, 15, 0, 0, DateTimeKind.Utc);
        var taskSpring = new HNMO.GameLogic.PlugIns.PeriodicTasks.PeriodicTaskConfiguration
        {
            Timetable = [new TimeOnly(2, 30), new TimeOnly(4, 0)],
        };
        var expected0400Utc = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 4, 4, 0, 0), sydney);
        Assert.That(taskSpring.GetNextStartUtc(beforeSpringUtc, sydney), Is.EqualTo(expected0400Utc));

        var snapSpring = TimetableEngine.BuildSnapshot(cfg, enabled: true, beforeSpringUtc, [sourceFallBack], [], sydney);
        var expected0300Utc = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 4, 3, 0, 0), sydney);
        Assert.That(snapSpring.Entries[0].NextStartUtc, Is.EqualTo(expected0300Utc));
    }

    /// <summary>Host editing the timetable without a restart updates NextStartUtc and invalidates ETag immediately.</summary>
    [Test]
    public async Task HostScheduleEditWithoutRestartUpdatesNextStartAndInvalidatesETagAsync()
    {
        var now = new DateTime(2026, 12, 30, 11, 5, 0, DateTimeKind.Utc);
        var sydney = TimetableEngine.ResolveTimeZone("Australia/Sydney");
        var cfg = new TimetableConfiguration { TimeZoneId = "Australia/Sydney" };
        var provider = new EditableScheduleProvider { Enabled = true, Revision = 10, NowUtc = now, TimeZone = sydney, Config = cfg, BloodCastleTimes = [new TimeOnly(23, 0)] };

        var ctx1 = CreateContext();
        await (await EventsTimetableEndpoints.HandleGetAsync(ctx1, provider, "s6")).ExecuteAsync(ctx1);
        var etag1 = ctx1.Response.Headers.ETag.ToString();
        ctx1.Response.Body.Position = 0;
        var dto1 = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctx1.Response.Body);

        // Host edits Blood Castle schedule from 23:00 to 23:40 without restarting.
        provider.BloodCastleTimes = [new TimeOnly(23, 40)];
        provider.Revision = 11;

        var ctx2 = CreateContext(ifNoneMatch: etag1);
        await (await EventsTimetableEndpoints.HandleGetAsync(ctx2, provider, "s6")).ExecuteAsync(ctx2);
        var etag2 = ctx2.Response.Headers.ETag.ToString();
        ctx2.Response.Body.Position = 0;
        var dto2 = await JsonSerializer.DeserializeAsync<PortalEventsTimetableResponseDto>(ctx2.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(ctx2.Response.StatusCode, Is.EqualTo(200));
            Assert.That(etag2, Is.Not.EqualTo(etag1));
            Assert.That(dto1?.Events[0].NextStartUtc, Is.EqualTo("2026-12-30T12:00:00Z"));
            Assert.That(dto2?.Events[0].NextStartUtc, Is.EqualTo("2026-12-30T12:40:00Z"));
        });
    }

    private sealed class EditableScheduleProvider : IPortalEventsScheduleProvider
    {
        public bool Enabled { get; set; }

        public long Revision { get; set; }

        public DateTime NowUtc { get; set; }

        public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Utc;

        public TimetableConfiguration Config { get; set; } = new();

        public List<TimeOnly> BloodCastleTimes { get; set; } = [];

        public bool IsFeatureEnabled() => this.Enabled;

        public ValueTask<PortalEventsScheduleData> GetScheduleAsync(string realmKey, CancellationToken cancellationToken = default)
        {
            var snapshot = TimetableEngine.BuildSnapshot(
                this.Config,
                enabled: true,
                this.NowUtc,
                [
                    new TimetableSourceItem
                    {
                        Id = "blood_castle",
                        Category = "classic_instance",
                        NameEn = "Blood Castle",
                        NameVi = "Huyết Lâu",
                        DailyTimes = this.BloodCastleTimes,
                        Duration = TimeSpan.FromMinutes(15),
                    },
                ],
                [],
                this.TimeZone);
            return ValueTask.FromResult(new PortalEventsScheduleData { Snapshot = snapshot, ScheduleRevision = this.Revision });
        }
    }

    private static HttpContext CreateContext(string? ifNoneMatch = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var ctx = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("account", "player1")], "Portal")),
        };
        if (!string.IsNullOrEmpty(ifNoneMatch))
        {
            ctx.Request.Headers.IfNoneMatch = ifNoneMatch;
        }

        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    private sealed class FakeScheduleProvider : IPortalEventsScheduleProvider
    {
        public bool Enabled { get; set; }

        public long Revision { get; set; } = 1;

        public bool IsFeatureEnabled() => this.Enabled;

        public ValueTask<PortalEventsScheduleData> GetScheduleAsync(string realmKey, CancellationToken cancellationToken = default)
        {
            var now = new DateTime(2026, 12, 30, 11, 5, 0, DateTimeKind.Utc);
            var snapshot = new TimetableSnapshot
            {
                Enabled = true,
                NowUtc = now,
                TimeZoneId = "Australia/Sydney",
                FindGmWinners = [],
                Entries =
                [
                    new TimetableComputedEntry
                    {
                        Id = "blood_castle",
                        Category = "classic_instance",
                        NameEn = "Blood Castle",
                        NameVi = "Huyết Lâu",
                        MapsEn = "Blood Castle",
                        MapsVi = "Huyết Lâu",
                        DropsEn = "Jewels",
                        DropsVi = "Ngọc",
                        ScheduleText = "Every 2h",
                        DurationMinutes = 15,
                        IsActive = false,
                        NextStartUtc = now.AddMinutes(25),
                    },
                    new TimetableComputedEntry
                    {
                        Id = "devil_square",
                        Category = "classic_instance",
                        NameEn = "Devil Square",
                        NameVi = "Quảng Trường Quỷ",
                        MapsEn = "Devil Square",
                        MapsVi = "Quảng Trường Quỷ",
                        DropsEn = "EXP",
                        DropsVi = "EXP",
                        ScheduleText = "Every 2h",
                        DurationMinutes = 20,
                        IsActive = true,
                        NextStartUtc = now.AddMinutes(-5),
                        EndsAtUtc = now.AddMinutes(15),
                    },
                    new TimetableComputedEntry
                    {
                        Id = "chaos_castle",
                        Category = "classic_instance",
                        NameEn = "Chaos Castle",
                        NameVi = "Hỗn Nguyên Lâu",
                        MapsEn = "Chaos Castle",
                        MapsVi = "Hỗn Nguyên Lâu",
                        DropsEn = "Ancient",
                        DropsVi = "Đồ Thần",
                        ScheduleText = "Every 4h",
                        DurationMinutes = 10,
                        IsActive = false,
                        NextStartUtc = now.AddHours(2),
                    },
                    new TimetableComputedEntry
                    {
                        Id = "golden_invasion",
                        Category = "invasion",
                        NameEn = "Golden Invasion",
                        NameVi = "Binh Đoàn Vàng",
                        MapsEn = "Lorencia, Noria, Devias",
                        MapsVi = "Lorencia, Noria, Devias",
                        DropsEn = "Box of Kundun",
                        DropsVi = "Hộp Kundun",
                        ScheduleText = "Every 3h",
                        DurationMinutes = 30,
                        IsActive = false,
                        NextStartUtc = now.AddMinutes(45),
                    },
                ],
            };

            return ValueTask.FromResult(new PortalEventsScheduleData
            {
                Snapshot = snapshot,
                ScheduleRevision = this.Revision,
            });
        }
    }
}
