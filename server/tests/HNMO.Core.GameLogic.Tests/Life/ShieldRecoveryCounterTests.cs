// <copyright file="ShieldRecoveryCounterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// Tests the counter which delays the recovery of the shield.
/// </summary>
[TestFixture]
internal class ShieldRecoveryCounterTests
{
    /// <summary>GL-LIFE-016, with the ramp of the formula where the recovery is still blocked.</summary>
    /// <param name="seconds">The seconds since the last hit.</param>
    /// <param name="recovers">Whether the shield recovers.</param>
    /// <param name="ramp">The ramp factor.</param>
    [TestCase(5.0, false, 1.6666667f)]
    [TestCase(10.0, true, 2f)]
    [TestCase(17.5, true, 2.5f)]
    [TestCase(25.0, true, 3f)]
    [TestCase(30.0, true, 3f)]
    public void ShieldRecoversSomeTimeAfterAHit(double seconds, bool recovers, float ramp)
    {
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 100);
        clock.Advance(60);
        counter.Update();
        counter.OnHit(1, CombatantKind.Player);
        clock.Advance(seconds);
        counter.Update();

        var shield = RegenerationRule.Shield.Regenerate(new(0, 100, 0, 1), new(0, 1, counter.Hiatus), TimeSpan.FromSeconds(1));

        Assert.That(shield > 0, Is.EqualTo(recovers));
        Assert.That(ShieldRecoveryCounter.GetRampFactor(counter.Hiatus), Is.EqualTo(ramp).Within(1e-6f));
    }

    [Test]
    public void TimeCountsFromEnteringTheWorld()
    {
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 1);
        Assert.That(counter.Hiatus, Is.Zero);

        clock.Advance(4);
        counter.Update();
        clock.Advance(5);

        Assert.That(counter.Hiatus, Is.EqualTo(4f));
        counter.Update();
        Assert.That(counter.Hiatus, Is.EqualTo(9f));
    }

    [Test]
    public void NothingCountsWithoutAShield()
    {
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 0);
        clock.Advance(100);
        counter.Update();

        Assert.That(counter.Hiatus, Is.Zero);
    }

    [TestCase(1u, CombatantKind.Player, true)]
    [TestCase(1u, CombatantKind.SummonedMonster, true)]
    [TestCase(1u, CombatantKind.Pet, false)]
    [TestCase(1u, CombatantKind.Monster, false)]
    [TestCase(1u, CombatantKind.Trap, false)]
    [TestCase(1u, CombatantKind.SiegeStructure, false)]
    [TestCase(0u, CombatantKind.Player, false)]
    [TestCase(0u, CombatantKind.SummonedMonster, false)]
    public void HitsOfOtherPlayersReset(uint shieldDamage, CombatantKind attacker, bool resets)
    {
        var counter = CreateAfter(12);
        counter.OnHit(shieldDamage, attacker);

        Assert.That(counter.Hiatus, Is.EqualTo(resets ? 0f : 12f));
    }

    [TestCase(0f, 50f, true)]
    [TestCase(0f, 100f, true)]
    [TestCase(1f, 100f, true)]
    [TestCase(0.99f, 50f, true)]
    [TestCase(1f, 99.5f, false)]
    [TestCase(1f, 100.5f, false)]
    [TestCase(1f, 0f, false)]
    public void MovementResetsUnlessTheShieldIsRecovering(float active, float shield, bool resets)
    {
        var counter = CreateAfter(12);
        counter.OnMoved(active, shield, 100);

        Assert.That(counter.Hiatus, Is.EqualTo(resets ? 0f : 12f));
    }

    [Test]
    public void TickAfterAResetAddsItsWholeSecond()
    {
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 100);
        clock.Advance(0.75);
        counter.OnHit(5, CombatantKind.Player);
        clock.Advance(0.25);
        counter.Update();

        Assert.That(counter.Hiatus, Is.EqualTo(1f));
    }

    /// <summary>
    /// One thread updates nearly without a pause, so that many resets meet an update. The clock stands still during a reset,
    /// so nothing but a lost reset can leave more than 0.
    /// </summary>
    /// <param name="isHit">Whether a hit resets, or else a movement.</param>
    /// <returns>The task of the test.</returns>
    [Test]
    public async Task UpdateNeverUndoesAResetAsync([Values] bool isHit)
    {
        const int Rounds = 10_000;
        var timeLimit = TimeSpan.FromSeconds(2);
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 100);
        var updates = 0L;
        var isDone = false;
        var updating = Task.Run(() =>
        {
            while (!Volatile.Read(ref isDone))
            {
                counter.Update();
                Interlocked.Increment(ref updates);
                Thread.SpinWait(5);
            }
        });

        var lost = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var round = 0; round < Rounds && watch.Elapsed < timeLimit; round++)
        {
            clock.Advance(20);
            WaitForAWholeUpdate();
            if (isHit)
            {
                counter.OnHit(1, CombatantKind.Player);
            }
            else
            {
                counter.OnMoved(0, 50, 100);
            }

            WaitForAWholeUpdate();
            lost += counter.Hiatus == 0 ? 0 : 1;
        }

        Volatile.Write(ref isDone, true);
        await updating.ConfigureAwait(false);
        Assert.That(lost, Is.Zero);

        void WaitForAWholeUpdate()
        {
            var target = Interlocked.Read(ref updates) + 2;
            var spinner = default(SpinWait);
            while (Interlocked.Read(ref updates) < target)
            {
                spinner.SpinOnce();
            }
        }
    }

    private static ShieldRecoveryCounter CreateAfter(double seconds)
    {
        var clock = new ThreadSafeClock();
        var counter = new ShieldRecoveryCounter(clock, 100);
        clock.Advance(seconds);
        counter.Update();
        return counter;
    }
}
