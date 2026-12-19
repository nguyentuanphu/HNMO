// <copyright file="DdosAndEdgeShieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.CentralServer.Host;
using HNMO.ConnectServer;
using HNMO.ConnectServer.PacketHandler;
using HNMO.Dapr.Common;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.Login;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.ServerClients;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Swashbuckle.AspNetCore.Swagger;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for ConnectServer handler &amp; bridge pre-PROXY admission, GameServer post-login flood limits,
/// per-handler rate limits on high-cost opcodes, Dapr controller &amp; Swagger hardening, and detailed error flags.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DdosAndEdgeShieldTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private int _savedBridgeOffset;
    private TimeSpan _savedProxyDeadline;

    /// <summary>Captures static network settings before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedBridgeOffset = ProxyHeader.BridgePortOffset;
        this._savedProxyDeadline = ProxyHeader.RequiredDeadline;
        LoginAttemptGuard.Reset();
    }

    /// <summary>Restores static network settings after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedBridgeOffset;
        ProxyHeader.RequiredDeadline = this._savedProxyDeadline;
        LoginAttemptGuard.Reset();
    }

    /// <summary>
    /// Verifies that ConnectServer bridge listeners reject over-capacity sockets via <c>ClientAccepting</c>
    /// immediately before waiting for a <c>PROXY</c> header line.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConnectServer_BridgeListener_RejectsOverCapacityBeforeReadingProxyHeaderAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(10);

        var clientVer = new Mock<IGameClientVersion>();
        clientVer.SetupGet(v => v.Season).Returns(6);
        clientVer.SetupGet(v => v.Episode).Returns(3);
        clientVer.SetupGet(v => v.Version).Returns([1, 0, 4, 0, 4]);

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(16);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(2));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.MaxConnections).Returns(1);
        settings.SetupGet(s => s.CheckMaxConnectionsPerAddress).Returns(false);
        settings.SetupGet(s => s.MaxConnectionsPerAddress).Returns(10);
        settings.SetupGet(s => s.Client).Returns(clientVer.Object);
        settings.SetupGet(s => s.Description).Returns("cs-bridge-test");
        var connectServer = new ConnectServer(settings.Object, NullLoggerFactory.Instance);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connectServer.ClientListener.ConnectedClientsChanged += (_, _) => connected.TrySetResult();

        await connectServer.StartAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            using var firstClient = new TcpClient(AddressFamily.InterNetwork);
            await firstClient.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TestTimeout).ConfigureAwait(false);
            await connected.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
            Assert.That(connectServer.CurrentConnections, Is.EqualTo(1));

            // Connect to the bridge port without sending any PROXY line; admission must reject BEFORE PROXY read.
            using var excessBridgeClient = new TcpClient(AddressFamily.InterNetwork);
            await excessBridgeClient.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            var closedQuickly = await DidCloseWithinAsync(excessBridgeClient, TimeSpan.FromMilliseconds(600)).ConfigureAwait(false);
            Assert.That(closedQuickly, Is.True, "Bridge connection exceeding MaxConnections must close immediately before reading PROXY.");
        }
        finally
        {
            await connectServer.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that ConnectServer packet handlers disconnect and strike <see cref="PreAuthIpGate"/> on malformed
    /// lengths (short FTP requests, invalid ServerInfoRequest lengths, and unknown packets) without logging full hex payloads.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConnectServer_MalformedPackets_StrikeGateDisconnectAndAvoidFullHexLogsAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(16);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(2));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.MaxConnections).Returns(20);
        settings.SetupGet(s => s.MaxIpRequests).Returns(10);
        settings.SetupGet(s => s.MaxFtpRequests).Returns(10);
        settings.SetupGet(s => s.MaxServerListRequests).Returns(10);
        settings.SetupGet(s => s.DisconnectOnUnknownPacket).Returns(true);
        settings.SetupGet(s => s.PatchAddress).Returns("patch.example.test");
        settings.SetupGet(s => s.CurrentPatchVersion).Returns([1, 0, 0]);
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings.Object);
        server.SetupGet(s => s.ServerList).Returns(new ServerList(new ClientVersion(6, 3, ClientLanguage.Invariant)));
        server.SetupGet(s => s.ConnectInfos).Returns(new ConcurrentDictionary<ushort, byte[]>());

        var loggerFactory = new RecordingLoggerFactory();
        var gateOptions = new PreAuthGateOptions
        {
            MalformedStrikeThreshold = 1,
            MalformedIpStrikeThreshold = 2,
            ExemptLoopback = false,
            BanDuration = TimeSpan.FromMinutes(5),
        };
        var listener = new ClientListener(server.Object, loggerFactory, gateOptions);
        listener.StartListener();
        try
        {
            // 1. Short FTP request (< 6 bytes): C1 04 05 00 must disconnect & avoid idling open.
            using (var ftpBad = new TcpClient(AddressFamily.InterNetwork))
            {
                await ftpBad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await ftpBad.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("198.51.100.31"), 40001), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);
                await ftpBad.GetStream().WriteAsync(new byte[] { 0xC1, 0x04, 0x05, 0x00 }).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(ftpBad, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Short FTP request must disconnect cleanly.");
            }

            // 2. Malformed ServerInfoRequest F4 03 with bad length 7 (C1 07 F4 03 00 00 99): must disconnect & not log full hex warning.
            using (var badInfo = new TcpClient(AddressFamily.InterNetwork))
            {
                await badInfo.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await badInfo.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("198.51.100.32"), 40002), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);
                await badInfo.GetStream().WriteAsync(new byte[] { 0xC1, 0x07, 0xF4, 0x03, 0x00, 0x00, 0x99 }).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(badInfo, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Invalid-length ServerInfoRequest must disconnect cleanly.");
            }

            // 3. Unknown packet C1 06 AA BB CC DD: must strike & avoid dumping full raw hex payload in logs.
            using (var unknownBad = new TcpClient(AddressFamily.InterNetwork))
            {
                await unknownBad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await unknownBad.GetStream().WriteAsync(ProxyHeader.Line(new IPEndPoint(IPAddress.Parse("198.51.100.32"), 40003), new IPEndPoint(IPAddress.Loopback, port))).ConfigureAwait(false);
                await unknownBad.GetStream().WriteAsync(new byte[] { 0xC1, 0x06, 0xAA, 0xBB, 0xCC, 0xDD }).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(unknownBad, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
            }

            // Second malformed strike from 198.51.100.32 (MalformedIpStrikeThreshold=2) must ban that IP.
            var gate = (PreAuthIpGate)typeof(ClientListener).GetField("_preAuthIpGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(listener)!;
            Assert.That(gate.IsIpBlocked(new IPEndPoint(IPAddress.Parse("198.51.100.32"), 1234)), Is.True);

            var allLogs = string.Join('\n', loggerFactory.Messages);
            Assert.That(allLogs, Does.Not.Contain("C1 07 F4 03 00 00 99"), "Must not dump full packet hex on malformed ServerInfoRequest.");
            Assert.That(allLogs, Does.Not.Contain("C1 06 AA BB CC DD"), "Must not dump full packet hex on unknown ConnectServer packet.");
        }
        finally
        {
            listener.StopListener();
        }
    }

    /// <summary>
    /// Verifies that <see cref="DefaultTcpGameServerListener"/> continues enforcing a generous sustain packet-flood
    /// limit even after a player has authenticated past the login state.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DefaultTcpGameServerListener_PostLoginFlood_DisconnectsExtremeBurstWhileNormalBurstPassesAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object,
            maximumPlayers: 50);
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "post-login-flood-test", 0, 50);
        var options = new PreAuthGateOptions
        {
            ConnectionRateBurst = 5,
            ConnectionRateReplenishPerSecond = 0.01,
            ExemptLoopback = false,
        };
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance, listenerPort: null, idleTimeout: null, preAuthGateOptions: options);

        var loggedInConnected = new TaskCompletionSource<Player>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.PlayerConnected += async args =>
        {
            await args.ConntectedPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await args.ConntectedPlayer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            loggedInConnected.TrySetResult(args.ConntectedPlayer);
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            using var floodClient = new TcpClient(AddressFamily.InterNetwork);
            await floodClient.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await floodClient.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.78 127.0.0.1 48001 {port}\r\n")).ConfigureAwait(false);
            var player = await loggedInConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState.IsWaitingForLogin(), Is.False);

            // Normal post-login burst (20 keep-alives > pre-auth burst 5) must stay connected.
            var normalBurst = BuildKeepAliveBurst(20);
            await floodClient.GetStream().WriteAsync(normalBurst).ConfigureAwait(false);
            await Task.Delay(100).ConfigureAwait(false);
            Assert.That(await DidCloseWithinAsync(floodClient, TimeSpan.FromMilliseconds(100)).ConfigureAwait(false), Is.False, "Normal authenticated burst must remain connected.");

            // Extreme post-login flood (> generous authenticated burst ceiling) must be disconnected.
            var floodBurst = BuildKeepAliveBurst(700);
            await floodClient.GetStream().WriteAsync(floodBurst).ConfigureAwait(false);
            Assert.That(await DidCloseWithinAsync(floodClient, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Extreme post-login flood must disconnect.");
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that <see cref="LogInHandlerPlugIn"/> and <see cref="HnmoTicketLoginHandlerPlugIn"/> rate-limit
    /// repeated attempts per player socket so flooding bad credentials cannot spam account lookups or lockouts.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LoginAndTicketLoginHandlers_RateLimitFloodPerPlayerAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext.Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.FromResult<AccountState?>(null));
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);

        var p1 = new LoginTestPlayer(gameContext);
        await p1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        var p2 = new LoginTestPlayer(gameContext);
        await p2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var loginHandler = new LogInHandlerPlugIn();
        var encryptor = new Xor3Encryptor(0);
        byte[] BuildLoginPacket(string user)
        {
            var loginPacket = new byte[LoginLongPassword.Length];
            loginPacket[0] = 0xC3;
            loginPacket[1] = (byte)loginPacket.Length;
            loginPacket[2] = LoginLongPassword.Code;
            loginPacket[3] = LoginLongPassword.SubCode;
            var longLogin = new LoginLongPassword(loginPacket);
            Encoding.UTF8.GetBytes(user, longLogin.Username);
            Encoding.UTF8.GetBytes("wrongpass", longLogin.Password);
            Encoding.ASCII.GetBytes("10404", longLogin.ClientVersion);
            encryptor.Encrypt(longLogin.Username);
            encryptor.Encrypt(longLogin.Password);
            return loginPacket;
        }

        for (var i = 0; i < 30; i++)
        {
            await loginHandler.HandlePacketAsync(p1, BuildLoginPacket($"flood{i}")).ConfigureAwait(false);
        }

        // Another player retains a clean bucket.
        await loginHandler.HandlePacketAsync(p2, BuildLoginPacket("cleanuser")).ConfigureAwait(false);

        playerContext.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Between(1, 15, Moq.Range.Inclusive));
        playerContext.Verify(c => c.AuthenticateAsync("cleanuser", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        // Ticket login flooding across 30 distinct accounts must stop before hitting LoginAction/LoginAttemptGuard on all 30.
        LoginAttemptGuard.Reset();
        var t1 = new LoginTestPlayer(gameContext);
        var t2 = new LoginTestPlayer(gameContext);
        var ticketHandler = new HnmoTicketLoginHandlerPlugIn();
        for (var i = 0; i < 30; i++)
        {
            var ticketPacket = new byte[HnmoTicketLogin.Length];
            var msg = new HnmoTicketLogin(ticketPacket)
            {
                Username = $"victim{i}",
                Ticket = "invalid-ticket-token",
            };
            await ticketHandler.HandlePacketAsync(t1, ticketPacket).ConfigureAwait(false);
        }

        var t2Packet = new byte[HnmoTicketLogin.Length];
        _ = new HnmoTicketLogin(t2Packet) { Username = "cleanv2", Ticket = "invalid-ticket-token" };
        await ticketHandler.HandlePacketAsync(t2, t2Packet).ConfigureAwait(false);

        Mock.Get(t1.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(p => p.ShowLoginResultAsync(It.IsAny<LoginResult>()), Times.Between(1, 12, Moq.Range.Inclusive));
        Mock.Get(t2.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(p => p.ShowLoginResultAsync(It.IsAny<LoginResult>()), Times.Once);
    }

    /// <summary>
    /// Verifies that ChaosMix, ChatMessage, Market, GiftCodes, JewelBank, Escrow, and Resets handlers
    /// enforce per-player packet rate limits while allowing independent second players through cleanly.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HighCostGameHandlers_RateLimitFloodPerPlayerWithoutCrossPlayerContaminationAsync()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        await using var gameContext = new GameContext(
            gameConfig,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var giftCodes = new GiftCodesPlugIn { Configuration = new GiftCodesConfiguration { FileName = string.Empty } };
        var resets = new ResetOptionsPlugIn { Configuration = new ResetOptionsConfiguration { FileName = string.Empty } };
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(giftCodes);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(resets);

        var chatLog = new RecordingChatSentPlugIn();
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IChatMessageSentPlugIn>(chatLog);

        var p1 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var p2 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(p1).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(p2).ConfigureAwait(false);
        p1.Account!.LoginName = "player1";
        p1.SelectedCharacter!.Id = Guid.NewGuid();
        p2.Account!.LoginName = "player2";
        p2.SelectedCharacter!.Id = Guid.NewGuid();

        // 1. ChaosMixHandlerPlugIn (3-byte packet infers items -> ShowResultAsync when empty)
        var chaosHandler = new ChaosMixHandlerPlugIn();
        var chaosPacket = new byte[] { 0xC1, 0x03, ChaosMachineMixRequest.Code };
        for (var i = 0; i < 40; i++)
        {
            await chaosHandler.HandlePacketAsync(p1, chaosPacket).ConfigureAwait(false);
        }

        await chaosHandler.HandlePacketAsync(p2, chaosPacket).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IShowItemCraftingResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(CraftingResult.IncorrectMixItems, null), Times.Between(1, 20, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IShowItemCraftingResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(CraftingResult.IncorrectMixItems, null), Times.Once);

        // 2. ChatMessageBaseHandlerPlugIn (via ChatMessageHandlerPlugIn)
        var chatHandler = new ChatMessageHandlerPlugIn();
        var chatBytes = new byte[PublicChatMessage.GetRequiredSize("hello")];
        _ = new PublicChatMessage(chatBytes) { Character = p1.SelectedCharacter!.Name, Message = "hello" };
        for (var i = 0; i < 40; i++)
        {
            await chatHandler.HandlePacketAsync(p1, chatBytes).ConfigureAwait(false);
        }

        Assert.That(chatLog.Count, Is.InRange(1, 20), "Chat floods on one player must be rate-limited.");
        var countBeforeP2 = chatLog.Count;
        var p2ChatBytes = new byte[PublicChatMessage.GetRequiredSize("hello")];
        _ = new PublicChatMessage(p2ChatBytes) { Character = p2.SelectedCharacter!.Name, Message = "hello" };
        await chatHandler.HandlePacketAsync(p2, p2ChatBytes).ConfigureAwait(false);
        Assert.That(chatLog.Count, Is.EqualTo(countBeforeP2 + 1), "Second player chat must not be throttled.");

        // 3. HnmoMarketCommandHandlerPlugIn (Request action triggers disabled state ShowMarketAsync)
        var marketHandler = new HnmoMarketCommandHandlerPlugIn();
        var marketBytes = new byte[HnmoMarketCommand.Length];
        _ = new HnmoMarketCommand(marketBytes) { Action = HnmoMarketCommand.HnmoMarketActionType.Request };
        for (var i = 0; i < 40; i++)
        {
            await marketHandler.HandlePacketAsync(p1, marketBytes).ConfigureAwait(false);
        }

        await marketHandler.HandlePacketAsync(p2, marketBytes).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IHnmoMarketViewPlugIn>()!)
            .Verify(v => v.ShowMarketAsync(It.IsAny<string>(), true), Times.Between(1, 24, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IHnmoMarketViewPlugIn>()!)
            .Verify(v => v.ShowMarketAsync(It.IsAny<string>(), true), Times.Once);

        // 4. HnmoGiftCodesActionHandlerPlugIn (default action sends state via IHnmoGiftCodesViewPlugIn)
        var giftHandler = new HnmoGiftCodesActionHandlerPlugIn();
        var giftBytes = new byte[HnmoGiftCodesAction.GetRequiredSize(string.Empty)];
        _ = new HnmoGiftCodesAction(giftBytes) { Action = 0, Argument = string.Empty };
        for (var i = 0; i < 40; i++)
        {
            await giftHandler.HandlePacketAsync(p1, giftBytes).ConfigureAwait(false);
        }

        await giftHandler.HandlePacketAsync(p2, giftBytes).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IHnmoGiftCodesViewPlugIn>()!)
            .Verify(v => v.ShowGiftCodesAsync(It.IsAny<string>(), true), Times.Between(1, 20, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IHnmoGiftCodesViewPlugIn>()!)
            .Verify(v => v.ShowGiftCodesAsync(It.IsAny<string>(), true), Times.Once);

        // 5. HnmoJewelBankCommandHandlerPlugIn (10-byte request triggers disabled state ShowJewelBankAsync)
        var jewelHandler = new HnmoJewelBankCommandHandlerPlugIn();
        byte[] jewelBytes = [0xC1, 0x0A, 0xF5, HnmoJewelBankCommand.SubCode, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00];
        for (var i = 0; i < 40; i++)
        {
            await jewelHandler.HandlePacketAsync(p1, jewelBytes).ConfigureAwait(false);
        }

        await jewelHandler.HandlePacketAsync(p2, jewelBytes).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IHnmoJewelBankViewPlugIn>()!)
            .Verify(v => v.ShowJewelBankAsync(It.IsAny<string>(), true), Times.Between(1, 24, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IHnmoJewelBankViewPlugIn>()!)
            .Verify(v => v.ShowJewelBankAsync(It.IsAny<string>(), true), Times.Once);

        // 6. HnmoEscrowCommandHandlerPlugIn
        var escrowHandler = new HnmoEscrowCommandHandlerPlugIn();
        var escrowBytes = new byte[HnmoEscrowCommand.GetRequiredSize("{}")];
        _ = new HnmoEscrowCommand(escrowBytes) { Action = 1, Payload = "{}" };
        for (var i = 0; i < 40; i++)
        {
            await escrowHandler.HandlePacketAsync(p1, escrowBytes).ConfigureAwait(false);
        }

        await escrowHandler.HandlePacketAsync(p2, escrowBytes).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Verify(v => v.ShowEscrowAsync(It.IsAny<string>(), true), Times.Between(1, 20, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Verify(v => v.ShowEscrowAsync(It.IsAny<string>(), true), Times.Once);

        // 7. HnmoResetsActionHandlerPlugIn
        var resetsHandler = new HnmoResetsActionHandlerPlugIn();
        var resetsBytes = new byte[HnmoResetsAction.Length];
        _ = new HnmoResetsAction(resetsBytes) { Action = 0 };
        for (var i = 0; i < 40; i++)
        {
            await resetsHandler.HandlePacketAsync(p1, resetsBytes).ConfigureAwait(false);
        }

        await resetsHandler.HandlePacketAsync(p2, resetsBytes).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IHnmoResetsViewPlugIn>()!)
            .Verify(v => v.ShowResetsAsync(It.IsAny<string>(), true), Times.Between(1, 20, Moq.Range.Inclusive));
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IHnmoResetsViewPlugIn>()!)
            .Verify(v => v.ShowResetsAsync(It.IsAny<string>(), true), Times.Once);
    }

    /// <summary>
    /// Verifies that <see cref="DaprService"/> does not register Swagger in Production,
    /// <see cref="ManageableServerController"/> fails closed without a valid <c>dapr-api-token</c>,
    /// and shipped <c>appsettings.json</c> files set <c>DetailedErrors</c> to <c>false</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DaprService_ProductionDisablesSwaggerAndGuardsManageableServerControllerAndAppsettingsDisableDetailedErrorsAsync()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src"));
        foreach (var rel in new[] { Path.Combine("Startup", "appsettings.json"), Path.Combine("Dapr", "AdminPanel.Host", "appsettings.json") })
        {
            var full = Path.Combine(serverRoot, rel);
            Assert.That(File.Exists(full), Is.True, full);
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(full).ConfigureAwait(false));
            Assert.That(doc.RootElement.GetProperty("DetailedErrors").GetBoolean(), Is.False, $"{rel} must disable DetailedErrors.");
        }

        const string token = "test-dapr-control-token";
        var mockServer = new Mock<IManageableServer>();
        mockServer.SetupGet(s => s.Id).Returns(1);
        mockServer.Setup(s => s.ShutdownAsync()).Returns(new ValueTask());
        mockServer.Setup(s => s.StartAsync()).Returns(new ValueTask());

        // Configured token: rejects missing/wrong tokens and only allows exact dapr-api-token.
        var builder = DaprService.CreateBuilder("TestDapr", ["--environment=Production", "--APP_API_TOKEN=" + token]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.Services.AddSingleton(mockServer.Object);
        builder.Services.PublishManageableServer<IManageableServer>();

        await using (var app = builder.BuildAndConfigure())
        {
            await app.StartAsync().ConfigureAwait(false);
            Assert.That(app.Services.GetService<ISwaggerProvider>(), Is.Null, "Swagger must not be registered in Production.");

            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
            using var swagger = await http.GetAsync("/swagger/v1/swagger.json").ConfigureAwait(false);
            Assert.That(swagger.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            using var noToken = await http.PostAsync("/manageable-servers/1/ShutdownAsync", null).ConfigureAwait(false);
            Assert.That(noToken.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var wrongTokenReq = new HttpRequestMessage(HttpMethod.Post, "/manageable-servers/1/StartAsync");
            wrongTokenReq.Headers.Add("dapr-api-token", "wrong");
            using var wrongToken = await http.SendAsync(wrongTokenReq).ConfigureAwait(false);
            Assert.That(wrongToken.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var badCmd = JsonContent.Create(new ManageableServerCommandArguments(1, nameof(IManageableServer.ShutdownAsync)));
            using var noTokenCmd = await http.PostAsync("/manageable-servers/commands", badCmd).ConfigureAwait(false);
            Assert.That(noTokenCmd.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            mockServer.Verify(s => s.ShutdownAsync(), Times.Never);
            mockServer.Verify(s => s.StartAsync(), Times.Never);

            using var validReq = new HttpRequestMessage(HttpMethod.Post, "/manageable-servers/1/ShutdownAsync");
            validReq.Headers.Add("dapr-api-token", token);
            using var validRes = await http.SendAsync(validReq).ConfigureAwait(false);
            Assert.That(validRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            mockServer.Verify(s => s.ShutdownAsync(), Times.Once);
        }

        // Unconfigured APP_API_TOKEN also fails closed on ManageableServerController.
        var unconfiguredBuilder = DaprService.CreateBuilder("TestDaprNoToken", ["--environment=Production"]);
        unconfiguredBuilder.Logging.ClearProviders();
        unconfiguredBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        unconfiguredBuilder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        unconfiguredBuilder.Services.AddSingleton(mockServer.Object);
        unconfiguredBuilder.Services.PublishManageableServer<IManageableServer>();

        await using var unconfiguredApp = unconfiguredBuilder.BuildAndConfigure();
        await unconfiguredApp.StartAsync().ConfigureAwait(false);
        using var unconfiguredHttp = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(unconfiguredApp.Urls.Single()) };
        using var unconfiguredResp = await unconfiguredHttp.PostAsync("/manageable-servers/1/StartAsync", null).ConfigureAwait(false);
        Assert.That(unconfiguredResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    /// <summary>
    /// Verifies that CentralServer internal Dapr controllers fail closed without a valid
    /// <c>dapr-api-token</c> while public <c>/ServerInfo</c> remains reachable without a token.
    /// </summary>
    [Test]
    public async Task CentralServerDaprControllers_FailClosedWithoutTokenWhileServerInfoStaysPublicAsync()
    {
        const string token = "test-central-dapr-token";
        var mockGuildServer = new Mock<IGuildServer>();
        mockGuildServer.Setup(s => s.GuildExistsAsync("TestGuild")).Returns(new ValueTask<bool>(false));
        mockGuildServer.Setup(s => s.PlayerEnteredGameAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<byte>())).Returns(ValueTask.CompletedTask);

        var mockFriendServer = new Mock<IFriendServer>();
        mockFriendServer.Setup(s => s.SetPlayerVisibilityStateAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(ValueTask.CompletedTask);
        mockFriendServer.Setup(s => s.PlayerEnteredGameAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>())).Returns(ValueTask.CompletedTask);

        var persistenceProvider = new InMemoryPersistenceContextProvider();
        using (var configContext = persistenceProvider.CreateNewConfigurationContext())
        {
            var clientDef = configContext.CreateNew<GameClientDefinition>();
            clientDef.Season = 6;
            clientDef.Episode = 3;
            clientDef.Version = [1, 0, 4, 0, 4];

            var connectServerDef = configContext.CreateNew<ConnectServerDefinition>();
            connectServerDef.Client = clientDef;
            connectServerDef.ClientListenerPort = 44405;
            await configContext.SaveChangesAsync().ConfigureAwait(false);
        }

        static WebApplication BuildCentralTestHost(
            string[] args,
            Mock<IGuildServer> guildServer,
            Mock<IFriendServer> friendServer,
            IPersistenceContextProvider persistence)
        {
            var builder = DaprService.CreateBuilder("TestCentralDapr", args);
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
            builder.Services.AddSingleton(guildServer.Object);
            builder.Services.AddSingleton(friendServer.Object);
            builder.Services.AddSingleton<PersistentLoginServer>();
            builder.Services.AddSingleton<GameServerRegistry>();
            builder.Services.AddSingleton(persistence);
            builder.Services.AddSingleton<ConnectServerCollection>();
            builder.Services.AddControllers().AddApplicationPart(typeof(LoginServerController).Assembly);
            return builder.BuildAndConfigure();
        }

        static async Task<HttpResponseMessage> PostJsonAsync(HttpClient http, string path, object? payload, string? daprToken)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            if (payload is not null)
            {
                req.Content = JsonContent.Create(payload);
            }

            if (daprToken is not null)
            {
                req.Headers.Add("dapr-api-token", daprToken);
            }

            return await http.SendAsync(req).ConfigureAwait(false);
        }

        var charId = Guid.NewGuid();
        var visibilityArgs = new PlayerFriendOnlineStateArguments(charId, "TestHero", 0, true);
        var enteredArgs = new PlayerOnlineStateArguments(charId, "TestHero", 0);

        await using (var app = BuildCentralTestHost(
                         ["--environment=Production", "--APP_API_TOKEN=" + token],
                         mockGuildServer,
                         mockFriendServer,
                         persistenceProvider))
        {
            await app.StartAsync().ConfigureAwait(false);
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

            foreach (var badToken in new string?[] { null, "wrong-token" })
            {
                using var loginResp = await PostJsonAsync(http, "/login/GetSnapshotAsync", null, badToken).ConfigureAwait(false);
                Assert.That(loginResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var guildResp = await PostJsonAsync(http, "/guild/GuildExistsAsync", "TestGuild", badToken).ConfigureAwait(false);
                Assert.That(guildResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var friendResp = await PostJsonAsync(http, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, badToken).ConfigureAwait(false);
                Assert.That(friendResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var eventResp = await PostJsonAsync(http, "/events/PlayerEnteredGameAsync", enteredArgs, badToken).ConfigureAwait(false);
                Assert.That(eventResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            mockGuildServer.Verify(s => s.GuildExistsAsync(It.IsAny<string>()), Times.Never);
            mockGuildServer.Verify(s => s.PlayerEnteredGameAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<byte>()), Times.Never);
            mockFriendServer.Verify(s => s.SetPlayerVisibilityStateAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            mockFriendServer.Verify(s => s.PlayerEnteredGameAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

            using var okGuild = await PostJsonAsync(http, "/guild/GuildExistsAsync", "TestGuild", token).ConfigureAwait(false);
            Assert.That(okGuild.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await okGuild.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim(), Is.EqualTo("false"));

            using var okFriend = await PostJsonAsync(http, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, token).ConfigureAwait(false);
            Assert.That(okFriend.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var okEvent = await PostJsonAsync(http, "/events/PlayerEnteredGameAsync", enteredArgs, token).ConfigureAwait(false);
            Assert.That(okEvent.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            mockGuildServer.Verify(s => s.GuildExistsAsync("TestGuild"), Times.Once);
            mockGuildServer.Verify(s => s.PlayerEnteredGameAsync(charId, "TestHero", 0), Times.Once);
            mockFriendServer.Verify(s => s.SetPlayerVisibilityStateAsync(0, charId, "TestHero", true), Times.Once);
            mockFriendServer.Verify(s => s.PlayerEnteredGameAsync(0, charId, "TestHero"), Times.Once);

            using var serverInfoResp = await http.GetAsync("/ServerInfo").ConfigureAwait(false);
            Assert.That(serverInfoResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Unconfigured APP_API_TOKEN also fails closed on internal CentralServer controllers while /ServerInfo stays public.
        await using (var unconfiguredApp = BuildCentralTestHost(
                         ["--environment=Production"],
                         mockGuildServer,
                         mockFriendServer,
                         persistenceProvider))
        {
            await unconfiguredApp.StartAsync().ConfigureAwait(false);
            using var unconfiguredHttp = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(unconfiguredApp.Urls.Single()) };

            using var noCfgLogin = await PostJsonAsync(unconfiguredHttp, "/login/GetSnapshotAsync", null, null).ConfigureAwait(false);
            Assert.That(noCfgLogin.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgGuild = await PostJsonAsync(unconfiguredHttp, "/guild/GuildExistsAsync", "TestGuild", null).ConfigureAwait(false);
            Assert.That(noCfgGuild.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgFriend = await PostJsonAsync(unconfiguredHttp, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, null).ConfigureAwait(false);
            Assert.That(noCfgFriend.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgEvent = await PostJsonAsync(unconfiguredHttp, "/events/PlayerEnteredGameAsync", enteredArgs, null).ConfigureAwait(false);
            Assert.That(noCfgEvent.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var publicServerInfo = await unconfiguredHttp.GetAsync("/ServerInfo").ConfigureAwait(false);
            Assert.That(publicServerInfo.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
    }

    private static byte[] BuildKeepAliveBurst(int packetCount)
    {
        var payload = new byte[4 * packetCount];
        for (var i = 0; i < packetCount; i++)
        {
            payload[(i * 4) + 0] = 0xC1;
            payload[(i * 4) + 1] = 0x04;
            payload[(i * 4) + 2] = 0x0E;
            payload[(i * 4) + 3] = 0x00;
        }

        return payload;
    }

    private static async Task<bool> DidCloseWithinAsync(TcpClient client, TimeSpan timeout)
    {
        var buffer = new byte[64];
        try
        {
            while (await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(timeout).ConfigureAwait(false) > 0)
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        using var first = new TcpListener(IPAddress.Loopback, 0);
        using var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        var a = ((IPEndPoint)first.LocalEndpoint).Port;
        var b = ((IPEndPoint)second.LocalEndpoint).Port;
        first.Stop();
        second.Stop();
        return (Math.Min(a, b), Math.Max(a, b));
    }

    [System.Runtime.InteropServices.Guid("F14E2D9B-4209-4A1D-8B75-31F5D6D1B001")]
    private sealed class RecordingChatSentPlugIn : IChatMessageSentPlugIn
    {
        private int _count;

        public int Count => Volatile.Read(ref this._count);

        public ValueTask ChatMessageSentAsync(Player sender, string message, ChatMessageType messageType, Player? receiver)
        {
            Interlocked.Increment(ref this._count);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (this._messages)
                {
                    return this._messages.ToList();
                }
            }
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(RecordingLoggerFactory owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._messages)
                {
                    owner._messages.Add(formatter(state, exception));
                }
            }
        }
    }
}
