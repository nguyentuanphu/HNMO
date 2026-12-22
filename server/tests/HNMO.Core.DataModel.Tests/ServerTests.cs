// <copyright file="ServerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests the definitions of servers and clients.
/// </summary>
[TestFixture]
internal class ServerTests
{
    /// <summary>DM-040. All other properties keep their values.</summary>
    [Test]
    public void ConnectServerHasDefaults()
    {
        var client = new GameClientDefinition();
        var id = Guid.NewGuid();
        var server = new ConnectServerDefinition { Id = id, ServerId = 7, Description = "Server A", Client = client, ClientListenerPort = 1234 };

        server.InitializeDefaults();

        Assert.That(server.DisconnectOnUnknownPacket, Is.True);
        Assert.That(server.MaximumReceiveSize, Is.EqualTo(6));
        Assert.That(server.Timeout, Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(server.CurrentPatchVersion, Is.EqualTo(new byte[] { 1, 3, 43 }));
        Assert.That(server.PatchAddress, Is.EqualTo("localhost"));
        Assert.That(server.MaxConnectionsPerAddress, Is.EqualTo(30));
        Assert.That(server.CheckMaxConnectionsPerAddress, Is.True);
        Assert.That(server.MaxConnections, Is.EqualTo(10000));
        Assert.That(server.ListenerBacklog, Is.EqualTo(100));
        Assert.That(server.MaxFtpRequests, Is.EqualTo(1));
        Assert.That(server.MaxIpRequests, Is.EqualTo(5));
        Assert.That(server.MaxServerListRequests, Is.EqualTo(20));
        Assert.That((server.Id, server.ServerId, server.Description, server.Client, server.ClientListenerPort), Is.EqualTo((id, (byte)7, "Server A", client, 1234)));
    }

    [Test]
    public void DefaultsReplaceOtherValuesAndAreNotShared()
    {
        var first = new ConnectServerDefinition
        {
            DisconnectOnUnknownPacket = true,
            MaximumReceiveSize = 255,
            Timeout = TimeSpan.FromDays(7),
            CurrentPatchVersion = [7],
            PatchAddress = "other",
            MaxConnectionsPerAddress = 70_000,
            CheckMaxConnectionsPerAddress = true,
            MaxConnections = 70_000,
            ListenerBacklog = 70_000,
            MaxFtpRequests = 70_000,
            MaxIpRequests = 70_000,
            MaxServerListRequests = 70_000,
        };
        var second = new ConnectServerDefinition();
        first.InitializeDefaults();
        second.InitializeDefaults();
        foreach (var property in typeof(ConnectServerDefinition).GetProperties())
        {
            Assert.That(property.GetValue(first), Is.EqualTo(property.GetValue(second)), property.Name);
        }

        first.CurrentPatchVersion![0] = 9;
        Assert.That(second.CurrentPatchVersion, Is.EqualTo(new byte[] { 1, 3, 43 }));
    }

    [Test]
    public void ConfigurationIdIsTheId()
    {
        var server = new ConnectServerDefinition { Id = Guid.NewGuid() };
        Assert.That(server.ConfigurationId, Is.EqualTo(server.Id));
        server.Id = Guid.NewGuid();
        Assert.That(server.ConfigurationId, Is.EqualTo(server.Id));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void ServersAndClientsShowTheirDescriptions()
    {
        Assert.That(new ConnectServerDefinition { Description = "Server A" }.ToString(), Is.EqualTo("Server A"));
        Assert.That(new GameClientDefinition { Description = "Client A", Season = 7 }.ToString(), Is.EqualTo("Client A"));
        Assert.That(new GameServerDefinition { ServerID = 7, Description = "Server A" }.ToString(), Is.EqualTo("#7 - Server A"));
        Assert.That(new GameServerDefinition().ToString(), Is.EqualTo("#0 - "));

        var key = new Guid("00000000-0000-0000-0000-000000000007");
        Assert.That(new ConfigurationUpdate { Name = "Update A||vi=Bản cập nhật A", Key = key, Version = 8 }.ToString(), Is.EqualTo($"Bản cập nhật A ({key})"));
        Assert.That(new ConfigurationUpdate().ToString(), Is.EqualTo($" ({Guid.Empty})"));
    }
}
