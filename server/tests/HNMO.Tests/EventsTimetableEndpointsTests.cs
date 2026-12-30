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
