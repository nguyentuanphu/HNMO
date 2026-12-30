// <copyright file="BossContributionAndCooldownTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Threading;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;

/// <summary>Unit tests for <see cref="BoundedBossContributionTracker"/> and <see cref="SkillCooldownGuard"/>.</summary>
[TestFixture]
internal sealed class BossContributionAndCooldownTests
{
    /// <summary>Defaults are opt-in disabled and season gates disable Classic while allowing non-classic realms when enabled.</summary>
    [Test]
    public void SeasonGatesAndDefaultsFollowContract()
    {
        var defaultTracker = new BoundedBossContributionTracker();
        Assert.Multiple(() =>
        {
            Assert.That(defaultTracker.Options.Enabled, Is.False);
            Assert.That(defaultTracker.Options.MaximumAttackers, Is.EqualTo(40));
            Assert.That(defaultTracker.Options.MinimumDamageShareFraction, Is.EqualTo(0.005));
            Assert.That(defaultTracker.IsEnabledForSeason("s6"), Is.False);
            Assert.That(defaultTracker.IsEnabledForSeason("classic"), Is.False);
        });

        var enabledTracker = new BoundedBossContributionTracker(new BossContributionOptions(Enabled: true));
        Assert.Multiple(() =>
        {
            Assert.That(enabledTracker.IsEnabledForSeason("s6"), Is.True);
            Assert.That(enabledTracker.IsEnabledForSeason("s9"), Is.True);
            Assert.That(enabledTracker.IsEnabledForSeason("arena"), Is.True);
            Assert.That(enabledTracker.IsEnabledForSeason("classic"), Is.False);
        });

        var defaultGuard = new SkillCooldownGuard();
        Assert.Multiple(() =>
        {
            Assert.That(defaultGuard.DefaultPolicy.Enabled, Is.False);
            Assert.That(defaultGuard.IsEnabledForSeason("s6"), Is.False);
            Assert.That(defaultGuard.IsEnabledForSeason("classic"), Is.False);
        });

        var enabledGuard = new SkillCooldownGuard(new SkillCooldownPolicy(Enabled: true));
        Assert.Multiple(() =>
        {
            Assert.That(enabledGuard.IsEnabledForSeason("s6"), Is.True);
            Assert.That(enabledGuard.IsEnabledForSeason("s9"), Is.True);
            Assert.That(enabledGuard.IsEnabledForSeason("arena"), Is.True);
            Assert.That(enabledGuard.IsEnabledForSeason("classic"), Is.False);
        });
    }

    /// <summary>Ledger caps retained attackers at 40, keeps top contributors, and ignores low-damage overflow.</summary>
    [Test]
    public void BossLedgerCapsAtFortyAttackersAndRetainsTopContributors()
    {
        var tracker = new BoundedBossContributionTracker(new BossContributionOptions(Enabled: true));
        var bossId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        tracker.BeginEncounter(bossId, bossMaxHealth: 10_000);

        for (var i = 1; i <= 40; i++)
        {
            tracker.RecordDamage(bossId, Guid.NewGuid(), Guid.Empty, damage: i * 10, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(i));
        }

        // A 1-damage tap does NOT evict the lowest tracked attacker (10 damage).
        var tinyId = Guid.NewGuid();
        tracker.RecordDamage(bossId, tinyId, Guid.Empty, damage: 1, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(41));

        // A 500-damage hit evicts the 10-damage attacker.
        var bigId = Guid.NewGuid();
        tracker.RecordDamage(bossId, bigId, Guid.Empty, damage: 500, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(42));

        var snapshot = tracker.GetSnapshot(bossId);
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Entries, Has.Count.EqualTo(40));
            Assert.That(snapshot.EvictedCount, Is.EqualTo(2));
            Assert.That(snapshot.Entries[0].CharacterId, Is.EqualTo(bigId));
            Assert.That(snapshot.Entries.Any(e => e.CharacterId == tinyId), Is.False);
            Assert.That(snapshot.Entries.Min(e => e.TotalDamage), Is.EqualTo(20));
        });

        tracker.EndEncounter(bossId);
        Assert.That(tracker.GetSnapshot(bossId).Entries, Is.Empty);
    }

    /// <summary>A 41st attacker dealing many moderate hits totaling #1 damage is never evicted mid-fight and ranks #1 in the final top-40 snapshot.</summary>
    [Test]
    public void BossLedgerAccumulatesAllAttackersAndRanksTopFortyAtSnapshot()
    {
        var tracker = new BoundedBossContributionTracker(new BossContributionOptions(MaximumAttackers: 40, Enabled: true));
        var bossId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        tracker.BeginEncounter(bossId, bossMaxHealth: 100_000);

        for (var i = 1; i <= 40; i++)
        {
            tracker.RecordDamage(bossId, Guid.NewGuid(), Guid.Empty, damage: 1_000 + i, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(i));
        }

        // Attacker #41 deals 50 moderate hits of 100 damage each = 5,000 total (#1 overall).
        var leaderId = Guid.NewGuid();
        for (var hit = 0; hit < 50; hit++)
        {
            tracker.RecordDamage(bossId, leaderId, Guid.Empty, damage: 100, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(100 + hit));
        }

        // Remaining attackers 42..50 deal small hits.
        for (var i = 42; i <= 50; i++)
        {
            tracker.RecordDamage(bossId, Guid.NewGuid(), Guid.Empty, damage: 50, mapNumber: 0, x: 100, y: 100, hitUtc: now.AddSeconds(200 + i));
        }

        var snapshot = tracker.GetSnapshot(bossId);
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Entries, Has.Count.EqualTo(40));
            Assert.That(snapshot.EvictedCount, Is.EqualTo(10));
            Assert.That(snapshot.Entries[0].CharacterId, Is.EqualTo(leaderId));
            Assert.That(snapshot.Entries[0].TotalDamage, Is.EqualTo(5_000));
        });
    }

    /// <summary>Eligibility requires 0.5% damage share (or qualifying party sum) and party proximity to the boss.</summary>
    [Test]
    public void BossLedgerEnforcesDamageShareThresholdAndPartyProximity()
    {
        var tracker = new BoundedBossContributionTracker(new BossContributionOptions(MaximumAttackers: 40, MinimumDamageShareFraction: 0.005, PartyProximityDistance: 10, Enabled: true));
        var bossId = Guid.NewGuid();
        var partyId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        tracker.BeginEncounter(bossId, bossMaxHealth: 100_000); // 0.5% = 500 damage

        var soloEligible = Guid.NewGuid();
        var soloLow = Guid.NewGuid();
        var partyNearA = Guid.NewGuid();
        var partyNearB = Guid.NewGuid();
        var partyFar = Guid.NewGuid();

        tracker.RecordDamage(bossId, soloEligible, Guid.Empty, 500, mapNumber: 0, x: 100, y: 100, now);
        tracker.RecordDamage(bossId, soloLow, Guid.Empty, 499, mapNumber: 0, x: 100, y: 100, now);
        tracker.RecordDamage(bossId, partyNearA, partyId, 300, mapNumber: 0, x: 105, y: 100, now);
        tracker.RecordDamage(bossId, partyNearB, partyId, 250, mapNumber: 0, x: 100, y: 110, now);
        tracker.RecordDamage(bossId, partyFar, partyId, 600, mapNumber: 0, x: 120, y: 100, now);

        var eligibleIds = tracker.GetEligibleContributors(bossId, bossMapNumber: 0, bossX: 100, bossY: 100).Select(e => e.CharacterId).ToHashSet();
        Assert.Multiple(() =>
        {
            Assert.That(eligibleIds, Does.Contain(soloEligible));
            Assert.That(eligibleIds, Does.Not.Contain(soloLow));
            Assert.That(eligibleIds, Does.Contain(partyNearA));
            Assert.That(eligibleIds, Does.Contain(partyNearB));
            Assert.That(eligibleIds, Does.Not.Contain(partyFar));
            Assert.That(tracker.GetSnapshot(bossId).PartyDamageTotals[partyId], Is.EqualTo(1150));
            Assert.That(tracker.IsWithinPartyProximity(0, 100, 100, 1, 100, 100, 10), Is.False);
        });
    }

    /// <summary>Concurrent damage recording remains thread-safe and respects the attacker cap.</summary>
    [Test]
    public async Task BossLedgerIsThreadSafeUnderConcurrentUpdatesAsync()
    {
        var tracker = new BoundedBossContributionTracker(new BossContributionOptions(MaximumAttackers: 40, Enabled: true));
        var bossId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        tracker.BeginEncounter(bossId, bossMaxHealth: 1_000_000);

        await Task.WhenAll(Enumerable.Range(0, 80).Select(i => Task.Run(() =>
        {
            var id = Guid.NewGuid();
            for (var hit = 0; hit < 5; hit++)
            {
                tracker.RecordDamage(bossId, id, Guid.Empty, damage: 100 + i, mapNumber: 0, x: 50, y: 50, hitUtc: now);
            }
        }))).ConfigureAwait(false);

        var snapshot = tracker.GetSnapshot(bossId);
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Entries, Has.Count.EqualTo(40));
            Assert.That(snapshot.EvictedCount, Is.GreaterThanOrEqualTo(40));
            Assert.That(snapshot.Entries.Select(e => e.TotalDamage), Is.Ordered.Descending);
        });
    }

    /// <summary>Cooldown guard scales with attack speed, enforces minimum animation floor, tracks ticks monotonically, and cleans stale entries.</summary>
    [Test]
    public void SkillCooldownGuardScalesEnforcesFloorAndCleansUp()
    {
        var clock = new TestMonotonicTimeProvider();
        var policy = new SkillCooldownPolicy(
            BaseCooldownMs: 600,
            AgilitySpeedFactor: 0.01,
            MinimumAnimationFloorMs: 200,
            ToleranceMs: 20,
            MaximumTrackedSkillsPerPlayer: 2,
            StaleEntryMinutes: 5,
            Enabled: true);
        var guard = new SkillCooldownGuard(policy, clock);
        var playerId = Guid.NewGuid();

        Assert.Multiple(() =>
        {
            Assert.That(guard.ComputeRequiredIntervalMs(0, policy), Is.EqualTo(600));
            Assert.That(guard.ComputeRequiredIntervalMs(100, policy), Is.EqualTo(300));
            Assert.That(guard.ComputeRequiredIntervalMs(10_000, policy), Is.EqualTo(200));
        });

        // First cast allowed; immediate retry disallowed; advancing past (300 - 20) ms allows next cast.
        Assert.That(guard.EvaluateAndRecord(playerId, 1, attackSpeed: 100, policy).IsAllowed, Is.True);
        clock.Advance(TimeSpan.FromMilliseconds(200));
        var denied = guard.EvaluateAndRecord(playerId, 1, attackSpeed: 100, policy);
        Assert.Multiple(() =>
        {
            Assert.That(denied.IsAllowed, Is.False);
            Assert.That(denied.ElapsedMs, Is.EqualTo(200));
            Assert.That(denied.RemainingMs, Is.EqualTo(80));
        });

        clock.Advance(TimeSpan.FromMilliseconds(85));
        Assert.That(guard.EvaluateAndRecord(playerId, 1, attackSpeed: 100, policy).IsAllowed, Is.True);

        // Separate skill tracks independently; adding a 3rd skill respects MaximumTrackedSkillsPerPlayer = 2.
        Assert.That(guard.EvaluateAndRecord(playerId, 2, attackSpeed: 100, policy).IsAllowed, Is.True);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        Assert.That(guard.EvaluateAndRecord(playerId, 3, attackSpeed: 100, policy).IsAllowed, Is.True);
        // Skill 1 was evicted when skill 3 was added -> allowed immediately.
        Assert.That(guard.EvaluateAndRecord(playerId, 1, attackSpeed: 100, policy).IsAllowed, Is.True);

        // Cleanup removes stale entries.
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.That(guard.CleanupStaleEntries(TimeSpan.FromMinutes(5)), Is.EqualTo(1));
        Assert.That(guard.CleanupStaleEntries(TimeSpan.FromMinutes(5)), Is.EqualTo(0));
        guard.RemovePlayer(playerId);
    }

    /// <summary>Unlearned skill IDs are denied without entering the 32-slot tracker or evicting active learned skills.</summary>
    [Test]
    public void UnlearnedSkillsDoNotEvictLearnedSkillCooldowns()
    {
        var clock = new TestMonotonicTimeProvider();
        var policy = new SkillCooldownPolicy(
            BaseCooldownMs: 600,
            AgilitySpeedFactor: 0.0,
            MinimumAnimationFloorMs: 600,
            ToleranceMs: 0,
            MaximumTrackedSkillsPerPlayer: 32,
            StaleEntryMinutes: 5,
            Enabled: true);
        var guard = new SkillCooldownGuard(policy, clock);
        var playerId = Guid.NewGuid();

        Assert.That(guard.EvaluateAndRecord(playerId, skillNumber: 1, attackSpeed: 0, policy, isLearned: true).IsAllowed, Is.True);

        // Send 40 unlearned skill IDs (more than the 32-slot cap).
        for (short unlearned = 100; unlearned < 140; unlearned++)
        {
            var res = guard.EvaluateAndRecord(playerId, unlearned, attackSpeed: 0, policy, isLearned: false);
            Assert.That(res.IsAllowed, Is.False);
        }

        // Learned skill #1 must still be on cooldown (not evicted).
        clock.Advance(TimeSpan.FromMilliseconds(200));
        var check = guard.EvaluateAndRecord(playerId, skillNumber: 1, attackSpeed: 0, policy, isLearned: true);
        Assert.Multiple(() =>
        {
            Assert.That(check.IsAllowed, Is.False);
            Assert.That(check.RemainingMs, Is.EqualTo(400));
        });
    }

    private sealed class TestMonotonicTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref this._ticks);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref this._ticks, delta.Ticks);
    }
}
