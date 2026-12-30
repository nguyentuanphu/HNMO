// <copyright file="Batch50OfflineSelfDefenseLegalityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Tests.Offline;
using HNMO.Pathfinding;

/// <summary>Tests that offline leveling self-defense enforces PvP legality, range caps, and ignores misses/reflected hits.</summary>
[TestFixture]
internal sealed class Batch50OfflineSelfDefenseLegalityTests : OfflineTestBase
{
    /// <summary>Configures a legal combat baseline with UseSelfDefense enabled and HuntingRange = 4 (max self-defense = 8).</summary>
    [SetUp]
    public void SetUpSelfDefense()
    {
        this.Set(
            (nameof(MuHelper.IMuHelperSettings.UseSelfDefense), true),
            (nameof(MuHelper.IMuHelperSettings.HuntingRange), 4),
            (nameof(MuHelper.IMuHelperSettings.FallbackBasicAttack), true));
        this.Offline.MuHelperSettings = this.Settings;
        foreach (var (attribute, value) in new[] { (Stats.AttackRatePvp, 100_000f), (Stats.AttackDamageIncrease, 1f), (Stats.MinimumPhysBaseDmg, 50f), (Stats.MaximumPhysBaseDmg, 50f) })
        {
            this.Add(attribute, value, this.Offline);
        }

        this.World.FirstMap.Terrain.SafezoneMap[this.Offline.Position.X, this.Offline.Position.Y] = false;
        this.World.FirstMap.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = false;
    }

    /// <summary>A legal PvP attacker within 2 * HuntingRange dealing real damage triggers self-defense retaliation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegalAttackerWithinTwiceHuntingRange_DealingDamage_TriggersRetaliation()
    {
        this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        await this.Player.MoveAsync(new Point(108, 100)).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[108, 100] = false;

        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(50, 0, DamageAttributes.Undefined)), this.Player).ConfigureAwait(false);

        var combat = new CombatHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        var before = this.Player.Attributes![Stats.CurrentHealth];
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(this.Offline.IsWalking || this.Player.Attributes[Stats.CurrentHealth] < before, Is.True);
    }

    /// <summary>A 0-damage miss does not trigger self-defense retaliation even from an otherwise legal attacker.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ZeroDamageMiss_DoesNotTriggerRetaliation()
    {
        this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        await this.Player.MoveAsync(new Point(103, 100)).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = false;

        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(0, 0, DamageAttributes.Undefined)), this.Player).ConfigureAwait(false);

        var combat = new CombatHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        var before = this.Player.Attributes![Stats.CurrentHealth];
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Offline.IsWalking, Is.False);
            Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(before));
        });
    }

    /// <summary>Reflected damage does not trigger self-defense retaliation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReflectedDamage_DoesNotTriggerRetaliation()
    {
        this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        await this.Player.MoveAsync(new Point(103, 100)).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = false;

        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(50, 0, DamageAttributes.Reflected)), this.Player).ConfigureAwait(false);

        var combat = new CombatHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        var before = this.Player.Attributes![Stats.CurrentHealth];
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Offline.IsWalking, Is.False);
            Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(before));
        });
    }

    /// <summary>An attacker beyond 2 * HuntingRange does not trigger self-defense retaliation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AttackerBeyondTwiceHuntingRange_DoesNotTriggerRetaliation()
    {
        this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        await this.Player.MoveAsync(new Point(111, 100)).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[111, 100] = false;

        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(50, 0, DamageAttributes.Undefined)), this.Player).ConfigureAwait(false);

        var combat = new CombatHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        var before = this.Player.Attributes![Stats.CurrentHealth];
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Offline.IsWalking, Is.False);
            Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(before));
        });
    }

    /// <summary>An illegal PvP attacker (normal state without active self-defense window) does not trigger retaliation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IllegalPvpTarget_WithoutSelfDefenseWindow_DoesNotTriggerRetaliation()
    {
        var selfDefense = this.World.PlugInManager.GetActivePlugInsOf<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn>().OfType<HNMO.GameLogic.PlugIns.SelfDefensePlugIn>().Single();
        selfDefense.Configuration = new() { SelfDefenseTimeOut = TimeSpan.Zero };

        this.Player.SelectedCharacter!.State = HeroState.Normal;
        await this.Player.MoveAsync(new Point(103, 100)).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = false;

        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(50, 0, DamageAttributes.Undefined)), this.Player).ConfigureAwait(false);

        var combat = new CombatHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        var before = this.Player.Attributes![Stats.CurrentHealth];
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Offline.IsWalking, Is.False);
            Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(before));
        });
    }
}
