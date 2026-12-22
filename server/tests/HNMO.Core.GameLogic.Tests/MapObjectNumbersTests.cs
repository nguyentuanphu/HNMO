// <copyright file="MapObjectNumbersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Views;

/// <summary>
/// Tests the numbers of the objects on a map.
/// </summary>
[TestFixture]
internal class MapObjectNumbersTests
{
    [Test]
    public void DropsAndObjectsHaveTheirOwnRanges()
    {
        var numbers = new MapObjectNumbers();
        var drops = Enumerable.Range(0, 512).Select(_ => (int)numbers.TakeForDrop()).ToArray();
        var objects = Enumerable.Range(0, 32_767 - 512).Select(_ => (int)numbers.TakeForObject()).ToArray();

        Assert.That(drops, Is.EquivalentTo(Enumerable.Range(0, 512)));
        Assert.That(objects.Order(), Is.EqualTo(Enumerable.Range(513, 32_767 - 512)));
        Assert.That(objects, Does.Not.Contain(ViewExtensions.ConstantPlayerId));
        Assert.That(() => numbers.TakeForDrop(), Throws.InvalidOperationException);
        Assert.That(() => numbers.TakeForObject(), Throws.InvalidOperationException);
    }

    [Test]
    public void ReleasedNumberCanBeTakenAgain()
    {
        var numbers = new MapObjectNumbers();
        TakeAll(numbers);
        numbers.Release(77);
        numbers.Release(30_000);

        Assert.That(numbers.TakeForDrop(), Is.EqualTo(77));
        Assert.That(numbers.TakeForObject(), Is.EqualTo(30_000));
    }

    /// <summary>Numbers of drops are reused at once. Those of objects rest until every other one was used.</summary>
    [Test]
    public void DropsReuseNumbersBeforeObjectsDo()
    {
        var numbers = new MapObjectNumbers();
        for (var i = 0; i < 5; i++)
        {
            Assert.That(numbers.TakeForDrop(), Is.EqualTo(i));
            Assert.That(numbers.TakeForObject(), Is.EqualTo(513 + i));
        }

        foreach (var released in new ushort[] { 3, 1, 516, 514 })
        {
            numbers.Release(released);
        }

        Assert.That(new[] { numbers.TakeForDrop(), numbers.TakeForDrop(), numbers.TakeForDrop() }, Is.EqualTo(new[] { 3, 1, 5 }));
        Assert.That(Enumerable.Range(0, 32_767 - 517).Select(_ => (int)numbers.TakeForObject()), Is.EqualTo(Enumerable.Range(518, 32_767 - 517)));
        Assert.That(new[] { numbers.TakeForObject(), numbers.TakeForObject() }, Is.EqualTo(new[] { 516, 514 }));
        Assert.That(() => numbers.TakeForObject(), Throws.InvalidOperationException);
    }

    [Test]
    public void ZeroIsNeverReused()
    {
        var numbers = new MapObjectNumbers();
        TakeAll(numbers);
        numbers.Release(0);

        Assert.That(() => numbers.TakeForDrop(), Throws.InvalidOperationException);
    }

    [TestCase(77)]
    [TestCase(600)]
    [TestCase(ViewExtensions.ConstantPlayerId)]
    [TestCase(0x8000)]
    [TestCase(0xFFFF)]
    public void ReleasingAnUnusedNumberChangesNothing(int unused)
    {
        var numbers = new MapObjectNumbers();
        numbers.Release((ushort)unused);
        var taken = TakeAll(numbers);

        Assert.That(taken, Is.Unique);
        Assert.That(taken, Has.Count.EqualTo(32_767));
        numbers.Release(77);
        numbers.Release(77);
        Assert.That(numbers.TakeForDrop(), Is.EqualTo(77));
        Assert.That(() => numbers.TakeForDrop(), Throws.InvalidOperationException);
    }

    [Test]
    public void NumbersInUseStayUniqueWithManyThreads()
    {
        var numbers = new MapObjectNumbers();
        var inUse = new System.Collections.Concurrent.ConcurrentDictionary<ushort, bool>();
        var duplicates = 0;
        System.Threading.Tasks.Parallel.For(0, 8, thread =>
        {
            var input = new Random(thread);
            var mine = new Queue<ushort>();
            for (var i = 0; i < 20_000; i++)
            {
                if (mine.Count < 40 && input.Next(5) < 3)
                {
                    var number = i % 2 == 0 ? numbers.TakeForDrop() : numbers.TakeForObject();
                    mine.Enqueue(number);
                    if (!inUse.TryAdd(number, true))
                    {
                        System.Threading.Interlocked.Increment(ref duplicates);
                    }
                }
                else if (mine.TryDequeue(out var number))
                {
                    inUse.TryRemove(number, out _);
                    numbers.Release(number);
                }
            }
        });

        Assert.That(duplicates, Is.Zero);
    }

    [Test]
    public void PlayersSeeThemselvesUnderAConstantNumber()
    {
        var player = new MapObject(600);
        var other = new MapObject(600);

        Assert.That(player.GetId(player), Is.EqualTo(0x200));
        Assert.That(other.GetId(player), Is.EqualTo(600));
        Assert.That(((IIdentifiable?)null).GetId(player), Is.Zero);
    }

    private static List<ushort> TakeAll(MapObjectNumbers numbers)
    {
        return Enumerable.Range(0, 32_767).Select(i => i < 512 ? numbers.TakeForDrop() : numbers.TakeForObject()).ToList();
    }

    private sealed record MapObject(ushort Id) : IIdentifiable;
}
