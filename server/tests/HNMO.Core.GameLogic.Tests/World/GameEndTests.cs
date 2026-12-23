// <copyright file="GameEndTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that nothing is lost and nothing goes on when a game ends, also if something goes wrong.</summary>
[TestFixture]
internal class GameEndTests : GameContextTestBase
{
    private static readonly AsyncLocal<string?> Flow = new();

    /// <summary>The end waits for a player who is just leaving and isn't saved yet.</summary>
    [Test]
    public async Task WaitsForPlayerWhoIsJustLeavingAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var gate = new TaskCompletionSource();
        var turn = Task.Run(() => player.RunPersistenceExclusiveAsync(() => new ValueTask(gate.Task)).AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        var leaving = Task.Run(() => player.DisconnectAsync().AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        var end = this.Game.DisposeAsync().AsTask();
        await Task.Delay(300).ConfigureAwait(false);
        var (isEnded, isStillLoaded) = (end.IsCompleted, player.SelectedCharacter is not null);
        gate.SetResult();
        await Task.WhenAll(turn, leaving, end).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((isEnded, isStillLoaded), Is.EqualTo((false, true)), "DisposeAsync ended although the player isn't saved.");
    }

    /// <summary>A periodic task which hangs doesn't cost anybody its progress, and doesn't stop the end.</summary>
    [Test]
    public async Task HangingTaskAsync()
    {
        var gate = new TaskCompletionSource();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new TaskPlugIn { Work = _ => new(gate.Task) });
        var player = await this.EnterAsync().ConfigureAwait(false);
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(1000).ConfigureAwait(false);
        var end = this.Game.DisposeAsync().AsTask();
        Assert.That(() => player.SelectedCharacter, Is.Null.After(3000, 5), "The player isn't saved, because one plug-in hangs.");
        Assert.That(end.IsCompleted, Is.False);
        for (var i = 0; i < 100 && !end.IsCompleted; i++)
        {
            await this.PassAsync(1000, 1).ConfigureAwait(false);
        }

        await end.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        gate.SetResult();
    }

    /// <summary>Whoever ends the game a second time waits too.</summary>
    [Test]
    public async Task SecondEndWaitsAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var gate = new TaskCompletionSource();
        var turn = Task.Run(() => player.RunPersistenceExclusiveAsync(() => new ValueTask(gate.Task)).AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        var first = Task.Run(() => this.Game.DisposeAsync().AsTask());
        await Task.Delay(100).ConfigureAwait(false);
        var second = this.Game.DisposeAsync().AsTask();
        await Task.Delay(200).ConfigureAwait(false);
        var result = (first.IsCompleted, second.IsCompleted);
        gate.SetResult();
        await Task.WhenAll(turn, first, second).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo((false, false)));
    }

    /// <summary>A plug-in which hears of a new monster gets the map which is just made.</summary>
    [Test]
    public async Task PlugInAsksForTheMapAsync()
    {
        var plugIn = new AddedPlugIn();
        GameMap? asked = null;
        plugIn.Work = async (map, _) => asked = await this.Game.GetMapAsync(map.Definition).ConfigureAwait(false);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        var request = this.Game.GetMapAsync(MapWithMonsters(1)).AsTask();
        Assert.That((await request.WaitAsync(Limit).ConfigureAwait(false), plugIn.Count), Is.EqualTo((asked, 1)));
    }

    /// <summary>After the end nobody comes to a map any more.</summary>
    [Test]
    public async Task NothingComesAfterTheEndAsync()
    {
        var gate = new TaskCompletionSource();
        var plugIn = new AddedPlugIn();
        plugIn.Work = (_, _) => plugIn.Count == 1 ? new(gate.Task) : default;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        var request = this.Game.GetMapAsync(MapWithMonsters(20)).AsTask();
        await Task.Delay(100).ConfigureAwait(false);
        var end = this.Game.DisposeAsync().AsTask();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That((end.IsCompleted, plugIn.Count), Is.EqualTo((false, 1)));
        gate.SetResult();
        await Task.WhenAll(request, end).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((plugIn.Count, request.Result), Is.EqualTo((1, (GameMap?)null)));
    }

    /// <summary>A map whose making fails halfway leaves no monsters.</summary>
    [Test]
    public async Task FailedMapLeavesNoMonstersAsync()
    {
        Monster? monster = null;
        var maps = new Maps
        {
            Work = async map =>
            {
                monster = new(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, RealmKind.SeasonSix, clock: this.World.Clock);
                await monster.SpawnAsync().ConfigureAwait(false);
                throw new InvalidOperationException("Test");
            },
        };
        var game = this.Create(maps);
        Assert.That(await game.GetMapAsync(Map(5)).ConfigureAwait(false), Is.Null);
        await game.DisposeAsync().ConfigureAwait(false);
        Assert.That(monster!.IsAlive, Is.False, "It lives on a map which nobody knows, also after the end of the game.");
    }

    /// <summary>After the end no time of a drop runs any more.</summary>
    [Test]
    public async Task DropsEndAsync()
    {
        var map = await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var drop = new DroppedMoney(10, new(100, 100), map!, TimeSpan.FromSeconds(60), null, this.World.Clock);
        await map!.AddAsync(drop).ConfigureAwait(false);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        Assert.That(this.World.Clock.RunningDelays, Is.Zero, "The time of the drop still runs.");
    }

    /// <summary>A monster which can't end doesn't keep the others.</summary>
    [Test]
    public async Task OneMonsterCannotEndAsync()
    {
        var monsters = new List<Monster>();
        var maps = new Maps
        {
            Work = async map =>
            {
                for (var i = 0; i < 3; i++)
                {
                    var monster = new BadMonster(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, this.World.Clock) { IsBad = i == 0 };
                    monsters.Add(monster);
                    await monster.SpawnAsync().ConfigureAwait(false);
                }
            },
        };
        var game = this.Create(maps);
        await game.GetMapAsync(Map(5)).ConfigureAwait(false);
        Exception? error = null;
        try
        {
            await game.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            error = exception;
        }

        Assert.That((error, monsters.Skip(1).Count(x => x.IsAlive)), Is.EqualTo(((Exception?)null, 0)));
    }

    /// <summary>What belongs to the first visitor of a map isn't passed on to its monsters.</summary>
    [Test]
    public async Task MonstersDoNotBelongToTheFirstVisitorAsync()
    {
        string? seen = "nothing";
        var maps = new Maps
        {
            Work = async map =>
            {
                var monster = new Monster(
                    new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, RealmKind.SeasonSix, monsterOfSpy => new Spy(() => seen = Flow.Value), this.World.Clock);
                monster.Definition.MoveDelay = TimeSpan.FromSeconds(1);
                await monster.SpawnAsync().ConfigureAwait(false);
            },
        };
        await using var game = this.Create(maps);
        Flow.Value = "first visitor";
        await game.GetMapAsync(Map(5)).ConfigureAwait(false);
        Flow.Value = null;
        await this.PassAsync(1000, 1).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(seen, Is.Null, "The heartbeat of the monster carries the flow of whoever made the map.");
    }

    /// <summary>The same for whoever starts the periodic works, and for a drop.</summary>
    [Test]
    public async Task LongWorkDoesNotBelongToWhoeverStartsItAsync()
    {
        var seen = new List<string?>();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new TaskPlugIn
        {
            Work = _ =>
            {
                seen.Add(Flow.Value);
                return default;
            },
        });
        var map = await this.Game.GetMapAsync(Map(5)).ConfigureAwait(false);
        var drop = new DroppedMoney(10, new(100, 100), map!, TimeSpan.FromMilliseconds(500), null, this.World.Clock);
        drop.Expired += () =>
        {
            seen.Add(Flow.Value);
            return default;
        };
        Flow.Value = "caller";
        this.Game.ResumePeriodicTasks();
        await map!.AddAsync(drop).ConfigureAwait(false);
        Flow.Value = null;
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => seen, Is.EqualTo(new string?[] { null, null }).After(2000, 5));
    }

    /// <summary>Who is in the area of a duel at the end of the game is stored at its exit, also if the others have already left.</summary>
    /// <param name="hasBegun">Whether the fight has begun. Then somebody watches it.</param>
    [Test]
    public async Task EndsDuringADuelAsync([Values] bool hasBegun)
    {
        var settings = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 1, Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20) };
        settings.DuelAreas.Add(new Model.DuelArea
        {
            Id = Guid.NewGuid(),
            FirstPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100),
            SecondPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 102, 100, 102, 100),
            SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 104, 100, 104, 100),
        });
        this.World.Configuration.DuelConfiguration = settings;
        this.SwitchMapsOn();
        var actions = new PlayerActions.Duel.DuelActions();
        var players = new List<Player>();
        for (var i = 0; i < 4; i++)
        {
            players.Add(await this.EnterAsync().ConfigureAwait(false));
        }

        // The third one stands for many others, who take some time to leave.
        var (first, second, last) = (players[0], players[hasBegun ? 1 : 3], players[3]);
        players[2].PlayerState.StateChanged += (_, e) =>
        {
            if (e.Current == PlayerState.Disconnected)
            {
                System.Threading.Thread.Sleep(100);
            }
        };
        await actions.HandleDuelRequestAsync(first, second).ConfigureAwait(false);
        var room = first.DuelRoom!;
        await actions.HandleDuelResponseAsync(second, first, true).ConfigureAwait(false);
        await ArriveAsync(first).ConfigureAwait(false);
        await ArriveAsync(second).ConfigureAwait(false);
        if (hasBegun)
        {
            for (var i = 0; i < 20 && room.State != DuelState.DuelStarted; i++)
            {
                await this.PassAsync(1000).ConfigureAwait(false);
            }

            Assert.That(room.State, Is.EqualTo(DuelState.DuelStarted));
            await actions.HandleDuelChannelJoinRequestAsync(last, 0).ConfigureAwait(false);
            await ArriveAsync(last).ConfigureAwait(false);
        }

        var stored = new[] { first, second, last }.Select(x => x.SelectedCharacter!).ToList();
        await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(stored.Select(x => (x.CurrentMap?.Number, x.PositionX, x.PositionY)), Is.All.EqualTo(((short?)0, (byte)20, (byte)20)));

        async Task ArriveAsync(Player player)
        {
            for (var i = 0; i < 200 && player.CurrentMap?.Definition != this.World.SecondMap.Definition; i++)
            {
                await Task.Delay(5).ConfigureAwait(false);
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }

            Assert.That(player.CurrentMap?.Definition, Is.EqualTo(this.World.SecondMap.Definition));
        }
    }

    /// <summary>Who is dead at the end of the game is stored where it would have returned, even if nobody was on this map yet.</summary>
    [Test]
    public async Task EndsWhileDeadAsync()
    {
        var gate = PlayerWorld.Gate(this.World.SecondMap, 5, 5, 5, 5);
        gate.IsSpawnGate = true;
        this.World.SecondMap.Definition.ExitGates.Add(gate);
        this.World.FirstMap.Definition.SafezoneMap = this.World.SecondMap.Definition;
        this.SwitchMapsOn();
        var player = await this.EnterAsync().ConfigureAwait(false);
        await player.TakeHitAsync(new(new HitInfo(5000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(player.IsAlive, Is.False);
        await this.AssertStoredAsync(player, 1, 5).ConfigureAwait(false);
        Assert.That(this.Game.Maps.Select(x => x.Definition.Number), Is.EqualTo(new[] { 0 }));
    }

    /// <summary>A player whose shield can't be updated doesn't keep the others from it.</summary>
    [Test]
    public async Task OneShieldFailsAsync()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(60, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumShield)) { Id = Guid.NewGuid() });
        var first = await this.EnterAsync().ConfigureAwait(false);
        var second = await this.EnterAsync().ConfigureAwait(false);
        first.Attributes!.GetOrCreateAttribute(Stats.ShieldRecoveryHiatus).ValueChanged += (_, _) => throw new InvalidOperationException("Test");
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(() => second.Attributes![Stats.ShieldRecoveryHiatus], Is.GreaterThan(0).After(2000, 5));
        Assert.That(this.World.Logger.Errors, Is.Not.Empty);
    }

    /// <summary>The same if the map gets ready after the end.</summary>
    [Test]
    public async Task OneMonsterOfALateMapCannotEndAsync()
    {
        var gate = new TaskCompletionSource();
        var monsters = new List<Monster>();
        var maps = new Maps
        {
            Work = async map =>
            {
                for (var i = 0; i < 3; i++)
                {
                    var monster = new BadMonster(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, Npc(1), map, this.World.Clock) { IsBad = i == 0 };
                    monsters.Add(monster);
                    await monster.SpawnAsync().ConfigureAwait(false);
                }

                await gate.Task.ConfigureAwait(false);
            },
        };
        var game = this.Create(maps);
        var request = game.GetMapAsync(Map(5)).AsTask();
        var end = game.DisposeAsync().AsTask();
        gate.SetResult();
        Exception? error = null;
        try
        {
            await Task.WhenAll(request, end).WaitAsync(Limit).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            error = exception;
        }

        Assert.That((error, monsters.Skip(1).Count(x => x.IsAlive)), Is.EqualTo(((Exception?)null, 0)));
    }

    /// <summary>The end waits for a periodic task which still runs, and afterwards none of the three works runs any more.</summary>
    [Test]
    public async Task EndWaitsForTasksAsync()
    {
        var gate = new TaskCompletionSource();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new TaskPlugIn { Work = _ => new(gate.Task) });
        this.Game.ResumePeriodicTasks();
        Assert.That(this.World.Clock.RunningDelays, Is.EqualTo(3));
        await this.PassAsync(1000).ConfigureAwait(false);
        var end = this.Game.DisposeAsync().AsTask();
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(end.IsCompleted, Is.False);
        gate.SetResult();
        await end.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((this.World.Clock.RunningDelays, this.World.Logger.Errors.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>A stop ends all three periodic works.</summary>
    [Test]
    public async Task StopAsync()
    {
        this.Game.ResumePeriodicTasks();
        this.Game.StopPeriodicTasks();
        await this.PassAsync(0).ConfigureAwait(false);
        Assert.That(this.World.Clock.RunningDelays, Is.Zero);
    }

    /// <summary>A player who can't recover doesn't keep the others from it.</summary>
    [Test]
    public async Task OnePlayerCannotRecoverAsync()
    {
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 1000f), (Stats.HealthRecoveryAbsolute, 70f) })
        {
            this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, Tests.Bridge.ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }

        var first = await this.EnterAsync().ConfigureAwait(false);
        var second = await this.EnterAsync().ConfigureAwait(false);
        first.Attributes!.AddElement(new BrokenElement(), Stats.HealthRecoveryAbsolute);
        this.Game.ResumePeriodicTasks();
        await this.PassAsync(3000).ConfigureAwait(false);
        Assert.That(() => second.Attributes![Stats.CurrentHealth], Is.GreaterThan(50).After(2000, 5));
        Assert.That(this.World.Logger.Errors, Is.Not.Empty);
    }

    /// <summary>A player who can't leave doesn't keep the others from being saved.</summary>
    [Test]
    public async Task OnePlayerCannotLeaveAsync()
    {
        var first = await this.EnterAsync().ConfigureAwait(false);
        var second = await this.EnterAsync().ConfigureAwait(false);
        first.PlayerState.StateChanging += (_, _) => throw new InvalidOperationException("Test");
        await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((first.SelectedCharacter, second.SelectedCharacter), Is.EqualTo(((Model.Character?)null, (Model.Character?)null)));
    }

    private static Model.GameMapDefinition MapWithMonsters(short quantity)
    {
        var result = Map(5);
        result.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = Npc(1), X1 = 60, Y1 = 60, X2 = 90, Y2 = 90, Quantity = quantity });
        return result;
    }

    private sealed class BadMonster(MonsterSpawnArea area, MonsterDefinition definition, GameMap map, IClock clock)
        : Monster(area, definition, map, RealmKind.SeasonSix, clock: clock)
    {
        public bool IsBad { get; init; }

        protected override void Dispose(bool disposing)
        {
            if (this.IsBad)
            {
                throw new InvalidOperationException("Test");
            }

            base.Dispose(disposing);
        }
    }

    private sealed class BrokenElement : IElement
    {
        public event EventHandler? ValueChanged
        {
            add { }
            remove { }
        }

        public float Value => throw new InvalidOperationException("Test");

        public AggregateType AggregateType => AggregateType.AddRaw;
    }

    private sealed class Spy(Action act) : INpcIntelligence
    {
        public ValueTask<TimeSpan> ActAsync()
        {
            act();
            return new(TimeSpan.FromHours(1));
        }

        public void RegisterHit(ICombatant attacker)
        {
        }

        public void Forget()
        {
        }
    }

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7D11")]
    private sealed class AddedPlugIn : IObjectAddedToMapPlugIn
    {
        private int _count;

        public int Count => this._count;

        public Func<GameMap, ILocateable, ValueTask> Work { get; set; } = (_, _) => default;

        public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        {
            Interlocked.Increment(ref this._count);
            return this.Work(map, addedObject);
        }
    }

    [System.Runtime.InteropServices.Guid("0B9C6A5E-52B1-4C43-9B0B-1A6F0D9E7D12")]
    private sealed class TaskPlugIn : IPeriodicTaskPlugIn
    {
        public Func<GameContext, ValueTask> Work { get; set; } = _ => default;

        public ValueTask ExecuteTaskAsync(GameContext gameContext) => this.Work(gameContext);

        public void ForceStart()
        {
        }
    }

    private void SwitchMapsOn()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, Tests.Bridge.ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.FirstMap.Definition.IsActive = true;
        this.World.SecondMap.Definition.IsActive = true;
    }

    private async Task AssertStoredAsync(Player player, short map, byte column)
    {
        var stored = player.SelectedCharacter!;
        await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((stored.CurrentMap?.Number, stored.PositionX, stored.PositionY), Is.EqualTo(((short?)map, column, column)));
    }
}
