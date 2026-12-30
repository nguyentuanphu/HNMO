// <copyright file="Batch35RequiemRateStoreBossCleanupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #35: per-context GameServerRateStore scoping and boss encounter cleanup on non-player kills.</summary>
[TestFixture]
internal sealed class Batch35RequiemRateStoreBossCleanupTests : ActionTestBase
{
    /// <summary>Two GameContext instances maintain independent RateStore settings without leaking into each other.</summary>
    [Test]
    public void GameContextRateStoreIsScopedPerSubServer()
    {
        var contextA = new GameContext(new Model.GameConfiguration(), this.World.PersistenceContextProvider, this.Player.GameContext.PlugInManager, NullLoggerFactory.Instance, RealmKind.SeasonSix);
        var contextB = new GameContext(new Model.GameConfiguration(), this.World.PersistenceContextProvider, this.Player.GameContext.PlugInManager, NullLoggerFactory.Instance, RealmKind.SeasonSix);

        Assert.That(contextA.RateStore, Is.Not.SameAs(contextB.RateStore));
        Assert.That(contextA.RateStore, Is.Not.SameAs(GameServerRateStore.Instance));

        contextA.RateStore.Set(new GameServerRates(ExperienceRate: 5.0, MasterExperienceRate: 4.0, ItemDropRate: 2.5, ZenDropRate: 3.0, BonusItemDropRate: 0.75));
        contextB.RateStore.Set(new GameServerRates(ExperienceRate: 1.5, MasterExperienceRate: 1.2, ItemDropRate: 0.8, ZenDropRate: 1.1, BonusItemDropRate: 0.1));

        var map = this.Player.CurrentMap!;
        var ratesA = contextA.DropRates.GetRates(map);
        var ratesB = contextB.DropRates.GetRates(map);

        Assert.Multiple(() =>
        {
            Assert.That(ratesA.ServerItems, Is.EqualTo(2.5));
            Assert.That(ratesA.ServerZen, Is.EqualTo(3.0));
            Assert.That(ratesA.BonusItemDropRate, Is.EqualTo(0.75));
            Assert.That(ratesB.ServerItems, Is.EqualTo(0.8));
            Assert.That(ratesB.ServerZen, Is.EqualTo(1.1));
            Assert.That(ratesB.BonusItemDropRate, Is.EqualTo(0.1));
        });
    }

    /// <summary>Killing a tracked boss with a non-player killer still calls EndEncounter on the tracker so no encounter leaks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FinalizeBossContributionEndsEncounterForNonPlayerKillerAsync()
    {
        var inner = new BoundedBossContributionTracker(new BossContributionOptions(Enabled: true));
        var tracker = new SpyBossContributionTracker(inner);
        var map = this.Player.CurrentMap!;
        var bossDef = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 275,
            Designation = "Kundun",
            ObjectKind = NpcObjectKind.Monster,
        };
        bossDef.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.MaximumHealth, Value = 100f });
        bossDef.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.DefenseBase, Value = 0f });

        var boss = new Monster(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = bossDef }, bossDef, map, RealmKind.SeasonSix);
        var killerNpc = new Monster(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = bossDef }, bossDef, map, RealmKind.SeasonSix);
        await map.AddAsync(boss).ConfigureAwait(false);
        await map.AddAsync(killerNpc).ConfigureAwait(false);

        // Start a boss encounter with recorded player damage, then finalize with a non-player killer.
        var bossField = typeof(AttackableNpcBase).GetField("_bossEncounterId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var trackerField = typeof(AttackableNpcBase).GetField("_bossContributionTracker", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var finalizeMethod = typeof(AttackableNpcBase).GetMethod("FinalizeBossContribution", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        var encounterId = Guid.NewGuid();
        tracker.BeginEncounter(encounterId, 100);
        tracker.RecordDamage(encounterId, Guid.NewGuid(), Guid.Empty, 40, 0, 100, 100, DateTime.UtcNow);
        bossField.SetValue(boss, encounterId);
        trackerField.SetValue(boss, tracker);

        finalizeMethod.Invoke(boss, [killerNpc]);

        Assert.Multiple(() =>
        {
            Assert.That(tracker.EndedEncounters, Is.EqualTo(new[] { encounterId }));
            Assert.That(tracker.GetSnapshot(encounterId).Entries, Is.Empty);
            Assert.That(boss.LastBossContributionSnapshot, Is.Null);
        });
    }

    private sealed class SpyBossContributionTracker(IBossContributionTracker inner) : IBossContributionTracker
    {
        public List<Guid> EndedEncounters { get; } = [];

        public BossContributionOptions Options => inner.Options;

        public bool IsEnabledForSeason(string season) => inner.IsEnabledForSeason(season);

        public void BeginEncounter(Guid bossInstanceId, long bossMaxHealth) => inner.BeginEncounter(bossInstanceId, bossMaxHealth);

        public void RecordDamage(Guid bossInstanceId, Guid characterId, Guid partyId, long damage, short mapNumber, byte x, byte y, DateTime hitUtc)
            => inner.RecordDamage(bossInstanceId, characterId, partyId, damage, mapNumber, x, y, hitUtc);

        public bool IsWithinPartyProximity(short anchorMapNumber, byte anchorX, byte anchorY, short candidateMapNumber, byte candidateX, byte candidateY, int maxDistance)
            => inner.IsWithinPartyProximity(anchorMapNumber, anchorX, anchorY, candidateMapNumber, candidateX, candidateY, maxDistance);

        public BossContributionSnapshot GetSnapshot(Guid bossInstanceId) => inner.GetSnapshot(bossInstanceId);

        public IReadOnlyList<BossContributionEntry> GetEligibleContributors(Guid bossInstanceId, short bossMapNumber, byte bossX, byte bossY)
            => inner.GetEligibleContributors(bossInstanceId, bossMapNumber, bossX, bossY);

        public void EndEncounter(Guid bossInstanceId)
        {
            this.EndedEncounters.Add(bossInstanceId);
            inner.EndEncounter(bossInstanceId);
        }
    }
}
