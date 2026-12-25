// <copyright file="ArenaBattleRulesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>Nobody leaves an Arena battle by a gate, a ranked duel never vanishes without a word, and no kill makes a murderer.</summary>
[TestFixture]
public sealed class ArenaBattleRulesTest
{
    private const short OtherMap = 1;

    /// <summary>In the Arena a gate to another map is closed; one within the map, and every gate of the other seasons, stays open.</summary>
    /// <param name="arena">Whether the program is the Arena.</param>
    /// <param name="otherMap">Whether the gate leads to another map.</param>
    /// <param name="passes">Whether the player gets through.</param>
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    [TestCase(false, true, true)]
    public async Task GatesToOtherMapsAreClosedInTheArenaAsync(bool arena, bool otherMap, bool passes)
    {
        ArenaRules.ActiveForTests.Value = arena;
        var (context, players) = await CreateAsync(1).ConfigureAwait(false);
        var player = players[0];
        player.Position = new Point(100, 100);
        var home = player.CurrentMap!.Definition;
        var target = otherMap ? context.Configuration.Maps.First(m => m.Number == OtherMap) : home;
        var gate = new BasicModel.EnterGate { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, TargetGate = new BasicModel.ExitGate { Map = target, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 } };
        home.EnterGates.Add(gate);

        await new WarpGateAction().EnterGateAsync(player, gate).ConfigureAwait(false);

        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!);
        view.Verify(p => p.MapChangeAsync(), passes ? Times.Once : Times.Never);
        view.Verify(p => p.MapChangeFailedAsync(), passes ? Times.Never : Times.Once);
    }

    /// <summary>Whoever is on another map during the survival match is out, so nobody waits there until the others have fallen.</summary>
    [Test]
    public async Task WhoLeavesTheFieldIsOutAsync()
    {
        var (royale, context, players) = await StartRoyaleAsync().ConfigureAwait(false);
        foreach (var player in players)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        await MoveToOtherMapAsync(context, players[1]).ConfigureAwait(false);
        await royale.TickAsync(context, new ArenaTeams(), new ArenaDuels(null), NullLogger.Instance).ConfigureAwait(false);

        Assert.That(royale.IsAlive(players[1]), Is.False);
        Assert.That(royale.IsAlive(players[0]) && royale.IsAlive(players[2]), Is.True, "who is on the field stays in");
        Assert.That(MessagesOf(players[1]), Has.Some.Contains("left the field"));
    }

    /// <summary>A client which still loads the field has time for it, but not without end.</summary>
    /// <param name="limitIsOver">Whether the time to load is over.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LoadingTheFieldTakesNotForeverAsync(bool limitIsOver)
    {
        var (royale, context, players) = await StartRoyaleAsync().ConfigureAwait(false);
        await players[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assume.That(players[1].CurrentMap, Is.Null);
        if (limitIsOver)
        {
            royale.LoadingLimit = TimeSpan.Zero;
        }

        await royale.TickAsync(context, new ArenaTeams(), new ArenaDuels(null), NullLogger.Instance).ConfigureAwait(false);

        Assert.That(royale.IsAlive(players[0]), Is.True);
        Assert.That(royale.IsAlive(players[1]), Is.EqualTo(!limitIsOver));
    }

    /// <summary>A fighter of a team battle who is on another map comes back to the team's gate; the others stay where they are.</summary>
    [Test]
    public async Task ATeamFighterIsBroughtBackAsync()
    {
        var (context, players) = await CreateAsync(2).ConfigureAwait(false);
        var teams = new ArenaTeams(new ArenaConfiguration { TeamSize = 1, TeamMinSize = 1, TeamMapNumber = 0 });
        players.ForEach(p => teams.Join(p));
        var duels = new ArenaDuels(null);
        await teams.TickAsync(context, duels, NullLogger.Instance).ConfigureAwait(false);
        Assume.That(teams.BattleRunning, Is.True);
        foreach (var player in players)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        await MoveToOtherMapAsync(context, players[0]).ConfigureAwait(false);
        await teams.TickAsync(context, duels, NullLogger.Instance).ConfigureAwait(false);
        await players[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(players[0].CurrentMap?.Definition.Number, Is.Zero);
        Mock.Get(players[0].ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!).Verify(p => p.MapChangeAsync(), Times.Exactly(2));
        Mock.Get(players[1].ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!).Verify(p => p.MapChangeAsync(), Times.Once);
    }

    /// <summary>The same in a guild battle.</summary>
    [Test]
    public async Task AGuildFighterIsBroughtBackAsync()
    {
        var (context, players) = await CreateAsync(2).ConfigureAwait(false);
        var guilds = players.ToDictionary(p => p.Account!.LoginName, p => (Guid.NewGuid(), p.Name));
        var war = new ArenaGuildWar(new ArenaConfiguration { GuildWarMinMembers = 1, TeamMapNumber = 0 }, ArenaStore.Open(null)) { GuildOf = login => guilds[login] };
        var (teams, royale, duels) = (new ArenaTeams(), new ArenaRoyale(), new ArenaDuels(null));
        war.ForceStart(TimeSpan.FromMinutes(1), DateTime.UtcNow);
        players.ForEach(p => war.Join(p));
        war.ForceStart(TimeSpan.FromSeconds(-1), DateTime.UtcNow); // due now; the sign-ups stay
        await war.TickAsync(context, teams, royale, duels, NullLogger.Instance).ConfigureAwait(false);
        await war.TickAsync(context, teams, royale, duels, NullLogger.Instance).ConfigureAwait(false);
        Assume.That(war.Running, Is.True);
        foreach (var player in players)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        await MoveToOtherMapAsync(context, players[0]).ConfigureAwait(false);
        await war.TickAsync(context, teams, royale, duels, NullLogger.Instance).ConfigureAwait(false);
        await players[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(players[0].CurrentMap?.Definition.Number, Is.Zero);
    }

    /// <summary>When one player can't duel, both get the reason and the other one keeps the place in the queue.</summary>
    /// <param name="murderer">Whether the player is a murderer; otherwise an NPC window is open.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ADuelWhichCantStartGivesTheReasonAsync(bool murderer)
    {
        var (context, players) = await CreateAsync(2).ConfigureAwait(false);
        AddDuelArea(context);
        var (blocked, able) = (players[0], players[1]);
        if (murderer)
        {
            blocked.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
        }
        else
        {
            blocked.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), new BasicModel.MonsterDefinition(), blocked.CurrentMap!);
        }

        var duels = new ArenaDuels(null);
        players.ForEach(p => duels.Join(p));
        await duels.MatchAsync(NullLogger.Instance).ConfigureAwait(false);

        Assert.That(duels.IsQueued(able), Is.True, "who can duel waits on");
        Assert.That(duels.IsQueued(blocked), Is.False);
        Assert.That(players.All(p => p.DuelRoom is null), Is.True);
        var reason = murderer ? "a murderer" : "talking to an NPC";
        Assert.That(MessagesOf(blocked), Has.Some.Contains($"because you were {reason}"));
        Assert.That(MessagesOf(able), Has.Some.Contains($"{blocked.Name} was {reason}"));
    }

    /// <summary>When the duel can't start through no fault of the players, both are told and it isn't tried again without end.</summary>
    [Test]
    public async Task ADuelWithoutAnAreaTellsBothAsync()
    {
        var (context, players) = await CreateAsync(2).ConfigureAwait(false);
        AddDuelArea(context);
        context.Configuration.DuelConfiguration!.DuelAreas.First().FirstPlayerGate = null;
        var duels = new ArenaDuels(null);
        players.ForEach(p => duels.Join(p));

        await duels.MatchAsync(NullLogger.Instance).ConfigureAwait(false);

        Assert.That(duels.Waiting, Is.Zero);
        Assert.That(players.Select(MessagesOf), Has.All.Some.Contains("couldn't be started"));
    }

    /// <summary>Two able players still get their duel.</summary>
    [Test]
    public async Task AblePlayersDuelAsync()
    {
        var (context, players) = await CreateAsync(2).ConfigureAwait(false);
        AddDuelArea(context);
        var duels = new ArenaDuels(null);
        players.ForEach(p => duels.Join(p));

        await duels.MatchAsync(NullLogger.Instance).ConfigureAwait(false);

        Assert.That(duels.Waiting, Is.Zero);
        Assert.That(players[0].DuelRoom, Is.Not.Null.And.SameAs(players[1].DuelRoom));
        Assert.That(players[0].DuelRoom!.State, Is.EqualTo(DuelState.DuelAccepted));
    }

    /// <summary>No kill in the Arena makes a murderer, also outside the battles; the other seasons keep their rule.</summary>
    /// <param name="arena">Whether the program is the Arena.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NoKillInTheArenaMakesAMurdererAsync(bool arena)
    {
        ArenaRules.ActiveForTests.Value = arena;
        var (_, players) = await CreateAsync(2).ConfigureAwait(false);
        var arguments = new PlayerKillPenaltyExemptionArgs();

        new ArenaTeamRulesPlugIn().CheckExemption(players[0], players[1], arguments);

        Assert.That(arguments.IsExempted, Is.EqualTo(arena));
    }

    /// <summary>Stored gear equal to the first defaults is replaced when it's loaded; gear which the host changed stays.</summary>
    [Test]
    public void OnlyTheFirstDefaultGearIsReplaced()
    {
        // The Summoner's first default: a second class staff and the Elf's set.
        ArenaTemplateItem Item(byte slot, byte group, short number, byte level = 9) =>
            new() { Slot = slot, Group = group, Number = number, Level = level, Luck = true, Skill = slot == 0, OptionLevel = 2 };
        List<ArenaTemplateItem> First(byte level = 9) =>
            [Item(0, 5, 18), Item(2, 7, 24), Item(3, 8, 24, level), Item(4, 9, 24), Item(5, 10, 24), Item(6, 11, 24)];
        var stored = new ArenaConfiguration();
        var summoner = stored.Templates.Single(t => t.ClassFamily == 5);
        var expected = summoner.Items.Select(i => (i.Slot, i.Group, i.Number)).ToList();

        var points = (summoner.Strength, summoner.Energy);
        summoner.Items = First();
        (summoner.Strength, summoner.Energy) = (100, 1300);
        var replaced = JsonSerializer.Deserialize<ArenaConfiguration>(JsonSerializer.Serialize(stored))!;
        Assert.That(replaced.Templates.Single(t => t.ClassFamily == 5).Items.Select(i => (i.Slot, i.Group, i.Number)), Is.EqualTo(expected));
        Assert.That(replaced.Templates, Has.Count.EqualTo(7));
        var changed = replaced.Templates.Single(t => t.ClassFamily == 5);
        Assert.That((changed.Strength, changed.Energy), Is.EqualTo(points), "the new gear needs more strength");

        summoner.Strength = 101;
        var ownPoints = JsonSerializer.Deserialize<ArenaConfiguration>(JsonSerializer.Serialize(stored))!.Templates.Single(t => t.ClassFamily == 5);
        Assert.That((ownPoints.Strength, ownPoints.Energy), Is.EqualTo((101, 1300)), "points of the host stay");

        summoner.Items = First(level: 11);
        var kept = JsonSerializer.Deserialize<ArenaConfiguration>(JsonSerializer.Serialize(stored))!;
        Assert.That(kept.Templates.Single(t => t.ClassFamily == 5).Items.Select(i => i.Number), Is.EqualTo(new short[] { 18, 24, 24, 24, 24, 24 }));
    }

    private static IEnumerable<string> MessagesOf(Player player) =>
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IShowMessagePlugIn.ShowMessageAsync))
            .Select(i => (string)i.Arguments[0]).ToList();

    private static async ValueTask MoveToOtherMapAsync(IGameContext context, Player player)
    {
        player.CurrentMap = await context.GetMapAsync((ushort)OtherMap).ConfigureAwait(false);
        Assume.That(player.CurrentMap?.Definition.Number, Is.EqualTo(OtherMap));
    }

    private static void AddDuelArea(IGameContext context)
    {
        var map = context.Configuration.Maps.First(m => m.Number == OtherMap);
        ExitGate Gate(byte x) => new BasicModel.ExitGate { Map = map, X1 = x, X2 = x, Y1 = 100, Y2 = 100 };
        var configuration = new BasicModel.DuelConfiguration { EntranceFee = 1000, MaximumSpectatorsPerDuelRoom = 10, Exit = Gate(10) };
        configuration.DuelAreas.Add(new BasicModel.DuelArea { Index = 0, FirstPlayerGate = Gate(100), SecondPlayerGate = Gate(110), SpectatorsGate = Gate(120) });
        context.Configuration.DuelConfiguration = configuration;
        ((GameContext)context).DuelRoomManager = new DuelRoomManager(configuration);
    }

    private static async ValueTask<(ArenaRoyale Royale, IGameContext Context, List<Player> Players)> StartRoyaleAsync()
    {
        var (context, players) = await CreateAsync(4).ConfigureAwait(false);
        var royale = new ArenaRoyale(new ArenaConfiguration { RoyaleMinPlayers = 3, RoyaleTimes = string.Empty, RoyaleMapNumber = 0 });
        royale.ForceStart(TimeSpan.FromMinutes(1), DateTime.UtcNow);
        players.ForEach(p => royale.Join(p));
        royale.ForceStart(TimeSpan.FromSeconds(-1), DateTime.UtcNow);
        await royale.TickAsync(context, new ArenaTeams(), new ArenaDuels(null), NullLogger.Instance).ConfigureAwait(false);
        Assume.That(royale.Running, Is.True);
        return (royale, context, players);
    }

    private static async ValueTask<(IGameContext Context, List<Player> Players)> CreateAsync(int count)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.Maps.Add(new BasicModel.GameMapDefinition { Number = OtherMap, TerrainData = new byte[ushort.MaxValue + 3] });
        var players = new List<Player>();
        for (var i = 0; i < count; i++)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            player.Account = new BasicModel.Account { LoginName = $"battle{i}", VaultPassword = string.Empty };
            player.SelectedCharacter!.Name = $"Battler{i}";
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            player.IsAlive = true;
            players.Add(player);
        }

        return (context, players);
    }
}
