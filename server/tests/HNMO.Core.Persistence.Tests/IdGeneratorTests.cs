// <copyright file="IdGeneratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>Tests the <see cref="IdGenerator"/> with the vectors IDG-01 to IDG-09.</summary>
[TestFixture]
public class IdGeneratorTests
{
    /// <summary>Runs the steps of a vector: "7" expects the identifier 7, "&lt;7" gives 7 back and "x" expects that no identifier is left.</summary>
    /// <param name="first">The first value.</param>
    /// <param name="last">The last value.</param>
    /// <param name="policy">The policy.</param>
    /// <param name="steps">The steps.</param>
    [TestCase(0, 3, ReUsePolicy.ReUseOnNextRetrieve, "0 1 2 3 x", Description = "IDG-01")]
    [TestCase(1, 4, ReUsePolicy.ReUseOnNextRetrieve, "1 2 <2 <1 2 1 3 4 x", Description = "IDG-02")]
    [TestCase(10, 12, ReUsePolicy.ReUseWhenExceeded, "10 <10 11 12 10 x", Description = "IDG-03")]
    [TestCase(1, 2, ReUsePolicy.ReUseOnNextRetrieve, "1 2 <3 <2147483647 x <2 2", Description = "IDG-04")]
    [TestCase(10, 12, ReUsePolicy.ReUseOnNextRetrieve, "<0 <-5 0 -5 10", Description = "IDG-05")]
    [TestCase(5, 5, ReUsePolicy.ReUseOnNextRetrieve, "5 <5 <5 5 5 x", Description = "IDG-06")]
    [TestCase(42, 42, ReUsePolicy.ReUseWhenExceeded, "42 x <42 42 x", Description = "IDG-07")]
    [TestCase(10, 5, ReUsePolicy.ReUseWhenExceeded, "x <4 4", Description = "IDG-09")]
    [TestCase(int.MinValue, 5, ReUsePolicy.ReUseWhenExceeded, "x", Description = "The value before the first one isn't a number of this type anymore, so it starts at the end.")]
    public void StepsOfTheVector(int first, int last, ReUsePolicy policy, string steps)
    {
        var generator = new IdGenerator(first, last) { ReUseSetting = policy };
        foreach (var step in steps.Split(' '))
        {
            if (step == "x")
            {
                Assert.That(() => generator.GenerateId(), Throws.InvalidOperationException.With.Message.EqualTo("Maximum object id exceeded"));
            }
            else if (step[0] == '<')
            {
                generator.GiveBack(int.Parse(step[1..]));
            }
            else
            {
                Assert.That(generator.GenerateId(), Is.EqualTo(int.Parse(step)), steps);
            }
        }
    }

    /// <summary>IDG-01: Returned identifiers are used first, if nothing else is set.</summary>
    [Test]
    public void ReturnedIdentifiersAreUsedFirstByDefault()
    {
        Assert.That(new IdGenerator(0, 3).ReUseSetting, Is.EqualTo(ReUsePolicy.ReUseOnNextRetrieve));
        Assert.That((int)ReUsePolicy.ReUseOnNextRetrieve, Is.Zero);
        Assert.That((int)ReUsePolicy.ReUseWhenExceeded, Is.EqualTo(1));
    }

    /// <summary>IDG-08: No identifier is given twice or is too great, even if many ask at the same time.</summary>
    [Test]
    public void ManyCallersGetDifferentIdentifiers()
    {
        for (var round = 0; round < 200; round++)
        {
            var generator = new IdGenerator(32752, 32767) { ReUseSetting = ReUsePolicy.ReUseWhenExceeded };
            var (identifiers, failures) = Ask(generator, 24);
            Assert.That(identifiers, Is.EquivalentTo(Enumerable.Range(32752, 16)));
            Assert.That(failures, Is.EqualTo(8));

            generator.GiveBack(32752);
            generator.GiveBack(32767);
            (identifiers, failures) = Ask(generator, 8);
            Assert.That(identifiers, Is.EquivalentTo(new[] { 32752, 32767 }));
            Assert.That(failures, Is.EqualTo(6));
        }
    }

    /// <summary>The same with so many requests that threads meet each other often.</summary>
    [Test]
    public void BusyThreadsGetDifferentIdentifiers()
    {
        const int threads = 4;
        const int requests = 100_000;
        var generator = new IdGenerator(1, threads * requests);
        using var start = new Barrier(threads);
        var found = Enumerable.Range(0, threads).Select(_ => new int[requests]).ToArray();
        var workers = found.Select(identifiers => new Thread(() =>
        {
            start.SignalAndWait();
            for (var i = 0; i < requests; i++)
            {
                identifiers[i] = generator.GenerateId();
            }
        })).ToList();
        workers.ForEach(x => x.Start());
        workers.ForEach(x => x.Join());
        Assert.That(found.SelectMany(x => x).Order().SequenceEqual(Enumerable.Range(1, threads * requests)), Is.True);
    }

    private static (ConcurrentBag<int> Identifiers, int Failures) Ask(IdGenerator generator, int callers)
    {
        var identifiers = new ConcurrentBag<int>();
        var failures = 0;
        Parallel.For(0, callers, new ParallelOptions { MaxDegreeOfParallelism = callers }, _ =>
        {
            try
            {
                identifiers.Add(generator.GenerateId());
            }
            catch (InvalidOperationException)
            {
                Interlocked.Increment(ref failures);
            }
        });
        return (identifiers, failures);
    }
}
