// <copyright file="VpsListenerAndConnectServerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Net.Sockets;
using HNMO.ConnectServer;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ConnectServer;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Integration tests for i251 B1 (non-blocking listener bind &amp; registration when IP lookup hangs)
/// and B4 (atomic ConnectServer GameServer registration without server-list drop gaps).
/// </summary>
[TestFixture]
[NonParallelizable]
public class VpsListenerAndConnectServerTests
{
    private GameServerContext? _context;
    private int _savedOffset;

    /// <summary>Disables bridge listener port offset during listener tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        ProxyHeader.BridgePortOffset = 0;
    }

    /// <summary>Restores bridge port offset and disposes context.</summary>
    /// <returns>The asynchronous operation.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
        if (this._context is not null)
        {
            await this._context.DisposeAsync().ConfigureAwait(false);
            this._context = null;
        }
    }

    /// <summary>
    /// B1: DefaultTcpGameServerListener starts, binds its TCP socket, and registers with FallbackAddress
    /// within the short initial wait budget even when the external public IP lookup hangs indefinitely,
    /// then updates via AddressChanged once the lookup succeeds.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ListenerStartsQuicklyWhenPublicIpLookupHangsAndUpdatesWhenResolvedAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);

        var lookupGate = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            new NullLoggerFactory(),
            true,
            (_, _) => new HungResolver(lookupGate.Task))
        {
            InitialLookupWaitBudget = TimeSpan.FromMilliseconds(50),
        };

        var registered = new List<IPEndPoint>();
        var reregistered = new TaskCompletionSource<IPEndPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = new Mock<IGameServerStateObserver>();
        observer.Setup(o => o.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((_, ep) =>
            {
                registered.Add(ep);
                if (!ep.Address.Equals(ConfigurableIpResolver.FallbackAddress))
                {
                    reregistered.TrySetResult(ep);
                }
            });

        var port = GetFreePort();
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            AlternativePublishedPort = 45901,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "s6", 0, this._context.ServerConfiguration.MaximumPlayers);
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, this._context, observer.Object, resolver, new NullLoggerFactory());

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await listener.StartAsync().ConfigureAwait(false);
        sw.Stop();

        try
        {
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)), "Listener startup must not stall on hung public IP lookup.");
            Assert.That(registered, Is.Not.Empty);
            Assert.That(registered[0].Address, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));

            var publicIp = IPAddress.Parse("198.51.100.77");
            lookupGate.SetResult(publicIp);
            var completed = await Task.WhenAny(reregistered.Task, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            Assert.That(completed, Is.SameAs(reregistered.Task));
            Assert.That(reregistered.Task.Result, Is.EqualTo(new IPEndPoint(publicIp, 45901)));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// B4: Calling ConnectServer.RegisterGameServer for an existing ServerId updates endpoint and load
    /// in place without removing ConnectInfos or mutating the previously published packet buffer.
    /// </summary>
    [Test]
    public void ConnectServerRegisterGameServerUpdatesAtomicallyWithoutDropGap()
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(GetFreePort());
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());

        var connectServer = new ConnectServer(settings.Object, new NullLoggerFactory());

        var info = new ServerInfo(1, "Server 1", 10, 100);
        var firstEp = new IPEndPoint(IPAddress.Parse("127.127.127.127"), 55901);
        var secondEp = new IPEndPoint(IPAddress.Parse("203.0.113.55"), 45901);

        connectServer.RegisterGameServer(info, firstEp);
        Assert.That(connectServer.ConnectInfos.TryGetValue(info.Id, out var firstPacket), Is.True);
        ConnectionInfoRef firstView = firstPacket!.AsSpan();
        Assert.That(firstView.IpAddress, Is.EqualTo("127.127.127.127"));
        Assert.That(firstView.Port, Is.EqualTo(55901));

        info.CurrentConnections = 50;
        connectServer.RegisterGameServer(info, secondEp);

        // Old packet snapshot remains intact (not zeroed/torn in-place), while ConnectInfos now holds updated atomic packet.
        ConnectionInfoRef preservedOld = firstPacket.AsSpan();
        Assert.That(preservedOld.IpAddress, Is.EqualTo("127.127.127.127"));
        Assert.That(connectServer.ConnectInfos.TryGetValue(info.Id, out var updatedPacket), Is.True);
        ConnectionInfoRef updatedView = updatedPacket!.AsSpan();
        Assert.That(updatedView.IpAddress, Is.EqualTo("203.0.113.55"));
        Assert.That(updatedView.Port, Is.EqualTo(45901));
    }

    private static int GetFreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private sealed class HungResolver(Task<IPAddress> task) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => new(task);
    }
}
