// <copyright file="MetricsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Diagnostics.Metrics;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests the numbers about the running game.</summary>
[TestFixture]
[NonParallelizable]
internal class MetricsTests : GameContextTestBase
{
    private readonly Dictionary<string, int> _counts = [];
    private MeterListener _listener = null!;

    [SetUp]
    public void StartListening()
    {
        this._counts.Clear();
        this._listener = new() { InstrumentPublished = (instrument, owner) => owner.EnableMeasurementEvents(instrument) };
        this._listener.SetMeasurementEventCallback<int>((instrument, value, _, _) =>
        {
            lock (this._counts)
            {
                var key = $"{instrument.Meter.Name}/{instrument.Name}";
                this._counts[key] = this._counts.GetValueOrDefault(key) + value;
            }
        });
        this._listener.Start();
    }

    [TearDown]
    public void StopListening() => this._listener.Dispose();

    /// <summary>The names which a collector is told. The one of the parties isn't there.</summary>
    [Test]
    public void Names() => Assert.That(Metrics.Meters, Is.EquivalentTo(new[] { "HNMO.GameLogic.GameContext", "HNMO.GameLogic.PlayerActions.Trade", "HNMO.Pathfinding.PathFinder" }));

    /// <summary>A player counts from the moment it's in until it leaves, and only once.</summary>
    [Test]
    public async Task PlayersAsync()
    {
        const string Name = "HNMO.GameLogic.GameContext/PlayerCount";
        var player = new Player(this.Game, new PlayerViews());
        Assert.That((this.Game.TryAddPlayer(player), this.Game.TryAddPlayer(player), this.Get(Name)), Is.EqualTo((true, false, 1)));
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That((this.Game.PlayerCount, this.Get(Name)), Is.EqualTo((0, 0)));
        Assert.That((this.Game.TryAddPlayer(player), this.Get(Name)), Is.EqualTo((false, 0)), "It has left already.");
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A map counts when it's ready, and not any more when the game has ended.</summary>
    [Test]
    public async Task MapsAsync()
    {
        const string Name = "HNMO.GameLogic.GameContext/MapCount";
        var before = this.Get(Name);
        await using var game = this.Create(new Maps());
        await game.GetMapAsync(Map(5)).ConfigureAwait(false);
        await game.GetMapAsync(Map(5)).ConfigureAwait(false);
        await game.GetMapAsync(Map(6)).ConfigureAwait(false);
        Assert.That(this.Get(Name) - before, Is.EqualTo(2));
        await game.DisposeAsync().ConfigureAwait(false);
        await game.DisposeAsync().ConfigureAwait(false);
        Assert.That(this.Get(Name) - before, Is.Zero);
        await using var broken = this.Create(new Maps { Work = _ => throw new InvalidOperationException("Test") });
        await broken.GetMapAsync(Map(5)).ConfigureAwait(false);
        Assert.That(this.Get(Name) - before, Is.Zero, "It couldn't be made.");
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A party counts until it ends.</summary>
    [Test]
    public async Task PartiesAsync()
    {
        const string Name = "HNMO.GameLogic.Party/PartyCount";
        var world = new PlayerWorld();
        var players = new List<Player>();
        for (var i = 0; i < 3; i++)
        {
            players.Add((await world.EnterAsync(world.Character()).ConfigureAwait(false)).Player);
        }

        var party = world.PartyManager.CreateParty(players[0], players[1])!;
        Assert.That(world.PartyManager.CreateParty(players[2], players[1]), Is.Null);
        Assert.That((party.Add(players[2]), this.Get(Name)), Is.EqualTo((true, 1)));
        party.Remove(players[2]);
        Assert.That(this.Get(Name), Is.EqualTo(1));
        party.Remove(players[1]);
        party.Remove(players[0]);
        Assert.That((party.IsClosed, this.Get(Name)), Is.EqualTo((true, 0)));
        foreach (var player in players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private int Get(string name)
    {
        lock (this._counts)
        {
            return this._counts.GetValueOrDefault(name);
        }
    }
}
