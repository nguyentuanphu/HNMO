// <copyright file="GameMapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the observers on a map get to see.</summary>
[TestFixture]
internal class GameMapTests
{
    private const ushort First = MapObjectNumbers.FirstObjectNumber;

    private readonly ManualClock _clock = new();

    private GameMap _map = null!;

    [SetUp]
    public void SetUp() => this._map = new(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 7 });

    /// <summary>GL-LIFE-003: the bucket of a point.</summary>
    [Test]
    public void BucketsOfPoints()
    {
        var map = new BucketMap<ILocateable>();
        (byte X, byte Y)[] points = [(0, 0), (31, 31), (32, 0), (0, 32), (125, 130), (255, 255)];
        Assert.That(points.Select(x => map[new Point(x.X, x.Y)].Index), Is.EqualTo(new[] { 0, 0, 1, 8, 35, 63 }));
    }

    /// <summary>GL-LIFE-004: an observer watches four tiles more than its range.</summary>
    [Test]
    public async Task ObservedBucketsAsync()
    {
        var observer = await this.AddObserverAsync(35, 35).ConfigureAwait(false);
        Assert.That(observer.ObservingBuckets.Select(x => x.Index), Is.EqualTo(new[] { 0, 1, 8, 9 }));
        await this._map.RemoveAsync(observer).ConfigureAwait(false);
        Assert.That(observer.ObservingBuckets, Is.Empty);
    }

    /// <summary>GL-LIFE-005: the buckets change with the position (range 28 + 4).</summary>
    [Test]
    public async Task ObservedBucketsChangeAsync()
    {
        var npcs = new List<NonPlayerCharacter>();
        for (var index = 0; index < 24; index++)
        {
            npcs.Add(await this.AddNpcAsync((byte)((index % 8 * 32) + 1), (byte)((index / 8 * 32) + 1)).ConfigureAwait(false));
        }

        var observer = await this.AddObserverAsync(31, 40, 28).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"npc {Ids(0, 1, 8, 9, 16, 17)}" }));
        await this._map.MoveAsync(observer, new Point(64, 40), MoveType.Instant).ConfigureAwait(false);
        Assert.That(observer.ObservingBuckets.Select(x => x.Index).Order(), Is.EqualTo(new[] { 1, 2, 3, 9, 10, 11, 17, 18, 19 }));
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"out {Ids(0, 8, 16)}", $"npc {Ids(2, 3, 10, 11, 18, 19)}", $"moved {observer.Id} Instant 64/40" }));
        Assert.That(npcs.Where(x => x.Observers.Contains(observer)).Select(x => x.Id - First), Is.EqualTo(new[] { 1, 2, 3, 9, 10, 11, 17, 18, 19 }));

        static string Ids(params int[] indices) => string.Join(',', indices.Select(x => x + First));
    }

    /// <summary>A new object appears as new for everybody who sees its place, and it disappears with its removal.</summary>
    [Test]
    public async Task ObjectsAppearAndDisappearAsync()
    {
        var near = await this.AddObserverAsync(40, 40).ConfigureAwait(false);
        var far = await this.AddObserverAsync(200, 200).ConfigureAwait(false);
        var npc = await this.AddNpcAsync(33, 33).ConfigureAwait(false);
        Assert.That(near.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new" }));
        Assert.That(npc.Observers, Is.EqualTo(new[] { near }));

        var id = npc.Id;
        Assert.That(this._map.GetObject(id), Is.SameAs(npc));
        Assert.That(await this._map.RemoveAsync(npc).ConfigureAwait(false), Is.True);
        Assert.That(near.TakeLog(), Is.EqualTo(new[] { $"out {id}" }));
        Assert.That((npc.Observers.Count, this._map.GetObject(id)), Is.EqualTo((0, (ILocateable?)null)));
        Assert.That(await this._map.RemoveAsync(npc).ConfigureAwait(false), Is.False);
        Assert.That(far.TakeLog(), Is.Empty);
        Assert.That((near.Observers.Single(), far.Observers.Single()), Is.EqualTo((near, far)), "Everybody observes themselves.");
    }

    /// <summary>Whoever comes to a map sees what is already there. Whoever leaves isn't told anything more.</summary>
    [Test]
    public async Task ObserverComesAndLeavesAsync()
    {
        var npc = await this.AddNpcAsync(33, 33).ConfigureAwait(false);
        var item = this.CreateItem(34, 34);
        await this._map.AddAsync(item).ConfigureAwait(false);
        var money = new DroppedMoney(500, new Point(35, 36), this._map, TimeSpan.FromSeconds(15), this._clock);
        await this._map.AddAsync(money).ConfigureAwait(false);

        var observer = await this.AddObserverAsync(40, 40).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id}", "item 0", "money 500 at 35/36 1" }));
        await this._map.RemoveAsync(observer).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.Empty);
        Assert.That((npc.Observers.Count, item.Observers.Count, observer.Observers.Count, observer.Id), Is.EqualTo((0, 0, 0, (ushort)0)));
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.Empty);
    }

    /// <summary>A moving object tells those who still see it, and appears or disappears for the others.</summary>
    [Test]
    public async Task ObjectCrossesABorderAsync()
    {
        var left = await this.AddObserverAsync(10, 10).ConfigureAwait(false);
        var both = await this.AddObserverAsync(60, 10).ConfigureAwait(false);
        var right = await this.AddObserverAsync(85, 10).ConfigureAwait(false);
        var npc = await this.AddNpcAsync(30, 10).ConfigureAwait(false);
        Assert.That((left.TakeLog().Length, both.TakeLog().Length, right.TakeLog().Length), Is.EqualTo((1, 0, 0)));

        await this._map.MoveAsync(npc, new Point(33, 10), MoveType.Walk).ConfigureAwait(false);
        Assert.That(npc.Position, Is.EqualTo(new Point(33, 10)));
        Assert.That(left.TakeLog(), Is.EqualTo(new[] { $"out {npc.Id}" }));
        Assert.That(both.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id}" }));
        Assert.That(right.TakeLog(), Is.Empty);

        await this._map.MoveAsync(npc, new Point(65, 10), MoveType.Teleport).ConfigureAwait(false);
        Assert.That(both.TakeLog(), Is.EqualTo(new[] { $"moved {npc.Id} Teleport 65/10" }));
        Assert.That(right.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id}" }));
        Assert.That(npc.Observers, Is.EquivalentTo(new[] { both, right }));
    }

    /// <summary>Whoever moves is told too, except if the move only adopts what the client said.</summary>
    /// <param name="notice">Who is told.</param>
    /// <param name="self">Whether the moved observer is told.</param>
    /// <param name="other">Whether the others are told.</param>
    [TestCase(MoveNotice.Everybody, true, true)]
    [TestCase(MoveNotice.OnlyOthers, false, true)]
    [TestCase(MoveNotice.Nobody, false, false)]
    public async Task NoticesOfAMoveAsync(MoveNotice notice, bool self, bool other)
    {
        var moving = await this.AddObserverAsync(40, 40).ConfigureAwait(false);
        var watching = await this.AddObserverAsync(41, 41).ConfigureAwait(false);
        await this._map.MoveAsync(moving, new Point(42, 42), MoveType.Instant, notice).ConfigureAwait(false);
        string[] expected = [$"moved {moving.Id} Instant 42/42"];
        Assert.That(moving.TakeLog(), Is.EqualTo(self ? expected : []));
        Assert.That(watching.TakeLog(), Is.EqualTo(other ? expected : []));
        Assert.That(moving.Position, Is.EqualTo(new Point(42, 42)));
    }

    /// <summary>A step was already taken. The map only looks who sees the object now.</summary>
    [Test]
    public async Task StepAsync()
    {
        var left = await this.AddObserverAsync(10, 10).ConfigureAwait(false);
        var npc = await this.AddNpcAsync(31, 10).ConfigureAwait(false);
        left.TakeLog();
        npc.Position = new Point(32, 10);
        Assert.That(await this._map.UpdatePositionAsync(npc).ConfigureAwait(false), Is.True);
        Assert.That(left.TakeLog(), Is.EqualTo(new[] { $"out {npc.Id}" }));
        npc.Position = new Point(31, 10);
        await this._map.UpdatePositionAsync(npc).ConfigureAwait(false);
        Assert.That(left.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id}" }));
        npc.Position = new Point(30, 10);
        await this._map.UpdatePositionAsync(npc).ConfigureAwait(false);
        Assert.That(left.TakeLog(), Is.Empty);
    }

    /// <summary>A late move of an object which has already left changes nothing.</summary>
    [Test]
    public async Task ObjectWhichLeftDoesNotMoveAsync()
    {
        var npc = await this.AddNpcAsync(33, 33).ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        Assert.That(await this._map.MoveAsync(npc, new Point(1, 1), MoveType.Walk).ConfigureAwait(false), Is.False);
        Assert.That(await this._map.UpdatePositionAsync(npc).ConfigureAwait(false), Is.False);
        Assert.That(npc.Position, Is.EqualTo(new Point(33, 33)));
    }

    /// <summary>An object is on the map only once.</summary>
    [Test]
    public async Task ObjectCannotBeAddedTwiceAsync()
    {
        var npc = await this.AddNpcAsync(33, 33).ConfigureAwait(false);
        var id = npc.Id;
        Assert.That(async () => await this._map.AddAsync(npc).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(npc.Id, Is.EqualTo(id));
        var drop = this.CreateItem(1, 1);
        await this._map.AddAsync(drop).ConfigureAwait(false);
        Assert.That(async () => await this._map.AddAsync(drop).ConfigureAwait(false), Throws.InvalidOperationException, "The number 0 isn't special.");
        Assert.That(this._map.GetObject(id), Is.SameAs(npc));
        Assert.That((await this.AddNpcAsync(33, 33).ConfigureAwait(false)).Id, Is.EqualTo(id + 1));
    }

    /// <summary>Drops and other objects have their own numbers.</summary>
    [Test]
    public async Task NumbersAsync()
    {
        var (first, second, third) = (this.CreateItem(1, 1), this.CreateItem(1, 1), this.CreateItem(1, 1));
        await this._map.AddAsync(first).ConfigureAwait(false);
        await this._map.AddAsync(second).ConfigureAwait(false);
        var npc = await this.AddNpcAsync(1, 1).ConfigureAwait(false);
        Assert.That((first.Id, second.Id, npc.Id), Is.EqualTo(((ushort)0, (ushort)1, First)));
        Assert.That((this._map.GetDrop(1), this._map.GetDrop(First), this._map.GetObject(1)), Is.EqualTo(((MapDrop)second, (MapDrop?)null, (ILocateable)second)));
        await this._map.RemoveAsync(second).ConfigureAwait(false);
        await this._map.AddAsync(third).ConfigureAwait(false);
        Assert.That(third.Id, Is.EqualTo(1), "The number of a drop is used again at once.");
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        Assert.That((await this.AddNpcAsync(1, 1).ConfigureAwait(false)).Id, Is.EqualTo(First + 1));
    }

    /// <summary>Plug-ins hear about new and removed objects.</summary>
    [Test]
    public async Task EventsAsync()
    {
        var log = new List<string>();
        this._map.ObjectAdded += x => Write("added", x);
        this._map.ObjectRemoved += x => Write("removed", x);
        var npc = await this.AddNpcAsync(33, 33).ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { $"added {First} True", $"removed {First} True" }));

        ValueTask Write(string text, BucketItemEventArgs<ILocateable> args)
        {
            log.Add($"{text} {args.Item.Id} {args.Bucket.Index == 9}");
            return default;
        }
    }

    /// <summary>A client whose view fails doesn't stop the game or the views of others.</summary>
    [Test]
    public async Task FailingViewAsync()
    {
        var failing = await this.AddObserverAsync(40, 40).ConfigureAwait(false);
        var other = await this.AddObserverAsync(41, 41).ConfigureAwait(false);
        failing.BeforeView = () => throw new InvalidOperationException("no connection");
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), this._map) { Position = new Point(33, 33) };
        Assert.That(async () => await this._map.AddAsync(npc).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(other.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new" }));
        Assert.That(this._map.GetObject(npc.Id), Is.SameAs(npc));
        failing.BeforeView = null;
        await this._map.MoveAsync(npc, new Point(34, 34), MoveType.Walk).ConfigureAwait(false);
        Assert.That(failing.TakeLog(), Is.EqualTo(new[] { $"moved {npc.Id} Walk 34/34" }), "Later views still come.");
    }

    /// <summary>A view may use the map itself, also for the same observer.</summary>
    [Test]
    public async Task ViewUsesTheMapAsync()
    {
        var observer = await this.AddObserverAsync(40, 40).ConfigureAwait(false);
        observer.BeforeView = async () =>
        {
            observer.BeforeView = null;
            await this._map.MoveAsync(observer, new Point(41, 41), MoveType.Instant).ConfigureAwait(false);
        };
        var npc = await this.AddNpcAsync(33, 33).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new", $"moved {observer.Id} Instant 41/41" }));
    }

    /// <summary>Whatever moves, everybody sees exactly the objects in the buckets around them.</summary>
    /// <param name="seed">The seed of the random moves.</param>
    [Test]
    public async Task RandomMovesAsync([Range(1, 20)] int seed)
    {
        var random = new Random(seed);
        var observers = new List<TestObserver>();
        var objects = new List<ILocateable>();
        for (var i = 0; i < 400; i++)
        {
            var point = new Point((byte)random.Next(256), (byte)random.Next(256));
            switch (random.Next(10))
            {
                case 0 when observers.Count < 8:
                    observers.Add(await this.AddObserverAsync(point.X, point.Y, random.Next(40)).ConfigureAwait(false));
                    objects.Add(observers[^1]);
                    break;
                case 1 or 2:
                    objects.Add(await this.AddNpcAsync(point.X, point.Y).ConfigureAwait(false));
                    break;
                case 3 when objects.Count > 0:
                    var leaving = objects[random.Next(objects.Count)];
                    objects.Remove(leaving);
                    observers.RemoveAll(x => x == leaving);
                    await this._map.RemoveAsync(leaving).ConfigureAwait(false);
                    break;
                default:
                    if (objects.Count > 0)
                    {
                        await this._map.MoveAsync(objects[random.Next(objects.Count)], point, MoveType.Walk, (MoveNotice)random.Next(3)).ConfigureAwait(false);
                    }

                    break;
            }

            VerifyViews(observers, objects);
        }
    }

    /// <summary>The same with many threads: in the end everybody sees the right objects, and nothing appeared twice.</summary>
    [Test]
    public async Task ManyMovesAtTheSameTimeAsync()
    {
        var observers = new List<TestObserver>();
        for (var i = 0; i < 12; i++)
        {
            observers.Add(await this.AddObserverAsync((byte)(i * 20), 100).ConfigureAwait(false));
            observers[^1].BeforeView = async () => await Task.Yield();
        }

        var npcs = new List<NonPlayerCharacter>();
        for (var i = 0; i < 40; i++)
        {
            npcs.Add(await this.AddNpcAsync((byte)(i * 6), 100).ConfigureAwait(false));
        }

        List<ILocateable> objects = [.. observers, .. npcs];
        await Task.WhenAll(objects.Select((x, i) => Task.Run(async () =>
        {
            var random = new Random(i);
            for (var step = 0; step < 300; step++)
            {
                await this._map.MoveAsync(x, new Point((byte)random.Next(256), (byte)random.Next(256)), MoveType.Walk).ConfigureAwait(false);
                if (x is NonPlayerCharacter && step % 50 == 49)
                {
                    await this._map.RemoveAsync(x).ConfigureAwait(false);
                    await this._map.AddAsync(x).ConfigureAwait(false);
                }
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        VerifyViews(observers, objects);
    }

    private static void VerifyViews(List<TestObserver> observers, List<ILocateable> objects)
    {
        foreach (var observer in observers)
        {
            var buckets = MapSectors.GetIndicesInRange(observer.Position, observer.InfoRange + 4);
            var expected = objects.Where(x => buckets.Contains(MapSectors.GetIndex(x.Position))).ToList();
            Assert.That(observer.Mistakes, Is.Empty);
            Assert.That(observer.Visible, Is.EquivalentTo(expected.OfType<NonPlayerCharacter>().Select(x => x.Id)));
            Assert.That(objects.Where(x => ((IObservable)x).Observers.Contains(observer)), Is.EquivalentTo(expected));
        }
    }

    private async Task<TestObserver> AddObserverAsync(byte x, byte y, int range = 12)
    {
        var result = new TestObserver { Position = new Point(x, y), InfoRange = range, CurrentMap = this._map };
        await this._map.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private async Task<NonPlayerCharacter> AddNpcAsync(byte x, byte y)
    {
        var result = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition(), this._map) { Position = new Point(x, y) };
        await this._map.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private DroppedItem CreateItem(byte x, byte y) => new(new TemporaryItem(), new Point(x, y), this._map, TimeSpan.FromSeconds(60), clock: this._clock);
}
