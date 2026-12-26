// <copyright file="ConnectServerResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.ConnectServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>Verifies that <see cref="ConnectServer"/> returns to <see cref="ServerState.Stopped"/> after startup errors or bind failures.</summary>
[TestFixture]
public sealed class ConnectServerResilienceTests
{
    private byte[] _keys = null!;
    private PreAuthIpGate _gate = null!;

    /// <summary>Initializes shared test dependencies.</summary>
    [SetUp]
    public void SetUp()
    {
        this._keys = [0x11, 0x22, 0x33];
        this._gate = ChatServerRulesTests.CreateGate();
    }

    /// <summary>When the primary port stays taken after retries, state returns cleanly to <see cref="ServerState.Stopped"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OccupiedPortReturnsServerStateToStoppedAsync()
    {
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        var settings = CreateSettings(occupiedPort);
        var loggerFactory = new CapturingLoggerFactory();
        var server = new ConnectServer(
            settings,
            new ClientVersion(6, 3, ClientLanguage.Invariant),
            loggerFactory,
            this._gate,
            this._keys,
            (_, _) => Task.CompletedTask);

        await server.StartAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(server.BoundPrimaryPort, Is.Zero);
        Assert.That(loggerFactory.Entries.Any(e => e.Level == LogLevel.Error), Is.True);
    }

    /// <summary>If listener construction or bind throws unexpectedly, state resets from <see cref="ServerState.Starting"/> to <see cref="ServerState.Stopped"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExceptionDuringBindResetsStateToStoppedAsync()
    {
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        var settings = CreateSettings(occupiedPort);
        var server = new ConnectServer(
            settings,
            new ClientVersion(6, 3, ClientLanguage.Invariant),
            new CapturingLoggerFactory(),
            this._gate,
            this._keys,
            (_, _) => throw new InvalidOperationException("retry timer fault"));

        Assert.ThrowsAsync<InvalidOperationException>(() => server.StartAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(server.BoundPrimaryPort, Is.Zero);
        await server.ShutdownAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
    }

    /// <summary>If <see cref="ConnectServer.StartAsync"/> receives an invalid negative port configuration, it logs an error and returns to <see cref="ServerState.Stopped"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvalidPortLogsErrorAndReturnsStateToStoppedAsync()
    {
        var settings = CreateSettings(-1);
        var loggerFactory = new CapturingLoggerFactory();
        var server = new ConnectServer(
            settings,
            new ClientVersion(6, 3, ClientLanguage.Invariant),
            loggerFactory,
            this._gate,
            this._keys);

        await server.StartAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(server.BoundPrimaryPort, Is.Zero);
        Assert.That(loggerFactory.Entries.Any(e => e.Level == LogLevel.Error), Is.True);
    }

    private static ConnectServerDefinition CreateSettings(int port)
    {
        var definition = new ConnectServerDefinition();
        definition.InitializeDefaults();
        definition.ServerId = 1;
        definition.Description = "ConnectTest";
        definition.ClientListenerPort = port;
        definition.CurrentPatchVersion = [1, 3, 0x2B];
        definition.PatchAddress = "localhost";
        definition.Client = new GameClientDefinition { Season = 6, Episode = 3, Description = "Client" };
        return definition;
    }
}
