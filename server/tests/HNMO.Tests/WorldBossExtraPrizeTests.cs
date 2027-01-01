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

    /// <summary>
    /// Verifies killing the same boss twice with a server restart in the middle grants extra prizes both times.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KillBossTwiceAcrossRestartGrantsExtraPrizeBothTimesAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"wb-extra-restart-{Guid.NewGuid():N}.json");
        try
        {
            var boss = new WorldBossDefinition
            {
                Id = "test-boss",
                NameEn = "Test Boss",
                NameVi = "Boss Thử",
                MonsterNumber = 561,
                Enabled = true,
                ExtraPrize = new ExtraEventPrize
                {
                    Enabled = true,
                    Zen = 50_000,
                    Recipients = ExtraEventPrizeRecipients.Winners,
                },
            };
            var gameContext = GameContextTestHelper.CreateGameContext([]);
            var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            player.SelectedCharacter!.Name = "Hero";
            player.Account!.LoginName = "acc-hero";
            var now = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

            // Run 1: spawn & kill before restart.
            var engine1 = new WorldBossEngine(new WorldBossesConfiguration { Bosses = [boss] }, new WorldBossStore(file));
            var spawn1 = engine1.RegisterSpawn(boss, 0, 100, 100, 10_000, now);
            engine1.RecordDamage(spawn1.InstanceId, "c1", "Hero", "acc-hero", null, 5000);
            engine1.Kill(spawn1.InstanceId, "c1", now);
            lock (engine1.Store.Lock)
            {
                engine1.Store.SaveIfChanged();
            }

            var recipient = new EventExtraPrizeService.ExtraPrizeRecipient(player, Guid.Empty, "acc-hero", "Hero");
            await EventExtraPrizeService.GrantForRecipientsAsync(
                gameContext, boss.ExtraPrize, $"world-boss:{boss.Id}", spawn1.InstanceId, [recipient], [recipient], true, "World Boss", "Boss").ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(50_000));

            // Simulate server restart: reload WorldBossStore from disk and spawn & kill at the same timestamp.
            var engine2 = new WorldBossEngine(new WorldBossesConfiguration { Bosses = [boss] }, new WorldBossStore(file));
            var spawn2 = engine2.RegisterSpawn(boss, 0, 100, 100, 10_000, now);
            Assert.That(spawn2.InstanceId, Is.Not.EqualTo(spawn1.InstanceId));
            engine2.RecordDamage(spawn2.InstanceId, "c1", "Hero", "acc-hero", null, 5000);
            engine2.Kill(spawn2.InstanceId, "c1", now);

            await EventExtraPrizeService.GrantForRecipientsAsync(
                gameContext, boss.ExtraPrize, $"world-boss:{boss.Id}", spawn2.InstanceId, [recipient], [recipient], true, "World Boss", "Boss").ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(100_000));
        }
        finally
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }
}
