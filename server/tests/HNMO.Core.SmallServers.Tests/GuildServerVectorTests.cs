// <copyright file="GuildServerVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

[TestFixture]
public sealed class GuildServerVectorTests
{
    public static readonly string[] VectorIds =
    [
        "gs-create-guild-assigns-master-and-runtime-id",
        "gs-get-guild-id-loads-offline-guild",
        "gs-player-enter-orphan-member-deletes-membership",
        "gs-player-enter-renamed-member-updates-cached-name",
        "gs-last-member-leave-standalone-unloads-guild",
        "gs-last-member-leave-allied-keeps-guild-loaded",
        "gs-kick-normal-member-deletes-and-publishes",
        "gs-kick-case-sensitive-mismatch-noop",
        "gs-kick-guild-master-deletes-guild-and-disbands-alliance",
        "gs-role-rejects-guild-master-and-undefined",
        "gs-role-cannot-demote-existing-guild-master",
        "gs-role-second-assistant-rejected-both-overloads",
        "gs-role-battle-master-cap-formula",
        "gs-role-battle-master-cap-asymmetry",
        "gs-role-offline-member-persists-without-publish",
        "gs-role-save-failure-rolls-back-staged-status",
        "gs-alliance-create-new-publishes-master-then-target",
        "gs-alliance-create-errors",
        "gs-alliance-remove-member-dissolves-pair",
        "gs-alliance-remove-master-disbands-all",
        "gs-hostility-transitive-removal-suppressed-while-other-edge-exists",
        "gs-relationship-union-beats-stale-hostility",
        "gs-score-increase-rules",
        "gs-position-comparer-order",
        "gs-offline-lookup-methods-do-not-load-container",
    ];

    [Test]
    public async Task Vector_GsCreateGuildAssignsMasterAndRuntimeId()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var created = await harness.Sut.CreateGuildAsync("Wolves", "Alice", masterId, new byte[32], serverId: 1);

        Assert.That(created, Is.True);
        var runtimeId = await harness.Sut.GetGuildIdByNameAsync("Wolves");
        Assert.That(runtimeId, Is.EqualTo(1U));

        var list = await harness.Sut.GetGuildListAsync(runtimeId);
        Assert.That(list, Has.Count.EqualTo(1));
        Assert.That(list[0].PlayerPosition, Is.EqualTo(GuildPosition.GuildMaster));
        Assert.That(list[0].ServerId, Is.EqualTo((byte)1));
        Assert.That(harness.AssignedEvents, Is.EqualTo(new[] { ((byte)1, "Alice", 1U, GuildPosition.GuildMaster) }));
    }

    [Test]
    public async Task Vector_GsGetGuildIdLoadsOfflineGuild()
    {
        var harness = new GuildTestHarness();
        var guild = harness.SeedDbGuild("Ravens", "MasterA", out _);

        Assert.That(await harness.Sut.GetGuildIdByNameAsync("Ravens"), Is.EqualTo(0U));
        var runtimeId = await harness.Sut.GetGuildIdAsync(guild.Id);

        Assert.That(runtimeId, Is.GreaterThan(0U));
        Assert.That(await harness.Sut.GetGuildAsync(runtimeId), Is.Not.Null);
    }

    [Test]
    public async Task Vector_GsPlayerEnterOrphanMemberDeletesMembership()
    {
        var harness = new GuildTestHarness();
        var orphanCharId = Guid.NewGuid();
        var orphanMember = new TestableGuildMember(orphanCharId)
        {
            GuildId = Guid.NewGuid(),
            Status = GuildPosition.NormalMember,
        };
        harness.Members[orphanCharId] = orphanMember;

        await harness.Sut.PlayerEnteredGameAsync(orphanCharId, "Orphan", 1);

        Assert.That(harness.Members.ContainsKey(orphanCharId), Is.False);
        Assert.That(harness.AssignedEvents, Is.Empty);
    }

    [Test]
    public async Task Vector_GsPlayerEnterRenamedMemberUpdatesCachedName()
    {
        var harness = new GuildTestHarness();
        var guild = harness.SeedDbGuild("Falcons", "OldName", out var charId);
        var runtimeId = await harness.Sut.GetGuildIdAsync(guild.Id);

        await harness.Sut.PlayerEnteredGameAsync(charId, "NewName", 1);

        var list = await harness.Sut.GetGuildListAsync(runtimeId);
        Assert.That(list[0].PlayerName, Is.EqualTo("NewName"));
        Assert.That(list[0].ServerId, Is.EqualTo((byte)1));
        Assert.That(harness.AssignedEvents, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Vector_GsLastMemberLeaveStandaloneUnloadsGuild()
    {
        var harness = new GuildTestHarness();
        var aliceId = Guid.NewGuid();
        Assert.That(await harness.Sut.CreateGuildAsync("SoloGuild", "Alice", aliceId, new byte[32], 1), Is.True);
        var runtimeId = await harness.Sut.GetGuildIdByNameAsync("SoloGuild");
        harness.DisposedContextCount = 0;

        await harness.Sut.GuildMemberLeftGameAsync(runtimeId, aliceId, 1);

        Assert.That(await harness.Sut.GetGuildAsync(runtimeId), Is.Null);
        Assert.That(harness.DisposedContextCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Vector_GsLastMemberLeaveAlliedKeepsGuildLoaded()
    {
        var harness = new GuildTestHarness();
        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("MasterGuild", "Alice", aliceId, new byte[32], 1);
        await harness.Sut.CreateGuildAsync("AllyGuild", "Bob", bobId, new byte[32], 1);
        var masterId = await harness.Sut.GetGuildIdByNameAsync("MasterGuild");
        var allyId = await harness.Sut.GetGuildIdByNameAsync("AllyGuild");
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyId), Is.EqualTo(AllianceCreationResult.Success));

        await harness.Sut.GuildMemberLeftGameAsync(masterId, aliceId, 1);

        Assert.That(await harness.Sut.GetGuildAsync(masterId), Is.Not.Null);
        var list = await harness.Sut.GetGuildListAsync(masterId);
        Assert.That(list[0].ServerId, Is.EqualTo(GuildServer.OfflineServerId));
    }

    [Test]
    public async Task Vector_GsKickNormalMemberDeletesAndPublishes()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Pack", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Pack");
        await harness.Sut.CreateGuildMemberAsync(guildId, bobId, "Bob", GuildPosition.NormalMember, 1);

        await harness.Sut.KickMemberAsync(guildId, "Bob");

        Assert.That(await harness.Sut.GetGuildAsync(guildId), Is.Not.Null);
        var list = await harness.Sut.GetGuildListAsync(guildId);
        Assert.That(list.Any(e => e.PlayerName == "Bob"), Is.False);
        Assert.That(harness.KickedPlayers, Is.EqualTo(new[] { "Bob" }));
    }

    [Test]
    public async Task Vector_GsKickCaseSensitiveMismatchNoop()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Pack", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Pack");
        await harness.Sut.CreateGuildMemberAsync(guildId, bobId, "Bob", GuildPosition.NormalMember, 1);

        await harness.Sut.KickMemberAsync(guildId, "bob");

        var list = await harness.Sut.GetGuildListAsync(guildId);
        Assert.That(list.Any(e => e.PlayerName == "Bob"), Is.True);
        Assert.That(harness.KickedPlayers, Is.Empty);
    }

    [Test]
    public async Task Vector_GsKickGuildMasterDeletesGuildAndDisbandsAlliance()
    {
        var harness = new GuildTestHarness();
        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Crown", "Alice", aliceId, new byte[32], 1);
        await harness.Sut.CreateGuildAsync("Vassal", "Bob", bobId, new byte[32], 1);
        var crownId = await harness.Sut.GetGuildIdByNameAsync("Crown");
        var vassalId = await harness.Sut.GetGuildIdByNameAsync("Vassal");
        await harness.Sut.CreateAllianceAsync(crownId, vassalId);
        harness.EventTimeline.Clear();

        await harness.Sut.KickMemberAsync(crownId, "Alice");

        Assert.That(await harness.Sut.GetGuildAsync(crownId), Is.Null);
        Assert.That(
            harness.EventTimeline,
            Is.EqualTo(new[]
            {
                $"AllianceDisbanded({crownId}, {crownId})",
                $"GuildDeleted({crownId})",
            }));
    }

    [Test]
    public async Task Vector_GsRoleRejectsGuildMasterAndUndefined()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");
        await harness.Sut.CreateGuildMemberAsync(guildId, bobId, "Bob", GuildPosition.NormalMember, 1);

        await harness.Sut.ChangeGuildMemberPositionAsync(guildId, bobId, GuildPosition.GuildMaster);
        var pos1 = await harness.Sut.GetGuildPositionAsync(bobId);
        await harness.Sut.ChangeGuildMemberPositionAsync(guildId, bobId, GuildPosition.Undefined);
        var pos2 = await harness.Sut.GetGuildPositionAsync(bobId);

        var byNameMaster = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Bob", GuildPosition.GuildMaster, 400);
        var byNameUndefined = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Bob", GuildPosition.Undefined, 400);

        Assert.That(pos1, Is.EqualTo(GuildPosition.NormalMember));
        Assert.That(pos2, Is.EqualTo(GuildPosition.NormalMember));
        Assert.That(byNameMaster, Is.False);
        Assert.That(byNameUndefined, Is.False);
    }

    [Test]
    public async Task Vector_GsRoleCannotDemoteExistingGuildMaster()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");

        await harness.Sut.ChangeGuildMemberPositionAsync(guildId, masterId, GuildPosition.NormalMember);
        var byName = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Alice", GuildPosition.NormalMember, 400);

        Assert.That(await harness.Sut.GetGuildPositionAsync(masterId), Is.EqualTo(GuildPosition.GuildMaster));
        Assert.That(byName, Is.False);
    }

    [Test]
    public async Task Vector_GsRoleSecondAssistantRejectedBothOverloads()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        var carolId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");
        await harness.Sut.CreateGuildMemberAsync(guildId, bobId, "Bob", GuildPosition.AssistantMaster, 1);
        await harness.Sut.CreateGuildMemberAsync(guildId, carolId, "Carol", GuildPosition.NormalMember, 1);

        await harness.Sut.ChangeGuildMemberPositionAsync(guildId, carolId, GuildPosition.AssistantMaster);
        var byName = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Carol", GuildPosition.AssistantMaster, 400);

        Assert.That(await harness.Sut.GetGuildPositionAsync(carolId), Is.EqualTo(GuildPosition.NormalMember));
        Assert.That(byName, Is.False);
    }

    [Test]
    public void Vector_GsRoleBattleMasterCapFormula()
    {
        int[] levels = [0, 100, 199, 200, 399, 400, 600];
        int[] expectedCaps = [1, 1, 1, 2, 2, 3, 4];

        var actual = levels.Select(GuildRoleLimits.MaxBattleMasterCount).ToArray();
        Assert.That(actual, Is.EqualTo(expectedCaps));
    }

    [Test]
    public async Task Vector_GsRoleBattleMasterCapAsymmetry()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bm1Id = Guid.NewGuid();
        var candidateId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");
        await harness.Sut.CreateGuildMemberAsync(guildId, bm1Id, "BM1", GuildPosition.BattleMaster, 1);
        await harness.Sut.CreateGuildMemberAsync(guildId, candidateId, "Candidate", GuildPosition.NormalMember, 1);

        var byName = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Candidate", GuildPosition.BattleMaster, masterTotalLevel: 100);
        Assert.That(byName, Is.False);

        await harness.Sut.ChangeGuildMemberPositionAsync(guildId, candidateId, GuildPosition.BattleMaster);
        Assert.That(await harness.Sut.GetGuildPositionAsync(candidateId), Is.EqualTo(GuildPosition.BattleMaster));
    }

    [Test]
    public async Task Vector_GsRoleOfflineMemberPersistsWithoutPublish()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var offlineId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");
        await harness.Sut.CreateGuildMemberAsync(guildId, offlineId, "OfflineBob", GuildPosition.NormalMember, GuildServer.OfflineServerId);
        harness.AssignedEvents.Clear();

        var updated = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "OfflineBob", GuildPosition.BattleMaster, 400);

        Assert.That(updated, Is.True);
        Assert.That(await harness.Sut.GetGuildPositionAsync(offlineId), Is.EqualTo(GuildPosition.BattleMaster));
        Assert.That(harness.AssignedEvents, Is.Empty);
    }

    [Test]
    public async Task Vector_GsRoleSaveFailureRollsBackStagedStatus()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        await harness.Sut.CreateGuildAsync("Lions", "Alice", masterId, new byte[32], 1);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Lions");
        await harness.Sut.CreateGuildMemberAsync(guildId, bobId, "Bob", GuildPosition.NormalMember, 1);
        harness.AssignedEvents.Clear();
        harness.NextSaveResult = false;

        var changed = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "Bob", GuildPosition.BattleMaster, 400);

        Assert.That(changed, Is.False);
        Assert.That(harness.Members[bobId].Status, Is.EqualTo(GuildPosition.NormalMember));
        Assert.That(harness.AssignedEvents, Is.Empty);
    }

    [Test]
    public async Task Vector_GsAllianceCreateNewPublishesMasterThenTarget()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("Master", "Alice", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("Target", "Bob", Guid.NewGuid(), new byte[32], 1);
        var m = await harness.Sut.GetGuildIdByNameAsync("Master");
        var t = await harness.Sut.GetGuildIdByNameAsync("Target");
        harness.EventTimeline.Clear();

        var result = await harness.Sut.CreateAllianceAsync(m, t);

        Assert.That(result, Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(
            harness.EventTimeline,
            Is.EqualTo(new[]
            {
                $"AllianceCreated({m}, {m})",
                $"AllianceCreated({m}, {t})",
            }));
    }

    [Test]
    public async Task Vector_GsAllianceCreateErrors()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("Master", "Alice", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("Target", "Bob", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("OtherMaster", "Carol", Guid.NewGuid(), new byte[32], 1);
        var m = await harness.Sut.GetGuildIdByNameAsync("Master");
        var t = await harness.Sut.GetGuildIdByNameAsync("Target");
        var other = await harness.Sut.GetGuildIdByNameAsync("OtherMaster");

        var missingMaster = await harness.Sut.CreateAllianceAsync(999, t);
        var missingTarget = await harness.Sut.CreateAllianceAsync(m, 999);
        Assert.That(await harness.Sut.CreateAllianceAsync(m, t), Is.EqualTo(AllianceCreationResult.Success));
        var alreadyAllied = await harness.Sut.CreateAllianceAsync(other, t);

        Assert.That(
            new[] { missingMaster, missingTarget, alreadyAllied },
            Is.EqualTo(new[]
            {
                AllianceCreationResult.MasterGuildNotFound,
                AllianceCreationResult.TargetGuildNotFound,
                AllianceCreationResult.TargetGuildAlreadyInAlliance,
            }));
    }

    [Test]
    public async Task Vector_GsAllianceRemoveMemberDissolvesPair()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("M", "Alice", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("T", "Bob", Guid.NewGuid(), new byte[32], 1);
        var m = await harness.Sut.GetGuildIdByNameAsync("M");
        var t = await harness.Sut.GetGuildIdByNameAsync("T");
        await harness.Sut.CreateAllianceAsync(m, t);
        harness.EventTimeline.Clear();

        var removed = await harness.Sut.RemoveAllianceAsync(t);

        Assert.That(removed, Is.True);
        Assert.That((await harness.Sut.GetGuildAsync(m))!.AllianceGuild, Is.Null);
        Assert.That((await harness.Sut.GetGuildAsync(t))!.AllianceGuild, Is.Null);
        Assert.That(
            harness.EventTimeline,
            Is.EqualTo(new[]
            {
                $"AllianceDisbanded({m}, {t})",
                $"AllianceDisbanded({m}, {m})",
            }));
    }

    [Test]
    public async Task Vector_GsAllianceRemoveMasterDisbandsAll()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("M", "Alice", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("A", "Bob", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("B", "Carol", Guid.NewGuid(), new byte[32], 1);
        var m = await harness.Sut.GetGuildIdByNameAsync("M");
        var a = await harness.Sut.GetGuildIdByNameAsync("A");
        var b = await harness.Sut.GetGuildIdByNameAsync("B");
        await harness.Sut.CreateAllianceAsync(m, a);
        await harness.Sut.CreateAllianceAsync(m, b);
        harness.EventTimeline.Clear();

        var removed = await harness.Sut.RemoveAllianceAsync(m);

        Assert.That(removed, Is.True);
        Assert.That((await harness.Sut.GetGuildAsync(m))!.AllianceGuild, Is.Null);
        Assert.That((await harness.Sut.GetGuildAsync(a))!.AllianceGuild, Is.Null);
        Assert.That((await harness.Sut.GetGuildAsync(b))!.AllianceGuild, Is.Null);
        Assert.That(harness.EventTimeline, Is.EqualTo(new[] { $"AllianceDisbanded({m}, {m})" }));
    }

    [Test]
    public async Task Vector_GsHostilityTransitiveRemovalSuppressedWhileOtherEdgeExists()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("G1", "M1", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("G2", "M2", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("H1", "N1", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("H2", "N2", Guid.NewGuid(), new byte[32], 1);

        var g1 = await harness.Sut.GetGuildIdByNameAsync("G1");
        var g2 = await harness.Sut.GetGuildIdByNameAsync("G2");
        var h1 = await harness.Sut.GetGuildIdByNameAsync("H1");
        var h2 = await harness.Sut.GetGuildIdByNameAsync("H2");

        await harness.Sut.CreateAllianceAsync(g1, g2);
        await harness.Sut.CreateAllianceAsync(h1, h2);
        await harness.Sut.SetHostilityAsync(g1, h1, create: true);
        await harness.Sut.SetHostilityAsync(g2, h2, create: true);
        harness.HostilityEvents.Clear();

        var cleared = await harness.Sut.SetHostilityAsync(g1, h1, create: false);

        Assert.That(cleared, Is.True);
        Assert.That(harness.HostilityEvents, Is.Empty);
        Assert.That(await harness.Sut.GetGuildRelationshipAsync(g1, h1), Is.EqualTo(GuildRelationship.Rival));
    }

    [Test]
    public async Task Vector_GsRelationshipUnionBeatsStaleHostility()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("U1", "M1", Guid.NewGuid(), new byte[32], 1);
        await harness.Sut.CreateGuildAsync("U2", "M2", Guid.NewGuid(), new byte[32], 1);
        var u1 = await harness.Sut.GetGuildIdByNameAsync("U1");
        var u2 = await harness.Sut.GetGuildIdByNameAsync("U2");

        await harness.Sut.SetHostilityAsync(u1, u2, create: true);
        await harness.Sut.CreateAllianceAsync(u1, u2);

        Assert.That(await harness.Sut.GetGuildRelationshipAsync(u1, u2), Is.EqualTo(GuildRelationship.Union));
    }

    [Test]
    public async Task Vector_GsScoreIncreaseRules()
    {
        var harness = new GuildTestHarness();
        await harness.Sut.CreateGuildAsync("Scorers", "Alice", Guid.NewGuid(), new byte[32], 1);
        var id = await harness.Sut.GetGuildIdByNameAsync("Scorers");
        var guild = (await harness.Sut.GetGuildAsync(id))!;
        guild.Score = 10;
        harness.SaveCallCount = 0;

        await harness.Sut.IncreaseGuildScoreAsync(id, 0);
        var afterZero = guild.Score;

        await harness.Sut.IncreaseGuildScoreAsync(id, -5);
        var afterNegative = guild.Score;

        await harness.Sut.IncreaseGuildScoreAsync(id, 7);
        var afterPositive = guild.Score;

        Assert.That(new[] { afterZero, afterNegative, afterPositive }, Is.EqualTo(new[] { 10, 10, 17 }));
        Assert.That(harness.SaveCallCount, Is.EqualTo(1));
    }

    [Test]
    public void Vector_GsPositionComparerOrder()
    {
        GuildListEntry[] entries =
        [
            new() { PlayerPosition = GuildPosition.Undefined, PlayerName = "z" },
            new() { PlayerPosition = GuildPosition.NormalMember, PlayerName = "bob" },
            new() { PlayerPosition = GuildPosition.NormalMember, PlayerName = "Alice" },
            new() { PlayerPosition = GuildPosition.BattleMaster, PlayerName = "d" },
            new() { PlayerPosition = GuildPosition.AssistantMaster, PlayerName = "c" },
            new() { PlayerPosition = GuildPosition.GuildMaster, PlayerName = "e" },
        ];

        var sortedNames = entries.OrderBy(static e => e, GuildPositionComparer.Instance).Select(static e => e.PlayerName).ToArray();
        Assert.That(sortedNames, Is.EqualTo(new[] { "e", "c", "d", "Alice", "bob", "z" }));
    }

    [Test]
    public async Task Vector_GsOfflineLookupMethodsDoNotLoadContainer()
    {
        var harness = new GuildTestHarness();
        var offlineGuild = harness.SeedDbGuild("Dormant", "SleepingMaster", out var masterCharId);

        Assert.That(await harness.Sut.GuildExistsAsync("Dormant"), Is.True);
        Assert.That(await harness.Sut.GetPersistentGuildIdByNameAsync("Dormant"), Is.EqualTo(offlineGuild.Id));
        Assert.That(await harness.Sut.GetPersistentGuildNameAsync(offlineGuild.Id), Is.EqualTo("Dormant"));
        var names = await harness.Sut.GetPersistentGuildNamesAsync([offlineGuild.Id]);
        Assert.That(names[offlineGuild.Id], Is.EqualTo("Dormant"));
        Assert.That(await harness.Sut.GetGuildPositionAsync(masterCharId), Is.EqualTo(GuildPosition.GuildMaster));

        Assert.That(await harness.Sut.GetGuildIdByNameAsync("Dormant"), Is.EqualTo(0U));
    }
}
