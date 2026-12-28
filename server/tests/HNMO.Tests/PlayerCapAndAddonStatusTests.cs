// <copyright file="PlayerCapAndAddonStatusTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first and regression tests covering offline-session player cap enforcement and
/// 10-player commercial add-on licence handling.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PlayerCapAndAddonStatusTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    private readonly List<GameServerContext> _contexts = [];
    private string? _previousStateFile;
    private string? _previousLicenceFile;
    private string? _previousHubEnv;
    private IArenaShared? _previousShared;
    private Ed25519PrivateKeyParameters _privateKey = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>Initializes isolated licence, Hub, and ArenaShared state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousLicenceFile = DeveloperHub.LicenceFile;
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousShared = ArenaShared.Current;

        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        this._privateKey = (Ed25519PrivateKeyParameters)pair.Private;
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(pair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());

        DeveloperHub.StateFile = null;
        DeveloperHub.LicenceFile = null;
        DeveloperHub.ResetMemoryState();
        ArenaShared.Current = null;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
    }

    /// <summary>Disposes contexts and restores global static test state.</summary>
    /// <returns>A task representing the asynchronous teardown.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var context in this._contexts)
        {
            await context.DisposeAsync().ConfigureAwait(false);
        }

        this._contexts.Clear();
        ArenaShared.Current = this._previousShared;
        LicensedPlayerLimit.ResetVerification();
        LicensedPlayerLimit.Reset();
        DeveloperHub.LicenceFile = this._previousLicenceFile;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._previousStateFile;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
    }

    /// <summary>
    /// Verifies that transitioning real logged-in players to <c>/offlevel</c> or <c>/offtrade</c> preserves their
    /// <see cref="LicensedPlayerLimit"/> slots so 10 active offline sessions block an 11th player, stopping an
    /// offline session frees a slot, and reconnecting to take over an offline session succeeds without double-counting.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OfflineLevelAndOffTradeKeepLicensedSlotsHeldAndBlockEleventhAccountAsync()
    {
        // Enforce strict 10-player limit immediately (grace period already elapsed).
        DeveloperHub.ChangeState(s => s.GraceStartedUtc = DateTime.UtcNow.AddDays(-DeveloperHub.GraceDays - 1));

        var sharedMock = new Mock<IArenaShared>();
        var publishedSnapshots = new List<string[]>();
        sharedMock
            .Setup(s => s.LicensedElsewhere(It.IsAny<string>()))
            .Returns(Array.Empty<string>());
        sharedMock
            .Setup(s => s.PublishLicensed(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()))
            .Callback<string, IReadOnlyCollection<string>>((_, logins) =>
            {
                lock (publishedSnapshots)
                {
                    publishedSnapshots.Add(logins.ToArray());
                }
            });
        ArenaShared.Current = sharedMock.Object;

        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = SeedConfigWithClassAndMap(persistence);
        for (var i = 0; i < 12; i++)
        {
            await SeedAccountWithCharacterAsync(persistence, gameConfig, $"cap{i}", $"Hero{i}").ConfigureAwait(false);
        }

        var loginServer = new LoginServer.LoginServer();
        var botPlugInConfig = new Persistence.BasicModel.PlugInConfiguration
        {
            TypeId = typeof(HNMO.GameLogic.Bots.BotFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new HNMO.GameLogic.Bots.BotConfiguration
            {
                IncludeBotsInLoadIndicators = true,
            }),
        };
        var gameContext = LoginTestSetup.CreateGameServerContext(persistence, loginServer, maximumPlayers: 100, gameConfiguration: gameConfig, plugInConfigurations: [botPlugInConfig]);
        this._contexts.Add(gameContext);

        // Log in 10 real accounts (cap0..cap9).
        var loggedIn = new List<LoginTestPlayer>(10);
        for (var i = 0; i < 10; i++)
        {
            var player = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
            await new LoginAction().LoginAsync(player, $"cap{i}", "pw").ConfigureAwait(false);
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
                .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
            await EnterCharacterWorldAsync(player, $"Hero{i}").ConfigureAwait(false);
            player.Attributes![Stats.Level] = 50;
            loggedIn.Add(player);
        }

        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));

        // Transition cap0..cap4 into /offlevel and cap5..cap9 into /offtrade.
        for (var i = 0; i < 5; i++)
        {
            var started = await gameContext.OfflinePlayerManager.StartAsync(loggedIn[i], $"cap{i}").ConfigureAwait(false);
            Assert.That(started, Is.True, $"cap{i} should start /offlevel");
        }

        for (var i = 5; i < 10; i++)
        {
            var started = await gameContext.OfflinePlayerManager.StartOffTradeAsync(loggedIn[i], $"cap{i}", maxDurationHours: 12, stopWhenSoldOut: false).ConfigureAwait(false);
            Assert.That(started, Is.True, $"cap{i} should start /offtrade");
        }

        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10), "Active /offlevel and /offtrade sessions must still occupy licensed slots.");
        Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(10));

        // An 11th real account must be blocked while all 10 offline sessions remain active.
        var eleventh = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
        await new LoginAction().LoginAsync(eleventh, "cap10", "pw").ConfigureAwait(false);
        Mock.Get(eleventh.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
        Assert.That(eleventh.Account, Is.Null);
        Assert.That(eleventh.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));

        // Stopping an offline session frees 1 licensed slot so cap10 can log in.
        await gameContext.OfflinePlayerManager.StopAsync("cap0").ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(9));

        await new LoginAction().LoginAsync(eleventh, "cap10", "pw").ConfigureAwait(false);
        Mock.Get(eleventh.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10));

        // Same-account reconnect over /offlevel (cap1) and /offtrade (cap5) succeeds even at 10/10 full.
        var reconnectOffLevel = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
        await new LoginAction().LoginAsync(reconnectOffLevel, "cap1", "pw").ConfigureAwait(false);
        Mock.Get(reconnectOffLevel.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
        Assert.That(gameContext.OfflinePlayerManager.IsActive("cap1"), Is.False);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10), "Takeover over /offlevel must not double-count or lose slot.");

        var reconnectOffTrade = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
        await new LoginAction().LoginAsync(reconnectOffTrade, "cap5", "pw").ConfigureAwait(false);
        Mock.Get(reconnectOffTrade.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
        Assert.That(gameContext.OfflinePlayerManager.IsActive("cap5"), Is.False);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(10), "Takeover over /offtrade must not double-count or lose slot.");

        // Disconnecting the taken-over human session frees its slot cleanly.
        await reconnectOffLevel.DisconnectAsync().ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(9));
    }

    /// <summary>
    /// Verifies that if offline player initialization fails after replacing the real player,
    /// the licensed player slot is released instead of leaking.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task OfflineSessionInitializationFailureReleasesLicensedSlotAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = SeedConfigWithClassAndMap(persistence);
        await SeedAccountWithCharacterAsync(persistence, gameConfig, "ghost0", "GhostHero").ConfigureAwait(false);

        var loginServer = new LoginServer.LoginServer();
        var botPlugInConfig = new Persistence.BasicModel.PlugInConfiguration
        {
            TypeId = typeof(HNMO.GameLogic.Bots.BotFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new HNMO.GameLogic.Bots.BotConfiguration
            {
                IncludeBotsInLoadIndicators = true,
            }),
        };
        var gameContext = LoginTestSetup.CreateGameServerContext(persistence, loginServer, maximumPlayers: 100, gameConfiguration: gameConfig, plugInConfigurations: [botPlugInConfig]);
        this._contexts.Add(gameContext);

        var realPlayer = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
        await new LoginAction().LoginAsync(realPlayer, "ghost0", "pw").ConfigureAwait(false);
        await EnterCharacterWorldAsync(realPlayer, "GhostHero").ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(1));

        // Force persistence failure after character name was selected by deleting the character.
        using (var delCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = await delCtx.GetAccountByLoginNameAsync("ghost0").ConfigureAwait(false);
            account!.Characters.Clear();
            await delCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var started = await gameContext.OfflinePlayerManager.StartOffTradeAsync(realPlayer, "ghost0", maxDurationHours: 12, stopWhenSoldOut: false).ConfigureAwait(false);
        Assert.That(started, Is.False);
        Assert.That(gameContext.OfflinePlayerManager.IsActive("ghost0"), Is.False);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(0), "Failed offline initialization must release the held slot.");
    }

    /// <summary>
    /// Verifies that a valid non-tampered commercial feature add-on licence at 10 players preserves
    /// <see cref="LicensedPlayerLimit.Licensee"/> while tampered builds still fail closed and strip it.
    /// </summary>
    [Test]
    public void FeatureAddonOnly10PlayerLicensePreservesLicenseeUnlessTampered()
    {
        var machineId = "mach-addon-10";
        DeveloperHub.MachineId = machineId;
        var integrityStatus = IntegrityStatus.Ok;
        var addonBytes = this.SignLicense($$"""{"licensee":"Minh","maxPlayers":10,"expires":null,"machine":"{{machineId}}","features":["payments-vip:vip"]}""");

        LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => integrityStatus,
            (bytes, today) => PlayerLicense.Check(bytes, this._publicKeyPem, machineId, today));

        var enforced = LicensedPlayerLimit.ApplyLicence(addonBytes, new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc));
        Assert.That(enforced, Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.Licensee, Is.EqualTo("Minh"));

        integrityStatus = IntegrityStatus.FileMismatch;
        enforced = LicensedPlayerLimit.ApplyLicence(addonBytes, new DateTime(2026, 12, 18, 12, 1, 0, DateTimeKind.Utc));
        Assert.That(enforced, Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.Licensee, Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="Startup.Program.HostLicenseProvider.Apply"/> preserves valid status and
    /// licensee on verified <c>featureAddonOnly</c> 10-player add-on licences, while failing closed on
    /// tamper, Hub outage past grace, or plain 10-player files without add-ons.
    /// </summary>
    [Test]
    public void HostLicenseProviderApplyPreservesValidAddonStatusAtCap10AndFailsClosedOtherwise()
    {
        var machineId = "mach-provider-10";
        DeveloperHub.MachineId = machineId;
        var integrityStatus = IntegrityStatus.Ok;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => integrityStatus,
            (bytes, d) => PlayerLicense.Check(bytes, this._publicKeyPem, machineId, d));

        var provider = new Startup.Program.HostLicenseProvider(
            (bytes, d) => PlayerLicense.Check(bytes, this._publicKeyPem, machineId, d));

        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var licensePath = Path.Combine(dir.FullName, PlayerLicense.FileName);

            // 1. Valid featureAddonOnly at 10 players stays valid with licensee and features preserved.
            File.WriteAllBytes(
                licensePath,
                this.SignLicense($$"""{"licensee":"Minh","maxPlayers":10,"expires":null,"machine":"{{machineId}}","featureAddonOnly":true,"features":["payments-vip:vip"]}"""));

            var status = provider.Apply(licensePath);
            Assert.That(status.IsValid, Is.True);
            Assert.That(status.MaximumPlayers, Is.EqualTo(10));
            Assert.That(status.Licensee, Is.EqualTo("Minh"));
            Assert.That(status.FeatureAddonOnly, Is.True);
            Assert.That(status.Features, Is.EqualTo(new[] { "payments-vip:vip" }));

            // 2. Tamper still fails closed even for featureAddonOnly.
            integrityStatus = IntegrityStatus.FileMismatch;
            var tampered = provider.Apply(licensePath);
            Assert.That(tampered.IsValid, Is.False);
            Assert.That(tampered.MaximumPlayers, Is.EqualTo(10));
            Assert.That(tampered.Licensee, Is.Null);

            // 3. Hub unreachable past grace fails closed.
            integrityStatus = IntegrityStatus.Ok;
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, null);
            DeveloperHub.ChangeState(s =>
            {
                s.FirstHubUnreachableUtc = DateTime.UtcNow.AddDays(-DeveloperHub.HubOfflineGraceDays - 1);
                s.LastHubReachUtc = DateTime.UtcNow.AddDays(-DeveloperHub.HubOfflineGraceDays - 2);
            });
            var pastGrace = provider.Apply(licensePath);
            Assert.That(pastGrace.IsValid, Is.False);
            Assert.That(pastGrace.Licensee, Is.Null);

            // 4. Plain 10-player key without add-on/features/folders does not falsely report Paid.
            DeveloperHub.ResetMemoryState();
            File.WriteAllBytes(
                licensePath,
                this.SignLicense($$"""{"licensee":"Plain","maxPlayers":10,"expires":"{{today.AddYears(1):yyyy-MM-dd}}","machine":"{{machineId}}"}"""));
            var plain = provider.Apply(licensePath);
            Assert.That(plain.IsValid, Is.False);
            Assert.That(plain.MaximumPlayers, Is.EqualTo(10));
            Assert.That(plain.Licensee, Is.Null);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies that <see cref="HNMO.ConnectServer.ConnectServer"/> computes fill percentage against
    /// <see cref="LicensedPlayerLimit.Maximum"/> when lower than <see cref="ServerInfo.MaximumConnections"/>,
    /// and updates load cleanly when a higher player cap is applied.
    /// </summary>
    [Test]
    public void ConnectServerLoadReflectsLicensedCapAndRefreshesOnCapUpgrade()
    {
        var machineId = "mach-cs-load";
        DeveloperHub.MachineId = machineId;
        var integrityStatus = IntegrityStatus.Ok;
        LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => integrityStatus,
            (bytes, d) => PlayerLicense.Check(bytes, this._publicKeyPem, machineId, d));

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ServerId).Returns((byte)0);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());
        settings.SetupGet(s => s.Description).Returns("CS");
        settings.SetupGet(s => s.MaxConnections).Returns(1000);
        settings.SetupGet(s => s.Client).Returns(Mock.Of<IGameClientVersion>(c => c.Season == (byte)6 && c.Episode == (byte)3));

        var connectServer = new HNMO.ConnectServer.ConnectServer(settings.Object, NullLoggerFactory.Instance)
        {
            EffectiveMaximumConnectionsProvider = () => LicensedPlayerLimit.Maximum,
        };

        void OnMaxChanged(int _) => connectServer.RefreshServerLoads();
        LicensedPlayerLimit.MaximumChanged += OnMaxChanged;
        try
        {
            var serverInfo = new ServerInfo(0, "GS", 10, 1000);
            connectServer.RegisterGameServer(serverInfo, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 55901));

            var item = connectServer.RegisteredGameServers.Single();
            Assert.That(item.ServerLoadPercentage, Is.EqualTo((byte)100), "10/10 effective free cap must report 100% load instead of 1%.");

            var upgradeBytes = this.SignLicense($$"""{"licensee":"Minh","maxPlayers":100,"expires":null,"machine":"{{machineId}}"}""");
            LicensedPlayerLimit.ApplyLicence(upgradeBytes, DateTime.UtcNow);
            Assert.That(item.ServerLoadPercentage, Is.EqualTo((byte)10), "10/100 licensed cap must refresh load to 10%.");
        }
        finally
        {
            LicensedPlayerLimit.MaximumChanged -= OnMaxChanged;
        }
    }

    /// <summary>
    /// Verifies across all four seasons (Season 6.3, Season 9, Arena, Classic) that bots never cause
    /// <see cref="HNMO.ConnectServer.ConnectServer"/> or serialized server-list packets to report
    /// 100% (Full) while real player logins are still accepted, yet real human logins at capacity still reach 100%.
    /// </summary>
    /// <param name="season">The client season byte.</param>
    /// <param name="episode">The client episode byte.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase((byte)6, (byte)3, TestName = "BotsOnlyNeverFull_Season63")]
    [TestCase((byte)9, (byte)0, TestName = "BotsOnlyNeverFull_Season9")]
    [TestCase((byte)106, (byte)3, TestName = "BotsOnlyNeverFull_Arena")]
    [TestCase((byte)0, (byte)97, TestName = "BotsOnlyNeverFull_Classic")]
    public async Task BotsOnlyNeverReachFullLoadAcrossAllFourSeasonsAsync(byte season, byte episode)
    {
        DeveloperHub.ChangeState(s => s.GraceStartedUtc = DateTime.UtcNow.AddDays(-DeveloperHub.GraceDays - 1));

        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = SeedConfigWithClassAndMap(persistence);
        for (var i = 0; i < 10; i++)
        {
            await SeedAccountWithCharacterAsync(persistence, gameConfig, $"bot_{i}", $"Bot{i}", isBot: true).ConfigureAwait(false);
        }

        for (var i = 0; i < 11; i++)
        {
            await SeedAccountWithCharacterAsync(persistence, gameConfig, $"hum_{i}", $"Hero{i}", isBot: false).ConfigureAwait(false);
        }

        var loginServer = new LoginServer.LoginServer();
        var botPlugInConfig = new Persistence.BasicModel.PlugInConfiguration
        {
            TypeId = typeof(HNMO.GameLogic.Bots.BotFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new HNMO.GameLogic.Bots.BotConfiguration
            {
                IncludeBotsInLoadIndicators = true,
            }),
        };
        var gameContext = LoginTestSetup.CreateGameServerContext(persistence, loginServer, maximumPlayers: 100, gameConfiguration: gameConfig, plugInConfigurations: [botPlugInConfig]);
        this._contexts.Add(gameContext);

        var csSettings = new Mock<IConnectServerSettings>();
        csSettings.SetupGet(s => s.ServerId).Returns((byte)0);
        csSettings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());
        csSettings.SetupGet(s => s.Description).Returns("CS");
        csSettings.SetupGet(s => s.MaxConnections).Returns(1000);
        csSettings.SetupGet(s => s.Client).Returns(Mock.Of<IGameClientVersion>(c => c.Season == season && c.Episode == episode));

        var connectServer = new HNMO.ConnectServer.ConnectServer(csSettings.Object, NullLoggerFactory.Instance)
        {
            EffectiveMaximumConnectionsProvider = () => LicensedPlayerLimit.Maximum,
        };

        var endpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 55901);
        var serverInfo = new ServerInfo(gameContext.Id, "GS", gameContext.LoadIndicatorPlayerCount, gameContext.ServerConfiguration.MaximumPlayers, gameContext.HumanLoggedInPlayerCount);
        connectServer.RegisterGameServer(serverInfo, endpoint);
        var item = connectServer.RegisteredGameServers.Single();
        void SyncLoad() => connectServer.CurrentConnectionsChanged(gameContext.Id, gameContext.LoadIndicatorPlayerCount, gameContext.HumanLoggedInPlayerCount);
        gameContext.LoggedInPlayerCountChanged += (_, _) => SyncLoad();

        // 1. Spawn 10 bots against the 10-player licensed limit.
        var bots = new List<HNMO.GameLogic.Bots.BotPlayer>(10);
        var humans = new List<LoginTestPlayer>(10);
        try
        {
            for (var i = 0; i < 10; i++)
            {
                var bot = new HNMO.GameLogic.Bots.BotPlayer(gameContext);
                await gameContext.AddPlayerAsync(bot).ConfigureAwait(false);
                var started = await bot.InitializeAsync($"bot_{i}", $"Bot{i}").ConfigureAwait(false);
                Assert.That(started, Is.True);
                bots.Add(bot);
            }

            SyncLoad();
            Assert.That(gameContext.LoadIndicatorPlayerCount, Is.EqualTo(10));
            Assert.That(gameContext.HumanLoggedInPlayerCount, Is.EqualTo(0));
            Assert.That(item.CurrentConnections, Is.EqualTo(10), "Bots must still count in CurrentConnections.");
            Assert.That(item.ServerLoadPercentage, Is.LessThan((byte)100), "Bot-only load must stay below 100% (Full) so real players are not turned away.");
            Assert.That(item.ServerLoadPercentage, Is.EqualTo((byte)99), "Bot-only saturation must still show in the bar (99%).");

            // Verify the serialized server-list packet reflects 99 (new format for S6/S9/Arena, old format for Classic).
            var serverListField = typeof(HNMO.ConnectServer.ConnectServer).GetField("_serverList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var serverList = (HNMO.ConnectServer.ServerList)serverListField.GetValue(connectServer)!;
            var packet = serverList.Serialize();
            byte packetLoad = season == 0
                ? new HNMO.Network.Packets.ConnectServer.ServerListResponseOld(packet)[0].LoadPercentage
                : new HNMO.Network.Packets.ConnectServer.ServerListResponse(packet)[0].LoadPercentage;
            Assert.That(packetLoad, Is.EqualTo((byte)99));

            // 2. Real player login #1..#9 still succeeds while bots are online, and load stays < 100 until #10.
            for (var i = 0; i < 9; i++)
            {
                var human = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
                await new LoginAction().LoginAsync(human, $"hum_{i}", "pw").ConfigureAwait(false);
                Mock.Get(human.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
                await EnterCharacterWorldAsync(human, $"Hero{i}").ConfigureAwait(false);
                humans.Add(human);
            }

            SyncLoad();
            Assert.That(item.ServerLoadPercentage, Is.EqualTo((byte)99), "9 humans + 10 bots against cap 10 can still admit a 10th human.");

            // 3. Once the 10th human fills the real capacity, an 11th human really is refused and load hits 100% (Full).
            var tenthHuman = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
            await new LoginAction().LoginAsync(tenthHuman, "hum_9", "pw").ConfigureAwait(false);
            Mock.Get(tenthHuman.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
            await EnterCharacterWorldAsync(tenthHuman, "Hero9").ConfigureAwait(false);
            humans.Add(tenthHuman);

            SyncLoad();
            Assert.That(item.ServerLoadPercentage, Is.EqualTo((byte)100), "10 humans at cap 10 must report 100% (Full).");

            var eleventhHuman = await ConnectAtLoginScreenAsync(gameContext, loginServer).ConfigureAwait(false);
            await new LoginAction().LoginAsync(eleventhHuman, "hum_10", "pw").ConfigureAwait(false);
            Mock.Get(eleventhHuman.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
        }
        finally
        {
            foreach (var bot in bots)
            {
                await bot.StopAsync().ConfigureAwait(false);
            }

            foreach (var human in humans)
            {
                await human.DisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    private static Persistence.BasicModel.GameConfiguration SeedConfigWithClassAndMap(InMemoryPersistenceContextProvider persistence)
    {
        var ctx = persistence.CreateNewContext();
        var gameConfig = ctx.CreateNew<Persistence.BasicModel.GameConfiguration>();
        var map = ctx.CreateNew<Persistence.BasicModel.GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";
        map.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(map);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);
        gameConfig.MaximumLevel = 400;

        var charClass = ctx.CreateNew<Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = map;
        gameConfig.CharacterClasses.Add(charClass);
        return (Persistence.BasicModel.GameConfiguration)gameConfig;
    }

    private static async Task SeedAccountWithCharacterAsync(
        InMemoryPersistenceContextProvider persistence,
        Persistence.BasicModel.GameConfiguration gameConfig,
        string loginName,
        string characterName,
        bool isBot = false)
    {
        using var ctx = persistence.CreateNewPlayerContext(gameConfig);
        var account = ctx.CreateNew<Account>();
        account.LoginName = loginName;
        account.IsBot = isBot;
        account.PasswordHash = global::BCrypt.Net.BCrypt.HashPassword("pw");
        account.State = AccountState.Normal;

        var character = ctx.CreateNew<Character>();
        character.Name = characterName;
        character.CharacterClass = gameConfig.CharacterClasses.First();
        character.CurrentMap = gameConfig.Maps.First();
        account.Characters.Add(character);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static GameServerContext CreateGameServerContext(
        IPersistenceContextProvider persistence,
        ILoginServer loginServer,
        GameConfiguration gameConfig,
        short maximumPlayers)
        => LoginTestSetup.CreateGameServerContext(persistence, loginServer, maximumPlayers: maximumPlayers, gameConfiguration: gameConfig);

    private static async ValueTask<LoginTestPlayer> ConnectAtLoginScreenAsync(GameServerContext gameContext, ILoginServer loginServer)
    {
        var player = new LoginTestPlayer(gameContext);
        player.PlayerDisconnected += async disconnected =>
        {
            if (disconnected.ReleaseLoginServerRegistration() is { } login)
            {
                await loginServer.LogOffAsync(login, gameContext.Id).ConfigureAwait(false);
            }
        };
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private static async ValueTask EnterCharacterWorldAsync(LoginTestPlayer player, string characterName)
    {
        var character = player.Account!.Characters.First(c => c.Name == characterName);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

    private byte[] SignLicense(string payloadJson)
    {
        var payload = Encoding.UTF8.GetBytes(payloadJson);
        var signer = new Ed25519Signer();
        signer.Init(true, this._privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        var signature = signer.GenerateSignature();
        return Encoding.UTF8.GetBytes($$"""{"payload":"{{Convert.ToBase64String(payload)}}","signature":"{{Convert.ToBase64String(signature)}}"}""");
    }
}
