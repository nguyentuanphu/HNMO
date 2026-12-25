// <copyright file="HnmoShieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using HNMO.ChatServer;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.Guild;
using HNMO.GameServer.MessageHandler.Trade;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Fail-first L4 HNMO Shield, anti-flood, DB amplification, and rate-limiter tests for Commit 3.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HnmoShieldTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private int _savedBridgeOffset;
    private TimeSpan _savedRequiredDeadline;

    /// <summary>
    /// Saves static network knobs and resets <see cref="LoginAttemptGuard"/>.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedBridgeOffset = ProxyHeader.BridgePortOffset;
        this._savedRequiredDeadline = ProxyHeader.RequiredDeadline;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(2);
        LoginAttemptGuard.Reset();
        LoginAttemptGuard.Now = () => DateTime.UtcNow;
    }

    /// <summary>
    /// Restores static network knobs and <see cref="LoginAttemptGuard"/> state.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedBridgeOffset;
        ProxyHeader.RequiredDeadline = this._savedRequiredDeadline;
        LoginAttemptGuard.Now = () => DateTime.UtcNow;
        LoginAttemptGuard.Reset();
    }

    /// <summary>
    /// Verifies that <see cref="DefaultTcpGameServerListener"/> rejects excessive simultaneous pre-auth
    /// connections from a single IP while keeping other IPs unaffected.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DefaultTcpGameServerListener_PreAuthIpFlood_RejectsExcessAndAllowsCleanIpAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object,
            maximumPlayers: 200);
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "shield-test", 0, 200);
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance);

        var floodAccepted = 0;
        var cleanAccepted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.PlayerConnected += args =>
        {
            var ip = (args.ConntectedPlayer as RemotePlayer)?.IpAddress;
            if (ip == "198.51.100.77")
            {
                Interlocked.Increment(ref floodAccepted);
            }
            else if (ip == "198.51.100.78")
            {
                cleanAccepted.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        };

        var clients = new List<TcpClient>(80);
        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            for (var i = 0; i < 75; i++)
            {
                var client = new TcpClient(AddressFamily.InterNetwork);
                clients.Add(client);
                await client.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.77 127.0.0.1 {40000 + i} {port}\r\n")).ConfigureAwait(false);
            }

            await Task.Delay(350).ConfigureAwait(false);

            using var cleanClient = new TcpClient(AddressFamily.InterNetwork);
            await cleanClient.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await cleanClient.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.78 127.0.0.1 49999 {port}\r\n")).ConfigureAwait(false);
            var cleanOk = await cleanAccepted.Task.WaitAsync(TestTimeout).ConfigureAwait(false);

            Assert.That(cleanOk, Is.True, "Pre-auth flood from one IP must not starve another IP.");
            Assert.That(Volatile.Read(ref floodAccepted), Is.LessThan(75), "Single IP pre-auth flood must be capped.");
        }
        finally
        {
            foreach (var c in clients)
            {
                c.Dispose();
            }

            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerListener"/> rejects excessive simultaneous pre-auth connections from a
    /// single IP while allowing clean IPs.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServerListener_PreAuthIpFlood_RejectsExcessAndAllowsCleanIpAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        var endpoint = new HNMO.ChatServer.ChatServerEndpoint
        {
            NetworkPort = port,
            ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
        };
        var listener = new ChatServerListener(endpoint, new PlugInManager(null, NullLoggerFactory.Instance, null, null), NullLoggerFactory.Instance, TimeSpan.FromSeconds(30));

        var floodAccepted = 0;
        var cleanAccepted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ClientAccepted += args =>
        {
            var ip = (args.AcceptedConnection.EndPoint as IPEndPoint)?.Address.MapToIPv4().ToString();
            if (ip == "198.51.100.79")
            {
                Interlocked.Increment(ref floodAccepted);
            }
            else if (ip == "198.51.100.80")
            {
                cleanAccepted.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        };

        var clients = new List<TcpClient>(80);
        listener.Start();
        try
        {
            for (var i = 0; i < 75; i++)
            {
                var client = new TcpClient(AddressFamily.InterNetwork);
                clients.Add(client);
                await client.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.79 127.0.0.1 {41000 + i} {port}\r\n")).ConfigureAwait(false);
            }

            await Task.Delay(350).ConfigureAwait(false);

            using var cleanClient = new TcpClient(AddressFamily.InterNetwork);
            await cleanClient.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await cleanClient.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.80 127.0.0.1 49998 {port}\r\n")).ConfigureAwait(false);
            var cleanOk = await cleanAccepted.Task.WaitAsync(TestTimeout).ConfigureAwait(false);

            Assert.That(cleanOk, Is.True);
            Assert.That(Volatile.Read(ref floodAccepted), Is.LessThan(75), "ChatServerListener must cap pre-auth flood from one IP.");
        }
        finally
        {
            foreach (var c in clients)
            {
                c.Dispose();
            }

            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that malformed packets from one connection disconnect that connection without banning
    /// unrelated users behind the same shared IP.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DefaultTcpGameServerListener_MalformedPacket_DisconnectsOffenderWithoutBanningIpAsync()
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
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "strike-test", 0, 50);
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance);

        var sameIpCleanConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherIpCleanConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sameIpSeen = 0;
        listener.PlayerConnected += args =>
        {
            var ip = (args.ConntectedPlayer as RemotePlayer)?.IpAddress;
            if (ip == "198.51.100.81" && Interlocked.Increment(ref sameIpSeen) == 7)
            {
                sameIpCleanConnected.TrySetResult(true);
            }
            else if (ip == "198.51.100.82")
            {
                otherIpCleanConnected.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            for (var i = 0; i < 6; i++)
            {
                using var attacker = new TcpClient(AddressFamily.InterNetwork);
                await attacker.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                var proxyLine = Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.81 127.0.0.1 {42000 + i} {port}\r\n");
                await attacker.GetStream().WriteAsync(proxyLine).ConfigureAwait(false);
                // Invalid encrypted C3 length (2 payload bytes is invalid for SimpleModulus 11-byte blocks).
                await attacker.GetStream().WriteAsync(new byte[] { 0xC3, 0x04, 0xFF, 0xFF }).ConfigureAwait(false);
                await WaitForCloseAsync(attacker).ConfigureAwait(false);
            }

            using var sameIpClean = new TcpClient(AddressFamily.InterNetwork);
            await sameIpClean.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await sameIpClean.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.81 127.0.0.1 42999 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await sameIpCleanConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True, "Clean connection on same IP must not be banned by prior malformed connections.");

            using var clean = new TcpClient(AddressFamily.InterNetwork);
            await clean.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await clean.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.82 127.0.0.1 43000 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await otherIpCleanConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that <see cref="LoginAction.LoginAsync"/> and <see cref="LoginAction.LoginWithTicketAsync"/> check
    /// <see cref="LoginAttemptGuard.IsLocked"/> before hitting moderation storage or account persistence.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task LoginAction_LockedInAttemptGuard_SkipsModerationAndAccountDbLookupAsync()
    {
        var spyBackend = new SpyRowBackend(new InMemoryHnmoPlayerStateRowBackend());
        var banService = new BanManagerService(spyBackend);

        var accountContextMock = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(accountContextMock.Object),
            new LoginServer.LoginServer());

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAccount; i++)
        {
            LoginAttemptGuard.RecordFailure("lockeduser", "203.0.113.55");
            LoginAttemptGuard.RecordFailure("lockedticket", "203.0.113.56");
        }

        var player1 = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player1).ConfigureAwait(false);
        await player1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var player2 = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player2).ConfigureAwait(false);
        await player2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var tickets = new WebLoginTicketStore();
        var (ticket, _) = tickets.Issue("lockedticket");

        spyBackend.ResetCounts();
        var action = new LoginAction(banService);
        await action.LoginAsync(player1, "lockeduser", "password").ConfigureAwait(false);
        await action.LoginWithTicketAsync(player2, "lockedticket", ticket, tickets).ConfigureAwait(false);

        Assert.That(spyBackend.LoadAllCalls, Is.Zero, "Locked logins must short-circuit before hitting moderation/DB lookups.");
        accountContextMock.Verify(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Mock.Get(player1.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.ConnectionClosed3Fails), Times.Once);
        Mock.Get(player2.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.ConnectionClosed3Fails), Times.Once);
    }

    /// <summary>
    /// Verifies that <see cref="LoginAttemptGuard"/> caps table size even when an attacker sends over 10,000
    /// unique usernames within <see cref="LoginAttemptGuard.Window"/>.
    /// </summary>
    [Test]
    public void LoginAttemptGuard_FloodOfDistinctUsernamesWithinWindow_StaysBounded()
    {
        var fixedNow = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        LoginAttemptGuard.Now = () => fixedNow;

        for (var i = 0; i < 11_500; i++)
        {
            LoginAttemptGuard.RecordFailure($"bot-user-{i}", null);
        }

        var failuresField = typeof(LoginAttemptGuard).GetField("Failures", BindingFlags.Static | BindingFlags.NonPublic)!;
        var failures = (IDictionary)failuresField.GetValue(null)!;

        Assert.That(failures.Count, Is.LessThanOrEqualTo(10_000));
    }

    /// <summary>
    /// Verifies that <see cref="ConnectionConfigurator.SharedDatabaseConnectionString"/> applies
    /// <see cref="ConnectionConfigurator.WithLockTimeout"/>.
    /// </summary>
    [Test]
    public void SharedDatabaseConnectionString_EnforcesLockTimeout()
    {
        var connStr = ConnectionConfigurator.SharedDatabaseConnectionString("Host=localhost;Database=hnmo;", hostSetsPoolSize: false);
        var builder = new NpgsqlConnectionStringBuilder(connStr);

        Assert.That(builder.Options, Does.Contain("lock_timeout="));
    }

    /// <summary>
    /// Verifies that high-cost character, guild, and trade opcode handlers enforce per-opcode rate limiting
    /// against burst floods.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task HighCostOpcodeHandlers_BurstFlood_AreRateLimitedAsync()
    {
        var logCounter = new CountingLoggerFactory();
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        await using var gameContext = new GameContext(
            gameConfig,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            logCounter,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var charCreatePlayer = new LoginTestPlayer(gameContext)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "charflood" },
        };
        await charCreatePlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var charCreateHandler = new CharacterCreatePacketHandlerPlugIn();
        var charCreatePacket = new byte[15];
        charCreatePacket[0] = 0xC1;
        charCreatePacket[1] = 15;
        charCreatePacket[2] = 0xF3;
        charCreatePacket[3] = 0x01;
        for (var i = 0; i < 20; i++)
        {
            await charCreateHandler.HandlePacketAsync(charCreatePlayer, charCreatePacket).ConfigureAwait(false);
        }

        Mock.Get(charCreatePlayer.ViewPlugIns.GetPlugIn<IShowCharacterCreationFailedPlugIn>()!)
            .Verify(v => v.ShowCharacterCreationFailedAsync(), Times.AtMost(10));

        var guildPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var guildCreateHandler = new GuildCreateHandlerPlugIn();
        var guildCreatePacket = new byte[44];
        guildCreatePacket[0] = 0xC1;
        guildCreatePacket[1] = 44;
        guildCreatePacket[2] = 0x55;
        for (var i = 0; i < 20; i++)
        {
            await guildCreateHandler.HandlePacketAsync(guildPlayer, guildCreatePacket).ConfigureAwait(false);
        }

        Mock.Get(guildPlayer.ViewPlugIns.GetPlugIn<IShowGuildCreateResultPlugIn>()!)
            .Verify(v => v.ShowGuildCreateResultAsync(It.IsAny<GuildCreateErrorDetail>()), Times.AtMost(10));

        var guildJoinHandler = new GuildRequestHandlerPlugIn();
        var guildJoinPacket = new byte[] { 0xC1, 5, 0x50, 0x00, 0x01 };
        for (var i = 0; i < 20; i++)
        {
            await guildJoinHandler.HandlePacketAsync(guildPlayer, guildJoinPacket).ConfigureAwait(false);
        }

        Mock.Get(guildPlayer.ViewPlugIns.GetPlugIn<IGuildJoinResponsePlugIn>()!)
            .Verify(v => v.ShowGuildJoinResponseAsync(It.IsAny<GuildRequestAnswerResult>()), Times.AtMost(10));

        var tradeAcceptPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var tradeAcceptPartner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await tradeAcceptPlayer.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        await tradeAcceptPartner.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        var tradeAcceptSession = new TradeSession(tradeAcceptPartner, tradeAcceptPlayer);
        tradeAcceptPlayer.TradeSession = tradeAcceptSession;
        tradeAcceptPartner.TradeSession = tradeAcceptSession;
        tradeAcceptPlayer.TradingPartner = tradeAcceptPartner;
        tradeAcceptPartner.TradingPartner = tradeAcceptPlayer;
        var tradeAcceptHandler = new TradeAcceptHandlerPlugIn();
        var tradeAcceptPacket = new byte[] { 0xC1, 4, 0x37, 0x00 };
        for (var i = 0; i < 20; i++)
        {
            await tradeAcceptHandler.HandlePacketAsync(tradeAcceptPlayer, tradeAcceptPacket).ConfigureAwait(false);
        }

        Mock.Get(tradeAcceptPartner.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(false), Times.Once);
        Mock.Get(tradeAcceptPlayer.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(false), Times.Exactly(20));

        var trader = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);
        await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);
        trader.TradingPartner = partner;
        partner.TradingPartner = trader;
        var tradeButtonHandler = new TradeButtonHandlerPlugIn();
        for (var i = 0; i < 20; i++)
        {
            var stateByte = (byte)((i & 1) == 0 ? 1 : 0);
            await tradeButtonHandler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, stateByte }).ConfigureAwait(false);
        }

        Mock.Get(partner.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!)
            .Verify(v => v.ChangeTradeButtonStateAsync(It.IsAny<TradeButtonState>()), Times.AtMost(10));

        var templateRequester = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        templateRequester.Account!.IsTemplate = true;
        var target = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await templateRequester.CurrentMap!.AddAsync(target).ConfigureAwait(false);
        logCounter.Reset();
        var tradeReqHandler = new TradeRequestHandlerPlugIn();
        var tradeReqPacket = new byte[] { 0xC3, 5, 0x36, (byte)(target.Id >> 8), (byte)(target.Id & 0xFF) };
        for (var i = 0; i < 20; i++)
        {
            await tradeReqHandler.HandlePacketAsync(templateRequester, tradeReqPacket).ConfigureAwait(false);
        }

        Assert.That(logCounter.WarningCount, Is.LessThanOrEqualTo(10));
    }

    /// <summary>
    /// Verifies that <see cref="ChatLogBatchSink"/> enforces bounded buffering, never blocks callers when
    /// persistence stalls, and swallows DB exceptions without killing the background worker.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatLogBatchSink_BoundedBuffer_DropsOldestOnSpikeAndDrainsCleanlyAsync()
    {
        using var gate = new ManualResetEventSlim(false);
        var processed = new List<string>();
        await using var sink = new ChatLogBatchSink(
            entry =>
            {
                gate.Wait(TimeSpan.FromSeconds(2));
                if (entry.Text == "throw")
                {
                    throw new InvalidOperationException("Simulated DB outage.");
                }

                lock (processed)
                {
                    processed.Add(entry.Text);
                }
            },
            capacity: 4);

        var baseEntry = new HNMO.GameLogic.PlugIns.Chat.ChatLogEntry(
            1L,
            DateTime.UtcNow,
            0,
            "Lorencia",
            "Hero",
            Guid.NewGuid(),
            HNMO.GameLogic.Views.ChatMessageType.Normal,
            null,
            string.Empty);

        // Enqueue 50 entries while worker blocks on item 1; must never block caller or throw.
        for (var i = 0; i < 50; i++)
        {
            var text = i == 47 ? "throw" : $"m{i}";
            sink.Enqueue(baseEntry with { Text = text });
        }

        gate.Set();
        await sink.DisposeAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);

        lock (processed)
        {
            // Capacity is 4 + at most 1 in-flight item + skipped throwing item => strictly bounded!
            Assert.That(processed.Count, Is.LessThanOrEqualTo(5).And.GreaterThanOrEqualTo(1));
        }

        Assert.That(sink.DroppedCount, Is.GreaterThanOrEqualTo(45), "Bounded chat sink must count evicted items when capacity is exceeded.");
        Assert.That(sink.Enqueue(baseEntry with { Text = "after-dispose" }), Is.False);
    }

    /// <summary>
    /// Verifies that <see cref="ChatLog.Add"/> releases its internal lock before invoking <see cref="ChatLog.PersistentSink"/>
    /// so concurrent chat additions and lookups never block behind persistence.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatLog_Add_NeverHoldsLockAcrossPersistentSinkAsync()
    {
        var previousSink = ChatLog.PersistentSink;
        using var sinkEntered = new ManualResetEventSlim(false);
        using var releaseSink = new ManualResetEventSlim(false);
        try
        {
            ChatLog.PersistentSink = _ =>
            {
                sinkEntered.Set();
                releaseSink.Wait(TimeSpan.FromSeconds(5));
            };

            var addTask = Task.Run(() => ChatLog.Shared.Add(DateTime.UtcNow, 0, "Lorencia", "Hero", Guid.NewGuid(), HNMO.GameLogic.Views.ChatMessageType.Normal, null, "hello"));
            Assert.That(sinkEntered.Wait(TimeSpan.FromSeconds(2)), Is.True);

            // If ChatLog.Add kept _lock across PersistentSink, Find() would block for 5s and fail this 500ms budget.
            var findTask = Task.Run(() => ChatLog.Shared.Find("hello", 10));
            var found = await findTask.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            Assert.That(found, Is.Not.Empty);

            releaseSink.Set();
            await addTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        finally
        {
            releaseSink.Set();
            ChatLog.PersistentSink = previousSink;
        }
    }

    /// <summary>
    /// Verifies <see cref="PreAuthIpGate"/> concurrent leases, token refill, per-connection strike/rate tracking,
    /// and bounded eviction.
    /// </summary>
    [Test]
    public void PreAuthIpGate_EnforcesConcurrentTokenBucketPerConnectionStrikesAndEviction()
    {
        long nowMs = 1_000;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 2,
            burstPerIp: 2,
            replenishPerSecond: 1.0,
            malformedStrikeThreshold: 2,
            strikeWindow: TimeSpan.FromSeconds(5),
            nowMilliseconds: () => nowMs,
            maxTrackedEntries: 4,
            exemptLoopback: true,
            exemptIps: ["203.0.113.250"],
            connectionRateBurst: 2,
            connectionRateReplenishPerSecond: 1.0);

        var ep1 = new IPEndPoint(IPAddress.Parse("::ffff:203.0.113.10"), 12345);
        Assert.That(PreAuthIpGate.NormalizeIp(ep1), Is.EqualTo("203.0.113.10"));

        Assert.That(gate.TryAcquire(ep1, out var lease1), Is.True);
        Assert.That(gate.TryAcquire(ep1, out var lease2), Is.True);
        Assert.That(gate.TryAcquire(ep1, out var lease3), Is.False, "Max concurrent 2 must block 3rd socket.");
        lease1?.Dispose();

        // Still out of burst tokens immediately at same timestamp.
        Assert.That(gate.TryAcquire(ep1, out _), Is.False);

        // After 1000ms, 1 token refills and lease2 was still holding 1 slot (<2).
        nowMs += 1_000;
        Assert.That(gate.TryAcquire(ep1, out var lease4), Is.True);
        lease2?.Dispose();
        lease4?.Dispose();

        // Per-connection malformed strikes and rate tracking are isolated per connection and do not ban the IP.
        var conn1 = new object();
        var conn2 = new object();
        Assert.That(gate.TryConsumeConnectionRate(conn1), Is.True);
        Assert.That(gate.TryConsumeConnectionRate(conn1), Is.True);
        Assert.That(gate.TryConsumeConnectionRate(conn1), Is.False, "Per-connection rate burst exhausted on conn1.");
        Assert.That(gate.TryConsumeConnectionRate(conn2), Is.True, "conn2 rate bucket must remain unaffected.");

        Assert.That(gate.RecordMalformedPacket(conn1), Is.False);
        Assert.That(gate.RecordMalformedPacket(conn1), Is.True);
        Assert.That(gate.IsConnectionBlocked(conn1), Is.True);
        Assert.That(gate.IsConnectionBlocked(conn2), Is.False, "Blocking conn1 must not block conn2.");

        nowMs += 1_000;
        Assert.That(gate.TryAcquire(ep1, out var cleanPeerLease), Is.True, "Shared IP must remain open after one connection's malformed strikes.");
        cleanPeerLease?.Dispose();

        // Flagged connection clears once strike window expires.
        nowMs += 5_001;
        Assert.That(gate.IsConnectionBlocked(conn1), Is.False);

        // Explicit IP exemption allows unbounded concurrent acquisitions.
        for (var i = 0; i < 5; i++)
        {
            Assert.That(gate.TryAcquire(new IPEndPoint(IPAddress.Parse("203.0.113.250"), 2000 + i), out var exemptLease), Is.True);
            Assert.That(exemptLease, Is.Null);
        }

        // Eviction under many distinct IPs keeps entry dictionary bounded.
        for (var i = 0; i < 10; i++)
        {
            nowMs += 10;
            var ep = new IPEndPoint(IPAddress.Parse($"198.51.100.{i + 1}"), 1000);
            Assert.That(gate.TryAcquire(ep, out var l), Is.True);
            l?.Dispose();
        }
    }

    /// <summary>
    /// Verifies that <see cref="GuildCreateHandlerPlugIn075"/> enforces per-opcode rate limiting too.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task GuildCreateHandler075_BurstFlood_IsRateLimitedAsync()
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

        var guildPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var handler075 = new GuildCreateHandlerPlugIn075();
        var pkt = new byte[43];
        pkt[0] = 0xC1;
        pkt[1] = 43;
        pkt[2] = 0x55;
        for (var i = 0; i < 20; i++)
        {
            await handler075.HandlePacketAsync(guildPlayer, pkt).ConfigureAwait(false);
        }

        Mock.Get(guildPlayer.ViewPlugIns.GetPlugIn<IShowGuildCreateResultPlugIn>()!)
            .Verify(v => v.ShowGuildCreateResultAsync(It.IsAny<GuildCreateErrorDetail>()), Times.AtMost(10));
    }

    /// <summary>
    /// Verifies that malformed packets from connections behind a shared NAT/CGNAT IP disconnect only the offending
    /// connections without banning other legitimate players from the same IP.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task PreAuthIpGate_MalformedPacketsFromSharedNatIp_DoNotBanCleanConnectionsAsync()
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
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "nat-test", 0, 50);
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance);

        var seventhConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seenCount = 0;
        listener.PlayerConnected += args =>
        {
            var ip = (args.ConntectedPlayer as RemotePlayer)?.IpAddress;
            if (ip == "198.51.100.83" && Interlocked.Increment(ref seenCount) == 7)
            {
                seventhConnected.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            // Simulate 6 different connections behind one NAT/CGNAT IP sending malformed packets.
            for (var i = 0; i < 6; i++)
            {
                using var bad = new TcpClient(AddressFamily.InterNetwork);
                await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.83 127.0.0.1 {44000 + i} {port}\r\n")).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(new byte[] { 0xC3, 0x04, 0xFF, 0xFF }).ConfigureAwait(false);
                await WaitForCloseAsync(bad).ConfigureAwait(false);
            }

            // A 7th legitimate user from the same shared NAT IP must still be admitted.
            using var cleanSameNat = new TcpClient(AddressFamily.InterNetwork);
            await cleanSameNat.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await cleanSameNat.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.83 127.0.0.1 44999 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await seventhConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True, "Shared NAT IP must not be banned because prior connections sent malformed packets.");
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that <see cref="PreAuthIpGate"/> honors configurable limits, exempts loopback by default,
    /// and honors configured IP/CIDR exemptions.
    /// </summary>
    [Test]
    public void PreAuthIpGate_ConfigurabilityAndLoopbackCidExemptions_AreEnforced()
    {
        var prevBurst = Environment.GetEnvironmentVariable("HNMO_PREAUTH_BURST_PER_IP");
        var prevExempt = Environment.GetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS");
        var prevIpThreshold = Environment.GetEnvironmentVariable("HNMO_PREAUTH_MALFORMED_IP_THRESHOLD");
        var prevBanSeconds = Environment.GetEnvironmentVariable("HNMO_PREAUTH_BAN_SECONDS");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_BURST_PER_IP", "2");
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS", "198.51.100.128/25");
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_MALFORMED_IP_THRESHOLD", "3");
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_BAN_SECONDS", "30");

            var resolvedOptions = PreAuthGateOptions.FromEnvironment();
            Assert.That(resolvedOptions.MalformedIpStrikeThreshold, Is.EqualTo(3));
            Assert.That(resolvedOptions.BanDuration, Is.EqualTo(TimeSpan.FromSeconds(30)));

            long nowMs = 1_000;
            var gate = new PreAuthIpGate(resolvedOptions, () => nowMs);

            // Loopback must be safely exempt even past burst=2 and concurrent=64.
            var loopbackLeases = new List<IDisposable?>();
            try
            {
                for (var i = 0; i < 70; i++)
                {
                    Assert.That(gate.TryAcquire(new IPEndPoint(IPAddress.Loopback, 30000 + i), out var loopLease), Is.True, $"Loopback attempt {i} must remain exempt.");
                    loopbackLeases.Add(loopLease);
                }

                // Configured CIDR exemption (198.51.100.128/25) must also bypass limits.
                for (var i = 0; i < 10; i++)
                {
                    Assert.That(gate.TryAcquire(new IPEndPoint(IPAddress.Parse("198.51.100.200"), 31000 + i), out var cidrLease), Is.True, "Exempt CIDR IP must not be limited.");
                    cidrLease?.Dispose();
                }

                // Configured BurstPerIp=2 applies to non-exempt external IPs.
                var nonExempt = new IPEndPoint(IPAddress.Parse("198.51.100.10"), 32000);
                Assert.That(gate.TryAcquire(nonExempt, out var l1), Is.True);
                Assert.That(gate.TryAcquire(nonExempt, out var l2), Is.True);
                Assert.That(gate.TryAcquire(nonExempt, out var l3), Is.False, "Configured BurstPerIp=2 should throttle 3rd attempt from non-exempt IP.");
                l1?.Dispose();
                l2?.Dispose();
                l3?.Dispose();

                // Configured per-IP malformed threshold=3 bans non-exempt IP cleanly and lifts after BanDuration=30s.
                var strikeIp = new IPEndPoint(IPAddress.Parse("198.51.100.11"), 32001);
                Assert.That(gate.RecordMalformedPacket(new object(), strikeIp), Is.False);
                Assert.That(gate.RecordMalformedPacket(new object(), strikeIp), Is.False);
                Assert.That(gate.RecordMalformedPacket(new object(), strikeIp), Is.True);
                Assert.That(gate.IsIpBlocked(strikeIp), Is.True);
                Assert.That(gate.IsBlocked(null, strikeIp), Is.True);
                Assert.That(gate.TryAcquire(strikeIp, out _), Is.False, "Banned IP must be refused during BanDuration.");
                nowMs += 30_001;
                Assert.That(gate.IsIpBlocked(strikeIp), Is.False);
                Assert.That(gate.TryAcquire(strikeIp, out var recoveredLease), Is.True, "Ban must expire cleanly after BanDuration.");
                recoveredLease?.Dispose();

                // Exempt loopback and CIDR IPs are never IP-banned by malformed packet strikes.
                var loopbackEp = new IPEndPoint(IPAddress.Loopback, 32002);
                var cidrEp = new IPEndPoint(IPAddress.Parse("198.51.100.200"), 32003);
                for (var i = 0; i < 6; i++)
                {
                    _ = gate.RecordMalformedPacket(new object(), loopbackEp);
                    _ = gate.RecordMalformedPacket(new object(), cidrEp);
                }

                Assert.That(gate.TryAcquire(loopbackEp, out var loopRecovered), Is.True);
                Assert.That(gate.TryAcquire(cidrEp, out var cidrRecovered), Is.True);
                loopRecovered?.Dispose();
                cidrRecovered?.Dispose();
            }
            finally
            {
                foreach (var l in loopbackLeases)
                {
                    l?.Dispose();
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_BURST_PER_IP", prevBurst);
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS", prevExempt);
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_MALFORMED_IP_THRESHOLD", prevIpThreshold);
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_BAN_SECONDS", prevBanSeconds);
        }
    }

    /// <summary>
    /// Verifies that non-exempt IPs exceeding the higher per-IP malformed-packet threshold are blocked at
    /// listener admission while exempted IP/CIDR peers remain unaffected.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task PreAuthIpGate_MalformedFloodFromNonExemptIp_BansIpWhileExemptStaysOpenAsync()
    {
        var prevExempt = Environment.GetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS", "198.51.100.128/25");

            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            await using var gameContext = LoginTestSetup.CreateGameServerContext(
                LoginTestSetup.CreatePersistence(playerContext.Object),
                new Mock<ILoginServer>().Object,
                maximumPlayers: 200);
            var (port, bridgePort) = GetFreePortPair();
            ProxyHeader.BridgePortOffset = bridgePort - port;

            var resolver = new Mock<IIpAddressResolver>();
            resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
            var endpoint = new Persistence.BasicModel.GameServerEndpoint
            {
                NetworkPort = port,
                Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
            };
            var serverInfo = new ServerInfo(0, "malformed-ban-test", 0, 200);
            var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance);

            var nonExemptAccepted = 0;
            var exemptAccepted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var exemptCount = 0;
            listener.PlayerConnected += args =>
            {
                var ip = (args.ConntectedPlayer as RemotePlayer)?.IpAddress;
                if (ip == "198.51.100.99")
                {
                    Interlocked.Increment(ref nonExemptAccepted);
                }
                else if (ip == "198.51.100.200" && Interlocked.Increment(ref exemptCount) == 27)
                {
                    exemptAccepted.TrySetResult(true);
                }

                return ValueTask.CompletedTask;
            };

            await listener.StartAsync().ConfigureAwait(false);
            try
            {
                // Exceed the per-IP malformed threshold (25) from non-exempt 198.51.100.99 (< BurstPerIp 48).
                for (var i = 0; i < 25; i++)
                {
                    using var bad = new TcpClient(AddressFamily.InterNetwork);
                    await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                    await bad.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.99 127.0.0.1 {45000 + i} {port}\r\n")).ConfigureAwait(false);
                    await bad.GetStream().WriteAsync(new byte[] { 0xC3, 0x04, 0xFF, 0xFF }).ConfigureAwait(false);
                    await WaitForCloseAsync(bad).ConfigureAwait(false);
                }

                var before26 = Volatile.Read(ref nonExemptAccepted);
                using (var probe26 = new TcpClient(AddressFamily.InterNetwork))
                {
                    await probe26.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                    await probe26.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.99 127.0.0.1 45999 {port}\r\n")).ConfigureAwait(false);
                    var closed = await DidCloseWithinAsync(probe26, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                    Assert.That(closed, Is.True, "26th connection from banned IP must be closed immediately.");
                }

                Assert.That(Volatile.Read(ref nonExemptAccepted), Is.EqualTo(before26), "Banned non-exempt IP must not reach PlayerConnected on 26th connection.");

                // Exempt CIDR IP (198.51.100.128/25) must never be IP-banned despite 26 malformed connections.
                for (var i = 0; i < 26; i++)
                {
                    using var badExempt = new TcpClient(AddressFamily.InterNetwork);
                    await badExempt.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                    await badExempt.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.200 127.0.0.1 {46000 + i} {port}\r\n")).ConfigureAwait(false);
                    await badExempt.GetStream().WriteAsync(new byte[] { 0xC3, 0x04, 0xFF, 0xFF }).ConfigureAwait(false);
                    await WaitForCloseAsync(badExempt).ConfigureAwait(false);
                }

                using var cleanExempt = new TcpClient(AddressFamily.InterNetwork);
                await cleanExempt.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await cleanExempt.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.200 127.0.0.1 46999 {port}\r\n")).ConfigureAwait(false);
                Assert.That(await exemptAccepted.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True, "Exempt CIDR IP must still be admitted.");
            }
            finally
            {
                listener.Stop();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_PREAUTH_EXEMPT_IPS", prevExempt);
        }
    }

    /// <summary>
    /// Verifies that <see cref="DefaultTcpGameServerListener"/> wires per-connection pre-auth packet rate limits
    /// and disconnects flooding sockets without banning other peers on the same IP.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DefaultTcpGameServerListener_PreAuthPacketFlood_DisconnectsViaConnectionRateLimitAsync()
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
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "conn-rate-test", 0, 50);
        var options = new PreAuthGateOptions
        {
            ConnectionRateBurst = 5,
            ConnectionRateReplenishPerSecond = 0.01,
            ExemptLoopback = false,
        };
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance, listenerPort: null, idleTimeout: null, preAuthGateOptions: options);

        var firstConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var acceptedCount = 0;
        listener.PlayerConnected += args =>
        {
            var ip = (args.ConntectedPlayer as RemotePlayer)?.IpAddress;
            if (ip == "198.51.100.77")
            {
                var n = Interlocked.Increment(ref acceptedCount);
                if (n == 1)
                {
                    firstConnected.TrySetResult(true);
                }
                else if (n == 2)
                {
                    secondConnected.TrySetResult(true);
                }
            }

            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            using var floodClient = new TcpClient(AddressFamily.InterNetwork);
            await floodClient.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await floodClient.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.77 127.0.0.1 47001 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await firstConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);

            // Send 20 valid unencrypted C1 keep-alive packets (> ConnectionRateBurst=5) pre-auth.
            var floodPayload = new byte[4 * 20];
            for (var i = 0; i < 20; i++)
            {
                floodPayload[(i * 4) + 0] = 0xC1;
                floodPayload[(i * 4) + 1] = 0x04;
                floodPayload[(i * 4) + 2] = 0x0E;
                floodPayload[(i * 4) + 3] = 0x00;
            }

            await floodClient.GetStream().WriteAsync(floodPayload).ConfigureAwait(false);
            var closed = await DidCloseWithinAsync(floodClient, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(closed, Is.True, "Pre-auth socket exceeding ConnectionRateBurst must be disconnected.");

            // Another peer behind the same IP must remain unaffected.
            using var cleanPeer = new TcpClient(AddressFamily.InterNetwork);
            await cleanPeer.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await cleanPeer.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.77 127.0.0.1 47002 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await secondConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Verifies that triggering a per-IP malformed-packet ban also closes already-open sockets from that IP.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task PreAuthIpGate_IpBan_ClosesExistingOpenConnectionsAndBlocksNewAcceptsAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object,
            maximumPlayers: 100);
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;

        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "open-conn-ban-test", 0, 100);
        var options = new PreAuthGateOptions
        {
            MalformedIpStrikeThreshold = 3,
            BurstPerIp = 20,
            MaxConcurrentPerIp = 20,
        };
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, NullLoggerFactory.Instance, listenerPort: null, idleTimeout: null, preAuthGateOptions: options);

        var openConnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.PlayerConnected += args =>
        {
            if ((args.ConntectedPlayer as RemotePlayer)?.IpAddress == "198.51.100.88")
            {
                openConnected.TrySetResult(true);
            }

            return ValueTask.CompletedTask;
        };

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            using var existingOpen = new TcpClient(AddressFamily.InterNetwork);
            await existingOpen.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await existingOpen.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.88 127.0.0.1 47100 {port}\r\n")).ConfigureAwait(false);
            Assert.That(await openConnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false), Is.True);

            for (var i = 0; i < 3; i++)
            {
                using var bad = new TcpClient(AddressFamily.InterNetwork);
                await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.88 127.0.0.1 {47101 + i} {port}\r\n")).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(new byte[] { 0xC3, 0x04, 0xFF, 0xFF }).ConfigureAwait(false);
                await WaitForCloseAsync(bad).ConfigureAwait(false);
            }

            Assert.That(await DidCloseWithinAsync(existingOpen, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Already-open connection from newly banned IP must be closed.");
        }
        finally
        {
            listener.Stop();
        }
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
        catch (IOException)
        {
            return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static async Task WaitForCloseAsync(TcpClient client)
    {
        var buffer = new byte[64];
        try
        {
            while (await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException)
        {
            // Expected once server closes the connection.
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

    private sealed class SpyRowBackend(IHnmoPlayerStateRowBackend inner) : IHnmoPlayerStateRowBackend
    {
        private int _loadAllCalls;

        public int LoadAllCalls => Volatile.Read(ref this._loadAllCalls);

        public void ResetCounts() => Interlocked.Exchange(ref this._loadAllCalls, 0);

        public void EnsureSchema() => inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            Interlocked.Increment(ref this._loadAllCalls);
            return inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null)
            => inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null)
            => inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null)
            => inner.CountArchivedRows(feature);
    }

    private sealed class CountingLoggerFactory : ILoggerFactory
    {
        private int _warningCount;

        public int WarningCount => Volatile.Read(ref this._warningCount);

        public void Reset() => Interlocked.Exchange(ref this._warningCount, 0);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new CountingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CountingLogger(CountingLoggerFactory owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                {
                    Interlocked.Increment(ref owner._warningCount);
                }
            }
        }
    }
}
