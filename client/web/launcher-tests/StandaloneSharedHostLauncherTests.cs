using System.Net;
using System.Net.Http.Json;
using HNMO.Interfaces;
using HNMO.Launcher.Tests;
using HNMO.Network;
using NUnit.Framework;

/// <summary>
/// Unit tests for 1.0.9 i301 Slice 5: pinned standalone Shared Host resolution and process environment builders.
/// </summary>
[TestFixture]
public class StandaloneSharedHostLauncherTests
{
    [Test]
    public void StandaloneSharedHostPinsAdminUrlAndConnectPortForClassicOnlyAndS9Only()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var classicOnly = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var s9Only = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ClassicEnabled = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, classicOnly), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, classicOnly), Is.EqualTo(44406));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(null, options, classicOnly), Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, s9Only), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, s9Only), Is.EqualTo(44406));
        });
    }

    [Test]
    public void LegacyAllInOneModeKeepsFloatingPrimaryPromotion()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = false,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var classicOnly = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8098"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44706));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, classicOnly), Is.EqualTo("http://127.0.0.1:8098"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, classicOnly), Is.EqualTo(44706));
        });
    }

    [Test]
    public void EnvironmentBuildersEmitExpectedHostAndRealmVariables()
    {
        var sharedEnv = GameLauncher.BuildSharedHostEnvironment("test-host-token", "hnmo");
        var realmEnv = GameLauncher.BuildRealmProcessEnvironment("s9", "http://127.0.0.1:8095/", "test-host-token", splitSeasonSixDatabase: true, sharedHostDatabaseName: "hnmo_custom");

        Assert.Multiple(() =>
        {
            Assert.That(sharedEnv["HNMO_HOST_MODE"], Is.EqualTo("shared"));
            Assert.That(sharedEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("test-host-token"));
            Assert.That(sharedEnv["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

            Assert.That(realmEnv["HNMO_HOST_MODE"], Is.EqualTo("realm"));
            Assert.That(realmEnv["HNMO_SEASON"], Is.EqualTo("s9"));
            Assert.That(realmEnv["HNMO_SHARED_HOST_URL"], Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(realmEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("test-host-token"));
            Assert.That(realmEnv["HNMO_SPLIT_S6_DB"], Is.EqualTo("1"));
            Assert.That(realmEnv["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_custom"));
        });
    }

    [Test]
    public void BuildLaunchProcessPlanStartsSharedHostFirstForS9OnlyAndClassicOnlyWithoutS6Realm()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-an6-plan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var options = new LauncherOptions
            {
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
                HostSetupToken = "tok-123",
                StandaloneSharedHostMode = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);

            var s9Only = launcher.BuildLaunchProcessPlan(new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ClassicEnabled = false,
            });
            var classicOnly = launcher.BuildLaunchProcessPlan(new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ClassicEnabled = true,
            });

            Assert.Multiple(() =>
            {
                Assert.That(s9Only.StartsSharedHostFirst, Is.True);
                Assert.That(s9Only.SharedHostAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
                Assert.That(s9Only.SharedHostConnectPort, Is.EqualTo(44406));
                Assert.That(s9Only.SharedHostEnvironment!["HNMO_HOST_MODE"], Is.EqualTo("shared"));
                Assert.That(s9Only.Realms.Select(r => r.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonNine }));
                Assert.That(s9Only.Realms[0].DatabaseName, Is.EqualTo("hnmo_s9"));
                Assert.That(s9Only.Realms[0].AdminUrl, Is.EqualTo("http://127.0.0.1:8096"));

                Assert.That(classicOnly.StartsSharedHostFirst, Is.True);
                Assert.That(classicOnly.SharedHostAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
                Assert.That(classicOnly.SharedHostConnectPort, Is.EqualTo(44406));
                Assert.That(classicOnly.Realms.Select(r => r.Season), Is.EqualTo(new[] { HnmoSeasonInstance.Classic }));
                Assert.That(classicOnly.Realms[0].DatabaseName, Is.EqualTo("hnmo_classic"));
                Assert.That(classicOnly.Realms[0].AdminUrl, Is.EqualTo("http://127.0.0.1:8098"));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void BuildLaunchProcessPlanAddsStandaloneSeasonSixSlotAtPlusFourWithHnmoS6()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-an6-s6-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var options = new LauncherOptions
            {
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
                HostSetupToken = "tok-s6",
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);
            var plan = launcher.BuildLaunchProcessPlan(new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ClassicEnabled = false,
            });

            Assert.Multiple(() =>
            {
                Assert.That(plan.StartsSharedHostFirst, Is.True);
                Assert.That(plan.SharedHostAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
                Assert.That(plan.SharedHostConnectPort, Is.EqualTo(44406));
                Assert.That(plan.Realms, Has.Count.EqualTo(1));
                var s6 = plan.Realms[0];
                Assert.That(s6.Season, Is.EqualTo(HnmoSeasonInstance.SeasonSix));
                Assert.That(s6.DatabaseName, Is.EqualTo("hnmo_s6"));
                Assert.That(s6.AdminUrl, Is.EqualTo("http://127.0.0.1:8099"));
                Assert.That(s6.ConnectPort, Is.EqualTo(44406));
                Assert.That(s6.Environment["HNMO_HOST_MODE"], Is.EqualTo("realm"));
                Assert.That(s6.Environment["HNMO_SEASON"], Is.EqualTo("s6"));
                Assert.That(s6.Environment["HNMO_SPLIT_S6_DB"], Is.EqualTo("1"));
                Assert.That(s6.Environment["HNMO_SHARED_HOST_URL"], Is.EqualTo("http://127.0.0.1:8095"));
                Assert.That(s6.Environment["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("tok-s6"));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestCase("s6", true, true, false, true)]
    [TestCase("s6", true, true, true, false)]
    [TestCase("s6", false, true, false, false)]
    [TestCase("s6", true, false, false, false)]
    [TestCase("s9", true, true, false, true)]
    [TestCase("s9", true, true, true, true)]
    [TestCase("s9", false, true, false, false)]
    [TestCase("arena", true, true, false, true)]
    [TestCase("classic", true, true, false, true)]
    [TestCase("classic", false, true, false, false)]
    public void ShouldPassInitWorldMatchesPolicy(
        string season,
        bool databaseCreated,
        bool standaloneSharedHost,
        bool sourceHasLegacyWorld,
        bool expected)
    {
        Assert.That(
            GameLauncher.ShouldPassInitWorld(season, databaseCreated, standaloneSharedHost, sourceHasLegacyWorld),
            Is.EqualTo(expected));
    }

    /// <summary>A database whose first start was interrupted is built at a later start, but never over an old Season 6.3 world.</summary>
    [TestCase("s6", true, false, true)]
    [TestCase("s6", true, true, false)]
    [TestCase("s9", true, false, true)]
    [TestCase("arena", true, false, true)]
    [TestCase("classic", true, false, true)]
    [TestCase("s9", false, false, false)]
    public void ShouldPassInitWorldForAnUnfinishedWorld(string season, bool standaloneSharedHost, bool sourceHasLegacyWorld, bool expected)
    {
        Assert.That(
            GameLauncher.ShouldPassInitWorld(season, databaseCreated: false, standaloneSharedHost, sourceHasLegacyWorld, worldIsUnfinished: true),
            Is.EqualTo(expected));
    }

    [Test]
    public void ResolveServerInvocationAppendsInitWorldOnlyWhenRequested()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-an6-inv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var (_, defaultArgs, _) = GameLauncher.ResolveServerInvocation(tempDir, "HNMO.Startup", null, initWorld: false);
            var (_, initArgs, _) = GameLauncher.ResolveServerInvocation(tempDir, "HNMO.Startup", null, initWorld: true);

            Assert.Multiple(() =>
            {
                Assert.That(defaultArgs, Does.Not.Contain("--init-world"));
                Assert.That(initArgs, Does.Contain("--init-world"));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void BuildSecondaryApiBaseUrlResolverUsesOffsetFourForSplitSeasonSixOnlyInStandaloneMode()
    {
        var splitSettings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };
        var legacySettings = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            SeasonSixEnabled = true,
            StandaloneSharedHostMode = false,
        };

        var splitResolver = Program.BuildSecondaryApiBaseUrlResolver(
            () => splitSettings,
            options,
            (offset, adminPort) => $"http://127.0.0.1:{(adminPort ?? 8095) + offset}");
        var legacyResolver = Program.BuildSecondaryApiBaseUrlResolver(
            () => legacySettings,
            options,
            (offset, adminPort) => $"http://127.0.0.1:{(adminPort ?? 8095) + offset}");

        Assert.Multiple(() =>
        {
            Assert.That(splitResolver(HnmoSeasonInstance.SeasonSix), Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(legacyResolver(HnmoSeasonInstance.SeasonSix), Is.EqualTo("http://127.0.0.1:8095"));
        });
    }

    /// <summary>
    /// The website's requests without a season go to a panel with a world: the first season which is on, as the Shared
    /// Host answers none of them. Without a Shared Host they stay at the host's panel.
    /// </summary>
    /// <param name="sharedHost">Whether the seasons run next to a Shared Host.</param>
    /// <param name="seasonSix">Whether Season 6.3 is on.</param>
    /// <param name="seasonNine">Whether Season 9 is on.</param>
    /// <param name="classic">Whether Classic is on.</param>
    /// <param name="expectedPort">The port of the expected panel.</param>
    [TestCase(false, true, true, true, 8095)]
    [TestCase(false, false, true, false, 8095)]
    [TestCase(true, true, true, true, 8099)]
    [TestCase(true, false, true, true, 8096)]
    [TestCase(true, false, false, true, 8098)]
    [TestCase(true, false, false, false, 8095)]
    public void WebsiteWithoutASeasonAsksAPanelWithAWorld(bool sharedHost, bool seasonSix, bool seasonNine, bool classic, int expectedPort)
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = sharedHost,
            AdminPort = 8095,
            SeasonSixEnabled = seasonSix,
            SeasonNineEnabled = seasonNine,
            ClassicEnabled = classic,
        };
        var options = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", SeasonNineDataAvailable = true };
        var seasons = Program.BuildSecondaryApiBaseUrlResolver(
            () => settings,
            options,
            (offset, adminPort) => $"http://127.0.0.1:{(adminPort ?? 8095) + offset}");

        var resolve = Program.BuildPlayableApiBaseUrlResolver(() => settings, options, () => "http://127.0.0.1:8095", seasons);

        Assert.That(resolve(), Is.EqualTo($"http://127.0.0.1:{expectedPort}"));
    }

    [Test]
    public void StandaloneLifecycleHelpersAndSecondarySnapshotsMatchSplitSemantics()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-an6-snap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var standaloneLauncher = new GameLauncher(
                new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", StandaloneSharedHostMode = true, SeasonSixEnabled = true },
                tempDir,
                new StubLifetime(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);
            var legacyLauncher = new GameLauncher(
                new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", StandaloneSharedHostMode = false, SeasonSixEnabled = true },
                tempDir,
                new StubLifetime(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);

            var standaloneSeasons = standaloneLauncher.SecondaryStatusSnapshots()
                .Select(s => (string)s.GetType().GetProperty("season")!.GetValue(s)!)
                .ToList();
            var legacySeasons = legacyLauncher.SecondaryStatusSnapshots()
                .Select(s => (string)s.GetType().GetProperty("season")!.GetValue(s)!)
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(GameLauncher.ResolveRestartWaitConnectPort(standaloneSharedHost: true, 44406), Is.EqualTo(0));
                Assert.That(GameLauncher.ResolveRestartWaitConnectPort(standaloneSharedHost: false, 44506), Is.EqualTo(44506));
                Assert.That(GameLauncher.ShouldUsePrimaryStopWait(isS6: true, standaloneSharedHost: true), Is.False);
                Assert.That(GameLauncher.ShouldUsePrimaryStopWait(isS6: true, standaloneSharedHost: false), Is.True);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: true, HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: false, HnmoSeasonInstance.SeasonSix), Is.False);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: true, HnmoSeasonInstance.SeasonNine), Is.True);
                Assert.That(GameLauncher.PrimaryDisplayName(standaloneSharedHost: true), Is.EqualTo("Shared Host"));
                Assert.That(GameLauncher.PrimaryDisplayName(standaloneSharedHost: false), Is.EqualTo("Season 6.3"));
                Assert.That(standaloneSeasons, Does.Contain(HnmoSeasonInstance.SeasonSix));
                Assert.That(legacySeasons, Does.Not.Contain(HnmoSeasonInstance.SeasonSix));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>Only the Shared Host has the connect servers in the standalone layout: web play finds each one through its snapshot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RelayFindsEveryRealmsConnectServerOnTheSharedHostAsync()
    {
        var options = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", ConnectServerPort = 44406 };
        var live = new HostSettings { AdminPort = 8095, ConnectServerPort = 44406, StandaloneSharedHostMode = true, SeasonSixEnabled = false, SeasonNineEnabled = true };
        static string AdminAt(int offset, int? port) => $"http://127.0.0.1:{(port ?? 8095) + offset}";
        var asked = new List<int>();
        using var http = new HttpClient(new SnapshotHandler(port =>
        {
            asked.Add(port);
            return port switch
            {
                8095 => [RelayRoutingTests.Endpoint("ConnectServer", 44406, 44406, 54406), RelayRoutingTests.Endpoint("ConnectServer", 44506, 44506, 54506)],
                8096 => [RelayRoutingTests.Endpoint("GameServer", 46001, 46001, 56001)],
                _ => null,
            };
        }));
        var catalog = new RealmEndpointCatalog(
            () => Program.BuildRealmSources(live, options, AdminAt),
            http,
            () => null,
            () => Program.BuildSharedHostSource(live, options, AdminAt));
        var offset = new ProxyHeader.OffsetSetting(10_000, null);

        await catalog.RefreshAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(asked, Is.EquivalentTo(new[] { 8095, 8096 }), "the Shared Host and Season 9, no Season 6.3");
        var connect = RelayRouting.Decide(IPAddress.Loopback, 44506, true, true, offset, catalog, _ => false);
        var game = RelayRouting.Decide(IPAddress.Loopback, 46001, true, true, offset, catalog, _ => false);
        Assert.Multiple(() =>
        {
            Assert.That(connect.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 54506)), connect.Refusal);
            Assert.That(connect.Realm, Is.EqualTo(HnmoSeasonInstance.SeasonNine));
            Assert.That(game.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 56001)), game.Refusal);
            Assert.That(catalog.FindOnSharedHost(44506)?.BridgePort, Is.EqualTo(54506));
            Assert.That(catalog.EndpointsOf(HnmoSeasonInstance.SeasonNine).Select(e => e.PrimaryPort), Is.EqualTo(new[] { 46001, 44506 }), "not the connect server of Season 6.3");
            Assert.That(
                UpnpPortAllowlist.ResolveEligible(new UpnpAllowlistContext(live, 8080, catalog.CurrentSnapshots(), false, true)).Select(p => p.ExternalPort),
                Is.EquivalentTo(new[] { 46001, 44506 }),
                "the router opens the connect port too");
            Assert.That(catalog.Sources.Select(s => s.Realm), Does.Not.Contain(RealmEndpointCatalog.SharedHostKey), "the Shared Host isn't offered as a season");
        });

        live.StandaloneSharedHostMode = false;
        await catalog.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(catalog.Get(RealmEndpointCatalog.SharedHostKey), Is.Null, "the legacy layout has no Shared Host");
    }

    /// <summary>Season 6.3's own admin panel is on port +4 next to a Shared Host, for every launcher function that asks it.</summary>
    [Test]
    public void SeasonSixIsAskedOnItsOwnAdminPortAndTheRelayNeverReachesIt()
    {
        var options = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", ConnectServerPort = 44406 };
        var standalone = new HostSettings { AdminPort = 8095, StandaloneSharedHostMode = true };
        var legacy = new HostSettings { AdminPort = 8095 };
        static string AdminAt(int offset, int? port) => $"http://127.0.0.1:{(port ?? 8095) + offset}";
        string SourceOf(HostSettings live) => Program.BuildRealmSources(live, options, AdminAt).Single(s => s.Realm == HnmoSeasonInstance.SeasonSix).AdminUrl;

        Assert.Multiple(() =>
        {
            Assert.That(SourceOf(standalone), Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(SourceOf(legacy), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(ControlEndpoints.RealmAdminUrl(options, standalone, HnmoSeasonInstance.SeasonSix), Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(ControlEndpoints.RealmAdminUrl(options, legacy, HnmoSeasonInstance.SeasonSix), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(ControlEndpoints.RealmAdminUrl(options, standalone, HnmoSeasonInstance.Classic), Is.EqualTo("http://127.0.0.1:8098"));
            Assert.That(Program.BuildSharedHostSource(legacy, options, AdminAt), Is.Null);
            Assert.That(RelayPorts.IsRefused(8099, databasePort: 55432, adminPort: 8095, webPort: 8080), Is.True);
        });
    }

    /// <summary>A backup of a split host holds Season 6.3's own database too.</summary>
    [Test]
    public void SplitSeasonSixDatabaseIsPartOfBackupsAndRestores()
    {
        const string Dump = """
            -- HNMO_DB_BEGIN hnmo
            SELECT 1;
            -- HNMO_DB_END hnmo
            -- HNMO_DB_BEGIN hnmo_s6
            SELECT 6;
            -- HNMO_DB_END hnmo_s6
            """;
        Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_s6"), Is.True);
        Assert.That(GameLauncher.SplitDatabaseDumpSections(Dump)?.Select(s => s.Database), Is.EqualTo(new[] { "hnmo", "hnmo_s6" }));
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            Assert.That(GameLauncher.IsSafeDatabaseIdentifier(GameLauncher.SeasonDatabaseName(season.Key, standaloneSharedHost: true)), Is.True, season.Key);
        }
    }

    /// <summary>While the Shared Host is down no enabled season is offered to web players, and a season that is off stays off.</summary>
    [Test]
    public void SharedHostStopTakesEveryEnabledSeasonOffTheWeb()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-m301-ready-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var options = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", StandaloneSharedHostMode = true, SeasonSixEnabled = false, SeasonNineEnabled = true, ClassicEnabled = true };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLauncher>.Instance);
            var catalog = new RealmEndpointCatalog(() => Program.BuildRealmSources(null, options, (o, _) => $"http://127.0.0.1:{8095 + o}"), null, () => null);
            var readiness = new RealmReadiness(new NoChannels(), catalog, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
            foreach (var season in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic })
            {
                readiness.Store(readiness.Get(season) with { State = ReadinessStates.Ready, WebReady = true });
            }

            launcher.WebReadiness = readiness;
            launcher.ResetPrimaryWebReadiness("stopping");

            Assert.Multiple(() =>
            {
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.SeasonNine), Is.False);
                Assert.That(readiness.IsWebReady(HnmoSeasonInstance.Classic), Is.False);
                Assert.That(readiness.Get(HnmoSeasonInstance.SeasonSix).State, Is.EqualTo(ReadinessStates.Off));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class NoChannels : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No relay connection is expected in this test.");
    }

    private sealed class SnapshotHandler(Func<int, IReadOnlyList<RealmEndpointInfo>?> endpointsOf) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(endpointsOf(request.RequestUri!.Port) is { } endpoints
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { realm = "s6", processId = 1, bridgePortOffset = 10_000, endpoints }) }
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }

    private sealed class StubLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
