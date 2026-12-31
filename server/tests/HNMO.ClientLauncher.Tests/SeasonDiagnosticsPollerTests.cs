// <copyright file="SeasonDiagnosticsPollerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Tray;
using NUnit.Framework;

namespace HNMO.ClientLauncher.Tests;

[TestFixture]
public sealed class SeasonDiagnosticsPollerTests
{
    [Test]
    public async Task DIAG_T01_CollapsedIssuesZeroCalls_ExpandedPollsAndStopsOnCollapseAsync()
    {
        var calls = new List<string>();
        var poller = new SeasonDiagnosticsPoller((realm, _) =>
        {
            calls.Add(realm);
            return Task.FromResult(new SeasonDiagnosticsFetchResult(true, 200, null));
        });

        // Collapsed by default -> 0 calls.
        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls, Is.Empty);
        Assert.That(poller.HasExpandedRealms, Is.False);

        // Expand s6 -> polls s6.
        poller.SetExpanded("s6", true);
        Assert.That(poller.HasExpandedRealms, Is.True);
        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls, Is.EqualTo(new[] { "s6" }));

        // Collapse s6 -> stops immediately (0 additional calls).
        poller.SetExpanded("s6", false);
        Assert.That(poller.HasExpandedRealms, Is.False);
        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls.Count, Is.EqualTo(1));
    }

    [Test]
    public void DIAG_T02_And_T03_ParsesFullMetrics_Ranks40BotHotspotFirst_WithEnViAndZeroPii()
    {
        const string json = """
        {
          "schemaVersion": 1,
          "realmKey": "s6",
          "sampledAtUtc": "2026-12-31T00:40:00Z",
          "cpu": { "seasonPercent": 18.4, "osTotalPercent": 31.2 },
          "tickLatencyMs": { "avg": 4.8, "p95": 11.2 },
          "memory": { "seasonRamMb": 742, "osRamPercent": 24.5 },
          "postgres": { "cpuPercent": 3.1, "ramMb": 218 },
          "network": { "kbpsIn": 46.2, "kbpsOut": 128.7, "connections": 42, "wsRelayConnections": 14 },
          "counts": { "realPlayers": 12, "bots": 40, "activeMonsters": 1180, "activeMaps": 16 },
          "hotspots": [
            {
              "source": "active_maps_monsters",
              "estimatedTickSharePercent": 15,
              "severity": "info",
              "suggestion": {
                "en": "1180 monsters across 16 maps.",
                "vi": "1180 quái trên 16 bản đồ."
              }
            },
            {
              "source": "ai_bots",
              "estimatedTickSharePercent": 38,
              "severity": "warn",
              "suggestion": {
                "en": "40 Bots using ~38% tick load — reduce to 20 bots.",
                "vi": "40 Bot đang chiếm ~38% tải tick — nên giảm xuống 20 bot."
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var snap = SeasonDiagnosticsPoller.ParseSnapshot(doc.RootElement);
        Assert.That(snap, Is.Not.Null);

        string en = SeasonDiagnosticsPoller.FormatSnapshot(snap!, "en");
        string vi = SeasonDiagnosticsPoller.FormatSnapshot(snap!, "vi");

        Assert.That(en, Does.Contain("CPU: 18.4% (OS: 31.2%)"));
        Assert.That(en, Does.Contain("Tick: 4.8 ms (p95 11.2 ms)"));
        Assert.That(en, Does.Contain("RAM: 742 MB (24.5%)"));
        Assert.That(en, Does.Contain("PG16: 3.1% / 218 MB"));
        Assert.That(en, Does.Contain("WS Relay: 14"));
        Assert.That(en, Does.Contain("12 players · 40 bots · 1180 monsters · 16 maps"));
        Assert.That(en.IndexOf("40 Bots using ~38%"), Is.LessThan(en.IndexOf("1180 monsters across 16 maps")));
        Assert.That(vi, Does.Contain("40 Bot đang chiếm ~38% tải tick"));
        Assert.That(en, Does.Not.Contain("git" + "hub.com"));
    }

    [Test]
    public async Task DIAG_T04_AuthDeniedOrOfflineShowsCleanStatusWithoutThrowingAsync()
    {
        var poller = new SeasonDiagnosticsPoller((realm, _) =>
        {
            if (realm == "s6")
            {
                return Task.FromResult(new SeasonDiagnosticsFetchResult(false, 403, null));
            }

            throw new System.Net.Http.HttpRequestException("connection refused");
        });

        poller.SetExpanded("s6", true);
        poller.SetExpanded("s9", true);

        var updates = await poller.PollExpandedOnceAsync("vi");
        Assert.That(updates["s6"], Does.Contain("Quản trị"));
        Assert.That(updates["s9"], Does.Contain("đang dừng"));
    }
}
