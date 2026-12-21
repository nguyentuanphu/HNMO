// <copyright file="CoreDeterminismSeamTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for the Wave 0 determinism seam (<see cref="IRandomSource"/>, <see cref="Rand"/>,
/// <see cref="IClock"/>, <see cref="FixedClock"/>, and <see cref="GameClock"/>).
/// </summary>
[TestFixture]
public sealed class CoreDeterminismSeamTests
{
    /// <summary>
    /// Verifies that default <see cref="Rand"/> and <see cref="GameClock"/> resolve to the system implementations
    /// and produce valid runtime values.
    /// </summary>
    [Test]
    public void DefaultsUseSystemImplementationsAndBehaveNormally()
    {
        Assert.That(Rand.Current, Is.SameAs(SystemRandomSource.Instance));
        Assert.That(GameClock.Current, Is.SameAs(SystemClock.Instance));

        for (var i = 0; i < 64; i++)
        {
            var value = Rand.NextInt(10, 20);
            Assert.That(value, Is.InRange(10, 19));

            var unsigned = Rand.NextUInt(5, 9);
            Assert.That(unsigned, Is.InRange(5u, 8u));

            var fraction = Rand.NextDouble();
            Assert.That(fraction, Is.GreaterThanOrEqualTo(0.0).And.LessThan(1.0));
        }

        Assert.That(Rand.NextRandomBool(0), Is.False);
        Assert.That(Rand.NextRandomBool(100), Is.True);
        Assert.That(Rand.NextRandomBool(0.0), Is.False);
        Assert.That(Rand.GetRandomizer().NextInt(3, 4), Is.EqualTo(3));

        var before = DateTime.UtcNow;
        var clockUtc = GameClock.UtcNow;
        var after = DateTime.UtcNow;
        Assert.That(clockUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(clockUtc, Is.InRange(before.AddSeconds(-1), after.AddSeconds(1)));

        var offset = GameClock.UtcNowOffset;
        Assert.That(offset.Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(GameClock.TimeZone, Is.EqualTo(TimeZoneInfo.Local));
        Assert.That(
            GameClock.LocalNow,
            Is.EqualTo(TimeZoneInfo.ConvertTimeFromUtc(clockUtc, GameClock.TimeZone)).Within(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// Verifies that identical fixed seeds produce identical sequences across repeated runs
    /// and across edge seeds (0, non-zero, max).
    /// </summary>
    /// <param name="seed">The seed to test.</param>
    [TestCase(0UL)]
    [TestCase(42UL)]
    [TestCase(1234567890123456789UL)]
    [TestCase(ulong.MaxValue)]
    public void SeededRandomSourceIsDeterministicAcrossRepeatedRuns(ulong seed)
    {
        var first = CaptureSequence(seed);
        var second = CaptureSequence(seed);

        Assert.That(second.Ints, Is.EqualTo(first.Ints));
        Assert.That(second.UInts, Is.EqualTo(first.UInts));
        Assert.That(second.Doubles, Is.EqualTo(first.Doubles));
        Assert.That(second.Bools, Is.EqualTo(first.Bools));
        Assert.That(first.Doubles, Has.All.GreaterThanOrEqualTo(0.0).And.LessThan(1.0));
        Assert.That(first.Ints, Has.All.InRange(-50, 49));
        Assert.That(first.UInts, Has.All.InRange(10u, 99u));

        var other = CaptureSequence(seed == ulong.MaxValue ? 1UL : seed + 1UL);
        Assert.That(other.Ints, Is.Not.EqualTo(first.Ints));
    }

    /// <summary>
    /// Verifies <see cref="SeededRandomSource"/> boundary and validation behavior.
    /// </summary>
    [Test]
    public void SeededRandomSourceHandlesBoundsAndValidation()
    {
        var seeded = new SeededRandomSource(99UL);
        Assert.That(seeded.Seed, Is.EqualTo(99UL));
        Assert.That(seeded.NextInt(7, 7), Is.EqualTo(7));
        Assert.That(seeded.NextInt(int.MinValue, int.MaxValue), Is.InRange(int.MinValue, int.MaxValue - 1));
        Assert.That(seeded.NextRandomBool(0), Is.False);
        Assert.That(seeded.NextRandomBool(100), Is.True);
        Assert.That(seeded.NextRandomBool(0.0), Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => seeded.NextInt(10, 9));
        Assert.Throws<ArgumentNullException>(() => Rand.UseScope(null!));
        Assert.Throws<ArgumentNullException>(() => GameClock.UseScope(null!));
    }

    /// <summary>
    /// Verifies that captured <see cref="Rand.GetRandomizer"/> references delegate through
    /// active <see cref="Rand.UseScope"/> overrides.
    /// </summary>
    [Test]
    public void CapturedRandomizerRespectsAmbientScope()
    {
        var captured = Rand.GetRandomizer();
        var directExpected = new SeededRandomSource(777UL);
        var expectedValues = Enumerable.Range(0, 16).Select(_ => directExpected.NextInt(0, 1000)).ToArray();

        using (Rand.UseScope(new SeededRandomSource(777UL)))
        {
            var actualValues = Enumerable.Range(0, 16).Select(_ => captured.NextInt(0, 1000)).ToArray();
            Assert.That(actualValues, Is.EqualTo(expectedValues));
        }

        Assert.That(Rand.Current, Is.SameAs(SystemRandomSource.Instance));
    }

    /// <summary>
    /// Verifies that concurrent tasks running under separate <see cref="Rand.UseScope"/> instances
    /// never leak state into one another or into the caller.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RandScopeIsIsolatedAcrossConcurrentTasksAsync()
    {
        var seeds = new ulong[] { 101, 202, 303, 404, 505, 606 };
        var expected = seeds.ToDictionary(s => s, s => CaptureSequence(s).Ints);

        var tasks = seeds.Select(async seed =>
        {
            using (Rand.UseScope(new SeededRandomSource(seed)))
            {
                var results = new int[32];
                for (var i = 0; i < results.Length; i++)
                {
                    results[i] = Rand.NextInt(-50, 50);
                    await Task.Yield();
                }

                return (Seed: seed, Results: results);
            }
        }).ToArray();

        var completed = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var (seed, results) in completed)
        {
            Assert.That(results, Is.EqualTo(expected[seed]), $"Task with seed {seed} suffered ambient leakage.");
        }

        Assert.That(Rand.Current, Is.SameAs(SystemRandomSource.Instance));
    }

    /// <summary>
    /// Verifies <see cref="FixedClock"/> produces exact timestamps in both UTC and Sydney time
    /// across standard time (AEST, UTC+10) and daylight saving time (AEDT, UTC+11),
    /// using cross-platform resolution compatible with Windows and Linux CI runners.
    /// </summary>
    [Test]
    public void FixedClockProducesExactTimestampsForUtcAndSydney()
    {
        var winterUtc = new DateTime(2026, 7, 15, 14, 30, 0, DateTimeKind.Utc);
        var summerUtc = new DateTime(2026, 11, 15, 14, 30, 0, DateTimeKind.Utc);

        var utcClock = new FixedClock(winterUtc, TimeZoneInfo.Utc);
        Assert.That(utcClock.UtcNow, Is.EqualTo(winterUtc));
        Assert.That(utcClock.UtcNow.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(utcClock.UtcNowOffset, Is.EqualTo(new DateTimeOffset(winterUtc, TimeSpan.Zero)));
        Assert.That(utcClock.TimeZone, Is.EqualTo(TimeZoneInfo.Utc));
        Assert.That(utcClock.LocalNow, Is.EqualTo(winterUtc));

        // Resolves "AUS Eastern Standard Time" on Windows and maps cleanly to "Australia/Sydney" on Linux.
        var sydneyZone = HnmoTime.ResolveZone("AUS Eastern Standard Time");
        var sydneyClock = new FixedClock(winterUtc, sydneyZone);
        Assert.That(sydneyClock.UtcNow, Is.EqualTo(winterUtc));
        Assert.That(sydneyClock.LocalNow, Is.EqualTo(new DateTime(2026, 7, 16, 0, 30, 0)));

        sydneyClock.Set(summerUtc);
        Assert.That(sydneyClock.UtcNow, Is.EqualTo(summerUtc));
        Assert.That(sydneyClock.LocalNow, Is.EqualTo(new DateTime(2026, 11, 16, 1, 30, 0)));

        sydneyClock.Advance(TimeSpan.FromMinutes(90));
        Assert.That(sydneyClock.UtcNow, Is.EqualTo(new DateTime(2026, 11, 15, 16, 0, 0, DateTimeKind.Utc)));
        Assert.That(sydneyClock.LocalNow, Is.EqualTo(new DateTime(2026, 11, 16, 3, 0, 0)));

        var fromOffset = new FixedClock(new DateTimeOffset(2026, 11, 16, 1, 30, 0, TimeSpan.FromHours(11)), sydneyZone);
        Assert.That(fromOffset.UtcNow, Is.EqualTo(summerUtc));
        Assert.That(fromOffset.LocalNow, Is.EqualTo(new DateTime(2026, 11, 16, 1, 30, 0)));

        Assert.Throws<ArgumentException>(() => _ = new FixedClock(new DateTime(2026, 7, 15, 14, 30, 0, DateTimeKind.Unspecified)));
        Assert.Throws<ArgumentException>(() => sydneyClock.Set(new DateTime(2026, 7, 15, 14, 30, 0, DateTimeKind.Unspecified)));
    }

    /// <summary>
    /// Verifies that concurrent tasks running under separate <see cref="GameClock.UseScope"/> instances
    /// remain isolated (UTC vs Sydney).
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GameClockScopeIsIsolatedAcrossConcurrentTasksAsync()
    {
        var instant = new DateTime(2026, 11, 15, 14, 30, 0, DateTimeKind.Utc);
        var sydneyZone = HnmoTime.ResolveZone("AUS Eastern Standard Time");

        var utcTask = Task.Run(async () =>
        {
            using (GameClock.UseScope(new FixedClock(instant, TimeZoneInfo.Utc)))
            {
                await Task.Yield();
                return (GameClock.UtcNow, GameClock.LocalNow, GameClock.TimeZone.Id);
            }
        });

        var sydneyTask = Task.Run(async () =>
        {
            using (GameClock.UseScope(new FixedClock(instant.AddHours(2), sydneyZone)))
            {
                await Task.Yield();
                return (GameClock.UtcNow, GameClock.LocalNow, GameClock.TimeZone.Id);
            }
        });

        var utcResult = await utcTask.ConfigureAwait(false);
        var sydneyResult = await sydneyTask.ConfigureAwait(false);

        Assert.That(utcResult.UtcNow, Is.EqualTo(instant));
        Assert.That(utcResult.LocalNow, Is.EqualTo(instant));
        Assert.That(sydneyResult.UtcNow, Is.EqualTo(instant.AddHours(2)));
        Assert.That(sydneyResult.LocalNow, Is.EqualTo(new DateTime(2026, 11, 16, 3, 30, 0)));
        Assert.That(GameClock.Current, Is.SameAs(SystemClock.Instance));
    }

    /// <summary>
    /// Verifies that nested scopes and double-disposed scopes restore the prior source and clock cleanly,
    /// including when an exception unwinds the scope.
    /// </summary>
    [Test]
    public void ScopesRestoreCleanlyOnNestingDoubleDisposeAndException()
    {
        var outerRand = new SeededRandomSource(11UL);
        var innerRand = new SeededRandomSource(22UL);
        var outerClock = new FixedClock(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc);
        var innerClock = new FixedClock(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc);

        using (Rand.UseScope(outerRand))
        using (GameClock.UseScope(outerClock))
        {
            Assert.That(Rand.Current, Is.SameAs(outerRand));
            Assert.That(GameClock.Current, Is.SameAs(outerClock));

            Assert.Throws<InvalidOperationException>(() =>
            {
                var randScope = Rand.UseScope(innerRand);
                var clockScope = GameClock.UseScope(innerClock);
                try
                {
                    Assert.That(Rand.Current, Is.SameAs(innerRand));
                    Assert.That(GameClock.Current, Is.SameAs(innerClock));
                    throw new InvalidOperationException("boom");
                }
                finally
                {
                    randScope.Dispose();
                    randScope.Dispose();
                    clockScope.Dispose();
                    clockScope.Dispose();
                }
            });

            Assert.That(Rand.Current, Is.SameAs(outerRand));
            Assert.That(GameClock.Current, Is.SameAs(outerClock));
        }

        Assert.That(Rand.Current, Is.SameAs(SystemRandomSource.Instance));
        Assert.That(GameClock.Current, Is.SameAs(SystemClock.Instance));
    }

    private static (int[] Ints, uint[] UInts, double[] Doubles, bool[] Bools) CaptureSequence(ulong seed)
    {
        using (Rand.UseScope(new SeededRandomSource(seed)))
        {
            var ints = new int[32];
            for (var i = 0; i < ints.Length; i++)
            {
                ints[i] = Rand.NextInt(-50, 50);
            }

            var uints = new uint[16];
            for (var i = 0; i < uints.Length; i++)
            {
                uints[i] = Rand.NextUInt(10, 100);
            }

            var doubles = new double[16];
            for (var i = 0; i < doubles.Length; i++)
            {
                doubles[i] = Rand.NextDouble();
            }

            var bools = new bool[16];
            for (var i = 0; i < bools.Length; i++)
            {
                bools[i] = i % 2 == 0 ? Rand.NextRandomBool() : Rand.NextRandomBool(37);
            }

            return (ints, uints, doubles, bools);
        }
    }
}
