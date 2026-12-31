// <copyright file="BucketTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;

/// <summary>
/// Tests for the <see cref="Bucket{T}"/>.
/// </summary>
[TestFixture]
public class BucketTest
{
    /// <summary>
    /// Whoever looks at the items keeps nobody from adding and removing some, and sees those of the moment when it began.
    /// Otherwise, readers and writers wait for each other, and in a crowd they block all threads of the server.
    /// </summary>
    [Test]
    public async Task ReadersDontHoldUpWritersAsync()
    {
        var bucket = new Bucket<string>(4);
        await bucket.AddAsync("first").ConfigureAwait(false);
        await bucket.AddAsync("second").ConfigureAwait(false);

        var seen = new List<string>();
        foreach (var item in bucket)
        {
            seen.Add(item);
            await bucket.RemoveAsync(item).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await bucket.AddAsync(item + " again").AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        Assert.That(seen, Is.EqualTo(new[] { "first", "second" }));
        Assert.That(bucket, Is.EqualTo(new[] { "first again", "second again" }));
        Assert.That(bucket.Count, Is.EqualTo(2));
    }

    /// <summary>
    /// Many players come to and leave the same place at once, while everybody looks who is there. It goes on without a halt.
    /// </summary>
    [Test]
    [NonParallelizable]
    public async Task CrowdDoesNotHaltTheServerAsync()
    {
        const int people = 400;
        const int rounds = 50;
        var bucket = new Bucket<string>(people);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var everybody = Enumerable.Range(0, people).Select(number => Task.Run(async () =>
        {
            var name = number.ToString();
            for (var i = 0; i < rounds; i++)
            {
                await bucket.AddAsync(name).ConfigureAwait(false);
                Assert.That(bucket.Contains(name), Is.True);
                await Task.Yield();
                await bucket.RemoveAsync(name).ConfigureAwait(false);
                await Task.Yield();
            }
        })).ToList();
        var isDone = await Task.WhenAny(Task.WhenAll(everybody), Task.Delay(TimeSpan.FromSeconds(20))).ContinueWith(_ => true, TaskScheduler.Default).ConfigureAwait(false)
            && everybody.All(task => task.IsCompletedSuccessfully);
        TestContext.Out.WriteLine($"{watch.ElapsedMilliseconds} ms, {everybody.Count(task => task.IsCompleted)} of {people} finished, {System.Threading.ThreadPool.ThreadCount} threads");
        Assert.That(isDone, Is.True);
        Assert.That(bucket.Count, Is.Zero);
    }
}
