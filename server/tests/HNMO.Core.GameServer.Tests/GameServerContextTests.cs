// <copyright file="GameServerContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;

/// <summary>Tests the running game of a server.</summary>
[TestFixture]
internal class GameServerContextTests : ServerTestBase
{
    /// <summary>The settings of the server count together with those of the game.</summary>
    [Test]
    public void Settings()
    {
        var definition = this.CreateDefinition(7);
        definition.ExperienceRate = 2.5f;
        (this.World.Configuration.ExperienceRate, this.World.Configuration.MasterExperienceRate) = (4, 3);
        var context = this.CreateContext(definition);
        Assert.Multiple(() =>
        {
            Assert.That((context.Id, context.PvpEnabled, context.JoinRequirements), Is.EqualTo((7, true, definition.JoinRequirements)));
            Assert.That((context.ExperienceRate, context.MasterExperienceRate), Is.EqualTo((10f, 7.5f)));
            Assert.That(context.ExperienceRates, Is.EqualTo(new ServerExperienceRates(10, 7.5f)));
            Assert.That(context.ServerConfiguration, Is.SameAs(definition.ServerConfiguration));
        });
        definition.PvpEnabled = false;
        Assert.That(context.PvpEnabled, Is.False);
    }

    /// <summary>A server only has the maps which its settings name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnMapsAsync()
    {
        var definition = this.CreateDefinition(3);
        definition.ServerConfiguration!.Maps.Remove(this.World.Configuration.Maps.Single(x => x.Number == 1));
        await using var context = this.CreateContext(definition);
        Assert.Multiple(async () =>
        {
            Assert.That((await context.GetOwnMapAsync(0).ConfigureAwait(false))?.Definition.Number, Is.Zero);
            Assert.That(await context.GetOwnMapAsync(1).ConfigureAwait(false), Is.Null);
            Assert.That(await context.GetOwnMapAsync(99).ConfigureAwait(false), Is.Null);
        });
    }

    /// <summary>Hostility counts in both directions, and for each guild of both alliances.</summary>
    [Test]
    public void Hostility()
    {
        this.Context.UpdateGuildHostility([1, 2], [3, 4], true);
        this.Context.UpdateGuildHostility([5], [1], true);
        Assert.Multiple(() =>
        {
            Assert.That(this.Context.AreGuildsRival(1, 3) && this.Context.AreGuildsRival(4, 2) && this.Context.AreGuildsRival(3, 1) && this.Context.AreGuildsRival(1, 5), Is.True);
            Assert.That(this.Context.AreGuildsRival(1, 2) || this.Context.AreGuildsRival(3, 4) || this.Context.AreGuildsRival(5, 3), Is.False);
        });
        this.Context.UpdateGuildHostility([3], [1], false);
        Assert.That((this.Context.AreGuildsRival(1, 3), this.Context.AreGuildsRival(1, 4), this.Context.AreGuildsRival(2, 3)), Is.EqualTo((false, true, true)));
    }

    /// <summary>A guild is never hostile to itself, also if it's in both lists.</summary>
    [Test]
    public void OwnHostility()
    {
        this.Context.UpdateGuildHostility([1, 2], [1, 3], true);
        Assert.That((this.Context.AreGuildsRival(1, 1), this.Context.AreGuildsRival(1, 3), this.Context.AreGuildsRival(1, 2)), Is.EqualTo((false, true, true)));
    }

    /// <summary>With a guild all its hostilities end.</summary>
    [Test]
    public void DeletedGuild()
    {
        List<string> events = [];
        this.Context.GuildDeleted += (_, e) => events.Add($"deleted {e.GuildId}");
        this.Context.GuildChanged += (_, e) => events.Add($"changed {e.GuildId}");
        this.Context.UpdateGuildHostility([1, 5], [3], true);
        this.Context.NotifyGuildDeleted(1);
        this.Context.NotifyGuildChanged(3);
        Assert.That(events, Is.EqualTo(new[] { "deleted 1", "changed 3" }));
        Assert.That((this.Context.AreGuildsRival(1, 3), this.Context.AreGuildsRival(5, 3)), Is.EqualTo((false, true)));
    }

    /// <summary>The members of a guild, and those of its alliance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildPlayersAsync()
    {
        var players = new List<Player>();
        foreach (var guildId in new uint[] { 1, 2, 3, 1 })
        {
            var player = await this.EnterAsync($"P{players.Count}").ConfigureAwait(false);
            player.GuildStatus = new(guildId, GuildPosition.NormalMember);
            players.Add(player);
        }

        await this.EnterAsync("Alone").ConfigureAwait(false);
        this.Servers.Answers[nameof(IGuildServer.GetAllianceGuildsAsync)] = x => x[0] is 1u
            ? ImmutableList.Create(new AllianceGuildEntry(2, "Two", 1, default), new AllianceGuildEntry(1, "One", 1, default))
            : ImmutableList<AllianceGuildEntry>.Empty;
        Assert.That(await this.Context.GetGuildPlayersAsync(1).ConfigureAwait(false), Is.EquivalentTo(new[] { players[0], players[3] }));
        Assert.That(await this.Context.GetAlliancePlayersAsync(1).ConfigureAwait(false), Is.EquivalentTo(new[] { players[0], players[1], players[3] }));
        Assert.That(await this.Context.GetAlliancePlayersAsync(3).ConfigureAwait(false), Is.EquivalentTo(new[] { players[2] }));
    }

    /// <summary>The other servers hear of who comes and goes, with the guild.</summary>
    /// <param name="guildId">The guild.</param>
    /// <returns>The task.</returns>
    [TestCase(0u)]
    [TestCase(8u)]
    public async Task ComingAndLeavingAsync(uint guildId)
    {
        var player = await this.EnterAsync("Hero").ConfigureAwait(false);
        var id = player.SelectedCharacter!.Id;
        var log = this.Servers.TakeLog();
        Assert.That(log, Has.Length.EqualTo(2));
        Assert.That(log[0], Is.EqualTo($"PlayerEnteredGameAsync 3 {id} Hero"));
        var name = player.SelectedCharacter.CharacterClass!.Name.ValueInNeutralLanguage;
        Assert.That(log[1], Does.StartWith("GameEventAsync PlayerEnteredGameEvent").And.Contain("ServerId = 3").And.Contain($"CharacterName = Hero, CharacterClassName = {name}, Level = {(int)player.Attributes![Stats.Level]}"));
        player.GuildStatus = guildId == 0 ? null : new(guildId, GuildPosition.GuildMaster);
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(this.Servers.TakeLog(), Is.EqualTo(new[] { $"PlayerLeftGameAsync 3 {id} Hero {guildId}" }));
    }

    /// <summary>Who leaves while the servers are just told of the entry is reported as gone after that.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeavingDuringEntryAsync()
    {
        Task? leaving = null;
        this.Servers.Answers[nameof(IEventPublisher.PlayerEnteredGameAsync)] = _ =>
        {
            var player = this.Context.GetPlayerByCharacterName("Hero")!;
            player.GuildStatus = new(4, GuildPosition.NormalMember);
            leaving = player.DisconnectAsync().AsTask();
            Assert.That(leaving.Wait(Limit), Is.True);
            Assert.That(this.Servers.Log, Has.Count.EqualTo(1));
            return null;
        };
        await this.EnterAsync("Hero").ConfigureAwait(false);
        Assert.That(leaving?.IsCompletedSuccessfully, Is.True);
        Assert.That(this.Servers.TakeLog().Select(x => x.Split(' ')[0] + x.Split(' ')[^1]), Is.EqualTo(new[] { "PlayerEnteredGameAsyncHero", "GameEventAsync}", "PlayerLeftGameAsync4" }));
    }

    /// <summary>Of the servers which share a map, it's the running one with the lowest number; never the own one.</summary>
    /// <param name="states">The states of the servers 0 to 3.</param>
    /// <param name="hosts">Which of them have the map.</param>
    /// <param name="requester">The number of the server which looks for it.</param>
    /// <param name="expected">The number of the expected server.</param>
    /// <returns>The task.</returns>
    [TestCase("SSSS", "0110", 0, 1, Description = "VP-ROOT-LOC-01")]
    [TestCase("SSSS", "0110", 1, 2)]
    [TestCase("SXSS", "0111", 0, 2)]
    [TestCase("SXXS", "0110", 0, null)]
    [TestCase("SSSS", "1000", 0, null)]
    public async Task SharedMapAsync(string states, string hosts, byte requester, int? expected)
    {
        var servers = new Dictionary<int, IGameServer>();
        var contexts = new List<GameServerContext>();
        var locator = new InProcessMapHostLocator(servers);
        foreach (var i in new byte[] { 2, 0, 3, 1 })
        {
            var definition = this.CreateDefinition(i);
            if (hosts[i] == '0')
            {
                definition.ServerConfiguration!.Maps.Remove(this.World.Configuration.Maps.Single(x => x.Number == 1));
            }

            var context = this.CreateContext(definition, locator);
            contexts.Add(context);
            servers.Add(i, FakeServer.Create(context, states[i] == 'S' ? ServerState.Started : ServerState.Stopped));
        }

        var own = contexts.Single(x => x.Id == requester);
        var host = await locator.LocateAsync(own, 1).ConfigureAwait(false);
        Assert.That(host?.ServerId, Is.EqualTo(expected));
        Assert.That(host?.Map, Is.SameAs(expected is null ? null : await contexts.Single(x => x.Id == expected).GetOwnMapAsync(1).ConfigureAwait(false)));
        foreach (var context in contexts)
        {
            await context.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>A player goes to the map of another server and stays a player of the own one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VisitAsync()
    {
        var servers = new Dictionary<int, IGameServer>();
        await using var other = this.CreateContext(this.CreateDefinition(9));
        servers.Add(9, FakeServer.Create(other, ServerState.Started));
        var definition = this.CreateDefinition(3);
        var shared = this.World.Configuration.Maps.Single(x => x.Number == 1);
        definition.ServerConfiguration!.Maps.Remove(shared);
        this.Game = this.CreateContext(definition, new InProcessMapHostLocator(servers));
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = shared, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6 }).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(await other.GetOwnMapAsync(1).ConfigureAwait(false)));
        Assert.That((player.GameContext, player.Position), Is.EqualTo((this.Game, new Point(5, 6))));
        servers.Clear();
        Assert.That(await player.WarpToAsync(new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = shared }).ConfigureAwait(false), Is.False);
    }

    /// <summary>The safe map of the dead can be the one of another server, and so can the map of a gate which is selected for them.</summary>
    /// <param name="isGate">Whether a plug-in selects a gate.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ReturnToSharedMapAsync(bool isGate)
    {
        var servers = new Dictionary<int, IGameServer>();
        await using var other = this.CreateContext(this.CreateDefinition(9));
        servers.Add(9, FakeServer.Create(other, ServerState.Started));
        var definition = this.CreateDefinition(3);
        var shared = this.World.SecondMap.Definition;
        definition.ServerConfiguration!.Maps.Remove(shared);
        this.Game = this.CreateContext(definition, new InProcessMapHostLocator(servers));
        var gate = new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = shared, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6, IsSpawnGate = true };
        if (isGate)
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerSpawnGateSelectionPlugIn>(new GateSelection(gate));
        }
        else
        {
            shared.ExitGates.Add(gate);
            this.World.FirstMap.Definition.SafezoneMap = shared;
        }

        var player = await this.EnterAsync().ConfigureAwait(false);
        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        this.World.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        var map = await other.GetOwnMapAsync(1).ConfigureAwait(false);
        Assert.That(() => player.CurrentMap, Is.SameAs(map).After(2000, 5));
        Assert.That(player.Position, Is.EqualTo(new Point(5, 6)));
    }

    /// <summary>The first map, whose number is 0, can be shared, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FirstMapIsSharedAsync()
    {
        var servers = new Dictionary<int, IGameServer>();
        await using var other = this.CreateContext(this.CreateDefinition(9));
        servers.Add(9, FakeServer.Create(other, ServerState.Started));
        var definition = this.CreateDefinition(3);
        definition.ServerConfiguration!.Maps.Remove(this.World.FirstMap.Definition);
        this.Game = this.CreateContext(definition, new InProcessMapHostLocator(servers));
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(await other.GetOwnMapAsync(0).ConfigureAwait(false)));
    }

    [Guid("0B6F7C52-3C1B-4B0E-9C55-6C1F7E0A9D31")]
    [PlugIn]
    private sealed class GateSelection(ExitGate gate) : IPlayerSpawnGateSelectionPlugIn
    {
        public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
        {
            args.Gate = gate;
            return default;
        }
    }
}
