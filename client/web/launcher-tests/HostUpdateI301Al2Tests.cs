// <copyright file="HostUpdateI301Al2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Tray;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Unit tests for 1.0.9 i301 Slice AL-2: full-split Shared Host + symmetric 4-realm updater/wiring,
/// start/stop/health-check ordering, 0-season Shared Host mode, and EN/VI tray state/settings.
/// </summary>
[TestFixture]
public class HostUpdateI301Al2Tests
{
    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
    private static readonly TimeOnly Four = new(4, 0);

    [Test]
    public void FullSplitSharedHostPinsSharedAndMapsAllFourRealmsWithSplitS6AtPlusFour()
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var topology = UpdateApplier.ResolveHostPortTopology(settings);

        Assert.Multiple(() =>
        {
            Assert.That(topology.StandaloneSharedHostMode, Is.True);
            Assert.That(topology.SplitSeasonSixDatabase, Is.True);
            Assert.That(topology.IsZeroSeasonSharedHost, Is.False);
            Assert.That(topology.PrimaryAdminPort, Is.EqualTo(8095));
            Assert.That(topology.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(topology.Realms.Select(r => (r.Season, r.AdminPort, r.GamePortOffset, r.SplitDatabase)), Is.EqualTo(new[]
            {
                ("s6", 8099, 0, true),
                ("s9", 8096, 100, true),
                ("arena", 8097, 200, true),
                ("classic", 8098, 300, true),
            }));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true), Is.EqualTo(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset));
            Assert.That(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset, Is.EqualTo(4));
            Assert.That(UpdateApplier.SharedHostRealmId, Is.EqualTo("shared"));
            Assert.That(TrayState.SharedHostRealmId, Is.EqualTo("shared"));
            Assert.That(TrayState.SplitSeasonSixAdminPortOffset, Is.EqualTo(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset));
            Assert.That(topology.ExtraAdminPorts, Is.EqualTo(new[] { 8099, 8096, 8097, 8098 }));
            Assert.That(topology.ExtraTcpPorts, Is.EqualTo(new[] { 55432, 44406 }));
        });
    }

    [Test]
    public void FullSplitSharedHostSupportsZeroSeasonClassicOnlyS9OnlyAndArenaGuard()
    {
        var zeroSeason = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };

        var zeroTopo = UpdateApplier.ResolveHostPortTopology(zeroSeason);
        Assert.Multiple(() =>
        {
            Assert.That(zeroTopo.IsZeroSeasonSharedHost, Is.True);
            Assert.That(zeroTopo.PrimaryAdminPort, Is.EqualTo(18095));
            Assert.That(zeroTopo.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(zeroTopo.Realms, Is.Empty);
            Assert.That(zeroTopo.ExtraAdminPorts, Is.Empty);
            Assert.That(zeroTopo.ExtraTcpPorts, Is.EqualTo(new[] { 55432, 44406 }));
        });

        // One other season is enough for the Arena, also Season 9 alone.
        var s9WithArena = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };

        var s9Topo = UpdateApplier.ResolveHostPortTopology(s9WithArena);
        Assert.Multiple(() =>
        {
            Assert.That(s9Topo.IsZeroSeasonSharedHost, Is.False);
            Assert.That(s9Topo.PrimaryAdminPort, Is.EqualTo(18095));
            Assert.That(s9Topo.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(s9Topo.Realms.Select(r => (r.Season, r.AdminPort, r.GamePortOffset)), Is.EqualTo(new[]
            {
                ("s9", 18096, 100),
                ("arena", 18097, 200),
            }));
            Assert.That(s9Topo.ExtraAdminPorts, Is.EqualTo(new[] { 18096, 18097 }));
        });

        // The Arena alone stays off: its players come from another season.
        var arenaAlone = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };

        var arenaTopo = UpdateApplier.ResolveHostPortTopology(arenaAlone);
        Assert.Multiple(() =>
        {
            Assert.That(arenaTopo.IsZeroSeasonSharedHost, Is.True);
            Assert.That(arenaTopo.Realms, Is.Empty);
            Assert.That(arenaTopo.ExtraAdminPorts, Is.Empty);
        });

        // Classic + Arena satisfies HnmoSeasonInstance.HasArenaDependencies(s6: false, s9: false, classic: true).
        var classicWithArena = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var classicTopo = UpdateApplier.ResolveHostPortTopology(classicWithArena);
        Assert.Multiple(() =>
        {
            Assert.That(classicTopo.IsZeroSeasonSharedHost, Is.False);
            Assert.That(classicTopo.PrimaryAdminPort, Is.EqualTo(18095));
            Assert.That(classicTopo.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(classicTopo.Realms.Select(r => (r.Season, r.AdminPort, r.GamePortOffset)), Is.EqualTo(new[]
            {
                ("arena", 18097, 200),
                ("classic", 18098, 300),
            }));
            Assert.That(classicTopo.ExtraAdminPorts, Is.EqualTo(new[] { 18097, 18098 }));
        });
    }

    [Test]
    public void LegacyAllInOneModeIncludesClassicAndPreservesFloatingPrimaryPromotion()
    {
        var allFourLegacy = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var allTopo = UpdateApplier.ResolveHostPortTopology(allFourLegacy, splitSeasonSixOverride: false);
        Assert.Multiple(() =>
        {
            Assert.That(allTopo.PrimaryAdminPort, Is.EqualTo(18095));
            Assert.That(allTopo.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(allTopo.ExtraAdminPorts, Is.EqualTo(new[] { 18096, 18097, 18098 }));
            Assert.That(allTopo.ExtraTcpPorts, Is.EqualTo(new[] { 55432, 44406, 44506, 44606, 44706 }));
        });

        var classicOnlyLegacy = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 18095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var classicTopo = UpdateApplier.ResolveHostPortTopology(classicOnlyLegacy, splitSeasonSixOverride: false);
        Assert.Multiple(() =>
        {
            Assert.That(classicTopo.PrimaryAdminPort, Is.EqualTo(18098));
            Assert.That(classicTopo.PrimaryConnectServerPort, Is.EqualTo(44706));
            Assert.That(classicTopo.ExtraAdminPorts, Is.Empty);
            Assert.That(classicTopo.ExtraTcpPorts, Is.EqualTo(new[] { 55432, 44706 }));
        });
    }

    [Test]
    public void HostUpdateWiringResolvesSharedHostPlusFourS6AndReverseOrderNotices()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            StandaloneSharedHostMode = true,
        };

        var allFour = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var adminUrls = HostUpdateWiring.ResolveAdminUrls(options, allFour);
        var noticeUrls = HostUpdateWiring.ResolveRealmNoticeUrls(options, allFour);
        var logUrl = HostUpdateWiring.ResolvePrimaryLogAdminUrl(options, allFour);

        Assert.Multiple(() =>
        {
            Assert.That(logUrl, Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(adminUrls, Is.EqualTo(new[]
            {
                "http://127.0.0.1:8095", // Shared Host (+0)
                "http://127.0.0.1:8099", // Split S6 (+4)
                "http://127.0.0.1:8096", // S9 (+1)
                "http://127.0.0.1:8097", // Arena (+2)
                "http://127.0.0.1:8098", // Classic (+3)
            }));
            Assert.That(noticeUrls, Is.EqualTo(new[]
            {
                "http://127.0.0.1:8097", // Arena first
                "http://127.0.0.1:8098", // Classic
                "http://127.0.0.1:8096", // S9
                "http://127.0.0.1:8099", // Split S6 (+4)
            }));
            Assert.That(noticeUrls, Does.Not.Contain("http://127.0.0.1:8095"));
        });

        var zeroSeason = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HostUpdateWiring.ResolvePrimaryLogAdminUrl(options, zeroSeason), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(HostUpdateWiring.ResolveAdminUrls(options, zeroSeason), Is.EqualTo(new[] { "http://127.0.0.1:8095" }));
            Assert.That(HostUpdateWiring.ResolveRealmNoticeUrls(options, zeroSeason), Is.Empty);
        });
    }

    [Test]
    public async Task LauncherHostUpdateActionsRoutesLogsToSharedHostAndNoticesToRealmsOnlyAsync()
    {
        var root = CreateTempRoot();
        try
        {
            var saveDir = Path.Combine(root, "save");
            Directory.CreateDirectory(saveDir);
            var posted = new List<(string Url, string Body)>();
            var handler = new StubHttpHandler(async (req, ct) =>
            {
                var body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                posted.Add((req.RequestUri!.ToString(), body));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"players":2,"saved":2}""") };
            });

            var factory = new StubClientFactory(handler);
            var updater = new HnmoUpdater(root, saveDir, 8080, 8095, factory, NullLogger.Instance);
            using var http = new HttpClient(handler, disposeHandler: false);

            var options = new LauncherOptions
            {
                AdminUrl = "http://127.0.0.1:8095",
                StandaloneSharedHostMode = true,
            };
            var fullSplit = new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };

            var actions = new LauncherHostUpdateActions(
                updater,
                saveDir,
                () => HostUpdateWiring.ResolveAdminUrls(options, fullSplit),
                "host-tok",
                http,
                () => (true, "ok"),
                () => Sydney,
                NullLogger.Instance,
                () => HostUpdateWiring.ResolveRealmNoticeUrls(options, fullSplit),
                () => HostUpdateWiring.ResolvePrimaryLogAdminUrl(options, fullSplit));

            await actions.LogAsync("Shared Host update check passed", CancellationToken.None).ConfigureAwait(false);
            await actions.NoticeAsync(0, savePlayers: true, CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(posted, Has.Count.EqualTo(5));
                Assert.That(posted[0].Url, Is.EqualTo("http://127.0.0.1:8095/api/host-setup/update-notice"));
                Assert.That(posted[0].Body, Does.Contain("Shared Host update check passed"));
                Assert.That(posted.Skip(1).Select(p => p.Url), Is.EqualTo(new[]
                {
                    "http://127.0.0.1:8097/api/host-setup/update-notice",
                    "http://127.0.0.1:8098/api/host-setup/update-notice",
                    "http://127.0.0.1:8096/api/host-setup/update-notice",
                    "http://127.0.0.1:8099/api/host-setup/update-notice",
                }));
            });

            // 0-season Shared Host mode: LogAsync reaches Shared Host, NoticeAsync emits 0 realm notice requests.
            posted.Clear();
            var zeroSeason = new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = false,
            };
            var zeroActions = new LauncherHostUpdateActions(
                updater,
                saveDir,
                () => HostUpdateWiring.ResolveAdminUrls(options, zeroSeason),
                "host-tok",
                http,
                () => (true, "ok"),
                () => Sydney,
                NullLogger.Instance,
                () => HostUpdateWiring.ResolveRealmNoticeUrls(options, zeroSeason),
                () => HostUpdateWiring.ResolvePrimaryLogAdminUrl(options, zeroSeason));

            await zeroActions.LogAsync("Zero-season Shared Host update ready", CancellationToken.None).ConfigureAwait(false);
            await zeroActions.NoticeAsync(0, savePlayers: true, CancellationToken.None).ConfigureAwait(false);

            Assert.That(posted.Select(p => p.Url), Is.EqualTo(new[] { "http://127.0.0.1:8095/api/host-setup/update-notice" }));
        }
        finally
        {
            CleanupDir(root);
        }
    }

    [Test]
    public async Task ZeroSeasonSharedHostPlannerAndServiceInstallAtQuietTimeWithoutPlayerCountdownAsync()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-al2-zero-" + Guid.NewGuid().ToString("N"));
        try
        {
            var release = new LatestRelease("1.0.9", "2026-12-20", "Shared host update.", "Cập nhật Shared Host.");
            var clock = new ManualClock(TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 19, 21, 0, 0), Sydney));
            var actions = new RecordingHostUpdateActions();
            var service = new HostUpdateService(
                save,
                actions,
                _ => Task.FromResult<(LatestRelease?, string?)>((release, null)),
                () => (Four, Sydney),
                clock,
                NullLogger.Instance,
                () => (StandaloneSharedHostMode: true, HasPlayableRealms: false));

            await service.TickAsync(true, CancellationToken.None).ConfigureAwait(false);
            var initialView = service.View();
            Assert.Multiple(() =>
            {
                Assert.That(initialView.StandaloneSharedHostMode, Is.True);
                Assert.That(initialView.IsZeroSeasonSharedHost, Is.True);
                Assert.That(initialView.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
            });

            var quietUtc = initialView.ScheduledUtc!.Value;
            clock.Now = quietUtc.AddMinutes(-30);
            await service.TickAsync(false, CancellationToken.None).ConfigureAwait(false);
            Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.Ready));
            Assert.That(actions.Events, Is.EqualTo(new[] { "prepare" }));

            // At quiet time, 0-season Shared Host installs directly without sending player countdown notices.
            clock.Now = quietUtc;
            await service.TickAsync(false, CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.Installing));
                Assert.That(actions.Events, Is.EqualTo(new[] { "prepare", "install" }));
                Assert.That(actions.Notices, Is.Empty);
                Assert.That(actions.Logs.Any(l => l.Contains("0 playable seasons", StringComparison.OrdinalIgnoreCase)), Is.True);
            });
        }
        finally
        {
            CleanupDir(save);
        }
    }

    [Test]
    public async Task StartSharedHostThenRealmsEnforcesHealthBeforeRealmStartAndAbortsOnUnhealthySharedHostAsync()
    {
        var topology = UpdateApplier.ResolveHostPortTopology(new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });

        var healthyResult = await UpdateApplier.StartSharedHostThenRealmsAsync(
            topology,
            _ => Task.FromResult(true),
            _ => Task.FromResult(true),
            (realm, _) => Task.FromResult(true),
            (realm, _) => Task.FromResult(true),
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(healthyResult.Ok, Is.True);
            Assert.That(healthyResult.Steps, Is.EqualTo(new[]
            {
                "start:shared",
                "healthy:shared",
                "start:s6", "healthy:s6",
                "start:s9", "healthy:s9",
                "start:classic", "healthy:classic",
                "start:arena", "healthy:arena", // Arena starts after S6 + S9
            }));
        });

        // Negative control: if Shared Host fails health verification, NO realm is started.
        var realmStartCalled = false;
        var unhealthyResult = await UpdateApplier.StartSharedHostThenRealmsAsync(
            topology,
            _ => Task.FromResult(true),
            _ => Task.FromResult(false),
            (_, _) =>
            {
                realmStartCalled = true;
                return Task.FromResult(true);
            },
            null,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(unhealthyResult.Ok, Is.False);
            Assert.That(realmStartCalled, Is.False);
            Assert.That(unhealthyResult.Steps, Is.EqualTo(new[] { "start:shared" }));
            Assert.That(unhealthyResult.Error, Does.Contain("Shared Host"));
        });
    }

    [Test]
    public async Task StopRealmsThenSharedHostStopsRealmsFirstAndProtectsSharedHostOnRealmFailureAsync()
    {
        var topology = UpdateApplier.ResolveHostPortTopology(new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });

        var cleanStop = await UpdateApplier.StopRealmsThenSharedHostAsync(
            topology,
            (realm, _) => Task.FromResult(true),
            _ => Task.FromResult(true),
            forceSharedHostStopOnRealmFailure: false,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(cleanStop.Ok, Is.True);
            Assert.That(cleanStop.Steps, Is.EqualTo(new[]
            {
                "stop:arena",
                "stop:classic",
                "stop:s9",
                "stop:s6",
                "stop:shared",
            }));
        });

        // Negative control: if a realm fails to stop cleanly, Shared Host is NOT stopped.
        var sharedStopCalled = false;
        var abortedStop = await UpdateApplier.StopRealmsThenSharedHostAsync(
            topology,
            (realm, _) => Task.FromResult(realm.Season != "s9"),
            _ =>
            {
                sharedStopCalled = true;
                return Task.FromResult(true);
            },
            forceSharedHostStopOnRealmFailure: false,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(abortedStop.Ok, Is.False);
            Assert.That(sharedStopCalled, Is.False);
            Assert.That(abortedStop.Steps, Is.EqualTo(new[]
            {
                "stop:arena",
                "stop:classic",
                "stop-failed:s9",
                "stop:s6",
            }));
            Assert.That(abortedStop.Error, Does.Contain("s9"));
        });
    }

    [Test]
    public async Task CheckFullSplitHealthProbesSharedHostFirstAndSkipsRealmsWhenSharedHostUnhealthyAsync()
    {
        var topology = UpdateApplier.ResolveHostPortTopology(new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            DatabasePort = 55432,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });

        var probedUrls = new List<string>();
        var unhealthy = await UpdateApplier.CheckFullSplitHealthAsync(
            8080,
            topology,
            (url, _) =>
            {
                probedUrls.Add(url);
                return Task.FromResult(url.Contains(":8095/") ? 503 : 200);
            }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(unhealthy.SharedHostHealthy, Is.False);
            Assert.That(unhealthy.RealmResults, Is.Empty);
            Assert.That(probedUrls, Is.EqualTo(new[]
            {
                "http://127.0.0.1:8080/health",
                "http://127.0.0.1:8095/",
            }));
        });

        probedUrls.Clear();
        var healthy = await UpdateApplier.CheckFullSplitHealthAsync(
            8080,
            topology,
            (url, _) =>
            {
                probedUrls.Add(url);
                return Task.FromResult(url.Contains(":8098/") ? 0 : 200);
            }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(healthy.SharedHostHealthy, Is.True);
            Assert.That(healthy.AllRealmsHealthy, Is.False);
            Assert.That(probedUrls, Is.EqualTo(new[]
            {
                "http://127.0.0.1:8080/health",
                "http://127.0.0.1:8095/",
                "http://127.0.0.1:8099/",
                "http://127.0.0.1:8096/",
                "http://127.0.0.1:8097/",
                "http://127.0.0.1:8098/",
            }));
            Assert.That(healthy.RealmResults.Single(r => r.Season == "classic").Healthy, Is.False);
            Assert.That(healthy.Warnings.Single(), Does.Contain("classic").And.Contain("8098"));
        });
    }

    [Test]
    public void TrayStateReadsFullSplitTopologyAndLocalizesZeroSeasonSharedHostInEnAndVi()
    {
        var dir = CreateTempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "save"));

            // 1) StandaloneSharedHostMode + S9-only keeps AdminPort pinned at 8095 (never 8096).
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"ConnectServerPort":44406,"DatabasePort":55432,"StandaloneSharedHostMode":true,"SeasonSixEnabled":false,"SeasonNineEnabled":true,"ClassicEnabled":false}""");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8095)));

            // 2) Full-split with all 4 realms enabled: Shared=+0, S6=+4, S9=+1, Arena=+2, Classic=+3.
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":18080,"AdminPort":18095,"ConnectServerPort":44406,"DatabasePort":55432,"StandaloneSharedHostMode":true,"SeasonSixEnabled":true,"SeasonNineEnabled":true,"ArenaEnabled":true,"ClassicEnabled":true}""");
            var fullTopo = TrayState.ReadHostTopology(dir, standaloneSharedHostOverride: true);
            Assert.Multiple(() =>
            {
                Assert.That(fullTopo.WebPort, Is.EqualTo(18080));
                Assert.That(fullTopo.AdminPort, Is.EqualTo(18095));
                Assert.That(fullTopo.ConnectServerPort, Is.EqualTo(44406));
                Assert.That(fullTopo.SplitSeasonSixDatabase, Is.True);
                Assert.That(fullTopo.IsZeroSeasonSharedHost, Is.False);
                Assert.That(fullTopo.EnabledPlayableSeasons, Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
                Assert.That(fullTopo.RealmAdminPorts["s6"], Is.EqualTo(18099));
                Assert.That(fullTopo.RealmAdminPorts["s9"], Is.EqualTo(18096));
                Assert.That(fullTopo.RealmAdminPorts["arena"], Is.EqualTo(18097));
                Assert.That(fullTopo.RealmAdminPorts["classic"], Is.EqualTo(18098));
                Assert.That(fullTopo.RealmGamePortOffsets["s6"], Is.EqualTo(0));
                Assert.That(fullTopo.RealmGamePortOffsets["s9"], Is.EqualTo(100));
                Assert.That(fullTopo.RealmGamePortOffsets["arena"], Is.EqualTo(200));
                Assert.That(fullTopo.RealmGamePortOffsets["classic"], Is.EqualTo(300));
            });

            // 3) 0-season Shared Host mode.
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"StandaloneSharedHostMode":true,"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false,"ClassicEnabled":false}""");
            var zeroTopo = TrayState.ReadHostTopology(dir, standaloneSharedHostOverride: true);
            Assert.Multiple(() =>
            {
                Assert.That(zeroTopo.IsZeroSeasonSharedHost, Is.True);
                Assert.That(zeroTopo.EnabledPlayableSeasons, Is.Empty);
                Assert.That(zeroTopo.SharedHostSeasonsUrl(), Is.EqualTo("http://127.0.0.1:8095/seasons"));
            });

            // 4) Legacy AllInOne Classic-only floating promotion (+3 -> 8098).
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"StandaloneSharedHostMode":false,"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ClassicEnabled":true}""");
            Assert.That(TrayState.ReadPorts(dir), Is.EqualTo((8080, 8098)));

            // 4b) Classic + Arena honors HasArenaDependencies while S9-only + Arena suppresses Arena.
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"StandaloneSharedHostMode":true,"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":true,"ClassicEnabled":true}""");
            var classicArenaTopo = TrayState.ReadHostTopology(dir, standaloneSharedHostOverride: true);
            Assert.That(classicArenaTopo.EnabledPlayableSeasons, Is.EqualTo(new[] { "arena", "classic" }));

            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"StandaloneSharedHostMode":true,"SeasonSixEnabled":false,"SeasonNineEnabled":true,"ArenaEnabled":true,"ClassicEnabled":false}""");
            var s9InvalidArenaTopo = TrayState.ReadHostTopology(dir, standaloneSharedHostOverride: true);
            Assert.That(s9InvalidArenaTopo.EnabledPlayableSeasons, Is.EqualTo(new[] { "s9" }));

            // 5) EN and VI 0-season Shared Host status/labels/actions.
            var en = CultureInfo.InvariantCulture;
            var vi = CultureInfo.GetCultureInfo("vi");

            Assert.Multiple(() =>
            {
                Assert.That(TrayState.SharedHostStatusText(TrayStatus.Ready, 0, en), Does.Contain("0 playable realms"));
                Assert.That(TrayState.SharedHostStatusText(TrayStatus.Ready, 0, vi), Does.Contain("0 cụm máy chủ"));
                Assert.That(TrayState.SharedHostStatusText(TrayStatus.Starting, 0, en), Does.Contain("Shared Host"));
                Assert.That(TrayState.SharedHostStatusText(TrayStatus.Starting, 0, vi), Does.Contain("Shared Host"));
                Assert.That(TrayState.SharedHostStatusBadgeText(TrayStatus.Ready, 0, "en"), Is.EqualTo("Ready (0 seasons)"));
                Assert.That(TrayState.SharedHostStatusBadgeText(TrayStatus.Ready, 0, "vi"), Is.EqualTo("Sẵn sàng (0 season)"));
                Assert.That(TrayState.ResolveHostBadge(TrayStatus.Ready, false, false, false, 0, true, "en"), Is.EqualTo(("Shared Host (0 seasons)", "healthy")));
                Assert.That(TrayState.ResolveHostBadge(TrayStatus.Ready, false, false, false, 0, true, "vi"), Is.EqualTo(("Shared Host (0 season)", "healthy")));
                Assert.That(TrayState.ZeroSeasonRealmsNotice(en), Does.Contain("0 playable seasons"));
                Assert.That(TrayState.ZeroSeasonRealmsNotice(vi), Does.Contain("0 season khả dụng"));
                Assert.That(TrayState.StopConfirmationText(true, en), Is.EqualTo("Stop the HNMO Shared Host?"));
                Assert.That(TrayState.StopConfirmationText(true, vi), Is.EqualTo("Tắt HNMO Shared Host?"));
                Assert.That(TrayState.RealmDisplayName("shared", true, "en"), Does.Contain("Shared Host"));
                Assert.That(TrayState.RealmDisplayName("shared", true, "vi"), Does.Contain("Shared Host"));
                Assert.That(TrayState.RealmDisplayName("s6", true, "en"), Does.Contain("Split DB"));
                Assert.That(TrayState.RealmDisplayName("s6", true, "vi"), Does.Contain("tách riêng"));

                var zeroMenu = TrayState.ContextMenuActionsFor(isZeroSeasonSharedHost: true);
                var zeroWindow = TrayState.ControlWindowActionsFor(isZeroSeasonSharedHost: true);
                Assert.That(zeroMenu, Does.Contain(TrayAction.OpenSharedHostAdmin).And.Contain(TrayAction.OpenSeasonsSettings));
                Assert.That(zeroMenu, Does.Not.Contain(TrayAction.OpenGame));
                Assert.That(zeroWindow, Does.Contain(TrayAction.OpenSharedHostAdmin).And.Contain(TrayAction.OpenSeasonsSettings));

                Assert.That(TrayState.ActionLabel(TrayAction.OpenSharedHostAdmin, true, "en"), Does.Contain("Shared Host"));
                Assert.That(TrayState.ActionLabel(TrayAction.OpenSharedHostAdmin, true, "vi"), Does.Contain("Shared Host"));
                Assert.That(TrayState.ActionLabel(TrayAction.OpenSeasonsSettings, true, "en"), Does.Contain("seasons"));
                Assert.That(TrayState.ActionLabel(TrayAction.OpenSeasonsSettings, true, "vi"), Does.Contain("Season"));
                Assert.That(TrayState.ActionLabel(TrayAction.Stop, true, "en"), Is.EqualTo("Stop Shared Host"));
                Assert.That(TrayState.ActionLabel(TrayAction.Stop, true, "vi"), Is.EqualTo("Tắt Shared Host"));
            });
        }
        finally
        {
            CleanupDir(dir);
        }
    }

    [Test]
    public void TraySettingsRoundTripsSharedHostPreferencesAndNormalizesLanguage()
    {
        var trayDll = TryFindBuiltTrayAssemblyPath();
        if (trayDll is null)
        {
            Assert.Ignore("HNMO.Tray assembly is not built in this test run; run dotnet build on client/web/tray/HNMO.Tray.csproj to exercise TraySettings directly.");
            return;
        }

        var dir = CreateTempRoot();
        try
        {
            var trayAsm = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(trayDll);
            var settingsType = trayAsm.GetType("HNMO.Tray.TraySettings", throwOnError: true)!;
            var settings = Activator.CreateInstance(settingsType)!;

            settingsType.GetProperty("Language")!.SetValue(settings, "VI");
            settingsType.GetProperty("OpenGameOnStart")!.SetValue(settings, true);
            settingsType.GetProperty("AlertSharedHostIssue")!.SetValue(settings, false);
            settingsType.GetProperty("OpenAdminOnZeroSeasonStart")!.SetValue(settings, true);
            settingsType.GetProperty("ShowSharedHostInOverview")!.SetValue(settings, false);

            var resolveAutoOpen = settingsType.GetMethod("ResolveAutoOpenAction")!;
            Assert.Multiple(() =>
            {
                Assert.That(resolveAutoOpen.Invoke(settings, [true]), Is.EqualTo("admin-seasons"));
                Assert.That(resolveAutoOpen.Invoke(settings, [false]), Is.EqualTo("game"));
            });

            settingsType.GetMethod("Save")!.Invoke(null, [dir, settings]);
            var loaded = settingsType.GetMethod("Load")!.Invoke(null, [dir])!;

            Assert.Multiple(() =>
            {
                Assert.That(settingsType.GetProperty("Language")!.GetValue(loaded), Is.EqualTo("vi"));
                Assert.That(settingsType.GetProperty("OpenGameOnStart")!.GetValue(loaded), Is.EqualTo(true));
                Assert.That(settingsType.GetProperty("AlertSharedHostIssue")!.GetValue(loaded), Is.EqualTo(false));
                Assert.That(settingsType.GetProperty("OpenAdminOnZeroSeasonStart")!.GetValue(loaded), Is.EqualTo(true));
                Assert.That(settingsType.GetProperty("ShowSharedHostInOverview")!.GetValue(loaded), Is.EqualTo(false));
            });
        }
        finally
        {
            CleanupDir(dir);
        }
    }

    private static string? TryFindBuiltTrayAssemblyPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var binDir = Path.Combine(dir.FullName, "client", "web", "tray", "bin");
            if (Directory.Exists(binDir))
            {
                var found = Directory.EnumerateFiles(binDir, "Start HNMO.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (found is not null)
                {
                    return found;
                }
            }

            dir = dir.Parent;
        }

        return null;
    }

    [Test]
    public void PowerShellTrayScriptOrdersRealmPidsBeforeSharedHostAndResolvesPinnedPorts()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Windows PowerShell tray script test runs on Windows.");
        }

        var scriptPath = FindTrayScriptPath();
        Assert.That(File.Exists(scriptPath), Is.True, $"Missing {scriptPath}");

        var dir = CreateTempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "save"));
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":18080,"AdminPort":18095,"ConnectServerPort":44406,"DatabasePort":55432,"StandaloneSharedHostMode":true,"SeasonSixEnabled":true,"SeasonNineEnabled":true,"ArenaEnabled":true,"ClassicEnabled":true}""");
            foreach (var pidName in new[] { "server.pid", "server-shared.pid", "server-s6.pid", "server-s9.pid", "server-arena.pid", "server-classic.pid" })
            {
                File.WriteAllText(Path.Combine(dir, "save", pidName), "999999 0");
            }

            var psCommand =
                $"$env:HNMO_TRAY_HEADLESS='1'; "
                + $". '{scriptPath.Replace("'", "''")}' -SkipUiLoop; "
                + $"$script:root = '{dir.Replace("'", "''")}'; "
                + $"$ports = Get-Ports; "
                + $"$orderedPids = @(Get-HnmoRealmPidFiles '{dir.Replace("'", "''")}' | ForEach-Object {{ [System.IO.Path]::GetFileName($_) }}); "
                + $"[pscustomobject]@{{ admin = $ports.Admin; s6 = $ports.RealmAdminPorts['s6']; s9 = $ports.RealmAdminPorts['s9']; arena = $ports.RealmAdminPorts['arena']; classic = $ports.RealmAdminPorts['classic']; pids = $orderedPids }} | ConvertTo-Json -Compress";

            using var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"{psCommand.Replace("\"", "\\\"")}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(15_000);
            Assert.That(proc.ExitCode, Is.Zero, $"PowerShell failed: {stderr}");

            using var doc = JsonDocument.Parse(stdout.Trim());
            var rootEl = doc.RootElement;
            var pids = rootEl.GetProperty("pids").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(rootEl.GetProperty("admin").GetInt32(), Is.EqualTo(18095));
                Assert.That(rootEl.GetProperty("s6").GetInt32(), Is.EqualTo(18099));
                Assert.That(rootEl.GetProperty("s9").GetInt32(), Is.EqualTo(18096));
                Assert.That(rootEl.GetProperty("arena").GetInt32(), Is.EqualTo(18097));
                Assert.That(rootEl.GetProperty("classic").GetInt32(), Is.EqualTo(18098));
                Assert.That(pids, Is.EqualTo(new[]
                {
                    "server-arena.pid",
                    "server-classic.pid",
                    "server-s9.pid",
                    "server-s6.pid",
                    "server-shared.pid",
                    "server.pid",
                }));
            });

            // Also verify 0-season Shared Host mode in hnmo-tray.ps1 Get-Ports.
            File.WriteAllText(
                Path.Combine(dir, "save", "hnmo-settings.json"),
                """{"WebPort":8080,"AdminPort":8095,"ConnectServerPort":44406,"DatabasePort":55432,"StandaloneSharedHostMode":true,"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false,"ClassicEnabled":false}""");
            var zeroCmd =
                $"$env:HNMO_TRAY_HEADLESS='1'; "
                + $". '{scriptPath.Replace("'", "''")}' -SkipUiLoop; "
                + $"$script:root = '{dir.Replace("'", "''")}'; "
                + $"$ports = Get-Ports; "
                + $"[pscustomobject]@{{ admin = $ports.Admin; zero = $ports.IsZeroSeasonSharedHost; count = $ports.EnabledRealms.Count }} | ConvertTo-Json -Compress";
            using var zeroProc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"{zeroCmd.Replace("\"", "\\\"")}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
            var zeroOut = zeroProc.StandardOutput.ReadToEnd();
            var zeroErr = zeroProc.StandardError.ReadToEnd();
            zeroProc.WaitForExit(15_000);
            Assert.That(zeroProc.ExitCode, Is.Zero, $"PowerShell 0-season check failed: {zeroErr}");
            using var zeroDoc = JsonDocument.Parse(zeroOut.Trim());
            Assert.Multiple(() =>
            {
                Assert.That(zeroDoc.RootElement.GetProperty("admin").GetInt32(), Is.EqualTo(8095));
                Assert.That(zeroDoc.RootElement.GetProperty("zero").GetBoolean(), Is.True);
                Assert.That(zeroDoc.RootElement.GetProperty("count").GetInt32(), Is.Zero);
            });
        }
        finally
        {
            CleanupDir(dir);
        }
    }

    [Test]
    public async Task UpdaterStagePlanCapturesFullSplitSharedHostAndFourRealmPortsAsync()
    {
        var previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        var root = CreateTempRoot();
        try
        {
            var save = Path.Combine(root, "save");
            Directory.CreateDirectory(Path.Combine(root, "server"));
            Directory.CreateDirectory(save);
            File.WriteAllText(
                Path.Combine(save, HostSettingsStore.FileName),
                JsonSerializer.Serialize(new HostSettings
                {
                    WebUrls = "http://0.0.0.0:8080",
                    AdminPort = 8095,
                    ConnectServerPort = 44406,
                    DatabasePort = 55432,
                    StandaloneSharedHostMode = true,
                    SeasonSixEnabled = true,
                    SeasonNineEnabled = true,
                    ArenaEnabled = true,
                    ClassicEnabled = true,
                }));

            var oldBytes = Encoding.UTF8.GetBytes("old-v1");
            var oldHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(oldBytes));
            File.WriteAllBytes(Path.Combine(root, "server", "app.dll"), oldBytes);
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"1.0.8"}""");
            File.WriteAllText(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(new UpdateManifest("1.0.8", "HNMO-al2", [new("server/app.dll", oldBytes.Length, oldHash)])));

            var newBytes = Encoding.UTF8.GetBytes("new-v2");
            var newHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(newBytes));
            var handler = new StubHttpHandler((req, _) =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/update-check")
                {
                    var answer = $$"""
                    {
                      "manifestVersion": "1.0.9",
                      "notes": "Full split update",
                      "downloadBase": "https://hub.example/api/update-file",
                      "token": "tok-al2",
                      "files": [{"path": "server/app.dll", "sha256": "{{newHash}}", "size": {{newBytes.Length}}, "exec": false}]
                    }
                    """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
                }

                if (req.RequestUri.ToString() == "https://hub.example/api/update-file?path=server%2Fapp.dll")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(newBytes) });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var status = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(status.Available, Is.True);

            var plan = await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(plan, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(plan!.AdminPort, Is.EqualTo(8095));
                Assert.That(plan.ExtraAdminPorts, Is.EqualTo(new[] { 8099, 8096, 8097, 8098 }));
                Assert.That(plan.ExtraPorts, Is.EqualTo(new[] { 55432, 44406 }));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", previousHub);
            CleanupDir(root);
        }
    }

    [Test]
    public void UpdaterAndWiringTopologyMatchesGameLauncherBuildLaunchProcessPlan()
    {
        var tempDir = CreateTempRoot();
        try
        {
            var options = new LauncherOptions
            {
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
                DatabasePort = 55432,
                HostSetupToken = "tok-an6",
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new NoopHostApplicationLifetime(), NullLogger<GameLauncher>.Instance);

            var allFour = new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                DatabasePort = 55432,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };

            var launchPlan = launcher.BuildLaunchProcessPlan(allFour);
            var updateTopology = UpdateApplier.ResolveHostPortTopology(allFour);
            var adminUrls = HostUpdateWiring.ResolveAdminUrls(options, allFour);
            var snapshotSeasons = launcher.SecondaryStatusSnapshots()
                .Select(s => (string)s.GetType().GetProperty("season")!.GetValue(s)!)
                .ToArray();

            Assert.Multiple(() =>
            {
                Assert.That(launchPlan.StartsSharedHostFirst, Is.True);
                Assert.That(launchPlan.SharedHostAdminUrl, Is.EqualTo($"http://127.0.0.1:{updateTopology.PrimaryAdminPort}"));
                Assert.That(launchPlan.SharedHostConnectPort, Is.EqualTo(updateTopology.PrimaryConnectServerPort));
                Assert.That(launchPlan.Realms.Select(r => r.Season), Is.EqualTo(updateTopology.Realms.Select(r => r.Season)));
                Assert.That(snapshotSeasons, Is.EqualTo(updateTopology.Realms.Select(r => r.Season)));
                Assert.That(
                    launchPlan.Realms.Select(r => r.AdminUrl),
                    Is.EqualTo(updateTopology.Realms.Select(r => $"http://127.0.0.1:{r.AdminPort}")));
                Assert.That(adminUrls[0], Is.EqualTo(launchPlan.SharedHostAdminUrl));
                Assert.That(adminUrls.Skip(1), Is.EqualTo(launchPlan.Realms.Select(r => r.AdminUrl)));
                Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(allFour, "http://127.0.0.1:8095"), Is.EqualTo(adminUrls[1]));
                Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(new HostSettings { StandaloneSharedHostMode = false, SeasonSixEnabled = true }, "http://127.0.0.1:8095"), Is.Null);
                Assert.That(GameLauncher.PrimaryDisplayName(standaloneSharedHost: true), Is.EqualTo("Shared Host"));
                Assert.That(GameLauncher.ResolveRestartWaitConnectPort(standaloneSharedHost: true, 44406), Is.EqualTo(0));
                Assert.That(GameLauncher.ShouldUsePrimaryStopWait(isS6: true, standaloneSharedHost: true), Is.False);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: true, HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: true, HnmoSeasonInstance.Classic), Is.True);
            });
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private static string FindTrayScriptPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "client", "web", "tools", "hnmo", "launcher", "hnmo-tray.ps1");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate client/web/tools/hnmo/launcher/hnmo-tray.ps1 from AppContext.BaseDirectory.");
    }

    private static string CreateTempRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-al2-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CleanupDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
            }
        }
    }

    private sealed class ManualClock(DateTime start) : TimeProvider
    {
        public DateTime Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(this.Now, DateTimeKind.Utc));
    }

    private sealed class RecordingHostUpdateActions : IHostUpdateActions
    {
        public List<(int Minutes, bool Save)> Notices { get; } = [];

        public List<string> Logs { get; } = [];

        public List<string> Events { get; } = [];

        public string CurrentVersion => "1.0.8";

        public bool UpdaterBusy => false;

        public string? LastInstallProblem() => null;

        public Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken)
        {
            this.Notices.Add((minutesLeft, savePlayers));
            this.Events.Add($"notice {minutesLeft}");
            return Task.CompletedTask;
        }

        public Task LogAsync(string text, CancellationToken cancellationToken)
        {
            this.Logs.Add(text);
            return Task.CompletedTask;
        }

        public Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken)
        {
            this.Events.Add("prepare");
            return Task.FromResult(HostUpdateOutcome.Ok);
        }

        public Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken)
        {
            this.Events.Add("install");
            return Task.FromResult(HostUpdateOutcome.Ok);
        }
    }

    private sealed class StubClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }

    private sealed class NoopHostApplicationLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
