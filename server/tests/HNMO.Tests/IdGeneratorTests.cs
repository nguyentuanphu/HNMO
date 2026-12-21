// <copyright file="IdGeneratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Persistence;

/// <summary>
/// Tests for <see cref="IdGenerator"/>.
/// </summary>
[TestFixture]
public class IdGeneratorTests
{
    /// <summary>
    /// Verifies that <see cref="IdGenerator.ReUsePolicy.ReUseWhenExceeded"/> skips immediate reuse,
    /// hands out returned ids after reaching max, and throws once exhausted.
    /// </summary>
    [Test]
    public void ReUseWhenExceededDefersReuseUntilExhausted()
    {
        var generator = new IdGenerator(10, 12)
        {
            ReUseSetting = IdGenerator.ReUsePolicy.ReUseWhenExceeded,
        };

        Assert.That(generator.GenerateId(), Is.EqualTo(10));
        generator.GiveBack(10);

        Assert.That(generator.GenerateId(), Is.EqualTo(11));
        Assert.That(generator.GenerateId(), Is.EqualTo(12));
        Assert.That(generator.GenerateId(), Is.EqualTo(10));
        Assert.Throws<InvalidOperationException>(() => generator.GenerateId());
    }

    /// <summary>
    /// Verifies that <see cref="IdGenerator.ReUsePolicy.ReUseOnNextRetrieve"/> immediately reuses returned ids
    /// and throws once exhausted with no returned ids available.
    /// </summary>
    [Test]
    public void ReUseOnNextRetrieveReusesImmediatelyAndThrowsWhenExhausted()
    {
        var generator = new IdGenerator(1, 2)
        {
            ReUseSetting = IdGenerator.ReUsePolicy.ReUseOnNextRetrieve,
        };

        Assert.That(generator.GenerateId(), Is.EqualTo(1));
        generator.GiveBack(1);
        Assert.That(generator.GenerateId(), Is.EqualTo(1));
        Assert.That(generator.GenerateId(), Is.EqualTo(2));
        Assert.Throws<InvalidOperationException>(() => generator.GenerateId());
    }

    /// <summary>
    /// Verifies under contention at the upper bound that <see cref="IdGenerator.GenerateId"/> never overshoots max,
    /// never hands out duplicates, and continues reusing returned ids after exhaustion.
    /// </summary>
    [Test]
    public void ConcurrentGenerateIdNeverExceedsMaxOrDuplicates()
    {
        const int first = 0x7FF0;
        const int max = 0x7FFF;
        const int capacity = max - first + 1;
        const int threads = 24;

        for (int round = 0; round < 50; round++)
        {
            var generator = new IdGenerator(first, max)
            {
                ReUseSetting = IdGenerator.ReUsePolicy.ReUseWhenExceeded,
            };

            var ids = new ConcurrentBag<int>();
            var exhausted = 0;
            using var gate = new Barrier(threads);

            Parallel.For(0, threads, _ =>
            {
                gate.SignalAndWait();
                try
                {
                    ids.Add(generator.GenerateId());
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Increment(ref exhausted);
                }
            });

            Assert.That(ids.Count, Is.EqualTo(capacity));
            Assert.That(exhausted, Is.EqualTo(threads - capacity));
            Assert.That(ids.All(id => id >= first && id <= max), Is.True);
            Assert.That(ids.Distinct().Count(), Is.EqualTo(capacity));

            generator.GiveBack(first);
            generator.GiveBack(max);
            var reused = new ConcurrentBag<int>();
            var reusedExhausted = 0;
            using var reuseGate = new Barrier(8);

            Parallel.For(0, 8, _ =>
            {
                reuseGate.SignalAndWait();
                try
                {
                    reused.Add(generator.GenerateId());
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Increment(ref reusedExhausted);
                }
            });

            Assert.That(reused.Order(), Is.EqualTo(new[] { first, max }));
            Assert.That(reusedExhausted, Is.EqualTo(6));
        }
    }
}
