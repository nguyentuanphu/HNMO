// <copyright file="Batch83Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #83: guards and Imperial Guardian monsters never sleep without observers, and full ArcaBattleSession.</summary>
[TestFixture]
internal sealed class Batch83Tests : ActionTestBase
{
    /// <summary>GuardIntelligence never sleeps without observers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuardDoesNotSleepWithoutObserversAsync()
    {
        var def = CreateMonsterDef(9301, "GuardTest", NpcObjectKind.Guard);
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 95, TerrainData = new byte[(256 * 256) + 3] });
        var spawn = new Model.MonsterSpawnArea { X1 = 50, X2 = 55, Y1 = 50, Y2 = 55 };
        GuardIntelligence? brain = null;
        using var guard = new Monster(spawn, def, map, RealmKind.SeasonSix, m => brain = new GuardIntelligence(m), clock: this.World.Clock);
        await guard.SpawnAsync().ConfigureAwait(false);

        var wait = await brain!.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(brain.IsSleeping, Is.False);
            Assert.That(wait, Is.LessThan(BasicMonsterIntelligence.IdleSleepDelay));
        });
    }

    /// <summary>ImperialGuardianIntelligence never sleeps without observers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ImperialGuardianMonsterDoesNotSleepWithoutObserversAsync()
    {
        var def = CreateMonsterDef(9302, "ImperialTest", NpcObjectKind.Monster);
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 96, TerrainData = new byte[(256 * 256) + 3] });
        var spawn = new Model.MonsterSpawnArea { X1 = 50, X2 = 55, Y1 = 50, Y2 = 55 };
        var settings = new ImperialGuardianEventDefinition();
        ImperialGuardianIntelligence? brain = null;
        using var monster = new Monster(spawn, def, map, RealmKind.SeasonSix, m => brain = new ImperialGuardianIntelligence(m, settings), clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);

        var wait = await brain!.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(brain.IsSleeping, Is.False);
            Assert.That(wait, Is.LessThan(BasicMonsterIntelligence.IdleSleepDelay));
        });
    }

    /// <summary>ArcaBattleSession connects NPC registration, map entry, score display, and exactly-once winner rewards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArcaBattleSessionRunsNpcMapScoresAndRewardsOnceAsync()
    {
        var session = new ArcaBattleSession();
        var t0 = new DateTime(2027, 1, 2, 16, 30, 0, DateTimeKind.Utc);
        session.OpenRegistration(TimeSpan.FromMinutes(10));

        // Register via Sir Lesnar NPC plug-in.
        var npcPlugIn = new SirLesnarTalkPlugIn { ActiveSession = session };
        var npcDef = CreateMonsterDef(584, "Sir Lesnar", NpcObjectKind.PassiveNpc);
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }, npcDef, this.World.FirstMap);
        this.Player.GuildStatus = new Interfaces.GuildMemberStatus(10, Interfaces.GuildPosition.NormalMember);
        var talkArgs = new NpcTalkEventArgs();
        await npcPlugIn.PlayerTalksToNpcAsync(this.Player, npc, talkArgs).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(talkArgs.HasBeenHandled, Is.True);
            Assert.That(session.Engine.Roster.TotalMemberCount, Is.EqualTo(1));
        });

        // Start battle, enter the map, score, and broadcast scores.
        Assert.That(session.TryStartBattle(t0), Is.True);
        var entered = await session.TryEnterBattleMapAsync(this.Player, this.World.FirstMap, new Point(120, 120)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(entered, Is.True);
            Assert.That(this.Player.Position, Is.EqualTo(new Point(120, 120)));
        });

        Assert.That(session.Engine.TryCaptureObelisk(1, "10"), Is.True);
        Assert.That(session.BroadcastScores(), Is.EqualTo(1));
        Assert.That(session.FormatScoresMessage(), Does.Contain("10: 50"));

        // End battle and grant rewards concurrently — winners must be paid strictly once.
        var result = session.Engine.TryEndBattle();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.WinnerGuild, Is.EqualTo("10"));

        var payouts = 0;
        var results = await Task.WhenAll(
            session.TryGrantWinnerRewardsOnceAsync((p, score) =>
            {
                Interlocked.Increment(ref payouts);
                return ValueTask.FromResult(true);
            }).AsTask(),
            session.TryGrantWinnerRewardsOnceAsync((p, score) =>
            {
                Interlocked.Increment(ref payouts);
                return ValueTask.FromResult(true);
            }).AsTask()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(payouts, Is.EqualTo(1));
            Assert.That(results.Sum(), Is.EqualTo(1));
            Assert.That(session.RewardsGranted, Is.True);
        });
    }

    private static Model.MonsterDefinition CreateMonsterDef(short number, string name, NpcObjectKind kind)
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            Designation = name,
            MoveRange = 5,
            AttackRange = 1,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = kind,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000 });
        return def;
    }
}
