// <copyright file="ConnectServerReaperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using HNMO.ConnectServer;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit tests verifying <see cref="ConnectServerContainer.ReapStaleGameServers"/> expires stale
/// realm registrations while preserving active entries.
/// </summary>
[TestFixture]
public sealed class ConnectServerReaperTests
{
    /// <summary>Verifies stale server entry expires and fresh entry remains registered after a sweep.</summary>
    [Test]
    public void ReapStaleGameServers_RemovesExpiredAndKeepsActiveEntries()
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns(6);
        client.SetupGet(c => c.Episode).Returns(3);

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());
        settings.SetupGet(s => s.ClientListenerPort).Returns(44406);
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.MaxConnections).Returns(100);
        settings.SetupGet(s => s.Description).Returns("Test CS");

        var server = new ConnectServer(settings.Object, new NullLoggerFactory());
        server.Register(new ConnectServerRegisterRequest(1, "GS1", 0, 100, "127.0.0.1", 55901));
        server.Register(new ConnectServerRegisterRequest(2, "GS2", 0, 100, "127.0.0.1", 55902));
        // Local in-process AllInOne registration must never be expired by the remote lease reaper.
        server.RegisterGameServer(new ServerInfo(3, "LocalGS", 0, 100), new IPEndPoint(IPAddress.Loopback, 55903));

        // First sweep right away removes nothing.
        var noneRemoved = ConnectServerContainer.ReapStaleGameServers([server], TimeSpan.FromSeconds(30), DateTime.UtcNow);
        Assert.That(noneRemoved, Is.EqualTo(0));

        // Sweep far in the future expires both remote entries and keeps the local entry.
        var removed = ConnectServerContainer.ReapStaleGameServers([server], TimeSpan.FromSeconds(30), DateTime.UtcNow.AddMinutes(5));
        Assert.That(removed, Is.EqualTo(2));
        Assert.That(server.RegisteredGameServers.Select(s => s.ServerId), Is.EqualTo(new ushort[] { 3 }));

        // Calling again with no remote registrations left removes 0.
        Assert.That(ConnectServerContainer.ReapStaleGameServers([server], TimeSpan.FromSeconds(30), DateTime.UtcNow.AddMinutes(10)), Is.EqualTo(0));
    }
}
