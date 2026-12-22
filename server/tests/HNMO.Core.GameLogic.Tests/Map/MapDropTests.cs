// <copyright file="MapDropTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests items and money which lie on the ground.</summary>
[TestFixture]
internal class MapDropTests
{
    private ManualClock _clock = null!;

    private GameMap _map = null!;

    [SetUp]
    public void SetUp() => (this._clock, this._map) = (new(), new(new Model.GameMapDefinition { Id = Guid.NewGuid() }));

    /// <summary>After its time, a drop disappears.</summary>
    [Test]
    public async Task DropDisappearsAsync()
    {
        var observer = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(observer).ConfigureAwait(false);
        var expired = 0;
        var drop = this.CreateItem();
        drop.Expired += () =>
        {
            expired++;
            return default;
        };
        await this._map.AddAsync(drop).ConfigureAwait(false);
        this._clock.Advance(59_999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._map.GetDrop(0), Is.SameAs(drop));
        this._clock.Advance(1);
        Assert.That(() => (this._map.GetDrop(0), expired), Is.EqualTo(((MapDrop?)null, 1)).After(5000, 5));
        Assert.That(() => observer.TakeLog(), Is.EqualTo(new[] { "item 0 new", "gone 0" }).After(5000, 5000));
        Assert.That(drop.TryTake(), Is.False);
    }

    /// <summary>Only one player gets a drop.</summary>
    [Test]
    public async Task OnlyOneCanTakeADropAsync()
    {
        var drop = this.CreateItem();
        Assert.That(drop.TryTake(), Is.False, "It isn't on the ground yet.");
        await this._map.AddAsync(drop).ConfigureAwait(false);
        var winners = 0;
        Parallel.For(0, 16, _ => System.Threading.Interlocked.Add(ref winners, drop.TryTake() ? 1 : 0));
        Assert.That(winners, Is.EqualTo(1));
        await this._map.RemoveAsync(drop).ConfigureAwait(false);
        await drop.PutBackAsync().ConfigureAwait(false);
        Assert.That(drop.TryTake(), Is.False, "It was already picked up.");
    }

    /// <summary>If it doesn't fit after all, the drop stays for others, but not longer than its time.</summary>
    [Test]
    public async Task DropCanBePutBackAsync()
    {
        var expired = 0;
        var drop = new DroppedMoney(100, new Point(1, 1), this._map, TimeSpan.FromSeconds(15), clock: this._clock);
        drop.Expired += () =>
        {
            expired++;
            return default;
        };
        await this._map.AddAsync(drop).ConfigureAwait(false);
        Assert.That(drop.TryTake(), Is.True);
        await drop.PutBackAsync().ConfigureAwait(false);
        Assert.That(drop.TryTake(), Is.True);
        this._clock.Advance(15_000);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this._map.GetDrop(0), expired), Is.EqualTo(((MapDrop?)drop, 0)), "Somebody is just taking it.");
        await drop.PutBackAsync().ConfigureAwait(false);
        Assert.That((this._map.GetDrop(0), expired, drop.TryTake()), Is.EqualTo(((MapDrop?)null, 1, false)));
    }

    /// <summary>A drop which was picked up doesn't expire later.</summary>
    [Test]
    public async Task PickedUpDropDoesNotExpireAsync()
    {
        var expired = false;
        var drop = this.CreateItem();
        drop.Expired += () =>
        {
            expired = true;
            return default;
        };
        await this._map.AddAsync(drop).ConfigureAwait(false);
        drop.TryTake();
        await this._map.RemoveAsync(drop).ConfigureAwait(false);
        Assert.That(this._clock.RunningDelays, Is.Zero);
        this._clock.Advance(60_000);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(expired, Is.False);
    }

    /// <summary>The first who sees a drop can take it, even while others haven't been told about it yet.</summary>
    [Test]
    public async Task DropCanBeTakenAsSoonAsItIsSeenAsync()
    {
        var drop = this.CreateItem();
        bool? isTaken = null;
        var observer = new TestObserver { Position = new Point(1, 1) };
        await this._map.AddAsync(observer).ConfigureAwait(false);
        observer.BeforeView = () =>
        {
            isTaken ??= drop.TryTake();
            return default;
        };
        await this._map.AddAsync(drop).ConfigureAwait(false);
        Assert.That(isTaken, Is.True);
    }

    /// <summary>What has to happen at the end of a drop happens even if the client of an observer fails.</summary>
    [Test]
    public async Task DropExpiresDespiteOfAFailingViewAsync()
    {
        var expired = 0;
        var drop = this.CreateItem();
        drop.Expired += () =>
        {
            expired++;
            return default;
        };
        var observer = new TestObserver { Position = new Point(1, 1) };
        await this._map.AddAsync(observer).ConfigureAwait(false);
        await this._map.AddAsync(drop).ConfigureAwait(false);
        observer.BeforeView = () => throw new InvalidOperationException("no connection");
        this._clock.Advance(60_000);
        Assert.That(() => expired, Is.EqualTo(1).After(5000, 5));
    }

    /// <summary>What was taken doesn't come back by itself; only a new drop can lie on the ground.</summary>
    [Test]
    public async Task DropIsOnTheMapOnlyOnceAsync()
    {
        var drop = this.CreateItem();
        await this._map.AddAsync(drop).ConfigureAwait(false);
        await this._map.RemoveAsync(drop).ConfigureAwait(false);
        Assert.That(async () => await this._map.AddAsync(drop).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(this._map.GetDrop(0) ?? this._map.GetDrop(1), Is.Null);
    }

    /// <summary>An error at the end of a drop can be found in the log.</summary>
    [Test]
    public async Task ErrorAtTheEndIsLoggedAsync()
    {
        var logger = new TestLogger();
        this._map = new(new Model.GameMapDefinition { Id = Guid.NewGuid() }, logger: logger);
        var drop = this.CreateItem();
        drop.Expired += () => throw new NotSupportedException();
        await this._map.AddAsync(drop).ConfigureAwait(false);
        this._clock.Advance(60_000);
        Assert.That(() => logger.Errors.SingleOrDefault(), Is.InstanceOf<NotSupportedException>().After(5000, 5));
    }

    /// <summary>Items and money know who may take them.</summary>
    [Test]
    public void Owners()
    {
        Assert.That(this.CreateItem().Owners, Is.Null);
        var owner = new object();
        var item = new TemporaryItem();
        var drop = new DroppedItem(item, new Point(1, 2), this._map, TimeSpan.FromSeconds(60), [owner], this._clock);
        Assert.That((drop.Item, drop.Position, drop.CurrentMap, drop.Owners!.Single()), Is.EqualTo((item, new Point(1, 2), this._map, owner)));
        Assert.That(new DroppedMoney(1, new Point(1, 2), this._map, TimeSpan.FromSeconds(60), [owner], this._clock).Owners, Is.EqualTo(new[] { owner }));
    }

    private DroppedItem CreateItem() => new(new TemporaryItem(), new Point(1, 1), this._map, TimeSpan.FromSeconds(60), clock: this._clock);
}
