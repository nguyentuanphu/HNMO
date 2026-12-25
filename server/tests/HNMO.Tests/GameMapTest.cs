// <copyright file="GameMapTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using Nito.AsyncEx;

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.Pathfinding;

/// <summary>
/// Tests for the game map.
/// </summary>
[TestFixture]
public class GameMapTest
{
    private const byte ChunkSize = 8;

    /// <summary>
    /// An interface which combines several other interfaces which are needed in combination for this test.
    /// </summary>
    public interface ITestPlayer : ILocateable, IBucketMapObserver, IObservable, ISupportIdUpdate
    {
    }

    /// <summary>
    /// The first drop of a map has the id 0. Its removal is reported like any other, its id is used again, and a player who
    /// has already left doesn't remove it.
    /// </summary>
    [Test]
    public async ValueTask TheFirstDropIsRemovedLikeAnyOtherAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var removed = new List<ILocateable>();
        map.ObjectRemoved += args =>
        {
            removed.Add(args.Object);
            return ValueTask.CompletedTask;
        };
        var first = new DroppedMoney(1, new Point(100, 100), map);
        await map.AddAsync(first).ConfigureAwait(false);
        Assert.That(first.Id, Is.Zero);

        var formerPlayer = this.GetPlayer();
        formerPlayer.Object.Position = new Point(100, 100);
        await map.RemoveAsync(formerPlayer.Object).ConfigureAwait(false);
        Assert.That(map.GetObject(0), Is.SameAs(first));
        Assert.That(removed, Is.Empty);

        await map.RemoveAsync(first).ConfigureAwait(false);
        Assert.That(map.GetObject(0), Is.Null);
        Assert.That(removed, Is.EqualTo(new ILocateable[] { first }));
    }

    /// <summary>
    /// Tests if the discovery of players works when a new player is entering the map in the view range.
    /// </summary>
    [Test]
    public async ValueTask TestPlayerEntersMapAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();
        player1.Object.Position = new Point(100, 100);
        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);
        player1.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player2.Object))), Times.Once);
        player2.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player1.Object))), Times.Once);
        player1.Verify(p => p.LocateableAddedAsync(It.IsAny<ILocateable>()), Times.Once);
    }

    /// <summary>
    /// Tests if movements of a player into the view range of another player causes
    /// that the players get notified about each other as soon as they are in view range.
    /// </summary>
    [Test]
    public async ValueTask TestPlayerMovesInMapAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();

        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);

        await map.MoveAsync(player1.Object, new Point(100, 100), new AsyncLock(), 0).ConfigureAwait(false);

        player1.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player2.Object))), Times.Once);
        player1.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player1.Object))), Times.Once);
        player2.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player1.Object))), Times.Once);
        player2.Verify(p => p.LocateableAddedAsync(It.IsAny<ILocateable>()), Times.Once);
    }

    /// <summary>
    /// Tests if movements of a player out of the view range of another player causes
    /// that the players get notified about it.
    /// </summary>
    [Test]
    public async ValueTask PlayerMovesOutOfRangeAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();
        player1.Object.Position = new Point(101, 100);
        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);

        await map.MoveAsync(player1.Object, new Point(100, 130), new AsyncLock(), 0).ConfigureAwait(false);
        player1.Verify(p => p.LocateablesOutOfScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player2.Object))), Times.Once);
        player2.Verify(p => p.LocateableRemovedAsync(It.IsAny<ILocateable>()), Times.Once);
    }

    /// <summary>
    /// Tests if movements of a player into and out of the view range of another player causes
    /// that the players get notified about it.
    /// </summary>
    [Test]
    public async ValueTask PlayerMovesOutAndIntoTheRangeAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();
        player1.Object.Position = new Point(101, 100);
        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);

        player1.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player2.Object))), Times.Once);
        player2.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player1.Object))), Times.Once);
        player1.Verify(p => p.LocateableAddedAsync(It.IsAny<ILocateable>()), Times.Once);
        player1.Invocations.Clear();
        player2.Invocations.Clear();

        await map.MoveAsync(player1.Object, new Point(100, 130), new AsyncLock(), 0).ConfigureAwait(false);
        player1.Verify(p => p.LocateablesOutOfScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player2.Object))), Times.Once);
        player2.Verify(p => p.LocateableRemovedAsync(It.IsAny<ILocateable>()), Times.Once);
        player1.Invocations.Clear();
        player2.Invocations.Clear();

        await map.MoveAsync(player2.Object, new Point(101, 130), new AsyncLock(), 0).ConfigureAwait(false);
        player2.Verify(p => p.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(n => n.Contains(player1.Object))), Times.Once);
        player1.Verify(p => p.LocateableAddedAsync(It.IsAny<ILocateable>()), Times.Once);
    }

    /// <summary>
    /// Tests the performance of the movements. Not a standard test.
    /// </summary>
    /// [Test]
    public async ValueTask TestPerformanceMoveAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();
        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);

        var sw = new System.Diagnostics.Stopwatch();
        sw.Start();
        var moveLock = new AsyncLock();
        for (int i = 0; i < 1000; i++)
        {
            await map.MoveAsync(player1.Object, new Point((byte)(100 + (i % 30)), (byte)(100 + (i % 30))), moveLock, 0).ConfigureAwait(false);
        }

        sw.Stop();
        Console.WriteLine(sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// Tests if the players in view range get notified when another player leaves the map.
    /// </summary>
    [Test]
    public async ValueTask TestPlayerLeavesMapAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player1 = this.GetPlayer();
        player1.Object.Position = new Point(100, 100);
        await map.AddAsync(player1.Object).ConfigureAwait(false);
        var player2 = this.GetPlayer();
        player2.Object.Position = new Point(101, 100);
        await map.AddAsync(player2.Object).ConfigureAwait(false);
        await map.RemoveAsync(player2.Object).ConfigureAwait(false);
        Assert.AreEqual(player2.Object.ObservingBuckets.Count, 0);
        player1.Verify(p => p.LocateableRemovedAsync(It.IsAny<ILocateable>()), Times.Once);
        player2.Verify(p => p.LocateableRemovedAsync(It.IsAny<ILocateable>()), Times.Once);
        Assert.That(player1.Object.Observers.Count, Is.EqualTo(0));
        Assert.That(player2.Object.Observers.Count, Is.EqualTo(0));
    }

    /// <summary>
    /// Tests that tearing down a map releases the registrations it owns.
    /// </summary>
    [Test]
    public async ValueTask TearDownReleasesOwnedRegistrationsAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var registration = new Mock<IDisposable>();
        map.RegisterOwnedRegistration(registration.Object);
        registration.Verify(r => r.Dispose(), Times.Never);

        await map.TearDownAsync().ConfigureAwait(false);

        registration.Verify(r => r.Dispose(), Times.Once);
    }

    /// <summary>
    /// Tests that a registration which is added to an already torn down map, e.g. by a spawn which raced the
    /// teardown, is released right away instead of being kept by the map.
    /// </summary>
    [Test]
    public async ValueTask RegistrationOfTornDownMapIsReleasedImmediatelyAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        await map.TearDownAsync().ConfigureAwait(false);
        var registration = new Mock<IDisposable>();

        map.RegisterOwnedRegistration(registration.Object);

        registration.Verify(r => r.Dispose(), Times.Once);
    }

    /// <summary>
    /// Tests that removing an object does not immediately reuse its id on the next add while unused ids remain.
    /// </summary>
    [Test]
    public async ValueTask RemovedObjectIdIsNotReusedImmediatelyAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var first = this.GetPlayer();
        first.Object.Position = new Point(100, 100);
        await map.AddAsync(first.Object).ConfigureAwait(false);
        var firstId = (first.Object as ISupportIdUpdate).Id;

        await map.RemoveAsync(first.Object).ConfigureAwait(false);

        var second = this.GetPlayer();
        second.Object.Position = new Point(100, 100);
        await map.AddAsync(second.Object).ConfigureAwait(false);
        var secondId = (second.Object as ISupportIdUpdate).Id;

        Assert.That(secondId, Is.Not.EqualTo(firstId));
    }

    /// <summary>
    /// A player leaves the map (e.g. through a gate) while a step it still makes changes the zones it observes: it leaves
    /// anyway, and observes nothing afterwards.
    /// </summary>
    [Test]
    public async ValueTask PlayerLeavesWhileItsLastStepChangesTheZonesAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var other = this.GetPlayer();
        other.Object.Position = new Point(100, 100);
        await map.AddAsync(other.Object).ConfigureAwait(false);
        var player = this.GetPlayer();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);

        var seen = new List<ILocateable>();
        player.Setup(p => p.LocateablesOutOfScopeAsync(It.IsAny<IEnumerable<ILocateable>>()))
            .Returns((IEnumerable<ILocateable> objects) =>
            {
                using var enumerator = objects.GetEnumerator();
                Assert.That(enumerator.MoveNext(), "something was observed");
                do
                {
                    seen.Add(enumerator.Current);
                    if (seen.Count == 1)
                    {
                        // The step comes in the middle.
                        player.Object.ObservingBuckets.Add(new Bucket<ILocateable>(1));
                        player.Object.ObservingBuckets.RemoveAt(player.Object.ObservingBuckets.Count - 1);
                    }
                }
                while (enumerator.MoveNext());
                return ValueTask.CompletedTask;
            });

        await map.RemoveAsync(player.Object).ConfigureAwait(false);

        Assert.That(seen, Does.Contain(other.Object));
        Assert.That(player.Object.ObservingBuckets, Is.Empty);
    }

    /// <summary>
    /// A step which comes after the player left the map changes nothing there: no copy of the player stays behind.
    /// </summary>
    /// <param name="entersNextMap">If the player is already on the next map.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask LateMoveLeavesNoCopyBehindAsync(bool entersNextMap)
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var nextMap = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player = this.GetPlayerWithBuckets();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);
        await map.RemoveAsync(player.Object).ConfigureAwait(false);
        if (entersNextMap)
        {
            player.Object.Position = new Point(50, 50);
            await nextMap.AddAsync(player.Object).ConfigureAwait(false);
        }

        var position = player.Object.Position;
        var observed = player.Object.ObservingBuckets.ToList();
        await map.MoveAsync(player.Object, new Point(120, 120), new AsyncLock(), MoveType.Instant).ConfigureAwait(false);

        Assert.That(player.Object.Position, Is.EqualTo(position));
        Assert.That(player.Object.ObservingBuckets, Is.EqualTo(observed));
        Assert.That(await this.SeenByNewcomerAsync(map, new Point(120, 120)).ConfigureAwait(false), Does.Not.Contain(player.Object));
        if (entersNextMap)
        {
            Assert.That(await this.SeenByNewcomerAsync(nextMap, position).ConfigureAwait(false), Does.Contain(player.Object));
        }
    }

    /// <summary>
    /// The player leaves the map while its step to another zone is under way: no copy of the player stays behind.
    /// </summary>
    [Test]
    public async ValueTask LeavingDuringAMoveLeavesNoCopyBehindAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player = this.GetPlayerWithBuckets();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);
        var other = this.GetPlayer();
        other.Object.Position = new Point(100, 100);
        await map.AddAsync(other.Object).ConfigureAwait(false);

        // The other player is told between the two zones that the player left the first one.
        var left = false;
        other.Setup(o => o.LocateableRemovedAsync(player.Object)).Returns(async () =>
        {
            if (!left)
            {
                left = true;
                await map.RemoveAsync(player.Object).ConfigureAwait(false);
            }
        });

        await map.MoveAsync(player.Object, new Point(110, 110), new AsyncLock(), MoveType.Instant).ConfigureAwait(false);

        Assert.That(left, "left during the move");
        Assert.That(await this.SeenByNewcomerAsync(map, new Point(110, 110)).ConfigureAwait(false), Does.Not.Contain(player.Object));
        Assert.That(player.Object.ObservingBuckets, Is.Empty);
    }

    /// <summary>
    /// The player leaves the map and comes back to it, e.g. by a respawn, while its step to another zone is under way:
    /// it's there exactly once.
    /// </summary>
    [Test]
    public async ValueTask LeavingAndReturningDuringAMoveLeavesOneEntryAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player = this.GetPlayerWithBuckets();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);
        var other = this.GetPlayer();
        other.Object.Position = new Point(100, 100);
        await map.AddAsync(other.Object).ConfigureAwait(false);
        var returned = false;
        other.Setup(o => o.LocateableRemovedAsync(player.Object)).Returns(async () =>
        {
            if (!returned)
            {
                returned = true;
                await map.RespawnAsync(player.Object).ConfigureAwait(false);
            }
        });

        await map.MoveAsync(player.Object, new Point(110, 110), new AsyncLock(), MoveType.Instant).ConfigureAwait(false);

        Assert.That(returned, "returned during the move");
        var seen = await this.SeenByNewcomerAsync(map, new Point(110, 110)).ConfigureAwait(false);
        Assert.That(seen.Count(o => o == player.Object), Is.EqualTo(1));
    }

    /// <summary>
    /// The player leaves the map between the two zones of a step. Who sees both zones took the first message for a step,
    /// so it has to be told again when the player is gone.
    /// </summary>
    [Test]
    public async ValueTask LeavingDuringAMoveIsToldToObserversOfTheNextZoneAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player = this.GetPlayerWithBuckets();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);
        var other = this.GetPlayer();
        other.Object.Position = new Point(100, 100);
        await map.AddAsync(other.Object).ConfigureAwait(false);
        var left = false;
        var toldWhenGone = 0;
        other.Setup(o => o.LocateableRemovedAsync(player.Object)).Returns(async () =>
        {
            if (left)
            {
                toldWhenGone += ((IHasBucketInformation)player.Object).NewBucket is null && player.Object.Id != 0 ? 1 : 0;
                return;
            }

            left = true;
            await map.RemoveAsync(player.Object).ConfigureAwait(false);
            Assert.That(toldWhenGone, Is.GreaterThan(0), "told before the removal is complete");
        });

        await map.MoveAsync(player.Object, new Point(110, 110), new AsyncLock(), MoveType.Instant).ConfigureAwait(false);

        Assert.That(left, "left during the move");
    }

    /// <summary>
    /// A step which waits for another one doesn't count anymore when the player respawned meanwhile, also not on the same map.
    /// </summary>
    [Test]
    public async ValueTask WaitingMoveEndsWithTheStayOnTheMapAsync()
    {
        var map = new GameMap(new GameMapDefinition(), TimeSpan.FromSeconds(60), ChunkSize);
        var player = this.GetPlayerWithBuckets();
        player.Object.Position = new Point(100, 100);
        await map.AddAsync(player.Object).ConfigureAwait(false);
        var moveLock = new AsyncLock();
        Task move;
        using (await moveLock.LockAsync().ConfigureAwait(false))
        {
            move = map.MoveAsync(player.Object, new Point(120, 120), moveLock, MoveType.Instant).AsTask();
            player.Object.Position = new Point(50, 50);
            await map.RespawnAsync(player.Object).ConfigureAwait(false);
        }

        await move.ConfigureAwait(false);

        Assert.That(player.Object.Position, Is.EqualTo(new Point(50, 50)));
        Assert.That(await this.SeenByNewcomerAsync(map, new Point(50, 50)).ConfigureAwait(false), Does.Contain(player.Object));
        Assert.That(await this.SeenByNewcomerAsync(map, new Point(120, 120)).ConfigureAwait(false), Does.Not.Contain(player.Object));
    }

    /// <summary>
    /// Being told twice that a party member is gone counts once, and not at all if the member wasn't seen.
    /// </summary>
    [Test]
    public async ValueTask PartyMemberIsCountedOnceAsync()
    {
        var member = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var observer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(member).ConfigureAwait(false);
        await party.AddAsync(observer).ConfigureAwait(false);
        await member.RemoveObserverAsync(observer).ConfigureAwait(false);
        observer.Attributes![Stats.NearbyPartyMemberCount] = 0;

        await member.AddObserverAsync(observer).ConfigureAwait(false);
        await member.AddObserverAsync(observer).ConfigureAwait(false);
        Assert.That(observer.Attributes[Stats.NearbyPartyMemberCount], Is.EqualTo(1));

        await member.RemoveObserverAsync(observer).ConfigureAwait(false);
        await member.RemoveObserverAsync(observer).ConfigureAwait(false);
        Assert.That(observer.Attributes[Stats.NearbyPartyMemberCount], Is.EqualTo(0));
    }

    private Mock<ITestPlayer> GetPlayerWithBuckets()
    {
        var player = this.GetPlayer();
        player.As<IHasBucketInformation>().SetupProperty(p => p.NewBucket);
        player.As<IHasBucketInformation>().SetupProperty(p => p.OldBucket);
        player.As<IHasBucketInformation>().SetupProperty(p => p.MapEntry);
        return player;
    }

    private async ValueTask<List<ILocateable>> SeenByNewcomerAsync(GameMap map, Point position)
    {
        var seen = new List<ILocateable>();
        var newcomer = this.GetPlayer();
        newcomer.Object.Position = position;
        newcomer.Setup(p => p.NewLocateablesInScopeAsync(It.IsAny<IEnumerable<ILocateable>>()))
            .Callback((IEnumerable<ILocateable> objects) => seen.AddRange(objects));
        await map.AddAsync(newcomer.Object).ConfigureAwait(false);
        return seen;
    }

    private Mock<ITestPlayer> GetPlayer()
    {
        var player = new Mock<ITestPlayer>();
        player.SetupAllProperties();
        player.As<ILocateable>().SetupGet(p => p.Id).Returns(() => (player.Object as ISupportIdUpdate).Id);

        player.Setup(p => p.ObservingBuckets).Returns(new List<Bucket<ILocateable>>());
        player.Setup(p => p.Observers).Returns(new HashSet<IWorldObserver>());
        player.Setup(p => p.ObserverLock).Returns(new AsyncReaderWriterLock());
        player.Setup(p => p.InfoRange).Returns(20);
        player.Setup(p => p.AddObserverAsync(It.IsAny<IWorldObserver>())).Callback<IWorldObserver>(o => player.Object.Observers.Add(o));
        player.Setup(p => p.RemoveObserverAsync(It.IsAny<IWorldObserver>())).Callback<IWorldObserver>(o => player.Object.Observers.Remove(o));
        return player;
    }
}