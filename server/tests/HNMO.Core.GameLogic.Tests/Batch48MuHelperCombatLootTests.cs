// <copyright file="Batch48MuHelperCombatLootTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Offline;
using HNMO.Pathfinding;

/// <summary>Unit tests for Batch #48 smart MuHelper target stickiness and survival-first looting.</summary>
[TestFixture]
internal sealed class Batch48MuHelperCombatLootTests : OfflineTestBase
{
    private CombatHandler? _combat;

    private CombatHandler Combat => this._combat ??= new(this.Offline, this.Settings, new(this.Offline, this.Settings));

    /// <summary>Configures reliable ranged attacks and a hunting range wide enough for stickiness checks.</summary>
    [SetUp]
    public void SetUpCombat()
    {
        this._combat = null;
        foreach (var (attribute, value) in new[]
        {
            (Stats.AttackRatePvm, 100000f),
            (Stats.AttackDamageIncrease, 1f),
            (Stats.SkillMultiplier, 1f),
            (Stats.MinimumPhysBaseDmg, 50f),
            (Stats.MaximumPhysBaseDmg, 50f),
        })
        {
            this.Add(attribute, value, this.Offline);
        }

        this.Learn(10, SkillType.DirectHit, range: 6, mana: 1, player: this.Offline).AttackDamage = 100;
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10), (nameof(IMuHelperSettings.HuntingRange), 8));
    }

    /// <summary>Keeps attacking the current live target inside HuntingRange even when a slightly closer monster appears.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RetainsCurrentTargetWhenSlightlyCloserMonsterAppearsAsync()
    {
        var first = await this.SpawnAsync(106, 100, 10_000).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(Lost(first), Is.GreaterThan(0f));
        var firstLostAfterInitial = Lost(first);

        var closer = await this.SpawnAsync(105, 100, 10_000).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(Lost(first), Is.GreaterThan(firstLostAfterInitial));
        Assert.That(Lost(closer), Is.Zero);
    }

    /// <summary>Switches target when the current target dies.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchesWhenCurrentTargetDiesAsync()
    {
        var first = await this.SpawnAsync(105, 100, 50).ConfigureAwait(false);
        var second = await this.SpawnAsync(106, 100, 10_000).ConfigureAwait(false);

        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(first.IsAlive, Is.False);

        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(Lost(second), Is.GreaterThan(0f));
    }

    /// <summary>Switches target when the current target leaves HuntingRange.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchesWhenCurrentTargetLeavesHuntingRangeAsync()
    {
        var first = await this.SpawnAsync(105, 100, 10_000).ConfigureAwait(false);
        var second = await this.SpawnAsync(106, 100, 10_000).ConfigureAwait(false);

        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(Lost(first), Is.GreaterThan(0f));

        await first.MoveAsync(new Point(120, 100)).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(Lost(second), Is.GreaterThan(0f));
    }

    /// <summary>Switches target when the current target becomes blocked after failed approach attempts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchesWhenCurrentTargetIsBlockedAsync()
    {
        this.Learn(11, SkillType.DirectHit, range: 1, mana: 1, player: this.Offline).AttackDamage = 100;
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 11));
        for (var x = 103; x <= 107; x++)
        {
            for (var y = 98; y <= 102; y++)
            {
                if (x is 103 or 107 || y is 98 or 102)
                {
                    this.World.FirstMap.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, 4, true);
                }
            }
        }

        var blocked = await this.SpawnAsync(105, 100, 10_000).ConfigureAwait(false);
        var reachable = await this.SpawnAsync(99, 100, 10_000).ConfigureAwait(false);

        for (var i = 0; i < 3; i++)
        {
            await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        }

        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(Lost(blocked), Is.Zero);
        Assert.That(this.Offline.IsWalking, Is.True);
        Assert.That(MovementHandler.GetDistance(this.Offline.WalkTarget, reachable.Position), Is.LessThanOrEqualTo(1));
    }

    /// <summary>Switches early to an attacking player only when UseSelfDefense is enabled.</summary>
    /// <param name="selfDefense">Whether UseSelfDefense is enabled.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SelfDefenseSwitchesToAttackingPlayerOnlyWhenEnabledAsync(bool selfDefense)
    {
        this.Set((nameof(IMuHelperSettings.UseSelfDefense), selfDefense));
        var monster = await this.SpawnAsync(106, 100, 10_000).ConfigureAwait(false);
        var (attacker, _) = await this.EnterAsync("PkAttacker48", 103, 100).ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        attacker.Attributes!.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.MaximumHealth);
        attacker.Attributes[Stats.CurrentHealth] = 1000f;
        this.Add(Stats.AttackRatePvm, 100000f, this.Offline);
        this.Add(Stats.AttackRatePvp, 100000f, this.Offline);
        this.Add(Stats.DefenseRatePvp, 1f, attacker);

        // First acquire the monster target.
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        var monsterLostBefore = Lost(monster);
        Assert.That(monsterLostBefore, Is.GreaterThan(0f));

        // Attacker hits the offline player.
        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(1, 0, default)), attacker).ConfigureAwait(false);
        var attackerHealthBefore = attacker.Attributes[Stats.CurrentHealth];
        this.Views.TakeLog();

        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        var attackedPlayer = attacker.Attributes[Stats.CurrentHealth] < attackerHealthBefore
            || this.Views.TakeLog().Any(x => x.Contains(" uses ", StringComparison.Ordinal) && x.Contains("PkAttacker48", StringComparison.Ordinal));
        var attackedMonster = Lost(monster) > monsterLostBefore;

        if (selfDefense)
        {
            Assert.That(attackedPlayer, Is.True);
            Assert.That(attackedMonster, Is.False);
        }
        else
        {
            Assert.That(attackedPlayer, Is.False);
            Assert.That(attackedMonster, Is.True);
        }
    }

    /// <summary>Switches early to a nearby melee monster when the current target is far (>= 5 tiles) and above 30% HP.</summary>
    /// <param name="meleeDistance">Distance of the melee threat (1 or 2 tiles).</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(2)]
    public async Task SwitchesToNearbyMeleeThreatWhenFarTargetAboveThirtyPercentAsync(int meleeDistance)
    {
        var far = await this.SpawnAsync(107, 100, 10_000).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        var lostAfterFirst = Lost(far);
        Assert.That(lostAfterFirst, Is.GreaterThan(0f));

        var melee = await this.SpawnAsync((byte)(102 + meleeDistance), 100, 10_000).ConfigureAwait(false);
        melee.Definition.AttackRange = 1;
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(Lost(melee), Is.GreaterThan(0f));
        Assert.That(Lost(far), Is.EqualTo(lostAfterFirst));
    }

    /// <summary>Does not switch early to a nearby melee monster when the far target is at or below 30% HP.</summary>
    /// <param name="remainingHealth">Remaining health of a 10,000-HP far target.</param>
    /// <returns>The task.</returns>
    [TestCase(3000)]
    [TestCase(2500)]
    public async Task FinishesFarTargetAtOrBelowThirtyPercentBeforeSwitchingAsync(int remainingHealth)
    {
        var far = await this.SpawnAsync(107, 100, 10_000).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        await far.TakeHitAsync(new HitResult(new HitInfo((uint)(far.CurrentHealth - remainingHealth), 0, default)), this.Player).ConfigureAwait(false);
        Assert.That(far.CurrentHealth, Is.EqualTo(remainingHealth));

        var melee = await this.SpawnAsync(103, 100, 10_000).ConfigureAwait(false);
        melee.Definition.AttackRange = 1;
        var lostBefore = Lost(far);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(Lost(far), Is.GreaterThan(lostBefore));
        Assert.That(Lost(melee), Is.Zero);
    }

    /// <summary>Does not switch early to a nearby ranged monster even when the far target is above 30% HP.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoesNotSwitchToNearbyRangedMonsterAsync()
    {
        var far = await this.SpawnAsync(107, 100, 10_000).ConfigureAwait(false);
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);
        var lostAfterFirst = Lost(far);

        var ranged = await this.SpawnAsync(103, 100, 10_000).ConfigureAwait(false);
        ranged.Definition.AttackRange = 4;
        await this.Combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(Lost(far), Is.GreaterThan(lostAfterFirst));
        Assert.That(Lost(ranged), Is.Zero);
    }

    /// <summary>Defers walking to ground items while HP is below 35%, and resumes looting at or above 35%.</summary>
    /// <param name="currentHealth">Current HP on a 1000-HP character.</param>
    /// <param name="shouldWalk">Whether the helper should walk toward the far drop.</param>
    [TestCase(349f, false)]
    [TestCase(100f, false)]
    [TestCase(350f, true)]
    [TestCase(600f, true)]
    public async Task SurvivalFirstLootingDefersWalkBelowThirtyFivePercentAsync(float currentHealth, bool shouldWalk)
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 6));
        this.Offline.Attributes![Stats.CurrentHealth] = currentHealth;

        var kind = this.Kind();
        (kind.Group, kind.Number, kind.Width) = (14, 13, 1);
        var drop = new DroppedItem(new TemporaryItem { Definition = kind, Durability = 1 }, new Point(106, 100), this.World.FirstMap, TimeSpan.FromHours(1), null, this.World.Clock);
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);

        var handler = new ItemPickupHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.EqualTo(shouldWalk));
    }

    /// <summary>Does not throw or block looting when MaximumHealth is zero or negative.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SurvivalFirstLootingHandlesZeroMaximumHealthSafelyAsync()
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 6));
        var max = this.Offline.Attributes![Stats.MaximumHealth];
        this.Add(Stats.MaximumHealth, -max, this.Offline);
        Assert.That(this.Offline.Attributes[Stats.MaximumHealth], Is.LessThanOrEqualTo(0f));
        this.Offline.Attributes[Stats.CurrentHealth] = 1f;

        var kind = this.Kind();
        (kind.Group, kind.Number, kind.Width) = (14, 13, 1);
        var drop = new DroppedItem(new TemporaryItem { Definition = kind, Durability = 1 }, new Point(106, 100), this.World.FirstMap, TimeSpan.FromHours(1), null, this.World.Clock);
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);

        var handler = new ItemPickupHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.True);
    }
}
