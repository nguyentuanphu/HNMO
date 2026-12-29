// <copyright file="Batch17HotPathHygieneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>Deterministic hot-path allocation hygiene and concurrency regression tests.</summary>
[TestFixture]
internal sealed class Batch17HotPathHygieneTests
{
    /// <summary>Repeated DamageCalculator + HitSplit runs remain deterministic and stay tightly bounded on managed allocations.</summary>
    [Test]
    public void CombatPipelineRepeatedHitsAreDeterministicAndLowAlloc()
    {
        var attacker = TestCombatant.Player(new()
        {
            [CombatAttribute.Level] = 300,
            [CombatAttribute.MinimumPhysBaseDmg] = 120,
            [CombatAttribute.MaximumPhysBaseDmg] = 180,
            [CombatAttribute.ShieldDecreaseRateIncrease] = 0.1f,
        });
        var defender = TestCombatant.Player(new()
        {
            [CombatAttribute.DefensePvp] = 80,
            [CombatAttribute.CurrentShield] = 500,
            [CombatAttribute.ShieldRatio] = 0.5f,
            [CombatAttribute.ShieldRateIncrease] = 0.1f,
        });
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender);

        // Warm up JIT.
        var rng = new FixedRandomSource();
        var baselineOutcome = DamageCalculator.CalculateDamage(attack, rng);
        var baselineHit = HitSplit.Split(baselineOutcome, attacker, defender, null, rng);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        const int iterations = 1000;
        var mismatches = 0;
        for (var i = 0; i < iterations; i++)
        {
            rng.Reset();
            var outcome = DamageCalculator.CalculateDamage(attack, rng);
            var hit = HitSplit.Split(outcome, attacker, defender, null, rng);
            if (outcome.Damage != baselineOutcome.Damage
                || hit.Hit.ShieldDamage != baselineHit.Hit.ShieldDamage
                || hit.Hit.HealthDamage != baselineHit.Hit.HealthDamage)
            {
                mismatches++;
            }
        }

        var perHitBytes = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / (double)iterations;
        Assert.That(mismatches, Is.Zero);
        Assert.That(perHitBytes, Is.LessThan(512), $"Unexpected per-hit allocation regression: {perHitBytes:F1} bytes/hit.");
    }

    /// <summary>Repeated DefaultDropGenerator kill rolls preserve exact RNG parity and item selection.</summary>
    [Test]
    public void DropGeneratorRepeatedRollsPreserveDeterminism()
    {
        var dropItem = new DropItemDefinition { Number = 1, DropLevel = 10, MaximumDropLevel = 100, MaximumItemLevel = 1, Durability = 1 };
        var group = new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.None, PossibleItems = [dropItem] };
        var monster = new DropMonster { Level = 50, MaximumItemDrops = 1, DropItemGroups = [group] };
        var config = new DropConfiguration();
        var kill = new MonsterKill { Monster = monster, GainedExperience = 100, Rates = DropRates.Default };

        var first = new DefaultDropGenerator(config, new ScriptedRandomSource(0.1, 0.1, 0.1)).GenerateItemDrops(kill);
        for (var i = 0; i < 100; i++)
        {
            var next = new DefaultDropGenerator(config, new ScriptedRandomSource(0.1, 0.1, 0.1)).GenerateItemDrops(kill);
            Assert.That(next.Items, Has.Count.EqualTo(first.Items.Count));
            Assert.That(next.Money, Is.EqualTo(first.Money));
        }
    }

    /// <summary>Concurrent add, move, visibility toggle, range query, and remove on BucketAreaOfInterestManager complete cleanly without faults or leaked entries.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BucketAreaOfInterestHandlesConcurrentUpdatesAndReadsSafelyAsync()
    {
        var manager = new BucketAreaOfInterestManager();
        var actors = Enumerable.Range(0, 16)
            .Select(i => new DummyLocateable((ushort)(i + 1), new Point((byte)(100 + (i % 4)), (byte)(100 + (i / 4)))))
            .ToArray();

        foreach (var actor in actors)
        {
            manager.Add(actor);
        }

        await Parallel.ForEachAsync(Enumerable.Range(0, 64), (step, ct) =>
        {
            _ = ct;
            var actor = actors[step % actors.Length];
            var target = new Point((byte)(100 + (step % 12)), (byte)(100 + ((step / 3) % 12)));
            manager.Move(actor, target, MoveType.Walk, MoveNotice.Everybody);
            _ = manager.GetObjectsAround(target, 8);
            manager.UpdateVisibility(actor);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        Assert.That(manager.GetObjectsAround(new Point(106, 106), 30), Has.Count.EqualTo(actors.Length));

        foreach (var actor in actors)
        {
            manager.Remove(actor);
        }

        Assert.That(manager.GetObjectsAround(new Point(106, 106), 30), Is.Empty);
    }

    private sealed class FixedRandomSource : RandomSourceBase
    {
        private int _step;

        public void Reset() => this._step = 0;

        public override int NextInt(int min, int max)
        {
            if (max <= min)
            {
                return min;
            }

            return min + (this._step++ % (max - min));
        }

        public override double NextDouble() => ((this._step++ % 10) + 0.5) / 10.0;
    }

    private sealed class DummyLocateable(ushort id, Point position) : ILocateable
    {
        public ushort Id { get; } = id;

        public GameMap CurrentMap => null!;

        public Point Position { get; set; } = position;
    }
}
