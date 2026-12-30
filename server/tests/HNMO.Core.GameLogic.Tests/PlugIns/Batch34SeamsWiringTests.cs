// <copyright file="Batch34SeamsWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies switch-OFF baseline behavior and switch-ON live wiring for all 4 unlocked seams.</summary>
[TestFixture]
internal sealed class Batch34SeamsWiringTests
{
    /// <summary>MarketPlugIn uses FeePercent when PriceBand is off or Classic, and applies PriceBandEvaluator when enabled on non-classic realms.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugInPriceBandSwitchOffAndOnAsync()
    {
        var s6World = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var classicWorld = new PlayerWorld { Realm = RealmKind.Classic };
        var cfg = new MarketConfiguration { FeePercent = 10 };
        var listing = new MarketPlugIn.MarketListing { Id = "m1", Price = 1_000, SellerLogin = "seller", Currency = "Zen" };
        var plugIn = new MarketPlugIn
        {
            PriceBandEvaluator = new PriceBandEvaluator(),
            PriceBandOptions = new PriceBandOptions(Enabled: false, MinimumSamples: 3, WindowSize: 10),
            RecentPricesProvider = _ => [1_000, 1_000, 1_000],
        };

        Assert.Multiple(() =>
        {
            // Switch OFF -> baseline 10% FeePercent (900 net).
            Assert.That(plugIn.ComputeNetPayout(s6World, cfg, listing), Is.EqualTo(900));

            // Switch ON -> S6 uses PriceBand (1000 is Normal = 2% fee -> 980 net); Classic stays on baseline 10% (900 net).
            plugIn.PriceBandOptions = new PriceBandOptions(Enabled: true, MinimumSamples: 3, WindowSize: 10);
            Assert.That(plugIn.ComputeNetPayout(s6World, cfg, listing), Is.EqualTo(980));
            Assert.That(plugIn.ComputeNetPayout(classicWorld, cfg, listing), Is.EqualTo(900));

            // 84% of median triggers 5% BelowBand fee (840 -> fee 42 -> net 798).
            var below = new MarketPlugIn.MarketListing { Id = "m2", Price = 840, SellerLogin = "seller", Currency = "Zen" };
            Assert.That(plugIn.ComputeNetPayout(s6World, cfg, below), Is.EqualTo(798));

            // 97% of median remains in Normal 2% fee (970 -> fee 19 -> net 951).
            var normalLow = new MarketPlugIn.MarketListing { Id = "m3", Price = 970, SellerLogin = "seller", Currency = "Zen" };
            Assert.That(plugIn.ComputeNetPayout(s6World, cfg, normalLow), Is.EqualTo(951));
        });

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>AttackableNpcBase skips BossContributionTracker when disabled/null and records + snapshots boss damage when enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BossContributionTrackerSwitchOffAndOnAsync()
    {
        var tracker = new BoundedBossContributionTracker(new BossContributionOptions(Enabled: true, MaximumAttackers: 40));
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var bossDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 275, Designation = "Kundun", ObjectKind = NpcObjectKind.Monster };
            var bossSpawn = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = bossDef, X1 = 100, Y1 = 100, X2 = 100, Y2 = 100, MaximumHealthOverride = 1000 };
            var boss = new Monster(bossSpawn, bossDef, world.FirstMap, RealmKind.SeasonSix);
            await boss.SpawnAsync().ConfigureAwait(false);

            // Switch OFF (default null tracker) -> LastBossContributionSnapshot stays null.
            await boss.TakeHitAsync(new HitResult(new HitInfo(500, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
            Assert.That(boss.LastBossContributionSnapshot, Is.Null);

            // Switch ON -> wire tracker + boss rules on a dedicated world context.
            var bossWorld = new PlayerWorld { Realm = RealmKind.SeasonSix, BossRules = new AllBossRules(), BossContributionTracker = tracker };
            var (hero, _) = await bossWorld.EnterAsync().ConfigureAwait(false);
            try
            {
                var boss2 = new Monster(bossSpawn, bossDef, bossWorld.FirstMap, RealmKind.SeasonSix);
                await boss2.SpawnAsync().ConfigureAwait(false);

                await boss2.TakeHitAsync(new HitResult(new HitInfo(400, 0, DamageAttributes.Undefined)), hero).ConfigureAwait(false);
                await boss2.TakeHitAsync(new HitResult(new HitInfo(600, 0, DamageAttributes.Undefined)), hero).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(boss2.LastBossContributionSnapshot, Is.Not.Null);
                    Assert.That(boss2.LastBossContributionSnapshot!.Entries, Has.Count.EqualTo(1));
                    Assert.That(boss2.LastBossContributionSnapshot.Entries[0].CharacterId, Is.EqualTo(hero.SelectedCharacter!.GetId()));
                    Assert.That(boss2.LastBossContributionSnapshot.Entries[0].TotalDamage, Is.EqualTo(1000));
                });
            }
            finally
            {
                await hero.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>SkillUse.CheckSkillCooldown passes through when null/disabled/Classic, and enforces cooldowns + learned-skill gating when enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkillCooldownGuardSwitchOffAndOnAsync()
    {
        var clock = new TestMonotonicTimeProvider();
        var policy = new SkillCooldownPolicy(BaseCooldownMs: 600, AgilitySpeedFactor: 0.0, MinimumAnimationFloorMs: 600, ToleranceMs: 0, MaximumTrackedSkillsPerPlayer: 32, Enabled: true);
        var guard = new SkillCooldownGuard(policy, clock);
        var checkMethod = typeof(Player).Assembly.GetType("HNMO.GameLogic.Skills.SkillUse")!
            .GetMethod("CheckSkillCooldown", BindingFlags.Static | BindingFlags.Public)!;

        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var skillDef = new Model.Skill { Id = Guid.NewGuid(), Number = 7, Name = "Twisting Slash" };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            // Switch OFF (null guard) -> always allowed.
            Assert.That((bool)checkMethod.Invoke(null, [player, (short)7])!, Is.True);

            // Switch ON -> learned skill allowed once, immediately blocked inside cooldown, unlearned skill denied without evicting.
            var guardedWorld = new PlayerWorld { Realm = RealmKind.SeasonSix, SkillCooldownGuard = guard };
            var (hero, _) = await guardedWorld.EnterAsync().ConfigureAwait(false);
            try
            {
                hero.SkillList!.Learn(skillDef);

                Assert.That((bool)checkMethod.Invoke(null, [hero, (short)7])!, Is.True);
                Assert.That((bool)checkMethod.Invoke(null, [hero, (short)7])!, Is.False);
                Assert.That((bool)checkMethod.Invoke(null, [hero, (short)999])!, Is.False, "Unlearned skill must be denied.");

                clock.Advance(TimeSpan.FromMilliseconds(600));
                Assert.That((bool)checkMethod.Invoke(null, [hero, (short)7])!, Is.True);
            }
            finally
            {
                await hero.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>HostCapabilityLeaseGate passes through when verifier is null and enforces scoped verification when configured.</summary>
    [Test]
    public void HostCapabilityLeaseGateSwitchOffAndOn()
    {
        var now = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var validSig = new byte[] { 1, 2, 3 };
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { hostId = "host-1", allowedRealms = new[] { "s6", "s9" }, planTier = "pro", expUtc = now.AddMinutes(5), nonce = "n1" });

        var offWorld = new PlayerWorld { Realm = RealmKind.SeasonSix };
        Assert.Multiple(() =>
        {
            Assert.That(HostCapabilityLeaseGate.Evaluate(offWorld, [], [], "host-1"), Is.Null);
            Assert.That(HostCapabilityLeaseGate.IsAllowed(offWorld, [], [], "host-1"), Is.True);
        });

        var verifier = new CapabilityLeaseVerifier((_, sig) => sig.Span.SequenceEqual(validSig), clock);
        var s6World = new PlayerWorld { Realm = RealmKind.SeasonSix, CapabilityLeaseVerifier = verifier };
        var s9World = new PlayerWorld { Realm = RealmKind.SeasonNine, CapabilityLeaseVerifier = verifier };
        var classicWorld = new PlayerWorld { Realm = RealmKind.Classic, CapabilityLeaseVerifier = verifier };

        Assert.Multiple(() =>
        {
            Assert.That(HostCapabilityLeaseGate.IsAllowed(s6World, payload, validSig, "host-1"), Is.True);
            Assert.That(HostCapabilityLeaseGate.IsAllowed(s9World, payload, validSig, "host-1"), Is.True, "Same active lease allowed across S6 and S9.");
            Assert.That(HostCapabilityLeaseGate.IsAllowed(classicWorld, payload, validSig, "host-1"), Is.False, "Classic not in allowedRealms.");
            Assert.That(HostCapabilityLeaseGate.IsAllowed(s6World, payload, new byte[] { 9 }, "host-1"), Is.False, "Bad signature rejected.");
        });
    }

    private sealed class AllBossRules : IBossRules
    {
        public bool IsBoss(MonsterDefinition definition, Monster? monster) => true;
    }

    private sealed class TestMonotonicTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref this._ticks);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref this._ticks, delta.Ticks);
    }

    private sealed class FixedTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => startUtc;
    }
}
