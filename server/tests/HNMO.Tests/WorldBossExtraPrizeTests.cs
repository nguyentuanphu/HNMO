// <copyright file="WorldBossExtraPrizeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.WorldBosses;

/// <summary>
/// Verifies <see cref="WorldBossDefinition.ExtraPrize"/> defaults and <see cref="WorldBossEngine.Kill"/> participant tracking.
/// </summary>
[TestFixture]
public class WorldBossExtraPrizeTests
{
    /// <summary>
    /// Verifies <see cref="WorldBossDefinition.ExtraPrize"/> defaults to disabled.
    /// </summary>
    [Test]
    public void ExtraPrizeDefaultsToDisabled()
    {
        var def = new WorldBossDefinition();
        Assert.That(def.ExtraPrize, Is.Not.Null);
        Assert.That(def.ExtraPrize.Enabled, Is.False);
    }

    /// <summary>
    /// Verifies <see cref="WorldBossEngine.Kill"/> records rank-ordered participants for extra prize distribution.
    /// </summary>
    [Test]
    public void KillPopulatesParticipantsOrderedByDamageRank()
    {
        var boss = new WorldBossDefinition { Id = "test-boss", NameEn = "Test Boss", NameVi = "Boss Thử", MonsterNumber = 561, Enabled = true };
        var store = new WorldBossStore(Path.Combine(Path.GetTempPath(), $"wb-extra-{Guid.NewGuid():N}.json"));
        var engine = new WorldBossEngine(new WorldBossesConfiguration { Bosses = [boss] }, store);

        var spawned = engine.RegisterSpawn(boss, 0, 100, 100, 10000, DateTime.UtcNow);
        engine.RecordDamage(spawned.InstanceId, "char-low", "LowPlayer", "acc-low", null, 500);
        engine.RecordDamage(spawned.InstanceId, "char-top", "TopPlayer", "acc-top", null, 2500);

        var outcome = engine.Kill(spawned.InstanceId, "char-low", DateTime.UtcNow);
        Assert.That(outcome, Is.Not.Null);
        Assert.That(outcome!.Participants, Is.Not.Null);
        Assert.That(outcome.Participants!, Has.Count.EqualTo(2));
        Assert.That(outcome.Participants![0], Is.EqualTo(new WorldBossKillParticipant("char-top", "acc-top", "TopPlayer", 1)));
        Assert.That(outcome.Participants![1], Is.EqualTo(new WorldBossKillParticipant("char-low", "acc-low", "LowPlayer", 2)));
    }
}
