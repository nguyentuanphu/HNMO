// <copyright file="ChatServerColdStartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Focused tests for i303 chat server cold start, bind-failure visibility, and non-blocking IP resolution.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ChatServerColdStartTests
{
    private int _savedOffset;

    /// <summary>Saves global proxy offset.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
    }

    /// <summary>Restores global proxy offset.</summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedOffset;
    }

    /// <summary>
    /// Verifies that a stopped chat server refuses to create rooms or issue registration tickets.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task StoppedChatServerRefusesRoomAndTicketApisAsync()
    {
        using var chatServer = new ChatServer(
            new LoopbackIpResolver(),
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(await chatServer.CreateChatRoomAsync().ConfigureAwait(false), Is.EqualTo(ushort.MaxValue));
        Assert.That(await chatServer.RegisterClientAsync(0, "Alice").ConfigureAwait(false), Is.Null);
        Assert.That(await chatServer.RegisterClientAsync(ushort.MaxValue, "Alice").ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Verifies that a primary bind failure on <see cref="ChatServerListener"/> still registers a non-Bound
    /// snapshot with error details and keeps <see cref="EndpointSnapshot.AdvertisedHost"/> null.
    /// </summary>
    [Test]
    public void ListenerPrimaryBindFailureStillRegistersFailedSnapshot()
    {
        var port = GetFreePort();
        ProxyHeader.BridgePortOffset = 10_000;
        using var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();

        var endpoint = new ChatServerEndpoint
        {
            NetworkPort = port,
            ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
        };
        var listener = new ChatServerListener(
            endpoint,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            NullLoggerFactory.Instance);

        try
        {
            Assert.Throws<SocketException>(() => listener.Start());

            var entry = Find(port);
            Assert.That(entry, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(entry!.PrimaryState, Is.EqualTo(EndpointBindState.Stopped));
                Assert.That(entry.AdvertisedHost, Is.Null);
                Assert.That(entry.PrimaryError, Is.Not.Null.And.Not.Empty);
                Assert.That(entry.BridgeError, Is.Not.Null.And.Not.Empty);
                Assert.That(entry.BridgeState, Is.Not.EqualTo(EndpointBindState.Bound));
                Assert.That(listener.IsPrimaryBound, Is.False);
            });
        }
        finally
        {
            listener.Stop();
        }

        Assert.That(Find(port), Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="ChatServer.StartAsync()"/> keeps the failed endpoint snapshot registered when binding
    /// fails, stays stopped, refuses room/ticket APIs, and clears the registration on dispose.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task StartFailureKeepsSnapshotVisibleAndRefusesTicketsAsync()
    {
        var port = GetFreePort();
        ProxyHeader.BridgePortOffset = 10_000;
        using var blocker = new TcpListener(IPAddress.Any, port);
        blocker.Start();

        var chatServer = new ChatServer(
            new LoopbackIpResolver(),
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        try
        {
            var settings = new ChatServerSettings
            {
                ClientTimeout = TimeSpan.FromSeconds(30),
                ClientCleanUpInterval = TimeSpan.FromMinutes(10),
                RoomCleanUpInterval = TimeSpan.FromMinutes(10),
            };
            settings.Endpoints.Add(new ChatServerEndpoint
            {
                NetworkPort = port,
                ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
            });
            chatServer.Initialize(settings);

            await chatServer.StartAsync().ConfigureAwait(false);

            var entry = Find(port);
            var roomId = await chatServer.CreateChatRoomAsync().ConfigureAwait(false);
            var auth = await chatServer.RegisterClientAsync(0, "Bob").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Stopped));
                Assert.That(entry, Is.Not.Null);
                Assert.That(entry!.PrimaryState, Is.EqualTo(EndpointBindState.Stopped));
                Assert.That(entry.PrimaryError, Is.Not.Null.And.Not.Empty);
                Assert.That(roomId, Is.EqualTo(ushort.MaxValue));
                Assert.That(auth, Is.Null);
            });

            await chatServer.ShutdownAsync().ConfigureAwait(false);
            Assert.That(Find(port), Is.Null, "a stopped server doesn't wait for its port any more");
        }
        finally
        {
            chatServer.Dispose();
        }

        Assert.That(Find(port), Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="ChatServer.RegisterClientAsync"/> uses non-blocking resolution on a slow
    /// <see cref="ConfigurableIpResolver"/> instead of stalling for the full 15-second lookup timeout.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task RegisterClientUsesNonBlockingResolveOnSlowConfigurableResolverAsync()
    {
        var port = GetFreePort();
        ProxyHeader.BridgePortOffset = 0;

        var releaseLookup = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowResolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            NullLoggerFactory.Instance,
            allowRuntimeReconfiguration: true,
            resolverFactory: (_, _) => new BlockingIpResolver(releaseLookup.Task))
        {
            LookupTimeout = TimeSpan.FromSeconds(15),
            InitialLookupWaitBudget = TimeSpan.FromMilliseconds(50),
        };

        using var chatServer = new ChatServer(
            slowResolver,
            NullLoggerFactory.Instance,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        var settings = new ChatServerSettings
        {
            ClientTimeout = TimeSpan.FromSeconds(30),
            ClientCleanUpInterval = TimeSpan.FromMinutes(10),
            RoomCleanUpInterval = TimeSpan.FromMinutes(10),
        };
        settings.Endpoints.Add(new ChatServerEndpoint
        {
            NetworkPort = port,
            ClientVersion = new ClientVersion(6, 3, ClientLanguage.English),
        });
        chatServer.Initialize(settings);

        await chatServer.StartAsync().ConfigureAwait(false);
        try
        {
            Assert.That(chatServer.ServerState, Is.EqualTo(ServerState.Started));
            var roomId = await chatServer.CreateChatRoomAsync().ConfigureAwait(false);
            Assert.That(roomId, Is.Not.EqualTo(ushort.MaxValue));

            var watch = Stopwatch.StartNew();
            var info = await chatServer.RegisterClientAsync(roomId, "Alice").AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            watch.Stop();

            Assert.That(info, Is.Not.Null);
            Assert.That(info!.HostAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress.ToString()));
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            releaseLookup.TrySetResult(IPAddress.Parse("203.0.113.10"));
            await chatServer.ShutdownAsync().ConfigureAwait(false);
        }
    }

    private static EndpointSnapshot? Find(int port) =>
        EndpointRegistry.Snapshot().FirstOrDefault(e => e.Role == "ChatServer" && e.PrimaryPort == port);

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class BlockingIpResolver(Task<IPAddress> pending) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => new(pending);
    }
}
