// <copyright file="SeasonDiagnosticsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.Diagnostics;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Deterministic tests for <see cref="SeasonDiagnosticsCollector"/> and <see cref="SeasonDiagnosticsEndpoints"/>
/// covering <c>DIAG-T02..T04</c>.
/// </summary>
[TestFixture]
public sealed class SeasonDiagnosticsTests
{
    /// <summary>DIAG-T02: Returns CPU, tick latency, RAM, PG16, network, counts, no-store, and zero PII.</summary>
    [Test]
    public async Task SnapshotIncludesAllMetricsZeroPiiAndNoStoreHeader()
    {
        var collector = new SeasonDiagnosticsCollector(
            "s6",
            utcNow: () => new DateTime(2026, 12, 31, 0, 40, 0, DateTimeKind.Utc),
            processSampler: () => new ProcessResourceSample(18.4, 31.2, 742, 24.5));

        collector.RecordTickLatency(4.0);
        collector.RecordTickLatency(5.0);
        collector.RecordTickLatency(11.2);
        collector.SetCounts(realPlayers: 12, bots: 10, activeMonsters: 1180, activeMaps: 16);
        collector.SetNetwork(kbpsIn: 46.2, kbpsOut: 128.7, connections: 42, wsRelayConnections: 14);
        collector.SetPostgres(cpuPercent: 3.1, ramMb: 218);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketActiveMapsMonsters, 600);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketAiBots, 300);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketPostgresql, 100);

        var provider = new FakeSeasonDiagnosticsProvider { Collector = collector };
        var ctx = CreateContext(authenticated: true, isAdmin: true);
        var result = await SeasonDiagnosticsEndpoints.HandleGetAsync(ctx, provider, "s6");
        await result.ExecuteAsync(ctx);

        ctx.Response.Body.Position = 0;
        var json = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
        var dto = JsonSerializer.Deserialize<SeasonDiagnosticsSnapshotDto>(json);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(ctx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto!.SchemaVersion, Is.EqualTo(1));
            Assert.That(dto.RealmKey, Is.EqualTo("s6"));
            Assert.That(dto.Online, Is.True);
            Assert.That(dto.Cpu.SeasonPercent, Is.EqualTo(18.4));
            Assert.That(dto.Cpu.OsTotalPercent, Is.EqualTo(31.2));
            Assert.That(dto.TickLatencyMs.P95, Is.EqualTo(11.2));
            Assert.That(dto.Memory.SeasonRamMb, Is.EqualTo(742));
            Assert.That(dto.Memory.OsRamPercent, Is.EqualTo(24.5));
            Assert.That(dto.Postgres.CpuPercent, Is.EqualTo(3.1));
            Assert.That(dto.Postgres.RamMb, Is.EqualTo(218));
            Assert.That(dto.Network.KbpsIn, Is.EqualTo(46.2));
            Assert.That(dto.Network.KbpsOut, Is.EqualTo(128.7));
            Assert.That(dto.Network.Connections, Is.EqualTo(42));
            Assert.That(dto.Network.WsRelayConnections, Is.EqualTo(14));
            Assert.That(dto.Counts.RealPlayers, Is.EqualTo(12));
            Assert.That(dto.Counts.Bots, Is.EqualTo(10));
            Assert.That(dto.Counts.ActiveMonsters, Is.EqualTo(1180));
            Assert.That(dto.Counts.ActiveMaps, Is.EqualTo(16));
            Assert.That(json, Does.Not.Contain("github" + ".com"));
            Assert.That(json, Does.Not.Contain("192.168."));
        });
    }

    /// <summary>DIAG-T03: Simulated 40-bot high-tick scenario ranks ai_bots #1 with localized EN/VI hint.</summary>
    [Test]
    public void FortyBotHighTickRanksAiBotsFirstWithEnViSuggestions()
    {
        var collector = new SeasonDiagnosticsCollector("s6");
        collector.SetCounts(realPlayers: 12, bots: 40, activeMonsters: 800, activeMaps: 12);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketAiBots, 4000);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketActiveMapsMonsters, 3000);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketEventsBossItemTrail, 2000);
        collector.RecordBucketTicks(SeasonDiagnosticsCollector.BucketPostgresql, 1000);

        var snapshot = collector.CreateSnapshot();

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Hotspots, Has.Count.EqualTo(4));
            Assert.That(snapshot.Hotspots[0].Source, Is.EqualTo(SeasonDiagnosticsCollector.BucketAiBots));
            Assert.That(snapshot.Hotspots[0].EstimatedTickSharePercent, Is.EqualTo(40));
            Assert.That(snapshot.Hotspots[0].Severity, Is.EqualTo("warn"));
            Assert.That(snapshot.Hotspots[0].Suggestion.En, Does.Contain("40 Bots").And.Contain("20 bots"));
            Assert.That(snapshot.Hotspots[0].Suggestion.Vi, Does.Contain("40 Bot").And.Contain("20 bot"));
            Assert.That(
                snapshot.Hotspots[0].EstimatedTickSharePercent,
                Is.GreaterThanOrEqualTo(snapshot.Hotspots[1].EstimatedTickSharePercent));
        });
    }

    /// <summary>DIAG-T04: Rejects unauthenticated/non-admin callers and degrades cleanly when realm is offline.</summary>
    [Test]
    public async Task RejectsUnauthorizedAndHandlesOfflineRealmCleanly()
    {
        var provider = new FakeSeasonDiagnosticsProvider { ThrowOnGet = true };

        var unauthCtx = CreateContext(authenticated: false, isAdmin: false);
        var unauthResult = await SeasonDiagnosticsEndpoints.HandleGetAsync(unauthCtx, provider, "s9");
        await unauthResult.ExecuteAsync(unauthCtx);

        var viewerCtx = CreateContext(authenticated: true, isAdmin: false);
        var viewerResult = await SeasonDiagnosticsEndpoints.HandleGetAsync(viewerCtx, provider, "s9");
        await viewerResult.ExecuteAsync(viewerCtx);

        var adminCtx = CreateContext(authenticated: true, isAdmin: true);
        var offlineResult = await SeasonDiagnosticsEndpoints.HandleGetAsync(adminCtx, provider, "s9");
        await offlineResult.ExecuteAsync(adminCtx);

        adminCtx.Response.Body.Position = 0;
        var dto = await JsonSerializer.DeserializeAsync<SeasonDiagnosticsSnapshotDto>(adminCtx.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(unauthCtx.Response.StatusCode, Is.EqualTo(401));
            Assert.That(unauthCtx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(viewerCtx.Response.StatusCode, Is.EqualTo(403));
            Assert.That(viewerCtx.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            Assert.That(adminCtx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto!.Online, Is.False);
            Assert.That(dto.Status, Is.EqualTo("offline"));
            Assert.That(dto.RealmKey, Is.EqualTo("s9"));
        });
    }

    private static DefaultHttpContext CreateContext(bool authenticated, bool isAdmin)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        var ctx = new DefaultHttpContext
        {
            RequestServices = services,
        };
        ctx.Response.Body = new MemoryStream();

        if (authenticated)
        {
            var claims = isAdmin
                ? new[] { new Claim(ClaimTypes.Name, "host"), new Claim(ClaimTypes.Role, AdminRoles.Administrator) }
                : new[] { new Claim(ClaimTypes.Name, "viewer"), new Claim(ClaimTypes.Role, AdminRoles.Viewer) };
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        return ctx;
    }

    private sealed class FakeSeasonDiagnosticsProvider : ISeasonDiagnosticsProvider
    {
        public SeasonDiagnosticsCollector? Collector { get; set; }

        public bool ThrowOnGet { get; set; }

        public Task<SeasonDiagnosticsSnapshotDto> GetSnapshotAsync(string realmKey, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnGet)
            {
                throw new InvalidOperationException("Realm unreachable");
            }

            return Task.FromResult((this.Collector ?? new SeasonDiagnosticsCollector(realmKey)).CreateSnapshot());
        }
    }
}
