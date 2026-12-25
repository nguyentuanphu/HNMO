// <copyright file="ConnectionServerStateObserverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Net;
using HNMO.Interfaces;

/// <summary>Tests for <see cref="MulticastConnectionServerStateObserver"/>.</summary>
[TestFixture]
internal sealed class ConnectionServerStateObserverTests
{
    private readonly TestLogger<MulticastConnectionServerStateObserver> _logger = new();
    private MulticastConnectionServerStateObserver _all = null!;

    /// <summary>Makes the object.</summary>
    [SetUp]
    public void SetUp()
    {
        this._logger.Errors.Clear();
        this._all = new(this._logger);
    }

    /// <summary>A connect server which comes later gets to know the game servers with their players (CNT-03).</summary>
    [Test]
    public void LateObserver()
    {
        var late = new Observer();
        foreach (var step in Cases.Input("CNT-03").GetProperty("sequence").EnumerateArray())
        {
            var id = step.TryGetProperty("serverId", out var value) ? value.GetUInt16() : default;
            switch (step.GetProperty("op").GetString())
            {
                case "RegisterGameServer":
                    this._all.RegisterGameServer(new(id, "S", 0, step.GetProperty("maxPlayers").GetInt32()), new(IPAddress.Loopback, step.GetProperty("port").GetInt32()));
                    break;
                case "CurrentConnectionsChanged":
                    this._all.CurrentConnectionsChanged(id, step.GetProperty("playerCount").GetInt32());
                    break;
                case "AddObserver":
                    this._all.AddObserver(late);
                    Assert.That(late.Log, Is.EqualTo(Cases.Expected("CNT-03").GetProperty("lateObserverReceivedOnAdd").EnumerateArray().Select(x => $"add {x.GetProperty("serverId")} {x.GetProperty("port")} 12/100")));
                    late.Log.Clear();
                    break;
                default:
                    this._all.UnregisterGameServer(id);
                    break;
            }
        }

        Assert.That(late.Log, Is.EqualTo(new[] { "remove 1" }));
        var last = new Observer();
        this._all.AddObserver(last);
        Assert.That(last.Log, Is.Empty);
    }

    /// <summary>All connect servers get every change, also if one has an error; a removed one gets nothing.</summary>
    [Test]
    public void AllObservers()
    {
        var (broken, first, gone) = (new Observer { HasError = true }, new Observer(), new Observer());
        this._all.AddObserver(broken);
        this._all.AddObserver(first);
        this._all.AddObserver(first);
        this._all.AddObserver(gone);
        this._all.RemoveObserver(gone);
        this._all.RegisterGameServer(new(4, "S", 1, 5), new(IPAddress.Loopback, 7));
        this._all.CurrentConnectionsChanged(4, 2);
        this._all.CurrentConnectionsChanged(5, 3);
        this._all.UnregisterGameServer(4);
        Assert.That(first.Log, Is.EqualTo(new[] { "add 4 7 1/5", "count 4 2", "count 5 3", "remove 4" }));
        Assert.That(gone.Log, Is.Empty);
        Assert.That(this._logger.Errors, Has.Count.EqualTo(4));
    }

    private sealed class Observer : IGameServerStateObserver
    {
        public List<string> Log { get; } = [];

        public bool HasError { get; set; }

        public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint) => this.Note($"add {gameServer.Id} {publicEndPoint.Port} {gameServer.CurrentConnections}/{gameServer.MaximumConnections}");

        public void UnregisterGameServer(ushort gameServerId) => this.Note($"remove {gameServerId}");

        public void CurrentConnectionsChanged(ushort serverId, int currentConnections) => this.Note($"count {serverId} {currentConnections}");

        private void Note(string text)
        {
            if (this.HasError)
            {
                throw new InvalidOperationException();
            }

            this.Log.Add(text);
        }
    }
}
