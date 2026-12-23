using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class SeasonsPayloadTests
{
    [Test]
    public void BuildSeasonsPayloadEmitsDefaultChatPortsForAllEnabledRealmsWithoutReadiness()
    {
        var options = CreateAllEnabledOptions();
        var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, null));
        var chat = payload.GetProperty("chat");

        Assert.That(chat.GetProperty("s6").GetInt32(), Is.EqualTo(45980));
        Assert.That(chat.GetProperty("s9").GetInt32(), Is.EqualTo(46080));
        Assert.That(chat.GetProperty("arena").GetInt32(), Is.EqualTo(46180));
        Assert.That(chat.GetProperty("classic").GetInt32(), Is.EqualTo(46280));
    }

    [Test]
    public void BuildSeasonsPayloadEmitsNullChatPortsWhenReadinessHasNoChatEndpoints()
    {
        var options = CreateAllEnabledOptions();
        var catalog = CreateCatalog();
        var readiness = new RealmReadiness(new UnusedChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        readiness.Store(ReadyState("s6", 44406));
        readiness.Store(ReadyState("s9", 44506));
        readiness.Store(ReadyState("arena", 44606));
        readiness.Store(ReadyState("classic", 44706));

        var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, readiness));
        var chat = payload.GetProperty("chat");

        Assert.That(chat.GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void BuildSeasonsPayloadUsesLiveChatServerPortsAndEmitsNullWhenInvalidOrMissing()
    {
        var options = CreateAllEnabledOptions();
        var catalog = CreateCatalog(
            RelayRoutingTests.Snapshot("s6", 10_000, ChatEndpoint("chatserver", primary: 47001, advertised: 0)),
            RelayRoutingTests.Snapshot("s9", 10_000, ChatEndpoint("ChatServer", primary: 46080, advertised: 47123)),
            RelayRoutingTests.Snapshot("arena", 10_000, ChatEndpoint("CHATSERVER", primary: 46180, advertised: 70000)),
            RelayRoutingTests.Snapshot("classic", 10_000, ChatEndpoint("ChatServer", primary: 46280, advertised: 47234)));
        var readiness = new RealmReadiness(new UnusedChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        readiness.Store(ReadyState("s6", 44406));
        readiness.Store(ReadyState("s9", 44506));
        readiness.Store(ReadyState("arena", 44606));
        readiness.Store(ReadyState("classic", 44706));

        var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, readiness));
        var chat = payload.GetProperty("chat");

        Assert.That(chat.GetProperty("s6").GetInt32(), Is.EqualTo(47001), "falls back to PrimaryPort when AdvertisedPort is 0");
        Assert.That(chat.GetProperty("s9").GetInt32(), Is.EqualTo(47123));
        Assert.That(chat.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null), "out-of-range advertised port emits null when readiness is present");
        Assert.That(chat.GetProperty("classic").GetInt32(), Is.EqualTo(47234));
    }

    [Test]
    public void BuildSeasonsPayloadEmitsNullChatPortsForUnreadyOrSkippedRealmsEvenWithChatEndpoints()
    {
        var options = CreateAllEnabledOptions();
        var catalog = CreateCatalog(
            RelayRoutingTests.Snapshot("s6", 10_000, ChatEndpoint("ChatServer", primary: 45980, advertised: 47001)),
            RelayRoutingTests.Snapshot("s9", 10_000, ChatEndpoint("ChatServer", primary: 46080, advertised: 47123)),
            RelayRoutingTests.Snapshot("arena", 10_000, ChatEndpoint("ChatServer", primary: 46180, advertised: 47223)),
            RelayRoutingTests.Snapshot("classic", 10_000, ChatEndpoint("ChatServer", primary: 46280, advertised: 47323)));
        var readiness = new RealmReadiness(new UnusedChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        readiness.Store(ReadyState("s6", 44406));

        var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, readiness));
        var chat = payload.GetProperty("chat");

        Assert.That(chat.GetProperty("s6").GetInt32(), Is.EqualTo(47001));
        Assert.That(chat.GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void BuildSeasonsPayloadEmitsNullChatPortsForDisabledRealmsMatchingConnect()
    {
        var options = new LauncherOptions
        {
            Enabled = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
            SettingsFilePath = string.Empty,
        };

        var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, null, null));
        var connect = payload.GetProperty("connect");
        var chat = payload.GetProperty("chat");

        Assert.That(connect.GetProperty("s6").GetInt32(), Is.EqualTo(options.ConnectServerPort));
        Assert.That(chat.GetProperty("s6").GetInt32(), Is.EqualTo(45980));

        Assert.That(connect.GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));

        Assert.That(connect.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null), "arena disabled when turned off");
        Assert.That(chat.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));

        Assert.That(connect.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var arenaAlonePayload = Serialize(ControlEndpoints.BuildSeasonsPayload(
            new LauncherOptions
            {
                Enabled = true,
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = true,
                ClassicEnabled = false,
                SettingsFilePath = string.Empty,
            },
            null,
            null));
        Assert.That(arenaAlonePayload.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null), "arena disabled when no other season is on");
        Assert.That(arenaAlonePayload.GetProperty("chat").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var arenaWithS6Payload = Serialize(ControlEndpoints.BuildSeasonsPayload(
            new LauncherOptions
            {
                Enabled = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = false,
                ArenaEnabled = true,
                ClassicEnabled = false,
                SettingsFilePath = string.Empty,
            },
            null,
            null));
        Assert.That(arenaWithS6Payload.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Number), "arena enabled when Season 6.3 is on");
        Assert.That(arenaWithS6Payload.GetProperty("chat").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Number));

        var arenaWithS9MissingDataPayload = Serialize(ControlEndpoints.BuildSeasonsPayload(
            new LauncherOptions
            {
                Enabled = true,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
                SettingsFilePath = string.Empty,
            },
            null,
            null,
            seasonNineDataAvailable: false));
        Assert.Multiple(() =>
        {
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("arena").GetBoolean(), Is.False, "arena must not advertise when only S9 is on and Data_S9 is missing");
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("chat").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo("off"));
            Assert.That(arenaWithS9MissingDataPayload.GetProperty("realms").GetProperty("arena").GetProperty("state").GetString(), Is.EqualTo("off"));
        });

        var arenaWithS9PresentPayload = Serialize(ControlEndpoints.BuildSeasonsPayload(
            new LauncherOptions
            {
                Enabled = true,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
                SettingsFilePath = string.Empty,
            },
            null,
            null,
            seasonNineDataAvailable: true));
        Assert.Multiple(() =>
        {
            Assert.That(arenaWithS9PresentPayload.GetProperty("arena").GetBoolean(), Is.True, "arena enabled when S9 is on and Data_S9 is present");
            Assert.That(arenaWithS9PresentPayload.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Number));
        });
    }

    [Test]
    public void BuildSeasonsPayloadAndLauncherGateArenaOnSeasonNineDataAvailability()
    {
        var s9OnlyNoData = new LauncherOptions
        {
            Enabled = true,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
            SeasonNineDataAvailable = false,
            SettingsFilePath = string.Empty,
        };

        var payloadS9Only = Serialize(ControlEndpoints.BuildSeasonsPayload(s9OnlyNoData, null, null, seasonNineDataAvailable: false));
        Assert.That(payloadS9Only.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(payloadS9Only.GetProperty("arena").GetBoolean(), Is.False);
        Assert.That(payloadS9Only.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadS9Only.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadS9Only.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo(ReadinessStates.Off));
        Assert.That(payloadS9Only.GetProperty("realms").GetProperty("s9").GetProperty("ready").GetBoolean(), Is.False);
        Assert.That(payloadS9Only.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var launcherS9Only = new GameLauncher(s9OnlyNoData, Path.GetTempPath(), new UnusedLifetime(), NullLogger<GameLauncher>.Instance);
        Assert.That(launcherS9Only.IsArenaEnabled(), Is.False);
        var check = launcherS9Only.CheckStartRealm("arena");
        Assert.That(check.Allowed, Is.False);
        Assert.That(check.MessageKey, Is.EqualTo("arenaRequiresBoth"));

        var withS6NoS9Data = new LauncherOptions
        {
            Enabled = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
            SeasonNineDataAvailable = false,
            SettingsFilePath = string.Empty,
        };

        var payloadWithS6 = Serialize(ControlEndpoints.BuildSeasonsPayload(withS6NoS9Data, null, null, seasonNineDataAvailable: false));
        Assert.That(payloadWithS6.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(payloadWithS6.GetProperty("arena").GetBoolean(), Is.True);
        Assert.That(payloadWithS6.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Number));
        var launcherWithS6 = new GameLauncher(withS6NoS9Data, Path.GetTempPath(), new UnusedLifetime(), NullLogger<GameLauncher>.Instance);
        Assert.That(launcherWithS6.IsArenaEnabled(), Is.True);
        Assert.That(launcherWithS6.CheckStartRealm("arena").Allowed, Is.True);

        var withClassic = new LauncherOptions
        {
            Enabled = true,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            SeasonNineDataAvailable = false,
            SettingsFilePath = string.Empty,
        };

        var payloadWithClassic = Serialize(ControlEndpoints.BuildSeasonsPayload(withClassic, null, null, seasonNineDataAvailable: false));
        Assert.That(payloadWithClassic.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(payloadWithClassic.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadWithClassic.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadWithClassic.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo(ReadinessStates.Off));
        Assert.That(payloadWithClassic.GetProperty("realms").GetProperty("s9").GetProperty("ready").GetBoolean(), Is.False);
        Assert.That(payloadWithClassic.GetProperty("arena").GetBoolean(), Is.True);
        var launcherWithClassic = new GameLauncher(withClassic, Path.GetTempPath(), new UnusedLifetime(), NullLogger<GameLauncher>.Instance);
        Assert.That(launcherWithClassic.IsArenaEnabled(), Is.True);
    }

    [Test]
    public void GetChatServerPortFallsBackToReadinessStateEndpointsWhenCatalogSnapshotMissing()
    {
        var catalog = CreateCatalog();
        var readiness = new RealmReadiness(new UnusedChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        readiness.Store(new RealmReadinessState(
            "s9",
            ReadinessStates.Ready,
            true,
            true,
            true,
            44506,
            DateTime.UtcNow,
            DateTime.UtcNow,
            null,
            [],
            [ChatEndpoint("ChatServer", primary: 46080, advertised: 47890)],
            null,
            null,
            10_000,
            null));

        Assert.That(readiness.GetChatServerPort("s9"), Is.EqualTo(47890));
        Assert.That(readiness.GetChatServerPort("s6"), Is.Null);
        Assert.That(readiness.GetChatServerPort(string.Empty), Is.Null);
    }

    private static LauncherOptions CreateAllEnabledOptions() => new()
    {
        Enabled = true,
        SeasonSixEnabled = true,
        SeasonNineEnabled = true,
        ArenaEnabled = true,
        ClassicEnabled = true,
        SettingsFilePath = string.Empty,
    };

    private static RealmEndpointCatalog CreateCatalog(params RealmEndpointSnapshot[] snapshots)
    {
        var sources = new[]
        {
            new RealmSource("s6", "http://127.0.0.1:1", true, 44406),
            new RealmSource("s9", "http://127.0.0.1:2", true, 44506),
            new RealmSource("arena", "http://127.0.0.1:3", true, 44606),
            new RealmSource("classic", "http://127.0.0.1:4", true, 44706),
        };
        var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
        foreach (var snapshot in snapshots)
        {
            catalog.Set(snapshot);
        }

        return catalog;
    }

    /// <summary>A season which the host has on, but which the start left off, isn't called on; the one which runs is.</summary>
    [Test]
    public void SeasonsWhichTheStartLeftOffAreNotOn()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-seasons-");
        var options = CreateAllEnabledOptions();
        var launcher = new GameLauncher(options, folder.FullName, new UnusedLifetime(), NullLogger<GameLauncher>.Instance);
        try
        {
            launcher.FindSecondary(HnmoSeasonInstance.SeasonNine)!.DownReason = SeasonAdmissionRules.HubLinkRequiredDownReason;
            launcher.FindSecondary(HnmoSeasonInstance.Arena)!.DownReason = SeasonAdmissionRules.HubLinkRequiredDownReason;

            var payload = Serialize(ControlEndpoints.BuildSeasonsPayload(options, launcher, null));

            Assert.That(payload.GetProperty("s6").GetBoolean(), Is.True);
            Assert.That(payload.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(payload.GetProperty("arena").GetBoolean(), Is.False);
            Assert.That(payload.GetProperty("classic").GetBoolean(), Is.True, "It wasn't left off.");
            Assert.That(payload.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));

            options.SettingsFilePath = Path.Combine(folder.FullName, HostSettingsStore.FileName);
            HostSettingsStore.Save(options.SettingsFilePath, new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true });
            Assert.That(Serialize(ControlEndpoints.BuildSeasonsPayload(options, launcher, null)).GetProperty("s9").GetBoolean(), Is.False, "Two seasons need the link.");
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, true);
            Assert.That(Serialize(ControlEndpoints.BuildSeasonsPayload(options, launcher, null)).GetProperty("s9").GetBoolean(), Is.True, "A season which runs is never hidden.");
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, false);

            HostSettingsStore.Save(options.SettingsFilePath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true });
            Assert.That(Serialize(ControlEndpoints.BuildSeasonsPayload(options, launcher, null)).GetProperty("s9").GetBoolean(), Is.True, "The only season may run without the link.");
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static RealmReadinessState ReadyState(string realm, int connectPort) =>
        new(
            realm,
            ReadinessStates.Ready,
            true,
            true,
            true,
            connectPort,
            DateTime.UtcNow,
            DateTime.UtcNow,
            null,
            [],
            [],
            null,
            null,
            10_000,
            null);

    private static RealmEndpointInfo ChatEndpoint(string role, int primary, int advertised) =>
        new(role, null, "6.3 English", "0.0.0.0", primary, "Bound", "127.0.0.1", advertised, "127.0.0.1", primary + 10_000, "Bound", null, 0, null);

    private static JsonElement Serialize(object payload) => JsonSerializer.SerializeToElement(payload);

    private sealed class UnusedChannelFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No relay connection is expected in this test.");
    }

    private sealed class UnusedLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
