// <copyright file="DuelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Duels;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Trades;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the duel of two players.</summary>
[TestFixture]
internal class DuelTests
{
    private const int Fee = 300;

    private readonly List<(Player Player, PlayerViews Views)> _all = [];
    private readonly DuelActions _actions = new();
    private TestDuelRules _rules = null!;
    private PlayerWorld _world = null!;
    private Model.DuelConfiguration _settings = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new() { DuelRules = this._rules = new() };
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.Configuration.DuelConfiguration = this._settings = new()
        {
            Id = Guid.NewGuid(),
            MaximumScore = 3,
            EntranceFee = Fee,
            MinimumCharacterLevel = 30,
            MaximumSpectatorsPerDuelRoom = 1,
            Exit = PlayerWorld.Gate(this._world.FirstMap, 20, 20, 20, 20),
        };
        foreach (var index in new short[] { 1, 0 })
        {
            var y = (byte)(100 + index);
            this._settings.DuelAreas.Add(new Model.DuelArea
            {
                Id = Guid.NewGuid(),
                Index = index,
                FirstPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 100, y, 100, y),
                SecondPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 102, y, 102, y),
                SpectatorsGate = PlayerWorld.Gate(this._world.SecondMap, 104, y, 104, y),
            });
        }

        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, UpdateDuelScorePlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IObjectRemovedFromMapPlugIn, EndDuelWhenLeavingDuelMapPlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IPlayerSpawnGateSelectionPlugIn, DuelSpawnGatePlugIn>();
        foreach (var map in new[] { this._world.FirstMap, this._world.SecondMap })
        {
            map.ObjectRemoved += e => this._world.PlugInManager.GetPlugInPoint<IObjectRemovedFromMapPlugIn>()?.ObjectRemovedFromMapAsync(map, e.Item) ?? default;
        }
        this._all.Clear();
        foreach (var name in new[] { "A", "B", "C", "D", "E" })
        {
            var character = this._world.Character();
            character.Name = name;
            character.Inventory!.Money = 500;
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 30) { Id = Guid.NewGuid() });
            this._all.Add(await this._world.EnterAsync(character).ConfigureAwait(false));
        }
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.Rooms.All(x => x is null)).ConfigureAwait(false);
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The other player is asked, and a room is reserved.</summary>
    [Test]
    public async Task RequestAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        Assert.That((room.State, room.Index, room.Requester, room.Opponent, this[1].DuelRoom), Is.EqualTo((DuelState.DuelRequested, 0, this[0], this[1], room)));
        await this.AssertViewsAsync(1, "duel with A?").ConfigureAwait(false);
        await this._actions.HandleDuelRequestAsync(this[0], this[2]).ConfigureAwait(false);
        await this.AssertViewsAsync(0, "You are already in a duel.").ConfigureAwait(false);
        await this._actions.HandleDuelRequestAsync(this[2], this[1]).ConfigureAwait(false);
        await this.AssertViewsAsync(2, "The other player is already in a duel.").ConfigureAwait(false);
    }

    /// <summary>Who may not fight each other isn't asked.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">What the one who asks sees.</param>
    [TestCase("self", null)]
    [TestCase("other map", "DuelRequestMustBeOnSameMap")]
    [TestCase("own state", "NoDuelWhileBeingPlayerKiller")]
    [TestCase("other state", "NoDuelWithPlayerKiller")]
    [TestCase("self-defense", "NoDuelDuringSelfDefense")]
    [TestCase("dialog", "NoDuelWithOpenedNpcDialog")]
    [TestCase("busy", "NoDuelWithWrongState")]
    [TestCase("level", "duel FailedByTooLowLevel B")]
    [TestCase("money", "duel FailedByNotEnoughMoney B")]
    [TestCase("rooms", "duel FailedByNoFreeRoom B")]
    [TestCase("bot", "duel Refused B")]
    [TestCase("offline", "duel Refused B")]
    [TestCase("closed", "B wants no questions of A.")]
    [TestCase("own closed", "")]
    [TestCase("own event", "NoDuelDuringMiniGame")]
    [TestCase("other event", "")]
    [TestCase("own battle", "in a battle.")]
    [TestCase("other battle", "in a battle.")]
    [TestCase("first stage", "")]
    [TestCase("exact money", "")]
    public async Task ConditionsAsync(string reason, string? expected)
    {
        var target = this[1];
        switch (reason)
        {
            case "self":
                target = this[0];
                break;
            case "other map":
                await target.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false);
                await target.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "own state":
                this[0].SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
                break;
            case "other state":
                target.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
                break;
            case "first stage":
                target.SelectedCharacter!.State = this[0].SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
                break;
            case "self-defense":
                await this[2].TakeHitAsync(Hit(1), target).ConfigureAwait(false);
                break;
            case "dialog":
                await target.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
                break;
            case "busy":
                await target.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                break;
            case "level":
                target.Attributes![Stats.Level] = 29;
                break;
            case "money":
                target.TryRemoveMoney(201);
                break;
            case "exact money":
                target.TryRemoveMoney(200);
                break;
            case "bot":
                target.Account!.IsBot = true;
                break;
            case "offline":
                this._rules.Unattended.Add(target);
                break;
            case "closed":
                this._rules.Closed.Add(target);
                break;
            case "own closed":
                this._rules.Closed.Add(this[0]);
                break;
            case "own event":
                this._rules.InMiniGame.Add(this[0]);
                break;
            case "other event":
                this._rules.InMiniGame.Add(target);
                break;
            case "own battle":
                this._rules.InBattle.Add(this[0]);
                break;
            case "other battle":
                this._rules.InBattle.Add(target);
                break;
            case "rooms":
                await this._actions.HandleDuelRequestAsync(this[2], this[3]).ConfigureAwait(false);
                this._settings.DuelAreas.Remove(this._settings.DuelAreas.First());
                break;
        }

        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleDuelRequestAsync(this[0], target).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom is not null && target.DuelRoom is not null, Is.EqualTo(expected is ""));
        if (expected is { Length: > 0 })
        {
            var text = expected.Contains(' ', StringComparison.Ordinal) ? expected : (string)typeof(PlayerMessage).GetProperty(expected)!.GetValue(null)!;
            await this.AssertViewsAsync(0, text).ConfigureAwait(false);
        }
    }

    /// <summary>After a no the room is free again.</summary>
    [Test]
    public async Task RefuseAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[0], this[1], true).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[2], this[0], true).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[0], this[0], true).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[1], true).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom!.State, Is.EqualTo(DuelState.DuelRequested));
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], false).ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel Refused B").ConfigureAwait(false);
        Assert.That((this[0].DuelRoom, this[1].DuelRoom, this[0].Money), Is.EqualTo(((DuelRoom?)null, (DuelRoom?)null, 500)));
        Assert.That(this._world.DuelRoomManager.Rooms, Is.All.Null);
    }

    /// <summary>The conditions are checked again at the answer. Nobody pays if they aren't met any more.</summary>
    [Test]
    public async Task ConditionsAtTheAnswerAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        this[0].Attributes![Stats.Level] = 29;
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel FailedByTooLowLevel B").ConfigureAwait(false);
        Assert.That((this[0].DuelRoom, this[1].DuelRoom, this[0].Money, this[1].Money), Is.EqualTo(((DuelRoom?)null, (DuelRoom?)null, 500, 500)));
    }

    /// <summary>If one of both can't pay any more, nobody pays.</summary>
    /// <param name="who">Who can't pay.</param>
    [Test]
    public async Task NoMoneyAsync([Values(0, 1)] int who)
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        this[who].TryRemoveMoney(400);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        Assert.That((this[who].Money, this[1 - who].Money, room.State), Is.EqualTo((100, 500, DuelState.DuelStartFailed)));
        Assert.That(this[0].DuelRoom ?? this[1].DuelRoom, Is.Null);
    }

    /// <summary>Both pay and go to the area. After five seconds the fight begins.</summary>
    [Test]
    public async Task StartAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await this.ArriveAsync(0).ConfigureAwait(false);
        await this.ArriveAsync(1).ConfigureAwait(false);
        Assert.That((this[0].Money, this[1].Money, room.State), Is.EqualTo((200, 200, DuelState.DuelAccepted)));
        Assert.That((this[0].CurrentMap, this[0].Position, this[1].Position), Is.EqualTo((this._world.SecondMap, new Point(100, 100), new Point(102, 100))));
        Assert.That(this[0].GetDuelOpponent(), Is.Null);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(room.State, Is.EqualTo(DuelState.DuelAccepted));
            await this.AdvanceAsync().ConfigureAwait(false);
        }

        Assert.That(() => room.State, Is.EqualTo(DuelState.DuelStarted).After(2000, 5));
        Assert.That((this[0].GetDuelOpponent(), this[1].GetDuelOpponent()), Is.EqualTo((this[1], this[0])));
        await this.AssertViewsAsync(
            1,
            ["duel Success A", "duel room 0", .. Enumerable.Range(1, 5).Reverse().Select(x => $"The duel begins in {x} seconds."), "duel 0:0"]).ConfigureAwait(false);
        var before = this._all[0].Views.DuelHealthUpdates;
        await this.AdvanceAsync().ConfigureAwait(false);
        Assert.That(() => this._all[0].Views.DuelHealthUpdates, Is.GreaterThan(before).After(2000, 5));
    }

    /// <summary>Nobody leaves a running duel by a warp, neither by the list nor by a gate, and nobody pays for the try.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">The text for the player.</param>
    [TestCase("en", "You can't warp during a duel.")]
    [TestCase("vi", "Bạn không thể dịch chuyển khi đang đấu tay đôi.")]
    public async Task WarpAsync(string culture, string text)
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        var target = PlayerWorld.Gate(this._world.FirstMap, 5, 5, 5, 5);
        var gate = new Model.EnterGate { Id = Guid.NewGuid(), X1 = 100, Y1 = 100, X2 = 100, Y2 = 100, TargetGate = target };
        this._world.SecondMap.Definition.EnterGates.Add(gate);
        PlayerMessage.Culture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            await new WarpAction().WarpToAsync(this[0], new Model.WarpInfo { Id = Guid.NewGuid(), Costs = 5, Gate = target }).ConfigureAwait(false);
            await new WarpGateAction().EnterGateAsync(this[0], gate).ConfigureAwait(false);
        }
        finally
        {
            PlayerMessage.Culture = null;
        }

        Assert.That(this._all[0].Views.TakeLog().Where(x => x.StartsWith("BlueNormal", StringComparison.Ordinal)), Is.EqualTo(new[] { $"BlueNormal: {text}", $"BlueNormal: {text}" }));
        Assert.That((this[0].CurrentMap, this[0].Money, room.State), Is.EqualTo((this._world.SecondMap, 200, DuelState.DuelStarted)));
    }

    /// <summary>Kills count, also the last one, without any penalty. After ten seconds both leave.</summary>
    [Test]
    public async Task WinAsync()
    {
        var state = this[0].SelectedCharacter!.State;
        var room = await this.FightAsync().ConfigureAwait(false);
        await this.KillAsync(0, 1).ConfigureAwait(false);
        Assert.That(this[1].Position, Is.EqualTo(new Point(102, 100)));
        await this.KillAsync(1, 0).ConfigureAwait(false);
        Assert.That(this[0].Position, Is.EqualTo(new Point(100, 100)));
        await this.KillAsync(0, 1).ConfigureAwait(false);
        Assert.That((room.State, room.Score.Requester, room.Score.Opponent), Is.EqualTo((DuelState.DuelStarted, 2, 1)));
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this.KillAsync(0, 1).ConfigureAwait(false);
        Assert.That((room.State, room.Score.Requester), Is.EqualTo((DuelState.DuelFinished, 3)));
        await this.AssertViewsAsync(0, "duel 3:1", "duel A beats B").ConfigureAwait(false);
        Assert.That((this[0].SelectedCharacter!.State, this[0].SelectedCharacter!.PlayerKillCount), Is.EqualTo((state, 0)));
        Assert.That((this[0].DuelRoom, this[0].GetDuelOpponent()), Is.EqualTo((room, (Player?)null)));
        await this.AdvanceUntilAsync(() => this[0].DuelRoom is null && this[1].DuelRoom is null).ConfigureAwait(false);
        await this.AssertExitAsync(0).ConfigureAwait(false);
        await this.AssertExitAsync(1).ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel ended").ConfigureAwait(false);
        Assert.That((this[0].Money, this[1].Money), Is.EqualTo((200, 200)));
    }

    /// <summary>Only kills during the fight count. Afterwards they still have no penalty.</summary>
    [Test]
    public async Task KillsAroundTheFightAsync()
    {
        var plugIn = new UpdateDuelScorePlugIn();
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(this[1], this[0]).ConfigureAwait(false);
        var room = await this.BeginAsync().ConfigureAwait(false);
        Assert.That((room.Score.Requester, room.Score.Opponent), Is.EqualTo((0, 0)));
        for (var i = 0; i < 3; i++)
        {
            await this.KillAsync(0, 1).ConfigureAwait(false);
        }

        var (state, kills) = (this[0].SelectedCharacter!.State, this[0].SelectedCharacter!.PlayerKillCount);
        await this.AdvanceUntilAsync(() => this[1].IsAlive && this[1].CurrentMap is not null).ConfigureAwait(false);
        Assert.That((this[1].DuelRoom, room.State), Is.EqualTo((room, DuelState.DuelFinished)));
        await this[1].TakeHitAsync(Hit(500), this[0]).ConfigureAwait(false);
        Assert.That(() => this[1].IsAlive, Is.False.After(2000, 5));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((room.Score.Requester, this[0].SelectedCharacter!.State, this[0].SelectedCharacter!.PlayerKillCount), Is.EqualTo((3, state, kills)));
    }

    /// <summary>What a summoned monster kills counts for its owner.</summary>
    [Test]
    public async Task KilledBySummonAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await new UpdateDuelScorePlugIn().AttackableGotKilledAsync(this[0], new TestCombatant(CombatantKind.SummonedMonster) { Owner = this[1] }).ConfigureAwait(false);
        Assert.That((room.Score.Requester, room.Score.Opponent), Is.EqualTo((0, 1)));
    }

    /// <summary>Both see at once what they have paid.</summary>
    [Test]
    public async Task FeeIsShownAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        foreach (var (_, views) in this._all.Take(2))
        {
            Assert.That(views.TakeLog(), Has.One.EqualTo("money 200"));
        }
    }

    /// <summary>If somebody gives up before the fight, nothing is counted down any more, and no timer is left.</summary>
    [Test]
    public async Task EndsDuringTheCountdownAsync()
    {
        var timers = this._world.Clock.RunningDelays;
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await this.ArriveAsync(0).ConfigureAwait(false);
        await this.ArriveAsync(1).ConfigureAwait(false);
        await this.AdvanceAsync().ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[0]).ConfigureAwait(false);
        Assert.That(() => this._world.Clock.RunningDelays, Is.EqualTo(timers).After(2000, 5));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._all[1].Views.TakeLog(), Has.None.Contains("begins"));
        await this.AssertExitAsync(1).ConfigureAwait(false);
    }

    /// <summary>A question isn't answered by going away from the map of the areas.</summary>
    [Test]
    public async Task RequestOnTheMapOfTheAreasAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await new EndDuelWhenLeavingDuelMapPlugIn().ObjectRemovedFromMapAsync(this._world.SecondMap, this[0]).ConfigureAwait(false);
        Assert.That((this[0].DuelRoom?.State, this[1].DuelRoom), Is.EqualTo(((DuelState?)DuelState.DuelRequested, this[0].DuelRoom)));
    }

    /// <summary>Only the two who fight return to a gate of the area.</summary>
    [Test]
    public async Task SpawnGateAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this[2].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var gates = new List<ExitGate?>();
        for (var i = 0; i < 4; i++)
        {
            var args = new SpawnGateSelectionArgs();
            await new DuelSpawnGatePlugIn().SelectSpawnGateAsync(this[i], args).ConfigureAwait(false);
            gates.Add(args.Gate);
        }

        Assert.That(this[2].DuelRoom, Is.EqualTo(room));
        Assert.That(gates, Is.EqualTo(new[] { room.Area.FirstPlayerGate, room.Area.SecondPlayerGate, null, null }));
    }

    /// <summary>The end is shown for ten seconds.</summary>
    [Test]
    public async Task TenSecondsAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[1]).ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel A beats B").ConfigureAwait(false);
        Assert.That(this._world.Clock.RunningDelays, Is.GreaterThan(0).After(2000, 5));
        this._world.Clock.Advance(9_999);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom, Is.EqualTo(room));
        this._world.Clock.Advance(1);
        Assert.That(() => this[0].DuelRoom, Is.Null.After(2000, 5));
    }

    /// <summary>Whoever goes away loses.</summary>
    /// <param name="how">How the player goes.</param>
    [TestCase("stop")]
    [TestCase("warp")]
    [TestCase("disconnect")]
    [TestCase("selection")]
    public async Task GoAwayAsync(string how)
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        var character = this[0].SelectedCharacter!;
        await (how switch
        {
            "stop" => this._actions.HandleStopDuelRequestAsync(this[0]),
            "warp" => this.WarpAwayAsync(this[0]),
            "disconnect" => this[0].DisconnectAsync(),
            _ => this[0].RemoveFromGameAsync(),
        }).ConfigureAwait(false);
        Assert.That(() => room.State, Is.EqualTo(DuelState.DuelFinished).After(2000, 5));
        await this.AssertViewsAsync(1, "duel B beats A").ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[1].DuelRoom is null).ConfigureAwait(false);
        await this.AssertExitAsync(1).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom, Is.Null.After(2000, 5));
        if (how is "disconnect" or "selection")
        {
            Assert.That((character.CurrentMap, character.PositionX, character.PositionY), Is.EqualTo((this._world.FirstMap.Definition, (byte)20, (byte)20)));
        }
        else if (how is "warp")
        {
            Assert.That(this[0].Position, Is.EqualTo(new Point(30, 30)));
        }
    }

    /// <summary>Before the fight nobody wins.</summary>
    /// <param name="isAccepted">Whether the duel was accepted already.</param>
    [Test]
    public async Task CancelAsync([Values] bool isAccepted)
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        if (isAccepted)
        {
            await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        }

        await this.TakeViewsAsync().ConfigureAwait(false);
        await this[0].DisconnectAsync().ConfigureAwait(false);
        Assert.That(room.State, Is.EqualTo(DuelState.DuelCancelled));
        Assert.That(() => this[1].DuelRoom, Is.Null.After(2000, 5));
        await this.AssertViewsAsync(1, isAccepted ? "duel ended" : "duel Refused A").ConfigureAwait(false);
        Assert.That(() => this._world.DuelRoomManager.Rooms, Is.All.Null.After(2000, 5));
    }

    /// <summary>Others can watch, if there is room for them.</summary>
    [Test]
    public async Task SpectatorsAsync()
    {
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        Assert.That(this[2].DuelRoom, Is.Null);
        var room = await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 1).ConfigureAwait(false);
        Assert.That(this[2].DuelRoom, Is.Null);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this[2].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this[2].DuelRoom, this[2].Position, room.Spectators.Single()), Is.EqualTo((room, new Point(104, 100), this[2])));
        await this.AssertViewsAsync(2, "duel room 0", "duel 0:0", "duel spectators C").ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel +C", "duel spectators C").ConfigureAwait(false);
        Assert.That(this[2].GetDuelOpponent(), Is.Null);
        Assert.That(() => this[2].IsInvisible, Is.True.After(2000, 5));
        await this._actions.HandleDuelChannelJoinRequestAsync(this[3], 0).ConfigureAwait(false);
        await this.AssertViewsAsync(3, "This duel already has the most spectators possible.").ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[2]).ConfigureAwait(false);
        Assert.That(room.State, Is.EqualTo(DuelState.DuelStarted));

        await this._actions.HandleDuelChannelQuitRequestAsync(this[0]).ConfigureAwait(false);
        await this._actions.HandleDuelChannelQuitRequestAsync(this[2]).ConfigureAwait(false);
        await this.AssertExitAsync(2).ConfigureAwait(false);
        Assert.That(() => this[2].IsInvisible, Is.False.After(2000, 5));
        Assert.That((this[2].DuelRoom, room.Spectators.Count, room.State), Is.EqualTo(((DuelRoom?)null, 0, DuelState.DuelStarted)));
        await this.AssertViewsAsync(2, "duel ended").ConfigureAwait(false);
        await this.AssertViewsAsync(0, "duel -C", "duel spectators ").ConfigureAwait(false);

        await this._actions.HandleDuelChannelJoinRequestAsync(this[3], 0).ConfigureAwait(false);
        await this[3].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[0]).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[3].DuelRoom is null).ConfigureAwait(false);
        await this.AssertExitAsync(3).ConfigureAwait(false);
        await this.AssertViewsAsync(3, "duel room 0", "duel 0:0", "duel spectators D", "duel B beats A", "duel ended").ConfigureAwait(false);
    }

    /// <summary>A spectator who goes away doesn't end the duel.</summary>
    /// <param name="isDisconnected">Whether the spectator disconnects.</param>
    [Test]
    public async Task SpectatorGoesAwayAsync([Values] bool isDisconnected)
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this[2].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await (isDisconnected ? this[2].DisconnectAsync() : this.WarpAwayAsync(this[2])).ConfigureAwait(false);
        Assert.That(() => room.Spectators, Is.Empty.After(2000, 5));
        Assert.That((this[2].DuelRoom, room.State), Is.EqualTo(((DuelRoom?)null, DuelState.DuelStarted)));
    }

    /// <summary>The damage between the two is smaller, and nobody has a right of self-defense.</summary>
    [Test]
    public async Task DamageAsync()
    {
        foreach (var (attribute, value) in new[] { (Stats.MinimumPhysBaseDmg, 20f), (Stats.MaximumPhysBaseDmg, 20f), (Stats.AttackRatePvp, 1000f), (Stats.AttackDamageIncrease, 1f), (Stats.DamageReceiveDecrement, 1f) })
        {
            this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }

        for (var i = 0; i < 2; i++)
        {
            var character = this[i].SelectedCharacter!;
            await this[i].DisposeAsync().ConfigureAwait(false);
            this._all[i] = await this._world.EnterAsync(character).ConfigureAwait(false);
        }

        var before = await this[0].AttackAsync(this[1]).ConfigureAwait(false);
        this._world.Clock.Advance(61_000);
        this[1].Heal(100);
        await this.FightAsync().ConfigureAwait(false);
        var hit = await this[0].AttackAsync(this[1]).ConfigureAwait(false);
        Assert.That(hit!.Value.Hit.HealthDamage, Is.EqualTo(before!.Value.Hit.HealthDamage * 6 / 10).And.GreaterThan(0));
        Assert.That(this._world.SelfDefense.CanArrangeDuel(this[0], this[1]), Is.True);
    }

    /// <summary>Many who ask, answer, stop and leave at the same time never leave a room or a player behind.</summary>
    /// <param name="seed">The seed.</param>
    [Test]
    public async Task ManyAtOnceAsync([Range(1, 10)] int seed)
    {
        this._settings.EntranceFee = 1;
        var random = new Random(seed);
        var seeds = this._all.Select(_ => random.Next()).ToArray();
        await Task.WhenAll(this._all.Select((x, i) => Task.Run(() => this.ActAsync(x.Player, new Random(seeds[i]))))).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        foreach (var (player, _) in this._all)
        {
            await this._actions.HandleStopDuelRequestAsync(player).ConfigureAwait(false);
            await this._actions.HandleDuelChannelQuitRequestAsync(player).ConfigureAwait(false);
        }

        await this.AdvanceUntilAsync(() => this._all.All(x => x.Player.DuelRoom is null)).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.Rooms.All(x => x is null)).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        foreach (var (player, _) in this._all)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(player.CurrentMap, Is.EqualTo(this._world.FirstMap));
        }
    }

    /// <summary>If the duel ends just before somebody goes to it, the player stays where it is, and can go on.</summary>
    /// <param name="isSpectator">Whether it's a spectator.</param>
    [Test]
    public async Task EndsOnTheWayAsync([Values] bool isSpectator)
    {
        var going = isSpectator ? 2 : 0;
        if (isSpectator)
        {
            await this.FightAsync().ConfigureAwait(false);
        }
        else
        {
            await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        }

        // The map comes late.
        var map = new TaskCompletionSource();
        this._world.BeforeMap = () => new(map.Task);
        var joining = isSpectator ? this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0) : this._actions.HandleDuelResponseAsync(this[1], this[0], true);
        await Task.Delay(50).ConfigureAwait(false);
        this._world.BeforeMap = null;
        await this._actions.HandleStopDuelRequestAsync(this[1]).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[going].DuelRoom is null).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        map.SetResult();
        await joining.ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this[going].CurrentMap, this[going].PlayerState.CurrentState), Is.EqualTo((this._world.FirstMap, PlayerState.EnteredWorld)));
        await this.WarpAwayAsync(this[going]).ConfigureAwait(false);
        Assert.That(this[going].Position, Is.EqualTo(new Point(30, 30)));
    }

    /// <summary>If the duel ends when somebody has just begun to go to it, the player stays where it is, and can go on.</summary>
    [Test]
    public async Task EndsWhenTheWayBeginsAsync()
    {
        await this.FightAsync().ConfigureAwait(false);
        this[2].PlayerState.StateChanged += (_, e) =>
        {
            for (var i = 0; i < 400 && e.Current == PlayerState.ChangingMap && this[2].DuelRoom is not null; i++)
            {
                _ = this._actions.HandleStopDuelRequestAsync(this[1]).AsTask();
                this._world.Clock.Advance(1000);
                Thread.Sleep(5);
            }
        };
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(this[2].DuelRoom, Is.Null);
        Assert.That((this[2].CurrentMap, this[2].PlayerState.CurrentState), Is.EqualTo((this._world.FirstMap, PlayerState.EnteredWorld)));
    }

    /// <summary>The next character of a player doesn't come from the area any more.</summary>
    [Test]
    public async Task NextCharacterAsync()
    {
        await this.FightAsync().ConfigureAwait(false);
        await this[0].RemoveFromGameAsync().ConfigureAwait(false);
        var next = this._world.Character();
        next.CurrentMap = this._world.SecondMap.Definition;
        await this[0].PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await this[0].EnterWorldAsync(next).ConfigureAwait(false), Is.True);
        await this[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this[0].CurrentMap, Is.EqualTo(this._world.SecondMap));
        await this[0].RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(next.CurrentMap, Is.EqualTo(this._world.SecondMap.Definition));
    }

    /// <summary>Whoever goes to the town while the result is shown, and dies there, returns to the area, and is brought to the exit in the end.</summary>
    [Test]
    public async Task DiesInTheTownAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this.WarpAwayAsync(this[0]).ConfigureAwait(false);
        Assert.That(() => room.State, Is.EqualTo(DuelState.DuelFinished).After(2000, 5));
        await this[0].TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].IsAlive && this[0].DuelRoom is null).ConfigureAwait(false);
        await this.AssertExitAsync(0).ConfigureAwait(false);
        Assert.That(this[0].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>Both are on the map of the area anyway. Who dies there while the duel is only a question isn't brought to the exit when the other one says no.</summary>
    [Test]
    public async Task DiesWhileOnlyAskedAsync()
    {
        var gate = PlayerWorld.Gate(this._world.SecondMap, 60, 60, 60, 60);
        gate.IsSpawnGate = true;
        this._world.SecondMap.Definition.ExitGates.Add(gate);
        foreach (var i in new[] { 0, 1 })
        {
            await this[i].WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 70, 70, 70, 70)).ConfigureAwait(false);
            await this[i].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom?.State, Is.EqualTo(DuelState.DuelRequested));
        await this[0].TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].IsAlive && this[0].CurrentMap is not null).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], false).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((this[0].CurrentMap, this[0].Position), Is.EqualTo((this._world.SecondMap, new Point(60, 60))));
    }

    /// <summary>The room is closed while the gate for the return from death is selected.</summary>
    [Test]
    public async Task EndsWhileTheDeadReturnsAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this.WarpAwayAsync(this[0]).ConfigureAwait(false);
        Assert.That(() => room.State, Is.EqualTo(DuelState.DuelFinished).After(2000, 5));
        var (gate, reached) = (new TaskCompletionSource(), new TaskCompletionSource());
        this._world.BeforeMap = () =>
        {
            reached.TrySetResult();
            return new(gate.Task);
        };
        await this[0].TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => reached.Task.IsCompleted).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].DuelRoom is null).ConfigureAwait(false);
        this._world.BeforeMap = null;
        gate.SetResult();
        await this.AssertExitAsync(0).ConfigureAwait(false);
    }

    /// <summary>If the exit is on the map of the area, nobody is brought back to it later.</summary>
    [Test]
    public async Task ExitOnTheSameMapAsync()
    {
        this._settings.Exit = PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20);
        await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[1]).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].DuelRoom is null).ConfigureAwait(false);
        Assert.That(() => this[0].Position, Is.EqualTo(new Point(20, 20)).After(2000, 5));
        await Task.Delay(30).ConfigureAwait(false);
        await this[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this[0].MoveAsync(new Point(60, 60)).ConfigureAwait(false);
        var stored = this[0].SelectedCharacter!;
        await this[0].DisconnectAsync().ConfigureAwait(false);
        Assert.That((stored.PositionX, stored.PositionY), Is.EqualTo((60, 60)));
    }

    /// <summary>A spectator who quits, but comes back before the way out goes on, isn't sent away.</summary>
    [Test]
    public async Task QuitAndComeBackAsync()
    {
        var room = await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this.ArriveAsync(2).ConfigureAwait(false);
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        await this.OpenTradeAsync(2).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(this[2], TradeButtonState.Checked).ConfigureAwait(false);
        var trading = Task.Run(() => new TradeButtonAction().TradeButtonChangedAsync(this[3], TradeButtonState.Checked).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var quitting = this._actions.HandleDuelChannelQuitRequestAsync(this[2]).AsTask();
        Assert.That(() => this[2].DuelRoom, Is.Null.After(2000, 5));
        saver.Answer.SetResult(TradeSaveResult.Saved);
        await trading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => this[2].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this[2].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await quitting.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        await this[2].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this[2].DuelRoom, this[2].CurrentMap), Is.EqualTo((room, this._world.SecondMap)));
    }

    /// <summary>A way which isn't needed any more doesn't change the state of another one, and the dead stay dead.</summary>
    /// <param name="dies">Whether the player dies at the beginning of the way.</param>
    [Test]
    public async Task EndsAtTheBeginningOfTheWayAsync([Values] bool dies)
    {
        var isDone = false;
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        this[0].PlayerState.StateChanged += (_, e) =>
        {
            if (e.Current != PlayerState.ChangingMap || isDone)
            {
                return;
            }

            isDone = true;
            Task.Run(() => this._actions.HandleStopDuelRequestAsync(this[1]).AsTask()).Wait(5000);
            SpinWait.SpinUntil(() => this[0].DuelRoom is null, 5000);
            if (dies)
            {
                Task.Run(() => this[0].TakeHitAsync(Hit(500), TestCombatant.Monster()).AsTask()).Wait(5000);
            }
            else
            {
                // Another warp finds the state already changed, and is faster.
                Task.Run(() => this[0].WarpToAsync(PlayerWorld.Gate(this._world.FirstMap, 30, 30, 30, 30)).AsTask()).Wait(5000);
            }
        };
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        Assert.That(() => isDone, Is.True.After(2000, 5));
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(
            (this[0].IsAlive, this[0].PlayerState.CurrentState, this[0].CurrentMap),
            Is.EqualTo((!dies, dies ? PlayerState.Dead : PlayerState.ChangingMap, dies ? this._world.FirstMap : null)));
    }

    /// <summary>The answer to a question which came although the player is in a duel makes no party.</summary>
    [Test]
    public async Task PartyQuestionDuringADuelAsync()
    {
        await this.FightAsync().ConfigureAwait(false);
        await this[0].PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
        this[0].LastPartyRequester = this[3];
        await new PartyResponseAction().HandleResponseAsync(this[0], true).ConfigureAwait(false);
        Assert.That((this[0].Party, this[0].PlayerState.CurrentState), Is.EqualTo(((HNMO.GameLogic.Party?)null, PlayerState.EnteredWorld)));
    }

    /// <summary>Somebody asks a player for a trade, a party or a guild just before everybody is sent away. The player still leaves the area.</summary>
    /// <param name="question">The question.</param>
    /// <param name="isSpectator">Whether somebody is asked who only watches.</param>
    [Test]
    public async Task QuestionAtTheEndAsync([Values("trade", "opened trade", "party", "guild")] string question, [Values] bool isSpectator)
    {
        await this.FightAsync().ConfigureAwait(false);
        var who = isSpectator ? 2 : 0;
        if (isSpectator)
        {
            await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
            await this.ArriveAsync(2).ConfigureAwait(false);
        }

        await this._actions.HandleStopDuelRequestAsync(this[1]).ConfigureAwait(false);
        if (question == "party")
        {
            await this[who].PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
            this[who].LastPartyRequester = this[3];
        }
        else if (question == "guild")
        {
            await this[who].PlayerState.TryAdvanceToAsync(PlayerState.GuildRequest).ConfigureAwait(false);
            this[who].LastGuildRequester = this[3];
        }
        else
        {
            Assert.That(await new TradeRequestAction().RequestTradeAsync(this[3], this[who]).ConfigureAwait(false), Is.True);
            if (question == "opened trade")
            {
                await new TradeAcceptAction().HandleTradeAcceptAsync(this[who], true).ConfigureAwait(false);
                Assert.That(this[who].PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
            }
        }

        await this.AdvanceUntilAsync(() => this[who].DuelRoom is null).ConfigureAwait(false);
        await this.AssertExitAsync(who).ConfigureAwait(false);
        Assert.That((this[who].LastPartyRequester, this[who].LastGuildRequester, this[who].TradeSession, this[3].TradeSession), Is.EqualTo(((Player?)null, (Player?)null, (TradeSession?)null, (TradeSession?)null)));
        Assert.That(this[3].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>The opponents can hurt each other on a server which doesn't allow it otherwise.</summary>
    [Test]
    public async Task HostileOnlyInDuelAsync()
    {
        var rules = new SkillRules(false);
        Assert.That(rules.IsHostile(this[0], this[1]), Is.False);
        await this.FightAsync().ConfigureAwait(false);
        Assert.That((rules.IsHostile(this[0], this[1]), rules.IsHostile(this[1], this[0]), rules.IsHostile(this[2], this[0])), Is.EqualTo((true, true, false)));
    }

    /// <summary>Nobody is called out of a duel by a skill of its party.</summary>
    [Test]
    public async Task NotSummonedAsync()
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 63, SkillType = SkillType.Other };
        this._world.Configuration.Skills.Add(skill);
        this[3].SkillList!.Learn(skill);
        await this.FightAsync().ConfigureAwait(false);
        this._world.PartyManager.CreateParty(this[3], this[0]);
        var (map, position) = (this[0].CurrentMap, this[0].Position);
        await new SummonPartySkillPlugin().PerformSkillAsync(this[3], this[3], 63).ConfigureAwait(false);
        Assert.That(this._all[3].Views.TakeLog(), Has.Some.Contains("uses 63"));
        for (var i = 0; i < 6; i++)
        {
            this._world.Clock.Advance(1000);
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That((this[0].CurrentMap, this[0].Position), Is.EqualTo((map, position)));
    }

    /// <summary>The same between the answer and the way to the area. The duel takes place.</summary>
    [Test]
    public async Task QuestionAtTheStartAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var gate = new TaskCompletionSource();
        this._world.BeforeMap = () => new(gate.Task);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(this[3], this[0]).ConfigureAwait(false), Is.True);
        this._world.BeforeMap = null;
        gate.SetResult();
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this[0].Money, this[1].Money), Is.EqualTo((500 - Fee, 500 - Fee)));
    }

    /// <summary>If one of the two can't get to the area, both get back the fee, and the area is free again.</summary>
    [Test]
    public async Task NoWayToTheAreaAsync()
    {
        this._settings.DuelAreas.First(x => x.Index == 0).SecondPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 50, 100, 50, 100);
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].DuelRoom is null && this[1].DuelRoom is null).ConfigureAwait(false);
        Assert.That((room.State, this[0].Money, this[1].Money), Is.EqualTo((DuelState.DuelStartFailed, 500, 500)));

        // The other one is brought to the exit, or was never brought away, if the start has failed before.
        await Task.Delay(100).ConfigureAwait(false);
        await this[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this[0].CurrentMap, this[0].PlayerState.CurrentState), Is.EqualTo((this._world.FirstMap, PlayerState.EnteredWorld)));
        Assert.That(this[0].Position, Is.AnyOf(new Point(20, 20), new Point(100, 100)));
        Assert.That(this[1].CurrentMap, Is.EqualTo(this._world.FirstMap));
        Assert.That(this._all[1].Views.TakeLog(), Does.Contain("duel FailedByError A").And.Contain("duel ended"));
    }

    /// <summary>If one of the two leaves the game on the way to the area, that isn't a failed start: the fee is gone.</summary>
    [Test]
    public async Task LeavesTheGameOnTheWayAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var (room, bag) = (this[0].DuelRoom!, this[0].SelectedCharacter!.Inventory!);
        var gate = new TaskCompletionSource();
        this._world.BeforeMap = () => new(gate.Task);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        this._world.FirstMap.ObjectRemoved += async e =>
        {
            if (e.Item == this[0])
            {
                // The way to the area ends while the player is still leaving.
                this._world.BeforeMap = null;
                gate.TrySetResult();
                await this.AdvanceUntilAsync(() => room.State != DuelState.DuelAccepted).ConfigureAwait(false);
            }
        };
        await this[0].DisconnectAsync().ConfigureAwait(false);
        Assert.That((room.State, bag.Money, this[1].Money), Is.EqualTo((DuelState.DuelCancelled, 500 - Fee, 500 - Fee)));
    }

    /// <summary>If the trade of a player is just being saved, the duel doesn't wait for it forever.</summary>
    [Test]
    public async Task TradeIsSavedOnTheWayAsync()
    {
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var (room, gate) = (this[0].DuelRoom!, new TaskCompletionSource());
        this._world.BeforeMap = () => new(gate.Task);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(this[3], this[0]).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(this[0], true).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(this[0], TradeButtonState.Checked).ConfigureAwait(false);
        var trading = Task.Run(() => new TradeButtonAction().TradeButtonChangedAsync(this[3], TradeButtonState.Checked).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        this._world.BeforeMap = null;
        gate.SetResult();
        await this.AdvanceUntilAsync(() => room.State != DuelState.DuelAccepted).ConfigureAwait(false);
        Assert.That((room.State, this[0].Money, this[1].Money), Is.EqualTo((DuelState.DuelStartFailed, 500, 500)));
        saver.Answer.SetResult(TradeSaveResult.Saved);
        await trading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await this.AssertExitAsync(1).ConfigureAwait(false);
    }

    /// <summary>A spectator can go while the partner of its trade ends the trade, without waiting for each other.</summary>
    /// <param name="isFinished">Whether the partner agrees, or cancels.</param>
    [Test]
    public async Task QuitWhilePartnerEndsTradeAsync([Values] bool isFinished)
    {
        await this.FightAsync().ConfigureAwait(false);
        await this._actions.HandleDuelChannelJoinRequestAsync(this[2], 0).ConfigureAwait(false);
        await this.ArriveAsync(2).ConfigureAwait(false);
        await this.OpenTradeAsync(2).ConfigureAwait(false);
        if (isFinished)
        {
            await new TradeButtonAction().TradeButtonChangedAsync(this[2], TradeButtonState.Checked).ConfigureAwait(false);
        }

        // The spectator has its turn, and the partner is faster with the end of the trade.
        var (gate, reached) = (new TaskCompletionSource(), new TaskCompletionSource());
        this._world.BeforeMap = () =>
        {
            reached.TrySetResult();
            return new(gate.Task);
        };
        var quitting = Task.Run(() => this[2].HandlePacketExclusiveAsync(() => this._actions.HandleDuelChannelQuitRequestAsync(this[2])).AsTask());
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var ending = Task.Run(() => isFinished
            ? new TradeButtonAction().TradeButtonChangedAsync(this[3], TradeButtonState.Checked).AsTask()
            : this[3].HandlePacketExclusiveAsync(() => new TradeCancelAction().CancelTradeAsync(this[3])).AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        this._world.BeforeMap = null;
        gate.SetResult();
        await Task.WhenAll(quitting, ending).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await this.AssertExitAsync(2).ConfigureAwait(false);
    }

    /// <summary>Whoever can't be sent away yet, because a trade is just being saved, and disconnects, is stored at the exit.</summary>
    [Test]
    public async Task DisconnectBeforeTheWayOutAsync()
    {
        var (saver, trading) = await this.EndDuringASaveAsync().ConfigureAwait(false);
        var stored = this[0].SelectedCharacter!;
        var leaving = Task.Run(() => this[0].DisconnectAsync().AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        saver.Answer.SetResult(TradeSaveResult.Saved);
        await Task.WhenAll(leaving, trading).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That((stored.CurrentMap, stored.PositionX, stored.PositionY), Is.EqualTo((this._world.FirstMap.Definition, 20, 20)));
    }

    /// <summary>The way out waits as long as a trade is saved.</summary>
    /// <param name="isElsewhere">Whether the player goes somewhere else before the way out goes on. Then it stays there.</param>
    [Test]
    public async Task LateWayOutAsync([Values] bool isElsewhere)
    {
        var (saver, trading) = await this.EndDuringASaveAsync().ConfigureAwait(false);
        for (var i = 0; i < 70; i++)
        {
            this._world.Clock.Advance(1000);
            await Task.Delay(5).ConfigureAwait(false);
        }

        saver.Answer.SetResult(TradeSaveResult.Saved);
        await trading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => this[0].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        if (!isElsewhere)
        {
            this._world.Clock.Advance(1000);
            await this.AssertExitAsync(0).ConfigureAwait(false);
            return;
        }

        await this.WarpAwayAsync(this[0]).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((this[0].Position, this[0].CurrentMap), Is.EqualTo((new Point(30, 30), this._world.FirstMap)));
    }

    /// <summary>If somebody disconnects just when it should go to the area, the fee is gone, no matter how far the disconnect has got.</summary>
    [Test]
    public async Task DisconnectsJustBeforeTheWayAsync()
    {
        var reached = new TaskCompletionSource();
        using var gate = new ManualResetEventSlim();
        this[0].PlayerState.StateChanged += (_, e) =>
        {
            if (e.Current == PlayerState.Disconnected)
            {
                reached.SetResult();
                gate.Wait(5000);
            }
        };
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        var way = new TaskCompletionSource();
        this._world.BeforeMap = () => new(way.Task);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        var leaving = Task.Run(() => this[0].DisconnectAsync().AsTask());
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        this._world.BeforeMap = null;
        way.SetResult();
        await Task.Delay(50).ConfigureAwait(false);
        gate.Set();
        await leaving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That((room.State, this[1].Money), Is.EqualTo((DuelState.DuelCancelled, 500 - Fee)));
    }

    /// <summary>In a duel nobody can form a party, neither with each other nor with others.</summary>
    /// <param name="hasBegun">Whether the fight has begun, or the players are still on the way.</param>
    [Test]
    public async Task NoPartyAsync([Values] bool hasBegun)
    {
        if (hasBegun)
        {
            await this.FightAsync().ConfigureAwait(false);
        }
        else
        {
            await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
            await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
            await this.ArriveAsync(0).ConfigureAwait(false);
            await this.ArriveAsync(1).ConfigureAwait(false);
        }

        foreach (var (from, to) in new[] { (0, 1), (0, 3), (3, 0) })
        {
            await new PartyRequestAction().HandlePartyRequestAsync(this[from], this[to]).ConfigureAwait(false);
            Assert.That((this[to].PlayerState.CurrentState, this[to].LastPartyRequester), Is.EqualTo((PlayerState.EnteredWorld, (Player?)null)));
        }
    }

    /// <summary>A question for a party from before the duel can't be answered with yes during it.</summary>
    [Test]
    public async Task EarlierPartyQuestionAsync()
    {
        await new PartyRequestAction().HandlePartyRequestAsync(this[0], this[3]).ConfigureAwait(false);
        await this.FightAsync().ConfigureAwait(false);
        await new PartyResponseAction().HandleResponseAsync(this[3], true).ConfigureAwait(false);
        Assert.That((this[0].Party, this[3].Party, this[3].PlayerState.CurrentState), Is.EqualTo(((Party?)null, (Party?)null, PlayerState.EnteredWorld)));
    }

    /// <summary>With nine to seven points, the next kill wins, and the duel ends (DUEL-SCORE-WIN-001).</summary>
    [Test]
    public async Task TenPointsAsync()
    {
        this._settings.MaximumScore = 10;
        var room = await this.FightAsync().ConfigureAwait(false);
        for (var i = 0; i < 16; i++)
        {
            await this.KillAsync(i < 9 ? 0 : 1, i < 9 ? 1 : 0).ConfigureAwait(false);
        }

        Assert.That((room.State, room.Score.Requester, room.Score.Opponent), Is.EqualTo((DuelState.DuelStarted, 9, 7)));
        await this.KillAsync(0, 1).ConfigureAwait(false);
        Assert.That((room.State, room.Score.Requester, room.Score.Opponent), Is.EqualTo((DuelState.DuelFinished, 10, 7)));
    }

    /// <summary>If the requester has no money left, before or after the check, the one who answers keeps the fee or gets it back (DUEL-FEE-REFUND-001).</summary>
    /// <param name="hasPaid">Whether the one who answers has paid already.</param>
    [Test]
    public async Task RefundWithNumbersAsync([Values] bool hasPaid)
    {
        this._settings.EntranceFee = 30000;
        this._world.Configuration.MaximumInventoryMoney = 100000;
        Assert.That(this[0].TryAddMoney(39500) && this[1].TryAddMoney(49500), Is.True);
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        await this.TakeViewsAsync().ConfigureAwait(false);
        if (hasPaid)
        {
            this._all[1].Views.OnMoney = () =>
            {
                this._all[1].Views.OnMoney = null;
                this[0].TryRemoveMoney(30000);
            };
        }
        else
        {
            this[0].TryRemoveMoney(30000);
        }

        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        Assert.That((this[0].Money, this[1].Money, room.State), Is.EqualTo((10000, 50000, DuelState.DuelStartFailed)));
        await this.AssertViewsAsync(0, hasPaid ? "duel FailedByError B" : "duel FailedByNotEnoughMoney B").ConfigureAwait(false);
    }

    /// <summary>The rules are the same in all realms.</summary>
    /// <param name="realm">The realm.</param>
    [Test]
    public async Task RealmsAsync([Values] RealmKind realm)
    {
        this._world.Realm = realm;
        var room = await this.FightAsync().ConfigureAwait(false);
        Assert.That((room.State, this[0].Money, this[1].Money), Is.EqualTo((DuelState.DuelStarted, 200, 200)));
        await this.KillAsync(0, 1).ConfigureAwait(false);
        Assert.That(room.Score.Requester, Is.EqualTo(1));
        await this._actions.HandleStopDuelRequestAsync(this[0]).ConfigureAwait(false);
        Assert.That(room.State, Is.Not.EqualTo(DuelState.DuelStarted));
    }

    /// <summary>The dead don't fight. Their state only follows a little later.</summary>
    /// <param name="who">Who is dead.</param>
    /// <param name="isAnswer">Whether it happens before the answer.</param>
    [Test]
    public async Task DeadAsync([Values(0, 1)] int who, [Values] bool isAnswer)
    {
        if (isAnswer)
        {
            await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        }

        var room = this[0].DuelRoom;
        await this.TakeViewsAsync().ConfigureAwait(false);
        this[who].Attributes![Stats.CurrentHealth] = 0;
        Assert.That((this[who].IsAlive, this[who].PlayerState.CurrentState), Is.EqualTo((false, PlayerState.EnteredWorld)));
        await (isAnswer ? this._actions.HandleDuelResponseAsync(this[1], this[0], true) : this._actions.HandleDuelRequestAsync(this[0], this[1])).ConfigureAwait(false);
        await this.AssertViewsAsync(isAnswer ? 1 : 0, PlayerMessage.NoDuelWithWrongState).ConfigureAwait(false);
        Assert.That((this[0].DuelRoom, this[0].Money, room?.State), Is.EqualTo(((DuelRoom?)null, 500, isAnswer ? DuelState.DuelStartFailed : (DuelState?)null)));
    }

    /// <summary>If there are many reasons, the first one of the list is shown.</summary>
    [Test]
    public async Task OrderOfAllReasonsAsync()
    {
        var (own, other) = (this[0].SelectedCharacter!, this[1].SelectedCharacter!);
        this._rules.Unattended.Add(this[1]);
        this._rules.Closed.Add(this[1]);
        this._rules.InMiniGame.Add(this[0]);
        this._rules.InBattle.Add(this[1]);
        own.State = other.State = HeroState.PlayerKiller2ndStage;
        this._world.SelfDefense.OnHit(new(CombatantKind.Player, this[1]), new(CombatantKind.Player, this[0]), new(new(), new()), 1, 0, false);
        this[1].Attributes![Stats.Level] = 29;
        this[1].TryRemoveMoney(300);
        (string Expected, Action Remove)[] steps =
        [
            ("duel Refused B", () => this._rules.Unattended.Clear()),
            ("B wants no questions of A.", () => this._rules.Closed.Clear()),
            (PlayerMessage.NoDuelDuringMiniGame, () => this._rules.InMiniGame.Clear()),
            (PlayerMessage.NoDuelWhileBeingPlayerKiller, () => own.State = HeroState.Normal),
            (PlayerMessage.NoDuelWithPlayerKiller, () => other.State = HeroState.Normal),
            ("in a battle.", () => this._rules.InBattle.Clear()),
            (PlayerMessage.NoDuelDuringSelfDefense, () => this._world.Clock.Advance(3_600_000)),
            ("duel FailedByTooLowLevel B", () => this[1].Attributes![Stats.Level] = 30),
            ("duel FailedByNotEnoughMoney B", () => this[1].TryAddMoney(300)),
        ];
        foreach (var (expected, remove) in steps)
        {
            await this.TakeViewsAsync().ConfigureAwait(false);
            await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
            await this.AssertViewsAsync(0, expected).ConfigureAwait(false);
            remove();
        }

        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        Assert.That(this[0].DuelRoom, Is.Not.Null);
    }

    /// <summary>If the other player has no money left after the check, the first one gets back the fee.</summary>
    [Test]
    public async Task RefundAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        var room = this[0].DuelRoom!;
        this._all[1].Views.OnMoney = () =>
        {
            this._all[1].Views.OnMoney = null;
            this[0].TryRemoveMoney(400);
        };
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        Assert.That((this._all[1].Views.OnMoney, this[0].Money, this[1].Money), Is.EqualTo(((Action?)null, 100, 500)));
        Assert.That((room.State, this[0].DuelRoom, this[1].DuelRoom), Is.EqualTo((DuelState.DuelStartFailed, (DuelRoom?)null, (DuelRoom?)null)));
    }

    /// <summary>When both have left the game, the area is free at once.</summary>
    [Test]
    public async Task BothDisconnectAsync()
    {
        await this.FightAsync().ConfigureAwait(false);
        await this[0].DisconnectAsync().ConfigureAwait(false);
        await this[1].DisconnectAsync().ConfigureAwait(false);
        Assert.That(() => (this._world.DuelRoomManager.Rooms.Count(x => x is not null), this._world.Clock.RunningDelays), Is.EqualTo((0, 0)).After(2000, 5));
    }

    /// <summary>If there are two reasons against a duel, the self-defense comes before the dialog.</summary>
    [Test]
    public async Task OrderOfReasonsAsync()
    {
        this._world.SelfDefense.OnHit(new(CombatantKind.Player, this[1]), new(CombatantKind.Player, this[0]), new(new(), new()), 1, 0, false);
        await this[1].PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._all[0].Views.TakeLog().Where(x => x.Contains(PlayerMessage.NoDuelDuringSelfDefense, StringComparison.Ordinal)), Has.Exactly(1).Items);
        await this[1].PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
    }

    private Player this[int index] => this._all[index].Player;

    private static HitResult Hit(uint damage) => new(new HitInfo(damage, 0, default));

    private async Task ActAsync(Player player, Random random)
    {
        for (var i = 0; i < 15; i++)
        {
            var other = this[random.Next(5)];
            switch (random.Next(8))
            {
                case < 3:
                    await this._actions.HandleDuelRequestAsync(player, other).ConfigureAwait(false);
                    break;
                case < 5:
                    if (player.DuelRoom is { } room)
                    {
                        await this._actions.HandleDuelResponseAsync(player, room.Requester, true).ConfigureAwait(false);
                    }

                    break;
                case 5:
                    await this._actions.HandleStopDuelRequestAsync(player).ConfigureAwait(false);
                    break;
                case 6:
                    await this._actions.HandleDuelChannelJoinRequestAsync(player, (byte)random.Next(2)).ConfigureAwait(false);
                    break;
                default:
                    this._world.Clock.Advance(3000);
                    break;
            }

            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask WarpAwayAsync(Player player)
    {
        await player.WarpToAsync(PlayerWorld.Gate(this._world.FirstMap, 30, 30, 30, 30)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

    /// <summary>Lets the first two players fight.</summary>
    private async Task<DuelRoom> FightAsync()
    {
        await this._actions.HandleDuelRequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this._actions.HandleDuelResponseAsync(this[1], this[0], true).ConfigureAwait(false);
        return await this.BeginAsync().ConfigureAwait(false);
    }

    /// <summary>Lets a player trade with the fourth one.</summary>
    private async Task OpenTradeAsync(int index)
    {
        Assert.That(await new TradeRequestAction().RequestTradeAsync(this[3], this[index]).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(this[index], true).ConfigureAwait(false);
    }

    /// <summary>Ends a duel while a trade of the first player is just being saved.</summary>
    private async Task<(WaitingSaver Saver, Task Trading)> EndDuringASaveAsync()
    {
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        await this.FightAsync().ConfigureAwait(false);
        await this.OpenTradeAsync(0).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(this[0], TradeButtonState.Checked).ConfigureAwait(false);
        var trading = Task.Run(() => new TradeButtonAction().TradeButtonChangedAsync(this[3], TradeButtonState.Checked).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await this._actions.HandleStopDuelRequestAsync(this[1]).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this[0].DuelRoom is null).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        return (saver, trading);
    }

    /// <summary>Waits until the fight begins.</summary>
    private async Task<DuelRoom> BeginAsync()
    {
        var room = this[0].DuelRoom!;
        await this.ArriveAsync(0).ConfigureAwait(false);
        await this.ArriveAsync(1).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => room.State == DuelState.DuelStarted).ConfigureAwait(false);
        await this.TakeViewsAsync().ConfigureAwait(false);
        return room;
    }

    private async Task KillAsync(int killer, int killed)
    {
        var room = this[killer].DuelRoom!;
        var points = room.Score.Requester + room.Score.Opponent;
        await this[killed].TakeHitAsync(Hit(500), this[killer]).ConfigureAwait(false);
        Assert.That(() => room.Score.Requester + room.Score.Opponent, Is.EqualTo(points + 1).After(2000, 5));
        if (room.State == DuelState.DuelStarted)
        {
            await this.AdvanceUntilAsync(() => this[killed].IsAlive && this[killed].CurrentMap is not null).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until a player goes to the area, and answers for the client.</summary>
    private async Task ArriveAsync(int index)
    {
        for (var i = 0; i < 200 && this[index].CurrentMap != this._world.SecondMap; i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
            await this[index].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That(this[index].CurrentMap, Is.EqualTo(this._world.SecondMap));
    }

    private async Task AdvanceAsync()
    {
        Assert.That(() => this._world.Clock.RunningDelays, Is.GreaterThan(0).After(2000, 5));
        this._world.Clock.Advance(1000);
        await Task.Delay(30).ConfigureAwait(false);
    }

    private async Task AdvanceUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            this._world.Clock.Advance(1000);
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    private async Task AssertExitAsync(int index)
    {
        Assert.That(() => this[index].Position, Is.EqualTo(new Point(20, 20)).After(2000, 5));
        await Task.Delay(20).ConfigureAwait(false);
        await this[index].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this[index].CurrentMap, Is.EqualTo(this._world.FirstMap));
    }

    private async Task TakeViewsAsync()
    {
        await Task.Delay(50).ConfigureAwait(false);
        this._all.ForEach(x => x.Views.TakeLog());
    }

    /// <summary>Compares what is shown about duels since the last time.</summary>
    private async Task AssertViewsAsync(int index, params string[] expected)
    {
        await Task.Delay(50).ConfigureAwait(false);
        var log = this._all[index].Views.TakeLog();
        Assert.That(log.Where(x => x.StartsWith("duel", StringComparison.Ordinal) || expected.Any(text => x.Contains(text, StringComparison.Ordinal))).Select(x => expected.FirstOrDefault(text => x.Contains(text, StringComparison.Ordinal)) ?? x), Is.EqualTo(expected));
    }
}
