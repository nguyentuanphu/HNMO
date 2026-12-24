// <copyright file="DefaultTcpGameServerListenerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Clients who come through the network.</summary>
[TestFixture]
[NonParallelizable]
internal class DefaultTcpGameServerListenerTests : GameServerTestBase
{
    private Observer _observer = null!;
    private DefaultTcpGameServerListener _tcp = null!;
    private DefaultTcpGameServerListener? _extra;

    /// <summary>Sets keys of the tests.</summary>
    [OneTimeSetUp]
    public void SetUpKeys() => ProtocolKeyStore.Configure(new MessageHandler.LoginAndCharacterHandlerTests.Keys());

    /// <summary>Removes the keys.</summary>
    [OneTimeTearDown]
    public void TearDownKeys() => ProtocolKeyStore.Reset();

    /// <summary>Adds the listener with any free port.</summary>
    [SetUp]
    public void SetUpListener()
    {
        this._observer = new();
        this.World.PlugInManager.RegisterPlugIn<HNMO.Core.PlugIns.IViewPlugIn, HNMO.GameServer.RemoteView.Login.ShowLoginWindowPlugIn>();
        this.Add(new PreAuthGateOptions { ExemptLoopback = false });
    }

    /// <summary>Nothing may have failed.</summary>
    [TearDown]
    public void CheckErrors()
    {
        this._extra?.Dispose();
        this._extra = null;
        Assert.That(this.World.Logger.Errors.OfType<Exception>(), Is.Empty);
    }

    /// <summary>The server can be found from the start to the end, with the number of its players.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RegistrationAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That(this._observer.TakeLog(), Is.EqualTo(new[] { "register 4 Server 4 0/10 203.0.113.5:55901", "count 4 0" }));
        var snapshot = EndpointRegistry.Snapshot().Single(x => x is { Role: "GameServer", ServerId: 4 });
        Assert.That(
            (snapshot.PrimaryBindAddress, snapshot.PrimaryState, snapshot.AdvertisedHost, snapshot.AdvertisedPort, snapshot.BridgeBindAddress, snapshot.ClientVariant),
            Is.EqualTo(("0.0.0.0", EndpointBindState.Bound, "203.0.113.5", 55901, "127.0.0.1", "Client")));
        using var client = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null);
        var player = await this.GetPlayerAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        Assert.That(this._observer.TakeLog(), Is.EqualTo(new[] { "count 4 1" }));
        await this.Server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(this._observer.TakeLog(), Is.EqualTo(new[] { "unregister 4" }));
        Assert.That((this._tcp.BoundPort, EndpointRegistry.Snapshot().Any(x => x.ServerId == 4)), Is.EqualTo((0, false)));
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Null, "the client was disconnected");
    }

    /// <summary>A server can be started again at the same listener.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAsync()
    {
        for (var i = 0; i < 2; i++)
        {
            await this.Server.StartAsync().ConfigureAwait(false);
            Assert.That(this.Server.ServerState, Is.EqualTo(ServerState.Started));
            using var client = await this.OpenAsync().ConfigureAwait(false);
            Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null);
            await this.Server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        }
    }

    /// <summary>The first packet invites to log in. A client which goes away leaves the game.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ComingAndGoingAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var context = (GameServerContext)this.Server.Context;
        using (var client = await this.OpenAsync().ConfigureAwait(false))
        {
            var packet = await ReadAsync(client).ConfigureAwait(false);
            Assert.That((packet![0], packet[2], packet[3]), Is.EqualTo(((byte)0xC1, (byte)0xF1, (byte)0x00)));
            Assert.That((await this.GetPlayerAsync().ConfigureAwait(false)).PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
        }

        await WaitUntilAsync(() => context.PlayerCount == 0).ConfigureAwait(false);
    }

    /// <summary>Not more clients can wait for the login than players can be on the server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TooManyWaitingAsync()
    {
        this.Server.Context.ServerConfiguration.MaximumPlayers = 1;
        await this.Server.StartAsync().ConfigureAwait(false);
        using var first = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(first).ConfigureAwait(false), Is.Not.Null);
        using var second = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(second).ConfigureAwait(false), Is.Null);
        await (await this.GetPlayerAsync().ConfigureAwait(false)).PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        using var third = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(third).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>One address can only have so many connections at the same time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TooManyOfOneAddressAsync()
    {
        this._tcp.Dispose();
        this.Add(new PreAuthGateOptions { ExemptLoopback = false, MaxConcurrentPerIp = 1 });
        await this.Server.StartAsync().ConfigureAwait(false);
        using (var first = await this.OpenAsync().ConfigureAwait(false))
        {
            Assert.That(await ReadAsync(first).ConfigureAwait(false), Is.Not.Null);
            using var second = await this.OpenAsync().ConfigureAwait(false);
            Assert.That(await ReadAsync(second).ConfigureAwait(false), Is.Null);
        }

        await WaitUntilAsync(() => ((GameServerContext)this.Server.Context).PlayerCount == 0).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        using var third = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(third).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>The number of packets is limited, before the login more than after it (VP-DISC-13, VP-DISC-14).</summary>
    /// <param name="isLoggedIn">Whether the player is logged in.</param>
    /// <param name="count">The number of packets.</param>
    /// <param name="stays">Whether the client stays connected.</param>
    /// <returns>The task.</returns>
    [TestCase(false, 50, true)]
    [TestCase(false, 400, false)]
    [TestCase(true, 400, true)]
    [TestCase(true, 3000, false)]
    public async Task TooManyPacketsAsync(bool isLoggedIn, int count, bool stays)
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        using var client = await this.OpenAsync().ConfigureAwait(false);
        await ReadAsync(client).ConfigureAwait(false);
        var player = await this.GetPlayerAsync().ConfigureAwait(false);
        if (isLoggedIn)
        {
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        }

        var packets = Enumerable.Repeat(new byte[] { 0xC1, 0x04, 0xFE, 0x00 }, count).SelectMany(x => x).ToArray();
        try
        {
            await client.GetStream().WriteAsync(packets).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The server can close the connection while the client still sends.
        }

        if (stays)
        {
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.False);
        }
        else
        {
            await WaitUntilAsync(() => player.PlayerState.CurrentState.IsDisconnectedOrFinished()).ConfigureAwait(false);
        }
    }

    /// <summary>A new address is published while the server runs, and no longer when it has stopped.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewAddressAsync()
    {
        this._tcp.Dispose();
        var resolver = new ConfigurableIpResolver(IpResolverType.Custom, "203.0.113.7", resolverBuilder: (_, address) => new Address(address!));
        this.Add(new PreAuthGateOptions(), resolver);
        await this.Server.StartAsync().ConfigureAwait(false);
        this._observer.TakeLog();
        resolver.Configure(IpResolverType.Custom, "203.0.113.8");
        string[] log = [];
        await WaitUntilAsync(() => (log = [.. log, .. this._observer.TakeLog()]).Any(x => x.EndsWith("203.0.113.8:55901", StringComparison.Ordinal))).ConfigureAwait(false);
        await this.Server.ShutdownAsync().ConfigureAwait(false);
        this._observer.TakeLog();
        resolver.Configure(IpResolverType.Custom, "203.0.113.9");
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(this._observer.TakeLog(), Is.Empty);
    }

    /// <summary>The language of the stored client belongs to its version.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LanguageAsync()
    {
        this._tcp.Dispose();
        this.Add(new PreAuthGateOptions(), language: ClientLanguage.Vietnamese);
        var other = new OwnEncryption();
        var own = new VietnameseEncryption();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<INetworkEncryptionFactoryPlugIn>(other);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<INetworkEncryptionFactoryPlugIn>(own);
        await this.Server.StartAsync().ConfigureAwait(false);
        using var client = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null);
        Assert.That((own.Log.Length, other.Log.Length), Is.EqualTo((2, 0)));
        var player = (HNMO.GameServer.RemoteView.RemotePlayer)await this.GetPlayerAsync().ConfigureAwait(false);
        Assert.That(player.ClientVersion, Is.EqualTo(new ClientVersion(6, 3, ClientLanguage.Vietnamese)));
    }

    /// <summary>The encryption of the client version is taken, and without one the one of the default version.</summary>
    /// <param name="hasOwn">Whether the client version has an encryption.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EncryptionAsync(bool hasOwn)
    {
        var own = new OwnEncryption();
        var fallback = new DefaultEncryption();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<INetworkEncryptionFactoryPlugIn>(fallback);
        if (hasOwn)
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<INetworkEncryptionFactoryPlugIn>(own);
        }

        await this.Server.StartAsync().ConfigureAwait(false);
        using var client = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null);
        string[] expected = ["in ClientToServer", "out ServerToClient"];
        Assert.That((own.Log, fallback.Log), Is.EqualTo(hasOwn ? (expected, Array.Empty<string>()) : (Array.Empty<string>(), expected)));
    }

    /// <summary>Another port can be published; 0 means that it's the own one, which the system chooses here.</summary>
    /// <param name="port">The stored port.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(65535)]
    public async Task PublishedPortAsync(int port)
    {
        this.Replace(new Model.GameServerEndpoint { Id = Guid.NewGuid(), NetworkPort = 55901, AlternativePublishedPort = port }, this.World);
        await this._tcp.StartAsync().ConfigureAwait(false);
        Assert.That(this._observer.TakeLog()[0], Does.EndWith($" 203.0.113.5:{port}"));
    }

    /// <summary>A listener which is disposed doesn't wait for players any more.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisposeAsync()
    {
        await this._tcp.StartAsync().ConfigureAwait(false);
        Assert.That(this._tcp.BoundPort, Is.Positive);
        this._tcp.Dispose();
        Assert.That((this._tcp.BoundPort, this._observer.TakeLog()[^1]), Is.EqualTo((0, "unregister 4")));
    }

    /// <summary>A silent client is asked after half of the time. Five seconds are the shortest one, and two minutes the usual one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IdleAsync()
    {
        Assert.That(DefaultTcpGameServerListener.DefaultIdleTimeout, Is.EqualTo(TimeSpan.FromMinutes(2)));
        this.Replace(CreateEndpoint(), this.World, TimeSpan.FromSeconds(5));
        this.Server.AddListener(this._tcp);
        await this.Server.StartAsync().ConfigureAwait(false);
        using var client = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Not.Null, "the question");
    }

    /// <summary>Only the first refused client is worth a line in the usual log, and then how many there were.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedInLogAsync()
    {
        var log = new LevelLog();
        this.Replace(CreateEndpoint(), log);
        this.Server.AddListener(this._tcp);
        this.Server.Context.ServerConfiguration.MaximumPlayers = 1;
        await this.Server.StartAsync().ConfigureAwait(false);
        using var first = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(first).ConfigureAwait(false), Is.Not.Null);
        for (var i = 0; i < 3; i++)
        {
            using var refused = await this.OpenAsync().ConfigureAwait(false);
            Assert.That(await ReadAsync(refused).ConfigureAwait(false), Is.Null);
        }

        await (await this.GetPlayerAsync().ConfigureAwait(false)).PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        using var next = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(next).ConfigureAwait(false), Is.Not.Null);
        Assert.That(
            log.Lines.Where(x => x.Text.Contains("refused", StringComparison.Ordinal)).Select(x => (x.Level, x.Text.Contains(" 3 ", StringComparison.Ordinal))),
            Is.EqualTo(new[] { (LogLevel.Information, false), (LogLevel.Debug, false), (LogLevel.Debug, false), (LogLevel.Information, true) }));
    }

    /// <summary>A client which nobody takes in, or whose entry fails, is disconnected.</summary>
    /// <param name="isFailing">Whether the entry fails.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NotTakenInAsync(bool isFailing)
    {
        this.Replace(CreateEndpoint(), this.World);
        if (isFailing)
        {
            this._tcp.PlayerConnected += _ => throw new InvalidOperationException("entry");
        }

        await this._tcp.StartAsync().ConfigureAwait(false);
        using var client = await this.OpenAsync().ConfigureAwait(false);
        Assert.That(await ReadAsync(client).ConfigureAwait(false), Is.Null);
        Assert.That(this.World.Logger.Errors.OfType<Exception>().Select(x => x.Message), Is.EqualTo(isFailing ? new[] { "entry" } : []));
        this.World.Logger.Errors.Clear();
    }

    private static async Task<byte[]?> ReadAsync(TcpClient client)
    {
        var buffer = new byte[256];
        try
        {
            var count = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(Limit).ConfigureAwait(false);
            return count == 0 ? null : buffer[..count];
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static Model.GameServerEndpoint CreateEndpoint() => new()
    {
        Id = Guid.NewGuid(), NetworkPort = 55901, AlternativePublishedPort = 55901, Client = new Model.GameClientDefinition { Season = 6, Episode = 3, Description = "Client" },
    };

    private void Add(PreAuthGateOptions options, IIpAddressResolver? resolver = null, ClientLanguage language = ClientLanguage.English)
    {
        var endpoint = CreateEndpoint();
        endpoint.Client!.Language = language;
        this._tcp = new(endpoint, this.Server.CreateServerInfo(), (GameServerContext)this.Server.Context, this._observer, resolver ?? new Address("203.0.113.5"), this.World, 0, TimeSpan.FromSeconds(1), options);
        this.Server.AddListener(this._tcp);
    }

    /// <summary>Takes another listener, which doesn't belong to the server yet.</summary>
    private void Replace(Model.GameServerEndpoint endpoint, ILoggerFactory loggerFactory, TimeSpan? idleTimeout = null)
    {
        this._tcp.Dispose();
        this._extra = this._tcp = new(endpoint, this.Server.CreateServerInfo(), (GameServerContext)this.Server.Context, this._observer, new Address("203.0.113.5"), loggerFactory, 0, idleTimeout, new());
    }

    private async Task<TcpClient> OpenAsync()
    {
        var result = new TcpClient();
        await result.ConnectAsync(IPAddress.Loopback, this._tcp.BoundPort).ConfigureAwait(false);
        return result;
    }

    private async Task<Player> GetPlayerAsync()
    {
        await WaitUntilAsync(() => ((GameServerContext)this.Server.Context).PlayerCount > 0).ConfigureAwait(false);
        var player = (await this.Server.Context.GetPlayersAsync().ConfigureAwait(false)).Single();
        await WaitUntilAsync(() => player.PlayerState.CurrentState != PlayerState.Initial).ConfigureAwait(false);
        return player;
    }

    private sealed class Address(string address) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Parse(address));
    }

    [Guid("0B5F6B0C-7E0C-4C55-9C58-6B3E3B1B7A01")]
    private sealed class OwnEncryption() : Encryption(new(6, 3, ClientLanguage.English));

    [Guid("0B5F6B0C-7E0C-4C55-9C58-6B3E3B1B7A03")]
    private sealed class VietnameseEncryption() : Encryption(new(6, 3, ClientLanguage.Vietnamese));

    [Guid("0B5F6B0C-7E0C-4C55-9C58-6B3E3B1B7A02")]
    private sealed class DefaultEncryption() : Encryption(default);

    private abstract class Encryption(ClientVersion key) : INetworkEncryptionFactoryPlugIn
    {
        private readonly ConcurrentQueue<string> _log = new();

        public string[] Log => [.. this._log.Order(StringComparer.Ordinal)];

        public ClientVersion Key => key;

        public IPipelinedDecryptor? CreateDecryptor(PipeReader source, DataDirection direction)
        {
            this._log.Enqueue($"in {direction}");
            return new PipelinedDecryptor(source);
        }

        public IPipelinedEncryptor? CreateEncryptor(PipeWriter target, DataDirection direction)
        {
            this._log.Enqueue($"out {direction}");
            return new PipelinedEncryptor(target);
        }
    }

    /// <summary>Keeps what is logged, with its level.</summary>
    private sealed class LevelLog : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Enqueue((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }

    private sealed class Observer : IGameServerStateObserver
    {
        private readonly List<string> _log = [];

        public string[] TakeLog()
        {
            lock (this._log)
            {
                string[] result = [.. this._log];
                this._log.Clear();
                return result;
            }
        }

        public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
            => this.Write($"register {gameServer.Id} {gameServer.Description} {gameServer.CurrentConnections}/{gameServer.MaximumConnections} {publicEndPoint}");

        public void UnregisterGameServer(ushort gameServerId) => this.Write($"unregister {gameServerId}");

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections) => this.Write($"count {serverId} {currentConnections}");

        private void Write(string line)
        {
            lock (this._log)
            {
                this._log.Add(line);
            }
        }
    }
}
