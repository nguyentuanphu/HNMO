// <copyright file="BucketAreaOfInterestManagerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Nito.AsyncEx;

/// <summary>
/// Unit tests for <see cref="BucketAreaOfInterestManager"/>.
/// </summary>
[TestFixture]
public sealed class BucketAreaOfInterestManagerTests
{
    /// <summary>Verifies adding, querying range, and removing an object.</summary>
    [Test]
    public async Task AddAndRemoveObject_UpdatesRangeQueriesAsync()
    {
        var manager = new BucketAreaOfInterestManager(16);
        var obj = new TestLocateable(new Point(10, 10));

        await manager.AddObjectAsync(obj).ConfigureAwait(false);
        Assert.That(manager.GetInRange(new Point(12, 12), 8), Has.Member(obj));

        await manager.RemoveObjectAsync(obj).ConfigureAwait(false);
        Assert.That(manager.GetInRange(new Point(12, 12), 8), Is.Empty);
    }

    /// <summary>Verifies moving across buckets updates observer scopes and notifies in/out of scope.</summary>
    [Test]
    public async Task MoveObjectAcrossBuckets_NotifiesObserverAsync()
    {
        var manager = new BucketAreaOfInterestManager(8);
        var observer = new Mock<IBucketMapObserver>();
        var locObserver = observer.As<ILocateable>();
        locObserver.SetupProperty(o => o.Position, new Point(4, 4));
        observer.Setup(o => o.InfoRange).Returns(8);
        observer.Setup(o => o.ObservingBuckets).Returns(new List<Bucket<ILocateable>>());
        observer.Setup(o => o.NewLocateablesInScopeAsync(It.IsAny<IEnumerable<ILocateable>>())).Returns(ValueTask.CompletedTask);
        observer.Setup(o => o.LocateablesOutOfScopeAsync(It.IsAny<IEnumerable<ILocateable>>())).Returns(ValueTask.CompletedTask);

        var obs = locObserver.Object;
        var farObj = new TestLocateable(new Point(80, 80));

        await manager.AddObjectAsync(farObj).ConfigureAwait(false);
        await manager.AddObjectAsync(obs).ConfigureAwait(false);

        await manager.MoveObjectAsync(obs, new Point(80, 80), new AsyncLock(), MoveType.Teleport, notifyMovedObject: false, notifyObservers: false).ConfigureAwait(false);

        Assert.That(obs.Position, Is.EqualTo(new Point(80, 80)));
        observer.Verify(o => o.NewLocateablesInScopeAsync(It.Is<IEnumerable<ILocateable>>(items => items.Contains(farObj))), Times.AtLeastOnce);
    }

    /// <summary>Verifies moving an object after it was removed from the map is a safe no-op.</summary>
    [Test]
    public async Task MoveObjectAsync_AfterRemoval_DoesNothingAsync()
    {
        var manager = new BucketAreaOfInterestManager(16);
        var obj = new TestBucketedLocateable(new Point(10, 10));
        await manager.AddObjectAsync(obj).ConfigureAwait(false);
        await manager.RemoveObjectAsync(obj).ConfigureAwait(false);

        await manager.MoveObjectAsync(obj, new Point(50, 50), new AsyncLock(), MoveType.Teleport, notifyMovedObject: false, notifyObservers: false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(obj.Position, Is.EqualTo(new Point(10, 10)));
            Assert.That(manager.GetInRange(new Point(50, 50), 16), Is.Empty);
        });
    }

    private sealed class TestLocateable(Point position) : ILocateable
    {
        public ushort Id => 1;

        public GameMap CurrentMap => null!;

        public Point Position { get; set; } = position;
    }

    private sealed class TestBucketedLocateable(Point position) : ILocateable, IHasBucketInformation
    {
        public ushort Id => 2;

        public GameMap CurrentMap => null!;

        public Point Position { get; set; } = position;

        public Bucket<ILocateable>? NewBucket { get; set; }

        public Bucket<ILocateable>? OldBucket { get; set; }

        public MapEntry? MapEntry { get; set; }
    }
}
