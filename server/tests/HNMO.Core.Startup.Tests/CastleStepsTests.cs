// <copyright file="CastleStepsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Pathfinding;

/// <summary>Regression tests for <see cref="CastleSteps"/>.</summary>
[TestFixture]
internal sealed class CastleStepsTests
{
    private const short SpiritSorcererNumber = 89;

    /// <summary>After the castle gate falls, a pending <see cref="KillTarget.Specific"/> target must take priority over closer respawning bridge monsters.</summary>
    [Test]
    public void SpecificKillObjectivePrecedesCloserBridgeMonsters()
    {
        var bridgeMonster = new FakeTarget(1);
        var spiritSorcerer = new FakeTarget(2);
        var spawnStatue = new MiniGameChangeEvent
        {
            Target = KillTarget.Specific,
            TargetDefinition = new MonsterDefinition { Number = SpiritSorcererNumber },
            NumberOfKills = 2,
        };

        var (objective, candidates) = CastleSteps.SelectCandidates(
            spawnStatue,
            [bridgeMonster, spiritSorcerer],
            number => number == SpiritSorcererNumber ? spiritSorcerer : null);

        Assert.That(objective, Is.SameAs(spiritSorcerer));
        Assert.That(candidates.First(), Is.SameAs(spiritSorcerer));
    }

    /// <summary>When a required specific target is unreachable on the current event, fall back to nearby monsters until the event advances.</summary>
    [Test]
    public void BlockedSpecificKillObjectiveFallsBackUntilChangeAdvances()
    {
        var bridgeMonster = new FakeTarget(1);
        var spiritSorcerer = new FakeTarget(2);
        var firstEvent = new MiniGameChangeEvent
        {
            Target = KillTarget.Specific,
            TargetDefinition = new MonsterDefinition { Number = SpiritSorcererNumber },
        };
        var nextEvent = new MiniGameChangeEvent
        {
            Target = KillTarget.Specific,
            TargetDefinition = new MonsterDefinition { Number = SpiritSorcererNumber },
        };

        var (_, whileBlocked) = CastleSteps.SelectCandidates(
            firstEvent,
            [bridgeMonster],
            number => number == SpiritSorcererNumber ? spiritSorcerer : null,
            hasBlocked: true,
            blockedTarget: spiritSorcerer,
            blockedAt: firstEvent);

        Assert.That(whileBlocked, Is.EqualTo(new IAttackable[] { bridgeMonster }));

        var (_, afterEventChange) = CastleSteps.SelectCandidates(
            nextEvent,
            [bridgeMonster],
            number => number == SpiritSorcererNumber ? spiritSorcerer : null,
            hasBlocked: true,
            blockedTarget: spiritSorcerer,
            blockedAt: firstEvent);

        Assert.That(afterEventChange.First(), Is.SameAs(spiritSorcerer));
    }

    private sealed class FakeTarget(ushort id) : IAttackable
    {
        public ushort Id { get; } = id;

        public GameMap? CurrentMap => null;

        public Point Position { get; set; }

        public CombatantKind Kind => CombatantKind.Monster;

        public ICombatAttributes Attributes => null!;

        public ICombatant? Owner => null;

        public bool IsAlive => true;

        public bool IsInSafezone => false;

        public MagicEffectsList MagicEffectList => null!;

        public bool IsInvisible => false;

        public bool IsTeleporting => false;

        public DeathInformation? LastDeath => null;

        public bool HasEffect(short number) => false;

        public void Heal(uint amount)
        {
        }

        public ValueTask TakeHitAsync(HitResult hit, ICombatant attacker) => ValueTask.CompletedTask;
    }
}
