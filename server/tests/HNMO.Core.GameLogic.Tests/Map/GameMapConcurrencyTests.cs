// <copyright file="GameMapConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that nobody on a map waits for something unrelated, and that errors and numbers don't get lost.</summary>
[TestFixture]
internal class GameMapConcurrencyTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    private TestLogger _logger = null!;

    private ManualClock _clock = null!;

    private GameMap _map = null!;

    [SetUp]
    public void SetUp()
    {
        this._logger = new();
        this._clock = new();
        this._map = new(new Model.GameMapDefinition { Id = Guid.NewGuid() }, logger: this._logger);
    }

    /// <summary>A plug-in which takes long for one object doesn't hold up others.</summary>
    [Test]
    public async Task SlowPlugInAsync()
    {
        var goOn = new TaskCompletionSource();
        var slow = this.CreateNpc();
        this._map.ObjectAdded += async x =>
        {
            if (x.Item == slow)
            {
                await goOn.Task.ConfigureAwait(false);
            }
        };
        var adding = this._map.AddAsync(slow).AsTask();
        var other = this.CreateNpc();
        await this._map.AddAsync(other).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        await this._map.RemoveAsync(other).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(adding.IsCompleted, Is.False);
        goOn.SetResult();
        await adding.WaitAsync(Limit).ConfigureAwait(false);
    }

    /// <summary>Whoever holds the lock of one object doesn't stop the others.</summary>
    [Test]
    public async Task HeldObserverLockAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var npc = this.CreateNpc();
        await this._map.AddAsync(npc).ConfigureAwait(false);
        var other = this.CreateNpc();
        await this._map.AddAsync(other).ConfigureAwait(false);
        Task moving;
        using (await npc.ObserverLock.ReaderLockAsync().ConfigureAwait(false))
        {
            moving = this._map.MoveAsync(npc, new Point(200, 200), MoveType.Walk).AsTask();
            await this._map.MoveAsync(other, new Point(200, 200), MoveType.Walk).AsTask().WaitAsync(Limit).ConfigureAwait(false);
            Assert.That(moving.IsCompleted, Is.False);
        }

        await moving.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((npc.Observers.Count, other.Observers.Count, observer.Visible.Count), Is.EqualTo((0, 0, 0)), "Whoever waited finds the observers up to date.");
    }

    /// <summary>What a view shows additionally belongs to it and comes before everything which happened later.</summary>
    [Test]
    public async Task ViewInsideOfAViewAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var npc = this.CreateNpc();
        observer.BeforeView = async () =>
        {
            observer.BeforeView = null;
            await goOn.Task.ConfigureAwait(false);
            await observer.InvokeViewPlugInAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(7, true, 1, default)).ConfigureAwait(false);
        };
        await this._map.AddAsync(npc).ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        goOn.SetResult();
        await FlushAsync(observer).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { "money 1 at 0/0 7 new", $"npc {npc.Id} new", $"out {npc.Id}" }));
    }

    /// <summary>What a view starts in the background is normal work after the view has ended: it waits and gets errors.</summary>
    [Test]
    public async Task BackgroundWorkOfAViewAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var other = await this.AddObserverAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        Task? background = null;
        observer.BeforeView = () =>
        {
            observer.BeforeView = null;
            background = Task.Run(async () =>
            {
                await goOn.Task.ConfigureAwait(false);
                await other.InvokeViewPlugInAsync<IObjectMovedPlugIn>(_ => throw new NotSupportedException()).ConfigureAwait(false);
            });
            return default;
        };
        await this._map.AddAsync(this.CreateNpc()).ConfigureAwait(false);
        goOn.SetResult();
        Assert.That(async () => await background!.WaitAsync(Limit).ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
    }

    /// <summary>A slow client isn't told anything about somebody who has already left, because their number isn't right anymore.</summary>
    [Test]
    public async Task LateViewsOfSomebodyWhoLeftAsync()
    {
        var slow = await this.AddObserverAsync().ConfigureAwait(false);
        var leaving = await this.AddObserverAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        slow.BeforeView = async () => await goOn.Task.ConfigureAwait(false);
        await this._map.AddAsync(this.CreateNpc()).ConfigureAwait(false);
        await this._map.MoveAsync(leaving, new Point(2, 2), MoveType.Walk).ConfigureAwait(false);
        await leaving.ForEachWorldObserverAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(leaving, MoveType.Teleport), false).ConfigureAwait(false);
        await this._map.RemoveAsync(leaving).ConfigureAwait(false);
        goOn.SetResult();
        await FlushAsync(slow).ConfigureAwait(false);
        Assert.That(slow.TakeLog().Where(x => x.StartsWith("moved", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>Whoever leaves still gets their own pending views, for example the hit just before a warp.</summary>
    [Test]
    public async Task OwnViewsOfSomebodyWhoLeftAsync()
    {
        var leaving = await this.AddObserverAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        leaving.BeforeView = async () => await goOn.Task.ConfigureAwait(false);
        await this._map.AddAsync(this.CreateNpc()).ConfigureAwait(false);
        await this._map.MoveAsync(leaving, new Point(2, 2), MoveType.Walk).ConfigureAwait(false);
        await leaving.ForEachWorldObserverAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(leaving, MoveType.Teleport), true).ConfigureAwait(false);
        await this._map.RemoveAsync(leaving).ConfigureAwait(false);
        goOn.SetResult();
        await FlushAsync(leaving).ConfigureAwait(false);
        Assert.That(leaving.TakeLog().Skip(1), Is.EqualTo(new[] { "moved 0 Walk 2/2", "moved 0 Teleport 2/2" }));
    }

    /// <summary>A view of one observer which shows something to another one keeps the order of the other one.</summary>
    [Test]
    public async Task ViewForSomebodyElseInsideOfAViewAsync()
    {
        var (first, second) = (await this.AddObserverAsync().ConfigureAwait(false), await this.AddObserverAsync().ConfigureAwait(false));
        var goOn = new TaskCompletionSource();
        second.BeforeView = async () =>
        {
            second.BeforeView = null;
            await goOn.Task.ConfigureAwait(false);
        };
        var earlier = second.InvokeViewPlugInAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(second, MoveType.Walk)).AsTask();
        await first.InvokeViewPlugInAsync<IObjectMovedPlugIn>(async _ =>
            await second.InvokeViewPlugInAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(7, true, 1, default)).ConfigureAwait(false)).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        goOn.SetResult();
        await earlier.WaitAsync(Limit).ConfigureAwait(false);
        await FlushAsync(second).ConfigureAwait(false);
        Assert.That(second.TakeLog(), Is.EqualTo(new[] { $"moved {second.Id} Walk 1/1", "money 1 at 0/0 7 new" }));
    }

    /// <summary>If an object can't be placed, it can be added again later.</summary>
    [Test]
    public async Task FailedAdditionAsync()
    {
        var area = new AreaWhichFailsOnce();
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid() }, area);
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), map);
        Assert.That(async () => await map.AddAsync(npc).ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
        Assert.That((npc.Id, map.GetObject(MapObjectNumbers.FirstObjectNumber)), Is.EqualTo(((ushort)0, (ILocateable?)null)));
        await map.AddAsync(npc).ConfigureAwait(false);
        Assert.That(map.GetObject(npc.Id), Is.SameAs(npc));
    }

    /// <summary>A drop can be taken as soon as somebody can find it, but not if it couldn't be placed. It can be added again later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DropIsTakeableAtOnceAsync()
    {
        var area = new AreaWhichFailsOnce();
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid() }, area);
        var drop = new DroppedItem(new TemporaryItem(), new Point(1, 1), map, TimeSpan.FromSeconds(60), clock: this._clock);
        Assert.That(async () => await map.AddAsync(drop).ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
        Assert.That(drop.TryTake(), Is.False);
        var isTaken = false;
        area.Adding = () => isTaken = map.GetDrop(drop.Id)?.TryTake() is true;
        await map.AddAsync(drop).ConfigureAwait(false);
        Assert.That(isTaken, Is.True);
    }

    /// <summary>A drop whose time can't be measured doesn't stay without a word.</summary>
    [Test]
    public async Task InvalidDurationIsLoggedAsync()
    {
        await this._map.AddAsync(new DroppedItem(new TemporaryItem(), default, this._map, TimeSpan.FromDays(100))).ConfigureAwait(false);
        Assert.That(this._logger.Errors, Has.One.InstanceOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Whoever goes back and forth between two maps from two threads always has the number of the map where they are.</summary>
    [Test]
    public async Task MapChangeFromTwoThreadsAsync()
    {
        var next = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid() });
        await next.AddAsync(new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), next)).ConfigureAwait(false);
        var traveler = await this.AddObserverAsync().ConfigureAwait(false);
        for (var i = 0; i < 3000; i++)
        {
            var arriving = Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        await next.AddAsync(traveler).ConfigureAwait(false);
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        // They haven't left the other map yet.
                    }
                }
            });
            await this._map.RemoveAsync(traveler).ConfigureAwait(false);
            await arriving.ConfigureAwait(false);
            Assert.That(next.GetObject(traveler.Id), Is.SameAs(traveler), $"Round {i}");
            await next.RemoveAsync(traveler).ConfigureAwait(false);
            await this._map.AddAsync(traveler).ConfigureAwait(false);
        }
    }

    /// <summary>A refused addition leaves the number alone, and it doesn't cost one.</summary>
    [Test]
    public async Task RefusedAdditionAsync()
    {
        await this._map.AddAsync(this.CreateNpc()).ConfigureAwait(false);
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var id = observer.Id;
        var next = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid() });
        Assert.That(async () => await next.AddAsync(observer).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(observer.Id, Is.EqualTo(id));
        var first = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), next);
        await next.AddAsync(first).ConfigureAwait(false);
        Assert.That(first.Id, Is.EqualTo(MapObjectNumbers.FirstObjectNumber));
    }

    /// <summary>A drop belongs to the map for which it was made.</summary>
    [Test]
    public void DropOfAnotherMap()
    {
        var next = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid() });
        Assert.That(async () => await next.AddAsync(this.CreateItem()).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(next.GetDrop(0), Is.Null);
    }

    /// <summary>An error of a plug-in is logged even if the one who caused it couldn't wait for it.</summary>
    [Test]
    public async Task ErrorOfAPlugInInsideOfAPlugInAsync()
    {
        this._map.ObjectAdded += async x => await this._map.RemoveAsync(x.Item).ConfigureAwait(false);
        this._map.ObjectRemoved += _ => throw new NotSupportedException();
        await this._map.AddAsync(this.CreateNpc()).ConfigureAwait(false);
        Assert.That(() => this._logger.Errors.ToArray(), Has.One.InstanceOf<NotSupportedException>().After(3000, 5));
    }

    /// <summary>A late plug-in still learns the number which the object had.</summary>
    [Test]
    public async Task PlugInGetsTheOldNumberAsync()
    {
        var numbers = new List<ushort>();
        this._map.ObjectRemoved += x =>
        {
            numbers.Add(x.Number);
            return default;
        };
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var id = observer.Id;
        await this._map.RemoveAsync(observer).ConfigureAwait(false);
        Assert.That(numbers, Is.EqualTo(new[] { id }));
    }

    /// <summary>The end of a drop is announced even if a plug-in fails because of the removal, and also if it was cancelled.</summary>
    [Test]
    public async Task ErrorsAtTheEndOfADropAsync()
    {
        this._map.ObjectRemoved += _ => throw new NotSupportedException();
        var expired = 0;
        var drop = this.CreateItem();
        drop.Expired += () =>
        {
            expired++;
            throw new OperationCanceledException();
        };
        await this._map.AddAsync(drop).ConfigureAwait(false);
        this._clock.Advance(60_000);
        Assert.That(() => expired, Is.EqualTo(1).After(3000, 5));
        Assert.That(() => this._logger.Errors.ToArray(), Has.One.InstanceOf<OperationCanceledException>().After(3000, 5));
    }

    /// <summary>An object which refuses its observers doesn't keep the others from being told.</summary>
    [Test]
    public async Task FailingObservableAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var added = 0;
        this._map.ObjectAdded += _ =>
        {
            added++;
            return default;
        };
        Assert.That(async () => await this._map.AddAsync(new FailingObject(this._map)).ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
        Assert.That(added, Is.EqualTo(1));
        Assert.That(observer.TakeLog(), Has.Length.EqualTo(1));
    }

    private static async Task FlushAsync(TestObserver observer)
        => await observer.InvokeViewPlugInAsync<IObjectMovedPlugIn>(_ => default).ConfigureAwait(false);

    private async Task<TestObserver> AddObserverAsync()
    {
        var result = new TestObserver { Position = new Point(1, 1) };
        await this._map.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private NonPlayerCharacter CreateNpc() => new(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), this._map) { Position = new Point(1, 1) };

    private DroppedItem CreateItem() => new(new TemporaryItem(), new Point(1, 1), this._map, TimeSpan.FromSeconds(60), clock: this._clock);

    /// <summary>An area which fails at the first addition.</summary>
    private sealed class AreaWhichFailsOnce : IAreaOfInterestManager
    {
        private readonly BucketAreaOfInterestManager _area = new();
        private bool _hasFailed;

        public Action? Adding { get; set; }

        public AreaChange Add(ILocateable obj)
        {
            if (!this._hasFailed)
            {
                this._hasFailed = true;
                throw new NotSupportedException();
            }

            this.Adding?.Invoke();
            return this._area.Add(obj);
        }

        public IReadOnlyList<ILocateable> GetObjectsAround(Point center, int range) => this._area.GetObjectsAround(center, range);

        public AreaChange? Remove(ILocateable obj) => this._area.Remove(obj);

        public AreaChange? Notify(ILocateable obj, Func<IWorldObserver, ValueTask> show) => this._area.Notify(obj, show);

        public AreaChange? UpdateVisibility(ILocateable obj) => this._area.UpdateVisibility(obj);

        public AreaChange? Move(ILocateable obj, Point? target, MoveType moveType, MoveNotice notice) => this._area.Move(obj, target, moveType, notice);

        public AreaChange? Step(ILocateable obj, MoveNotice notice, Func<bool> step) => this._area.Step(obj, notice, step);
    }

    /// <summary>An object which can't be observed.</summary>
    private sealed class FailingObject(GameMap map) : NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), map), IObservable
    {
        ValueTask IObservable.AddObserverAsync(IWorldObserver observer) => throw new NotSupportedException();
    }
}
