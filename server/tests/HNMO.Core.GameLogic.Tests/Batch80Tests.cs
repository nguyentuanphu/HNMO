// <copyright file="Batch80Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #80: idle monster sleep/wake and ArcaBattleRoster first slice.</summary>
[TestFixture]
internal sealed class Batch80Tests : ActionTestBase
{
    /// <summary>Batch 80 #1: a monster with no observers sleeps at IdleSleepDelay and wakes immediately when an observer arrives or hits it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterSleepsWithoutObserversAndWakesOnObserverAsync()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9001,
            Designation = "SleepTestMonster",
            MoveRange = 5,
            AttackRange = 1,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000 });

        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 99, TerrainData = new byte[(256 * 256) + 3] });
        var spawn = new Model.MonsterSpawnArea { X1 = 50, X2 = 55, Y1 = 50, Y2 = 55 };
        BasicMonsterIntelligence? brain = null;
        using var monster = new Monster(spawn, def, map, RealmKind.SeasonSix, m => brain = new BasicMonsterIntelligence(m), clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);

        Assert.That(monster.Observers, Is.Empty);
        var wait = await brain!.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(wait, Is.EqualTo(BasicMonsterIntelligence.IdleSleepDelay));
            Assert.That(brain.IsSleeping, Is.True);
        });

        // Adding a real observer transitions 0 -> 1 and wakes the sleeping monster immediately.
        await monster.AddObserverAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(monster.Observers, Has.Count.EqualTo(1));
            Assert.That(brain.IsSleeping, Is.False);
        });

        // With an observer present, acting returns normal MoveDelay instead of IdleSleepDelay.
        var awakeWait = await brain.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(awakeWait, Is.LessThan(BasicMonsterIntelligence.IdleSleepDelay));
            Assert.That(brain.IsSleeping, Is.False);
        });

        // Removing the observer lets the monster sleep again on the next idle act.
        await monster.RemoveObserverAsync(this.Player).ConfigureAwait(false);
        var sleepAgainWait = await brain.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(monster.Observers, Is.Empty);
            Assert.That(sleepAgainWait, Is.EqualTo(BasicMonsterIntelligence.IdleSleepDelay));
            Assert.That(brain.IsSleeping, Is.True);
        });
    }

    /// <summary>Batch 80 #3: ArcaBattleRoster enforces 6×30 cap, prevents duplicates, and locks during battle.</summary>
    [Test]
    public void ArcaBattleRosterEnforcesSixByThirtyCapAndPhases()
    {
        var roster = new ArcaBattleRoster();
        Assert.That(roster.TryRegister("G1", "P1"), Is.False);
        Assert.That(roster.TryStartBattle(), Is.False);

        roster.OpenRegistration();
        for (var g = 1; g <= ArcaBattleRoster.MaxGuilds; g++)
        {
            for (var m = 1; m <= ArcaBattleRoster.MaxMembersPerGuild; m++)
            {
                Assert.That(roster.TryRegister($"G{g}", $"G{g}_P{m}"), Is.True);
            }

            // Duplicate and 31st member refused.
            Assert.That(roster.TryRegister($"G{g}", $"G{g}_P1"), Is.False);
            Assert.That(roster.TryRegister($"G{g}", $"G{g}_Overflow"), Is.False);
            Assert.That(roster.GetMemberCount($"G{g}"), Is.EqualTo(ArcaBattleRoster.MaxMembersPerGuild));
        }

        // 7th guild refused.
        Assert.That(roster.TryRegister("G7", "G7_P1"), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(roster.GuildCount, Is.EqualTo(ArcaBattleRoster.MaxGuilds));
            Assert.That(roster.TotalMemberCount, Is.EqualTo(ArcaBattleRoster.MaxGuilds * ArcaBattleRoster.MaxMembersPerGuild));
        });

        // Unregister works while registration is open; then battle locks the roster.
        Assert.That(roster.TryUnregister("G1", "G1_P1"), Is.True);
        Assert.That(roster.TryStartBattle(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(roster.Phase, Is.EqualTo(ArcaBattlePhase.Battle));
            Assert.That(roster.TryRegister("G1", "G1_P1"), Is.False);
            Assert.That(roster.TryUnregister("G1", "G1_P2"), Is.False);
        });

        Assert.That(roster.TryEndBattle(), Is.True);
        Assert.That(roster.Phase, Is.EqualTo(ArcaBattlePhase.Ended));
        roster.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(roster.Phase, Is.EqualTo(ArcaBattlePhase.Idle));
            Assert.That(roster.GuildCount, Is.Zero);
            Assert.That(roster.TotalMemberCount, Is.Zero);
        });
    }
}
