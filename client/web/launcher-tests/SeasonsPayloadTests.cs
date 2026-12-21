using System.Text.Json;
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
            ArenaEnabled = true,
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

        Assert.That(connect.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null), "arena disabled when base dependencies are off");
        Assert.That(chat.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));

        Assert.That(connect.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(chat.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void BuildSeasonsPayloadAndLauncherGateArenaOnSeasonNineDataAvailability()
    {
        var noClassic = new LauncherOptions
        {
            Enabled = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
            SeasonNineDataAvailable = false,
            SettingsFilePath = string.Empty,
        };

        var payloadNoClassic = Serialize(ControlEndpoints.BuildSeasonsPayload(noClassic, null, null, seasonNineDataAvailable: false));
        Assert.That(payloadNoClassic.GetProperty("s9").GetBoolean(), Is.False);
        Assert.That(payloadNoClassic.GetProperty("arena").GetBoolean(), Is.False);
        Assert.That(payloadNoClassic.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadNoClassic.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(payloadNoClassic.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo(ReadinessStates.Off));
        Assert.That(payloadNoClassic.GetProperty("realms").GetProperty("s9").GetProperty("ready").GetBoolean(), Is.False);
        Assert.That(payloadNoClassic.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var launcherNoClassic = new GameLauncher(noClassic, Path.GetTempPath(), new UnusedLifetime(), NullLogger<GameLauncher>.Instance);
        Assert.That(launcherNoClassic.IsArenaEnabled(), Is.False);
        var check = launcherNoClassic.CheckStartRealm("arena");
        Assert.That(check.Allowed, Is.False);
        Assert.That(check.MessageKey, Is.EqualTo("arenaRequiresBoth"));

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
