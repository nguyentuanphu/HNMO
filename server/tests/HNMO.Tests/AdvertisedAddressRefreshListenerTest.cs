// <copyright file="AdvertisedAddressRefreshListenerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;

/// <summary>
/// A game server listener registers again at the connect server when the periodic refresh finds a new public address
/// (<see cref="ConfigurableIpResolver.AddressChanged"/>), and not after it stopped.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AdvertisedAddressRefreshListenerTest
{
    private GameServerContext? _context;
    private int _savedOffset;

    /// <summary>
    /// Turns the bridge listeners off for this test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        ProxyHeader.BridgePortOffset = 0;
    }

    /// <summary>
    /// Restores the bridge offset and disposes the game server context.
    /// </summary>
    /// <returns>The task.</returns>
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
    /// A changed address is registered with the published port; a failed lookup and an unchanged address register nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangedAddressIsRegisteredAgainAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), new Mock<ILoginServer>().Object);

        var answer = IPAddress.Parse("203.0.113.10");
        var fail = false;
        var lookup = new Mock<IIpAddressResolver>();
        lookup.Setup(r => r.ResolveIPv4Async()).Returns(() => fail
            ? ValueTask.FromException<IPAddress>(new InvalidOperationException("offline"))
            : ValueTask.FromResult(answer));
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, new NullLoggerFactory(), true, (_, _) => lookup.Object);

        var registered = new List<IPEndPoint>();
        var observer = new Mock<IGameServerStateObserver>();
        observer.Setup(o => o.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((_, ep) => registered.Add(ep));

        var port = GetFreePort();
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            AlternativePublishedPort = 45999,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "test", 0, this._context.ServerConfiguration.MaximumPlayers);
        var listener = new DefaultTcpGameServerListener(endpoint, serverInfo, this._context, observer.Object, resolver, new NullLoggerFactory());

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            Assert.That(registered, Is.EqualTo(new[] { new IPEndPoint(IPAddress.Parse("203.0.113.10"), 45999) }));

            Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
            fail = true;
            Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
            Assert.That(registered, Has.Count.EqualTo(1), "unchanged or failed: nothing registered again");

            fail = false;
            answer = IPAddress.Parse("203.0.113.20");
            Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
            Assert.That(registered, Has.Count.EqualTo(2));
            Assert.That(registered[1], Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.20"), 45999)));
            observer.Verify(o => o.UnregisterGameServer(serverInfo.Id), Times.Once);
        }
        finally
        {
            listener.Stop();
        }

        answer = IPAddress.Parse("203.0.113.30");
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
        Assert.That(registered, Has.Count.EqualTo(2), "a stopped listener doesn't register again");
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
