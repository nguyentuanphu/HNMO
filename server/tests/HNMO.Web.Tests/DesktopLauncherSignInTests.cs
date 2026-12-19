// <copyright file="DesktopLauncherSignInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;

/// <summary>
/// Fail-closed tests and negative controls for desktop one-click sign-in tickets and launcher metadata.
/// </summary>
[TestFixture]
public class DesktopLauncherSignInTests
{
    [Test]
    public void ScopedDesktopTicket_SucceedsOnceAndRejectsReuseExpiryWrongAccountServerSeasonAndOtherHost()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero));
        var store = new WebLoginTicketStore(clock);

        var (ticket1, _) = store.IssueScoped("alice", "srv-alpha", "s6");
        var ok = store.TryRedeemScoped("alice", ticket1, "srv-alpha", "s6");
        Assert.That(ok.Ok, Is.True);

        // Reuse rejected with bilingual EN/VI messages.
        var reused = store.TryRedeemScoped("alice", ticket1, "srv-alpha", "s6");
        Assert.That(reused.Ok, Is.False);
        Assert.That(reused.ErrorCode, Is.EqualTo("invalid_or_reused"));
        Assert.That(reused.MessageEn, Is.Not.Empty);
        Assert.That(reused.MessageVi, Is.Not.Empty);

        var (ticket2, _) = store.IssueScoped("alice", "srv-alpha", "s6");

        // Wrong account rejected.
        var wrongAccount = store.TryRedeemScoped("bob", ticket2, "srv-alpha", "s6");
        Assert.That(wrongAccount.Ok, Is.False);
        Assert.That(wrongAccount.ErrorCode, Is.EqualTo("wrong_account"));
        Assert.That(wrongAccount.MessageEn, Does.Contain("account"));
        Assert.That(wrongAccount.MessageVi, Is.Not.Empty);

        // Wrong server rejected.
        var wrongServer = store.TryRedeemScoped("alice", ticket2, "srv-beta", "s6");
        Assert.That(wrongServer.Ok, Is.False);
        Assert.That(wrongServer.ErrorCode, Is.EqualTo("wrong_server"));
        Assert.That(wrongServer.MessageEn, Does.Contain("server"));
        Assert.That(wrongServer.MessageVi, Is.Not.Empty);

        // Wrong season rejected.
        var wrongSeason = store.TryRedeemScoped("alice", ticket2, "srv-alpha", "s9");
        Assert.That(wrongSeason.Ok, Is.False);
        Assert.That(wrongSeason.ErrorCode, Is.EqualTo("wrong_season"));
        Assert.That(wrongSeason.MessageEn, Does.Contain("season"));
        Assert.That(wrongSeason.MessageVi, Is.Not.Empty);

        // Another host store rejects ticket2.
        var otherHostStore = new WebLoginTicketStore(clock);
        var otherHost = otherHostStore.TryRedeemScoped("alice", ticket2, "srv-alpha", "s6");
        Assert.That(otherHost.Ok, Is.False);
        Assert.That(otherHost.ErrorCode, Is.EqualTo("invalid_or_reused"));

        // Expired ticket rejected after 61 seconds.
        clock.Advance(TimeSpan.FromSeconds(61));
        var expired = store.TryRedeemScoped("alice", ticket2, "srv-alpha", "s6");
        Assert.That(expired.Ok, Is.False);
        Assert.That(expired.ErrorCode, Is.EqualTo("expired"));
        Assert.That(expired.MessageEn, Does.Contain("expired"));
        Assert.That(expired.MessageVi, Is.Not.Empty);
    }

    [Test]
    public async Task ScopedDesktopTicket_WorksWithDirectGameServerTryRedeemAsync_AndIsSingleUseAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero));
        var store = new WebLoginTicketStore(clock);

        var (ticket, _) = await store.IssueScopedAsync("alice", "srv-alpha", "s9", shared: null);
        Assert.That(await store.TryRedeemAsync("bob", ticket, shared: null), Is.False);
        Assert.That(await store.TryRedeemAsync("alice", ticket, shared: null), Is.True);
        Assert.That(await store.TryRedeemAsync("alice", ticket, shared: null), Is.False);
    }

    [Test]
    public async Task LauncherInfo_DeliversConfiguredHostNameLogoDescriptionAndNews_AndRejectsUnsafeLogoAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var gameCfg = ctx.CreateNew<PlugInConfiguration>();
            gameCfg.TypeId = typeof(GameNamePlugIn).GUID;
            gameCfg.IsActive = true;
            gameCfg.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration
            {
                Name = "HNMO Legends",
                ShortDescription = "Classic 6.3 & Season 9",
                LogoUrl = "https://cdn.example.com/logo.png",
            });

            var siteCfg = ctx.CreateNew<PlugInConfiguration>();
            siteCfg.TypeId = typeof(WebsitePlugIn).GUID;
            siteCfg.IsActive = true;
            siteCfg.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration
            {
                ContentRoadmapEn = "Patch 1.0.7 live\nWeekend double EXP",
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var controller = new WebsiteController(new Dictionary<int, IGameServer>(), persistence: persistence);
        var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        var root = doc.RootElement;
        Assert.That(root.GetProperty("name").GetString(), Is.EqualTo("HNMO Legends"));
        Assert.That(root.GetProperty("description").GetString(), Is.EqualTo("Classic 6.3 & Season 9"));
        Assert.That(root.GetProperty("logoUrl").GetString(), Is.EqualTo("https://cdn.example.com/logo.png"));
        Assert.That(root.GetProperty("news").EnumerateArray().Select(e => e.GetString()).ToArray(), Is.EqualTo(new[] { "Patch 1.0.7 live", "Weekend double EXP" }));

        // Negative control: javascript: / http:// logo URLs are stripped.
        using (var ctx2 = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var list = await ctx2.GetAsync<PlugInConfiguration>().ConfigureAwait(false);
            var g = list.First(c => c.TypeId == typeof(GameNamePlugIn).GUID);
            g.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration
            {
                Name = "HNMO Legends",
                LogoUrl = "javascript:alert(1)",
            });
            await ctx2.SaveChangesAsync().ConfigureAwait(false);
        }

        var unsafeResult = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        using var unsafeDoc = JsonDocument.Parse(JsonSerializer.Serialize(unsafeResult!.Value));
        Assert.That(unsafeDoc.RootElement.GetProperty("logoUrl").GetString(), Is.EqualTo(string.Empty));

        var seasonIds = doc.RootElement.GetProperty("seasons").EnumerateArray()
            .Select(e => e.GetProperty("id").GetString())
            .ToArray();
        Assert.That(seasonIds, Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
    }

    [Test]
    public void ReadAppVersion_ResolvesAncestorVersionFileAndPackageVersionJson()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-ver-" + Guid.NewGuid().ToString("N"));
        var binDir = Path.Combine(root, "server", "bin");
        Directory.CreateDirectory(binDir);
        try
        {
            var versionFile = Path.Combine(root, "VERSION");
            File.WriteAllText(versionFile, "2.4.6\n");
            Assert.That(WebsiteController.ReadAppVersion(binDir), Is.EqualTo("2.4.6"));

            File.Delete(versionFile);
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version":"2.5.1","build":"HNMO-TEST"}""");
            Assert.That(WebsiteController.ReadAppVersion(binDir), Is.EqualTo("2.5.1"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    [NonParallelizable]
    public async Task LauncherInfo_NonClassicInstanceDoesNotMarkClassicOnlineFromSeasonSixServersAsync()
    {
        var previousSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-classic-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                ClassicEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
            });
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

            var s6Server = new Mock<IGameServer>();
            s6Server.SetupGet(s => s.Id).Returns(0);
            s6Server.SetupGet(s => s.CurrentConnections).Returns(4);
            s6Server.SetupGet(s => s.MaximumConnections).Returns(100);
            s6Server.SetupGet(s => s.ServerState).Returns(ServerState.Started);

            var registry = new WorldRegistryService();
            registry.EnsureDefaultWorld([0]);

            var controller = new WebsiteController(
                new Dictionary<int, IGameServer> { [0] = s6Server.Object },
                worldRegistry: registry);

            var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(result, Is.Not.Null);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
            var seasons = doc.RootElement.GetProperty("seasons").EnumerateArray()
                .ToDictionary(s => s.GetProperty("id").GetString()!, s => s, StringComparer.OrdinalIgnoreCase);

            Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.True);
            Assert.That(seasons["classic"].GetProperty("online").GetBoolean(), Is.False);

            // Negative/positive control: once a live Classic world exists in the registry, classic becomes online.
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "classic-main",
                NameEn = "Classic 0.97d",
                Season = WorldSeason.Classic,
                ServerIds = [10],
            });
            var withClassicWorld = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(withClassicWorld, Is.Not.Null);
            using var doc2 = JsonDocument.Parse(JsonSerializer.Serialize(withClassicWorld!.Value));
            var seasons2 = doc2.RootElement.GetProperty("seasons").EnumerateArray()
                .ToDictionary(s => s.GetProperty("id").GetString()!, s => s, StringComparer.OrdinalIgnoreCase);
            Assert.That(seasons2["classic"].GetProperty("online").GetBoolean(), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, previousSettings);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies stopped worlds and stopped servers report offline across seasons and respect <see cref="HostSettings.ClassicEnabled"/>.</summary>
    [Test]
    [NonParallelizable]
    public async Task LauncherInfo_StoppedWorldsAndStoppedServers_ReportOfflineAcrossSeasonsAndRespectClassicEnabledAsync()
    {
        var previousSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-stopped-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                ClassicEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
            });
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

            var s6State = ServerState.Stopped;
            var classicState = ServerState.Stopped;

            var s6Server = new Mock<IGameServer>();
            s6Server.SetupGet(s => s.Id).Returns(0);
            s6Server.SetupGet(s => s.CurrentConnections).Returns(3);
            s6Server.SetupGet(s => s.MaximumConnections).Returns(100);
            s6Server.SetupGet(s => s.ServerState).Returns(() => s6State);

            var classicMappedServer = new Mock<IGameServer>();
            classicMappedServer.SetupGet(s => s.Id).Returns(2);
            classicMappedServer.SetupGet(s => s.CurrentConnections).Returns(1);
            classicMappedServer.SetupGet(s => s.MaximumConnections).Returns(100);
            classicMappedServer.SetupGet(s => s.ServerState).Returns(() => classicState);

            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main",
                NameEn = "World 1",
                Season = WorldSeason.Season6,
                IsDefault = true,
                IsRunning = true,
                ServerIds = [0],
            });
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "s9-main",
                NameEn = "Season 9",
                Season = WorldSeason.Season9,
                IsRunning = false,
                ServerIds = [20],
            });
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "classic-remote",
                NameEn = "Classic Remote",
                Season = WorldSeason.Classic,
                IsRunning = false,
                ServerIds = [10],
            });
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "classic-local",
                NameEn = "Classic Local",
                Season = WorldSeason.Classic,
                IsRunning = true,
                ServerIds = [2],
            });

            var controller = new WebsiteController(
                new Dictionary<int, IGameServer>
                {
                    [0] = s6Server.Object,
                    [2] = classicMappedServer.Object,
                },
                worldRegistry: registry);

            using (var stoppedDoc = await ReadLauncherInfoDocAsync(controller).ConfigureAwait(false))
            {
                var root = stoppedDoc.RootElement;
                Assert.That(root.GetProperty("classicEnabled").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("offline"));
                Assert.That(root.GetProperty("playersOnline").GetInt32(), Is.Zero);

                var seasons = ReadSeasonsById(root);
                Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.False);
                Assert.That(seasons["s9"].GetProperty("online").GetBoolean(), Is.False);
                Assert.That(seasons["classic"].GetProperty("online").GetBoolean(), Is.False);
            }

            s6State = ServerState.Started;
            classicState = ServerState.Started;
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "s9-main",
                NameEn = "Season 9",
                Season = WorldSeason.Season9,
                IsRunning = true,
                ServerIds = [20],
            });

            using (var startedDoc = await ReadLauncherInfoDocAsync(controller).ConfigureAwait(false))
            {
                var root = startedDoc.RootElement;
                Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("online"));
                Assert.That(root.GetProperty("playersOnline").GetInt32(), Is.EqualTo(4));

                var seasons = ReadSeasonsById(root);
                Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.True);
                Assert.That(seasons["s9"].GetProperty("online").GetBoolean(), Is.True);
                Assert.That(seasons["classic"].GetProperty("online").GetBoolean(), Is.True);
            }

            // Stopped S6 world reports s6 offline even when the underlying server mock reports Started.
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main",
                NameEn = "World 1",
                Season = WorldSeason.Season6,
                IsDefault = true,
                IsRunning = false,
                ServerIds = [0],
            });

            using (var stoppedWorldDoc = await ReadLauncherInfoDocAsync(controller).ConfigureAwait(false))
            {
                var seasons = ReadSeasonsById(stoppedWorldDoc.RootElement);
                Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.False);
                Assert.That(seasons["classic"].GetProperty("online").GetBoolean(), Is.True);
            }

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                ClassicEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
            });

            using (var disabledDoc = await ReadLauncherInfoDocAsync(controller).ConfigureAwait(false))
            {
                var root = disabledDoc.RootElement;
                Assert.That(root.GetProperty("classicEnabled").GetBoolean(), Is.False);
                var seasons = ReadSeasonsById(root);
                Assert.That(seasons[HnmoSeasonInstance.Classic].GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(seasons[HnmoSeasonInstance.Classic].GetProperty("online").GetBoolean(), Is.False);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, previousSettings);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies <see cref="WebsiteController.IsSeasonOnline"/> requires started servers and running worlds in a Classic process.</summary>
    [Test]
    public void IsSeasonOnline_ClassicProcess_RequiresStartedServersAndRunningWorlds()
    {
        var startedServer = new Mock<IGameServer>();
        startedServer.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        IGameServer[] started = [startedServer.Object];
        IGameServer[] noneStarted = [];

        var runningClassicWorld = new WorldPublicSummary
        {
            WorldId = "classic-main",
            Season = HnmoSeasonInstance.Classic,
            IsRunning = true,
            Servers = [new WorldServerEntry { Id = 0, IsRunning = true }],
        };
        var stoppedClassicWorld = new WorldPublicSummary
        {
            WorldId = "classic-main",
            Season = HnmoSeasonInstance.Classic,
            IsRunning = false,
            Servers = [new WorldServerEntry { Id = 0, IsRunning = true }],
        };
        var classicWorldWithStoppedServer = new WorldPublicSummary
        {
            WorldId = "classic-main",
            Season = HnmoSeasonInstance.Classic,
            IsRunning = true,
            Servers = [new WorldServerEntry { Id = 0, IsRunning = false }],
        };
        var stoppedS6World = new WorldPublicSummary
        {
            WorldId = "s6-main",
            Season = HnmoSeasonInstance.SeasonSix,
            IsRunning = false,
            Servers = [],
        };

        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic, started, [runningClassicWorld]), Is.True);
        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic, started, [stoppedClassicWorld]), Is.False);
        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic, noneStarted, [runningClassicWorld]), Is.False);
        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic, started, [classicWorldWithStoppedServer]), Is.False);
        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic, started, [stoppedS6World]), Is.True);
        Assert.That(WebsiteController.IsSeasonOnline(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic, started, [stoppedS6World]), Is.False);
    }

    private static async Task<JsonDocument> ReadLauncherInfoDocAsync(WebsiteController controller)
    {
        var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        return JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
    }

    private static Dictionary<string, JsonElement> ReadSeasonsById(JsonElement root) =>
        root.GetProperty("seasons").EnumerateArray()
            .ToDictionary(s => s.GetProperty("id").GetString()!, s => s, StringComparer.OrdinalIgnoreCase);

    [TestCase("/images/logo.png", "/images/logo.png")]
    [TestCase("http://127.0.0.1:55530/logo.png", "http://127.0.0.1:55530/logo.png")]
    [TestCase("http://localhost:8080/logo.png", "http://localhost:8080/logo.png")]
    [TestCase("//evil.com/logo.png", "")]
    [TestCase(@"/\evil.com/logo.png", "")]
    [TestCase("http://evil.com/logo.png", "")]
    [TestCase("https://user:secret@cdn.example.com/logo.png", "")]
    [TestCase("data:image/svg+xml,<svg/>", "")]
    public async Task LauncherInfo_ValidatesLogoUrl_AllowingRelativeAndLoopbackAndRejectingUnsafeAsync(string configuredLogo, string expectedLogo)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false))
        {
            var gameCfg = ctx.CreateNew<PlugInConfiguration>();
            gameCfg.TypeId = typeof(GameNamePlugIn).GUID;
            gameCfg.IsActive = true;
            gameCfg.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration
            {
                Name = "HNMO Legends",
                LogoUrl = configuredLogo,
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var controller = new WebsiteController(new Dictionary<int, IGameServer>(), persistence: persistence);
        var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        Assert.That(doc.RootElement.GetProperty("logoUrl").GetString(), Is.EqualTo(expectedLogo));
    }

    [Test]
    public async Task LauncherInfo_DoesNotAdvertiseSeasonNineOnline_WhenSeasonNineEnabledIsFalse_EvenWithS9WorldAsync()
    {
        var registry = new WorldRegistryService(storagePath: null, defaultSeason: WorldSeason.Season6);
        registry.EnsureDefaultWorld([0]);
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "s9-stale",
            Season = WorldSeason.Season9,
            NameEn = "Season 9 World",
            NameVi = "Season 9",
            DatabaseName = "hnmo_s9_stale",
            ServerIds = [100],
            IsRunning = true,
        });

        var persistence = new InMemoryPersistenceContextProvider();
        var s6OnlySettings = new StubHostSettingsService(new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ConnectServerPort = 44406,
        });
        var controller = new WebsiteController(
            new Dictionary<int, IGameServer>(),
            worldRegistry: registry,
            persistence: persistence,
            hostSettingsService: s6OnlySettings);
        var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        var seasons = doc.RootElement.GetProperty("seasons").EnumerateArray()
            .ToDictionary(e => e.GetProperty("id").GetString()!, StringComparer.OrdinalIgnoreCase);
        Assert.That(seasons.Keys, Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        Assert.That(seasons["s9"].GetProperty("online").GetBoolean(), Is.False, "Disabled Season 9 must not be advertised online even if an S9 world exists in registry");
        Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.True);

        // Also check S9-only marks s6 offline and routes connectPort + s9 to 44506.
        var s9OnlySettings = new StubHostSettingsService(new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ConnectServerPort = 44406,
        });
        var s9Controller = new WebsiteController(
            new Dictionary<int, IGameServer>(),
            worldRegistry: registry,
            persistence: persistence,
            hostSettingsService: s9OnlySettings);
        var s9Result = await s9Controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(s9Result, Is.Not.Null);
        using var s9Doc = JsonDocument.Parse(JsonSerializer.Serialize(s9Result!.Value));
        Assert.That(s9Doc.RootElement.GetProperty("connectPort").GetInt32(), Is.EqualTo(44506));
        var s9Seasons = s9Doc.RootElement.GetProperty("seasons").EnumerateArray()
            .ToDictionary(e => e.GetProperty("id").GetString()!, StringComparer.OrdinalIgnoreCase);
        Assert.That(s9Seasons.Keys, Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        Assert.That(s9Seasons["s6"].GetProperty("online").GetBoolean(), Is.False);
        Assert.That(s9Seasons["s9"].GetProperty("port").GetInt32(), Is.EqualTo(44506));
        Assert.That(s9Seasons["s9"].GetProperty("online").GetBoolean(), Is.True);
    }

    [Test]
    public async Task LauncherInfo_ClassicOnlyOmitsS6S9AndRoutesConnectPortTo44706Async()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var classicOnlySettings = new StubHostSettingsService(new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
            ConnectServerPort = 44406,
        });
        var controller = new WebsiteController(
            new Dictionary<int, IGameServer>(),
            persistence: persistence,
            hostSettingsService: classicOnlySettings);
        var result = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("connectPort").GetInt32(), Is.EqualTo(44706));
            var seasons = ReadSeasonsById(doc.RootElement);
            Assert.That(seasons.Keys, Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
            Assert.That(seasons["classic"].GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(seasons["classic"].GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(seasons["s6"].GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(seasons["s6"].GetProperty("online").GetBoolean(), Is.False);
            Assert.That(seasons["s9"].GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(seasons["s9"].GetProperty("online").GetBoolean(), Is.False);
            Assert.That(seasons["arena"].GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(seasons["arena"].GetProperty("online").GetBoolean(), Is.False);
        });
    }

    private sealed class StubHostSettingsService(HostSettings settings) : IHostSettingsService
    {
        public string SettingsFilePath => "save/hnmo-settings.json";
        public HostSettings Load() => settings;
        public IReadOnlyList<string> Validate(HostSettings candidate, IReadOnlySet<int>? currentlyBoundPorts = null) => [];
        public Task SaveAsync(HostSettings candidate, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "ok", "TEST", "license.hnmo", false);
        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default) => Task.FromResult("license.hnmo");
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public void Advance(TimeSpan delta) => this._now = this._now.Add(delta);

        public override DateTimeOffset GetUtcNow() => this._now;
    }
}
