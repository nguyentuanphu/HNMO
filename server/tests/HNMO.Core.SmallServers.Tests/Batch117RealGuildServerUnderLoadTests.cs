// <copyright file="Batch117RealGuildServerUnderLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Threading;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Batch 117 — Concurrency, restart, and integrity tests executed directly against the real
/// <see cref="GuildServer"/> over a thread-safe backing store (no fake <c>ConcurrentGuildServer</c>).
/// Also includes the Batch 116 deleted-guild orphaned-membership cleanup verification against the
/// real <see cref="GuildServer.PlayerEnteredGameAsync"/> path.
/// </summary>
[TestFixture]
internal sealed class Batch117RealGuildServerUnderLoadTests
{
    private const byte GameServerId = 1;
    private const int LeaveJoinRounds = 10;
    private static readonly byte[] Emblem = [.. Enumerable.Range(0, 32).Select(x => (byte)x)];
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Red-check: proves the guild integrity checker throws <see cref="AssertionException"/> when
    /// a player's guild ID points to a missing/deleted guild, disagrees with the guild's member list,
    /// has a mismatched role, or when a guild retains a dangling alliance reference.
    /// </summary>
    [Test]
    public void GuildIntegrityCheckerCatchesMismatch()
    {
        var charId = Guid.NewGuid();
        const uint missingGuildId = 99u;

        // (a) Player points to a missing/deleted guild.
        var missingGuildSnapshot = new GuildSnapshot(
            Guilds: new Dictionary<uint, GuildRecordSnapshot>(),
            PlayerGuilds: new Dictionary<Guid, GuildMemberStatus?>
            {
                [charId] = new GuildMemberStatus(missingGuildId, GuildPosition.NormalMember),
            },
            PlayerNames: new Dictionary<Guid, string> { [charId] = "Ghost" });

        Assert.Throws<AssertionException>(() => AssertGuildIntegrity(missingGuildSnapshot));

        // (b) Player claims membership in guild 1, but guild 1's member list omits the player.
        var omittedFromList = new GuildSnapshot(
            Guilds: new Dictionary<uint, GuildRecordSnapshot>
            {
                [1u] = new(1u, "Alpha", null, new Dictionary<string, GuildPosition>(StringComparer.OrdinalIgnoreCase)),
            },
            PlayerGuilds: new Dictionary<Guid, GuildMemberStatus?>
            {
                [charId] = new GuildMemberStatus(1u, GuildPosition.NormalMember),
            },
            PlayerNames: new Dictionary<Guid, string> { [charId] = "Orphan" });

        Assert.Throws<AssertionException>(() => AssertGuildIntegrity(omittedFromList));

        // (c) Guild 1's member list contains a player whose GuildStatus is null.
        var extraInList = new GuildSnapshot(
            Guilds: new Dictionary<uint, GuildRecordSnapshot>
            {
                [1u] = new(1u, "Alpha", null, new Dictionary<string, GuildPosition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Extra"] = GuildPosition.NormalMember,
                }),
            },
            PlayerGuilds: new Dictionary<Guid, GuildMemberStatus?>
            {
                [charId] = null,
            },
            PlayerNames: new Dictionary<Guid, string> { [charId] = "Extra" });

        Assert.Throws<AssertionException>(() => AssertGuildIntegrity(extraInList));

        // (d) Role mismatch between player's GuildStatus and guild member list.
        var roleMismatch = new GuildSnapshot(
            Guilds: new Dictionary<uint, GuildRecordSnapshot>
            {
                [1u] = new(1u, "Alpha", null, new Dictionary<string, GuildPosition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["RoleDrift"] = GuildPosition.BattleMaster,
                }),
            },
            PlayerGuilds: new Dictionary<Guid, GuildMemberStatus?>
            {
                [charId] = new GuildMemberStatus(1u, GuildPosition.NormalMember),
            },
            PlayerNames: new Dictionary<Guid, string> { [charId] = "RoleDrift" });

        Assert.Throws<AssertionException>(() => AssertGuildIntegrity(roleMismatch));

        // (e) Dangling alliance reference to a deleted guild.
        var danglingAlliance = new GuildSnapshot(
            Guilds: new Dictionary<uint, GuildRecordSnapshot>
            {
                [1u] = new(1u, "Alpha", AllianceMasterGuildId: 404u, new Dictionary<string, GuildPosition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Leader"] = GuildPosition.GuildMaster,
                }),
            },
            PlayerGuilds: new Dictionary<Guid, GuildMemberStatus?>
            {
                [charId] = new GuildMemberStatus(1u, GuildPosition.GuildMaster),
            },
            PlayerNames: new Dictionary<Guid, string> { [charId] = "Leader" });

        Assert.Throws<AssertionException>(() => AssertGuildIntegrity(danglingAlliance));
    }

    /// <summary>
    /// Races two guilds concurrently adding the same target character on the real <see cref="GuildServer"/>.
    /// Verifies the target belongs to at most one guild, total membership matches, and snapshot integrity holds.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoMastersInviteSamePlayerOnlyOneWinsAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("MasterA");
        var masterBId = store.RegisterCharacter("MasterB");
        var targetId = store.RegisterCharacter("Target");

        Assert.That(await server.CreateGuildAsync("Alpha", "MasterA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Beta", "MasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        Assert.That(guildAId, Is.GreaterThan(0u));
        Assert.That(guildBId, Is.GreaterThan(0u));

        using var barrier = new Barrier(2);
        var saveStarted = store.ArmSaveGate();
        var taskA = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out for A.");
            return await server.CreateGuildMemberAsync(guildAId, targetId, "Target", GuildPosition.NormalMember, GameServerId).ConfigureAwait(false);
        });

        var taskB = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out for B.");
            return await server.CreateGuildMemberAsync(guildBId, targetId, "Target", GuildPosition.NormalMember, GameServerId).ConfigureAwait(false);
        });

        // Wait until the first invite reaches SaveChangesAsync so the second invite overlaps deterministically.
        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        var results = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

        var listA = await server.GetGuildListAsync(guildAId).ConfigureAwait(false);
        var listB = await server.GetGuildListAsync(guildBId).ConfigureAwait(false);
        var inA = listA.Any(x => x.PlayerName == "Target");
        var inB = listB.Any(x => x.PlayerName == "Target");

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r), Is.EqualTo(1), "Exactly one invite must return true.");
            Assert.That(results.Count(r => !r), Is.EqualTo(1), "The losing invite must return false.");
            Assert.That(inA && inB, Is.False, "Target must never appear in both guilds.");
            Assert.That(inA || inB, Is.True, "Expected one guild invite to win.");
            Assert.That(listA.Count + listB.Count, Is.EqualTo(3), "Total membership across both guilds must equal 2 masters + 1 target.");
            Assert.That(inA ? results[0] : results[1], Is.True, "The winner result must match the guild containing Target.");
            Assert.That(inA ? results[1] : results[0], Is.False, "The loser result must be false for the guild not containing Target.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildBId]).ConfigureAwait(false);
        AssertGuildIntegrity(snapshot);
    }

    /// <summary>
    /// Across 10 rounds, races kicking the guild master (disbanding the guild) against concurrently adding
    /// a new member on the real <see cref="GuildServer"/>. Asserts no orphaned member points to a deleted guild.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastMemberLeavesWhileSomeoneJoinsIsConsistentAsync()
    {
        for (var round = 0; round < LeaveJoinRounds; round++)
        {
            var store = new ThreadSafeGuildStore();
            var server = store.CreateGuildServer();

            var masterName = $"Master_{round}";
            var joinerName = $"Joiner_{round}";
            var masterId = store.RegisterCharacter(masterName);
            var joinerId = store.RegisterCharacter(joinerName);
            var guildName = $"R{round}Guild";

            Assert.That(await server.CreateGuildAsync(guildName, masterName, masterId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
            var guildId = await server.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
            Assert.That(guildId, Is.GreaterThan(0u), $"Round {round}: guild creation failed.");

            using var barrier = new Barrier(2);
            var leaveTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, $"Round {round}: leave barrier timed out.");
                await server.KickMemberAsync(guildId, masterName).ConfigureAwait(false);
            });

            var joinTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, $"Round {round}: join barrier timed out.");
                await server.CreateGuildMemberAsync(guildId, joinerId, joinerName, GuildPosition.NormalMember, GameServerId).ConfigureAwait(false);
            });

            await Task.WhenAll(leaveTask, joinTask).ConfigureAwait(false);

            var snapshot = await store.SnapshotAsync(server, [guildId]).ConfigureAwait(false);
            AssertGuildIntegrity(snapshot);

            var survivingGuild = await server.GetGuildAsync(guildId).ConfigureAwait(false);
            if (survivingGuild is null)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(store.GetAssignedStatus(masterName), Is.Null, $"Round {round}: master must not reference deleted guild.");
                    Assert.That(store.GetAssignedStatus(joinerName), Is.Null, $"Round {round}: joiner must not reference deleted guild.");
                });
            }
        }
    }

    /// <summary>
    /// Races deleting a guild concurrently with reading its member list and forming an alliance on the real
    /// <see cref="GuildServer"/>. Asserts zero unhandled exceptions and no dangling alliance or membership.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteGuildDuringListAndAllianceRequestIsSafeAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("DelMasterA");
        var masterBId = store.RegisterCharacter("DelMasterB");
        var memberAId = store.RegisterCharacter("DelMemberA");

        Assert.That(await server.CreateGuildAsync("Doomed", "DelMasterA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Partner", "DelMasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Doomed").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Partner").ConfigureAwait(false);
        Assert.That(await server.CreateGuildMemberAsync(guildAId, memberAId, "DelMemberA", GuildPosition.NormalMember, GameServerId).ConfigureAwait(false), Is.True);

        using var barrier = new Barrier(3);

        var deleteTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Delete barrier timed out.");
            await server.KickMemberAsync(guildAId, "DelMasterA").ConfigureAwait(false);
        });

        var listTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "List barrier timed out.");
            for (var i = 0; i < 10; i++)
            {
                _ = await server.GetGuildListAsync(guildAId).ConfigureAwait(false);
            }
        });

        var allianceTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Alliance barrier timed out.");
            _ = await server.CreateAllianceAsync(guildAId, guildBId).ConfigureAwait(false);
        });

        Assert.DoesNotThrowAsync(async () => await Task.WhenAll(deleteTask, listTask, allianceTask).ConfigureAwait(false));

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildBId]).ConfigureAwait(false);
        AssertGuildIntegrity(snapshot);

        if (!snapshot.Guilds.ContainsKey(guildAId))
        {
            var partnerAllies = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(store.GetAssignedStatus("DelMasterA"), Is.Null, "Deleted guild master must have null status.");
                Assert.That(store.GetAssignedStatus("DelMemberA"), Is.Null, "Deleted guild member must have null status.");
                Assert.That(partnerAllies, Is.Empty, "Partner guild must not keep a dangling alliance to the deleted guild.");
            });
        }
    }

    /// <summary>
    /// Races two founders attempting to create a guild with the same name (different casing:
    /// <c>"Phoenix"</c> vs <c>"phoenix"</c>) against the real <see cref="GuildServer"/>.
    /// Asserts <c>succeeded == 1</c>, <c>failed == 1</c>, and only one guild exists with that name.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateGuildNameCreationOnlyOneWinsAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var founderAId = store.RegisterCharacter("FounderA");
        var founderBId = store.RegisterCharacter("FounderB");

        using var barrier = new Barrier(2);
        var succeeded = 0;
        var failed = 0;
        var saveStarted = store.ArmSaveGate();

        var taskA = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Create barrier timed out for A.");
            if (!await server.GuildExistsAsync("Phoenix").ConfigureAwait(false)
                && await server.CreateGuildAsync("Phoenix", "FounderA", founderAId, Emblem, GameServerId).ConfigureAwait(false))
            {
                Interlocked.Increment(ref succeeded);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }
        });

        var taskB = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Create barrier timed out for B.");
            if (!await server.GuildExistsAsync("phoenix").ConfigureAwait(false)
                && await server.CreateGuildAsync("phoenix", "FounderB", founderBId, Emblem, GameServerId).ConfigureAwait(false))
            {
                Interlocked.Increment(ref succeeded);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }
        });

        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

        var matchingGuilds = store.FindGuildsByName("Phoenix");
        Assert.Multiple(() =>
        {
            Assert.That(succeeded, Is.EqualTo(1), "Exactly one founder must succeed.");
            Assert.That(failed, Is.EqualTo(1), "Exactly one founder must fail.");
            Assert.That(matchingGuilds, Has.Count.EqualTo(1), "Exactly one Phoenix guild must exist.");
        });
    }

    /// <summary>
    /// Creates guilds, adds a member, forms an alliance, and disbands one guild on a first real
    /// <see cref="GuildServer"/>; then constructs a brand-new real <see cref="GuildServer"/> over
    /// the same persistent store and re-enters every character via <see cref="GuildServer.PlayerEnteredGameAsync"/>.
    /// Verifies that the reloaded member lists, roles, and alliance match exactly and the disbanded master stays <c>null</c>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AfterRestartMemberListMatchesGuildAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server1 = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("RestartMasterA");
        var memberAId = store.RegisterCharacter("RestartMemberA");
        var masterBId = store.RegisterCharacter("RestartMasterB");
        var masterCId = store.RegisterCharacter("RestartMasterC");

        Assert.That(await server1.CreateGuildAsync("KeepA", "RestartMasterA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server1.CreateGuildAsync("KeepB", "RestartMasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server1.CreateGuildAsync("DropC", "RestartMasterC", masterCId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId1 = await server1.GetGuildIdByNameAsync("KeepA").ConfigureAwait(false);
        var guildBId1 = await server1.GetGuildIdByNameAsync("KeepB").ConfigureAwait(false);
        var guildCId1 = await server1.GetGuildIdByNameAsync("DropC").ConfigureAwait(false);

        await server1.CreateGuildMemberAsync(guildAId1, memberAId, "RestartMemberA", GuildPosition.BattleMaster, GameServerId).ConfigureAwait(false);
        Assert.That(await server1.CreateAllianceAsync(guildAId1, guildBId1).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        // Disband DropC cleanly before restart.
        await server1.KickMemberAsync(guildCId1, "RestartMasterC").ConfigureAwait(false);

        // Simulate full guild server restart with a brand-new instance over the same backing store.
        store.ResetPublishedState();
        var server2 = store.CreateGuildServer();

        await server2.PlayerEnteredGameAsync(masterAId, "RestartMasterA", GameServerId).ConfigureAwait(false);
        await server2.PlayerEnteredGameAsync(memberAId, "RestartMemberA", GameServerId).ConfigureAwait(false);
        await server2.PlayerEnteredGameAsync(masterBId, "RestartMasterB", GameServerId).ConfigureAwait(false);
        await server2.PlayerEnteredGameAsync(masterCId, "RestartMasterC", GameServerId).ConfigureAwait(false);

        var guildAId2 = await server2.GetGuildIdByNameAsync("KeepA").ConfigureAwait(false);
        var guildBId2 = await server2.GetGuildIdByNameAsync("KeepB").ConfigureAwait(false);
        var dropCGuidAfterRestart = await server2.GetPersistentGuildIdByNameAsync("DropC").ConfigureAwait(false);

        var listA = await server2.GetGuildListAsync(guildAId2).ConfigureAwait(false);
        var listB = await server2.GetGuildListAsync(guildBId2).ConfigureAwait(false);
        var alliesA = await server2.GetAllianceGuildsAsync(guildAId2).ConfigureAwait(false);

        var snapshot = await store.SnapshotAsync(server2, [guildAId2, guildBId2]).ConfigureAwait(false);
        AssertGuildIntegrity(snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(guildAId2, Is.GreaterThan(0u));
            Assert.That(guildBId2, Is.GreaterThan(0u));
            Assert.That(dropCGuidAfterRestart, Is.Null, "Disbanded guild DropC must not exist after restart.");
            Assert.That((store.GetAssignedStatus("RestartMasterA")?.GuildId, store.GetAssignedStatus("RestartMasterA")?.Position), Is.EqualTo((guildAId2, GuildPosition.GuildMaster)));
            Assert.That((store.GetAssignedStatus("RestartMemberA")?.GuildId, store.GetAssignedStatus("RestartMemberA")?.Position), Is.EqualTo((guildAId2, GuildPosition.BattleMaster)));
            Assert.That((store.GetAssignedStatus("RestartMasterB")?.GuildId, store.GetAssignedStatus("RestartMasterB")?.Position), Is.EqualTo((guildBId2, GuildPosition.GuildMaster)));
            Assert.That(store.GetAssignedStatus("RestartMasterC"), Is.Null, "Disbanded master must have no guild after restart.");
            Assert.That(listA, Has.Count.EqualTo(2), "KeepA must retain master and member.");
            Assert.That(listA.Single(m => m.PlayerName == "RestartMemberA").PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(listB, Has.Count.EqualTo(1), "KeepB must retain master.");
            Assert.That(alliesA.Select(a => a.Id), Is.EquivalentTo(new[] { guildAId2, guildBId2 }), "Alliance link must survive restart.");
        });
    }

    /// <summary>
    /// Batch 116 deleted-guild cleanup on the real <see cref="GuildServer"/>: seeds a surviving guild
    /// and an orphaned <see cref="DataModel.Entities.GuildMember"/> row pointing to a missing/deleted guild,
    /// then enters both characters on a fresh <see cref="GuildServer"/>. Verifies the orphaned membership
    /// row is deleted from persistence and receives no guild assignment, while the surviving guild's master
    /// receives its active <see cref="GuildMemberStatus"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartCleansUpOrphanedMembershipForDeletedGuildAsync()
    {
        var store = new ThreadSafeGuildStore();
        var survivingGuild = store.SeedGuild("Survivors", "SurvMaster", out var survMasterId);
        var orphanId = store.SeedOrphanedMember("OrphanMember", deletedGuildId: Guid.NewGuid());

        var restartedServer = store.CreateGuildServer();

        await restartedServer.PlayerEnteredGameAsync(survMasterId, "SurvMaster", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(orphanId, "OrphanMember", GameServerId).ConfigureAwait(false);

        var survRuntimeId = await restartedServer.GetGuildIdAsync(survivingGuild.Id).ConfigureAwait(false);
        var savesAfterStart1 = store.SaveCallCount;

        // Second restart over the same store must be a no-op with zero additional saves.
        var secondRestartServer = store.CreateGuildServer();
        store.ResetPublishedState();
        await secondRestartServer.PlayerEnteredGameAsync(survMasterId, "SurvMaster", GameServerId).ConfigureAwait(false);
        await secondRestartServer.PlayerEnteredGameAsync(orphanId, "OrphanMember", GameServerId).ConfigureAwait(false);
        var survRuntimeId2 = await secondRestartServer.GetGuildIdAsync(survivingGuild.Id).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(survRuntimeId, Is.GreaterThan(0u));
            Assert.That(store.HasMember(orphanId), Is.False, "Orphaned GuildMember row pointing to deleted guild must be removed on restart.");
            Assert.That(store.HasMember(survMasterId), Is.True, "Surviving guild master membership must remain persisted.");
            Assert.That(savesAfterStart1, Is.EqualTo(1), "Start #1 must perform exactly one delete-save to clean up the orphaned membership.");
            Assert.That(store.SaveCallCount, Is.EqualTo(savesAfterStart1), "Start #2 must perform zero spurious writes.");
            Assert.That((store.GetAssignedStatus("SurvMaster")?.GuildId, store.GetAssignedStatus("SurvMaster")?.Position), Is.EqualTo((survRuntimeId2, GuildPosition.GuildMaster)));
            Assert.That(store.GetAssignedStatus("OrphanMember"), Is.Null, "Orphaned member must not be assigned to a deleted guild.");
        });
    }

    /// <summary>
    /// Verifies that when <see cref="IGuildServerContext.SaveChangesAsync"/> fails while adding a member,
    /// <see cref="GuildServer.CreateGuildMemberAsync"/> returns <c>false</c>, publishes no assignment,
    /// and discards all staged changes so the backing store and guild roster remain untouched.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateGuildMemberSaveFailureReturnsFalseAndLeavesStoreUntouchedAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterId = store.RegisterCharacter("SaveFailMaster");
        var targetId = store.RegisterCharacter("SaveFailTarget");

        Assert.That(await server.CreateGuildAsync("Alpha", "SaveFailMaster", masterId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        var guildId = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        Assert.That(guildId, Is.GreaterThan(0u));

        store.FailNextSave = true;
        var added = await server.CreateGuildMemberAsync(guildId, targetId, "SaveFailTarget", GuildPosition.NormalMember, GameServerId).ConfigureAwait(false);

        var list = await server.GetGuildListAsync(guildId).ConfigureAwait(false);
        var snapshot = await store.SnapshotAsync(server, [guildId]).ConfigureAwait(false);
        AssertGuildIntegrity(snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(added, Is.False, "Save failure must return false.");
            Assert.That(store.HasMember(targetId), Is.False, "Failed save must not commit the new member to the store.");
            Assert.That(store.GetAssignedStatus("SaveFailTarget"), Is.Null, "Failed save must not publish a guild assignment.");
            Assert.That(list.Select(x => x.PlayerName), Is.EqualTo(new[] { "SaveFailMaster" }), "Guild roster must remain unchanged.");
        });
    }

    private static void AssertGuildIntegrity(GuildSnapshot snapshot)
    {
        var guildIdsWithMemberName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        foreach (var (guildId, guild) in snapshot.Guilds)
        {
            if (guild.AllianceMasterGuildId is { } masterGuildId)
            {
                Assert.That(
                    snapshot.Guilds.ContainsKey(masterGuildId),
                    Is.True,
                    $"Guild {guildId} ({guild.Name}) has a dangling alliance pointing to missing guild {masterGuildId}.");
            }

            foreach (var (memberName, memberPosition) in guild.Members)
            {
                Assert.That(
                    guildIdsWithMemberName.TryAdd(memberName, guildId),
                    Is.True,
                    $"Player '{memberName}' appears in both guild {guildIdsWithMemberName.GetValueOrDefault(memberName)} and guild {guildId}.");

                var matchingPlayers = snapshot.PlayerNames
                    .Where(kvp => string.Equals(kvp.Value, memberName, StringComparison.OrdinalIgnoreCase))
                    .Select(kvp => kvp.Key)
                    .ToArray();

                Assert.That(
                    matchingPlayers,
                    Has.Length.EqualTo(1),
                    $"Guild {guildId} lists '{memberName}' which matched {matchingPlayers.Length} known players.");

                var playerId = matchingPlayers[0];
                var status = snapshot.PlayerGuilds.GetValueOrDefault(playerId);
                Assert.That(
                    status,
                    Is.Not.Null,
                    $"Guild {guildId} ({guild.Name}) lists '{memberName}' as {memberPosition}, but player's GuildStatus is null.");
                Assert.That(
                    status!.GuildId,
                    Is.EqualTo(guildId),
                    $"Guild {guildId} ({guild.Name}) lists '{memberName}', but player's GuildStatus points to guild {status.GuildId}.");
                Assert.That(
                    status.Position,
                    Is.EqualTo(memberPosition),
                    $"Guild {guildId} ({guild.Name}) lists '{memberName}' as {memberPosition}, but player's GuildStatus role is {status.Position}.");
            }
        }

        foreach (var (playerId, status) in snapshot.PlayerGuilds)
        {
            if (status is null)
            {
                continue;
            }

            Assert.That(
                snapshot.Guilds.TryGetValue(status.GuildId, out var guild),
                Is.True,
                $"Player {playerId} points to missing/deleted guild {status.GuildId}.");

            var playerName = snapshot.PlayerNames[playerId];
            Assert.That(
                guild!.Members.TryGetValue(playerName, out var listPosition),
                Is.True,
                $"Player '{playerName}' claims membership in guild {status.GuildId} ({guild.Name}), but is missing from its member list.");
            Assert.That(
                listPosition,
                Is.EqualTo(status.Position),
                $"Player '{playerName}' claims role {status.Position} in guild {status.GuildId}, but member list has {listPosition}.");
        }
    }

    private sealed record GuildRecordSnapshot(
        uint Id,
        string Name,
        uint? AllianceMasterGuildId,
        IReadOnlyDictionary<string, GuildPosition> Members);

    private sealed record GuildSnapshot(
        IReadOnlyDictionary<uint, GuildRecordSnapshot> Guilds,
        IReadOnlyDictionary<Guid, GuildMemberStatus?> PlayerGuilds,
        IReadOnlyDictionary<Guid, string> PlayerNames);

    private sealed class ThreadSafeGuildStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, TestableGuild> _guilds = [];
        private readonly Dictionary<Guid, DataModel.Entities.GuildMember> _members = [];
        private readonly Dictionary<Guid, string> _characterNames = [];
        private readonly Dictionary<string, GuildMemberStatus?> _assignedStatuses = new(StringComparer.OrdinalIgnoreCase);
        private int _saveCallCount;
        private bool _failNextSave;
        private TaskCompletionSource<bool>? _saveGate;
        private TaskCompletionSource<bool>? _saveStarted;

        public bool FailNextSave
        {
            get
            {
                lock (this._sync)
                {
                    return this._failNextSave;
                }
            }

            set
            {
                lock (this._sync)
                {
                    this._failNextSave = value;
                }
            }
        }

        public int SaveCallCount
        {
            get
            {
                lock (this._sync)
                {
                    return this._saveCallCount;
                }
            }
        }

        public TaskCompletionSource<bool> ArmSaveGate()
        {
            lock (this._sync)
            {
                this._saveGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                this._saveStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                return this._saveStarted;
            }
        }

        public void ReleaseSaveGate()
        {
            TaskCompletionSource<bool>? gate;
            lock (this._sync)
            {
                gate = this._saveGate;
                this._saveGate = null;
                this._saveStarted = null;
            }

            gate?.TrySetResult(true);
        }

        public Guid RegisterCharacter(string name)
        {
            var id = Guid.NewGuid();
            lock (this._sync)
            {
                this._characterNames[id] = name;
            }

            return id;
        }

        public DataModel.Entities.Guild SeedGuild(string guildName, string masterName, out Guid masterId)
        {
            masterId = Guid.NewGuid();
            lock (this._sync)
            {
                this._characterNames[masterId] = masterName;
                var guild = new TestableGuild { Name = guildName, Logo = Emblem };
                var master = new TestableGuildMember(masterId)
                {
                    GuildId = guild.Id,
                    Status = GuildPosition.GuildMaster,
                };
                guild.Members.Add(master);
                this._guilds[guild.Id] = guild;
                this._members[masterId] = master;
                return guild;
            }
        }

        public Guid SeedOrphanedMember(string characterName, Guid deletedGuildId)
        {
            var id = Guid.NewGuid();
            lock (this._sync)
            {
                this._characterNames[id] = characterName;
                var orphan = new TestableGuildMember(id)
                {
                    GuildId = deletedGuildId,
                    Status = GuildPosition.NormalMember,
                };
                this._members[id] = orphan;
            }

            return id;
        }

        public bool HasMember(Guid characterId)
        {
            lock (this._sync)
            {
                return this._members.ContainsKey(characterId);
            }
        }

        public List<TestableGuild> FindGuildsByName(string name)
        {
            lock (this._sync)
            {
                return this._guilds.Values
                    .Where(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        public GuildMemberStatus? GetAssignedStatus(string characterName)
        {
            lock (this._sync)
            {
                return this._assignedStatuses.TryGetValue(characterName, out var status) ? status : null;
            }
        }

        public void ResetPublishedState()
        {
            lock (this._sync)
            {
                this._assignedStatuses.Clear();
            }
        }

        public GuildServer CreateGuildServer()
        {
            var publisher = new Mock<IGuildChangePublisher>();
            publisher
                .Setup(p => p.AssignGuildToPlayerAsync(It.IsAny<byte>(), It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
                .Callback<byte, string, GuildMemberStatus>((_, name, status) =>
                {
                    lock (this._sync)
                    {
                        this._assignedStatuses[name] = status;
                    }
                })
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.GuildPlayerKickedAsync(It.IsAny<string>()))
                .Callback<string>(name =>
                {
                    lock (this._sync)
                    {
                        this._assignedStatuses[name] = null;
                    }
                })
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.GuildDeletedAsync(It.IsAny<uint>()))
                .Callback<uint>(guildId =>
                {
                    lock (this._sync)
                    {
                        foreach (var key in this._assignedStatuses.Keys.ToList())
                        {
                            if (this._assignedStatuses[key]?.GuildId == guildId)
                            {
                                this._assignedStatuses[key] = null;
                            }
                        }
                    }
                })
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.AllianceCreatedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.AllianceDisbandedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.GuildHostilityChangedAsync(
                    It.IsAny<uint>(),
                    It.IsAny<IReadOnlyList<uint>>(),
                    It.IsAny<uint>(),
                    It.IsAny<IReadOnlyList<uint>>(),
                    It.IsAny<bool>()))
                .Returns(ValueTask.CompletedTask);

            var provider = new Mock<IPersistenceContextProvider>();
            provider.Setup(p => p.CreateNewGuildContext()).Returns(this.CreateGuildContext);

            return new GuildServer(publisher.Object, provider.Object, NullLogger<GuildServer>.Instance);
        }

        public async ValueTask<GuildSnapshot> SnapshotAsync(GuildServer server, IReadOnlyCollection<uint> candidateGuildIds)
        {
            var guilds = new Dictionary<uint, GuildRecordSnapshot>();
            foreach (var guildId in candidateGuildIds)
            {
                var guild = await server.GetGuildAsync(guildId).ConfigureAwait(false);
                if (guild is null)
                {
                    continue;
                }

                var list = await server.GetGuildListAsync(guildId).ConfigureAwait(false);
                var allianceMasterGuid = await server.GetPersistentAllianceMasterGuildIdAsync(guildId).ConfigureAwait(false);
                var selfGuid = await server.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false);
                uint? allianceMasterRuntimeId = null;
                if (allianceMasterGuid is { } masterGuid && masterGuid != selfGuid)
                {
                    var resolved = await server.GetGuildIdAsync(masterGuid).ConfigureAwait(false);
                    allianceMasterRuntimeId = resolved == 0 ? uint.MaxValue : resolved;
                }
                else if (allianceMasterGuid is { } selfMaster && selfMaster == selfGuid)
                {
                    var allies = await server.GetAllianceGuildsAsync(guildId).ConfigureAwait(false);
                    if (allies.Count > 0)
                    {
                        allianceMasterRuntimeId = guildId;
                    }
                }

                guilds[guildId] = new GuildRecordSnapshot(
                    guildId,
                    guild.Name ?? string.Empty,
                    allianceMasterRuntimeId,
                    list.ToDictionary(m => m.PlayerName!, m => m.PlayerPosition, StringComparer.OrdinalIgnoreCase));
            }

            lock (this._sync)
            {
                var names = new Dictionary<Guid, string>(this._characterNames);
                var statuses = names.ToDictionary(
                    kvp => kvp.Key,
                    kvp => this._assignedStatuses.TryGetValue(kvp.Value, out var st) ? st : null);
                return new GuildSnapshot(guilds, statuses, names);
            }
        }

        private IGuildServerContext CreateGuildContext()
        {
            var pendingGuildAdds = new List<TestableGuild>();
            var pendingMemberAdds = new List<DataModel.Entities.GuildMember>();
            var pendingGuildDeletes = new List<Guid>();
            var pendingMemberDeletes = new List<Guid>();

            var ctx = new Mock<IGuildServerContext>();
            ctx.Setup(c => c.Dispose()).Callback(() =>
            {
                pendingGuildAdds.Clear();
                pendingMemberAdds.Clear();
                pendingGuildDeletes.Clear();
                pendingMemberDeletes.Clear();
            });
            ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    TaskCompletionSource<bool>? gate;
                    TaskCompletionSource<bool>? started;
                    lock (this._sync)
                    {
                        this._saveCallCount++;
                        gate = this._saveGate;
                        started = this._saveStarted;
                        this._saveStarted = null;
                    }

                    if (gate is not null)
                    {
                        started?.TrySetResult(true);
                        await gate.Task.ConfigureAwait(false);
                    }

                    lock (this._sync)
                    {
                        if (this._failNextSave)
                        {
                            this._failNextSave = false;
                            pendingGuildAdds.Clear();
                            pendingMemberAdds.Clear();
                            pendingGuildDeletes.Clear();
                            pendingMemberDeletes.Clear();
                            return false;
                        }

                        foreach (var id in pendingGuildDeletes)
                        {
                            this._guilds.Remove(id);
                        }

                        foreach (var id in pendingMemberDeletes)
                        {
                            this._members.Remove(id);
                        }

                        foreach (var g in pendingGuildAdds)
                        {
                            this._guilds[g.Id] = g;
                        }

                        foreach (var m in pendingMemberAdds)
                        {
                            this._members[m.Id] = m;
                        }

                        pendingGuildAdds.Clear();
                        pendingMemberAdds.Clear();
                        pendingGuildDeletes.Clear();
                        pendingMemberDeletes.Clear();
                        return true;
                    }
                });
            ctx.Setup(c => c.CreateNew<DataModel.Entities.Guild>(It.IsAny<object?[]>()))
                .Returns(() =>
                {
                    var g = new TestableGuild();
                    pendingGuildAdds.Add(g);
                    return g;
                });
            ctx.Setup(c => c.CreateNew<DataModel.Entities.GuildMember>(It.IsAny<object?[]>()))
                .Returns<object?[]>(args =>
                {
                    var charId = args is { Length: > 0 } && args[0] is Guid g ? g : Guid.NewGuid();
                    var m = new TestableGuildMember(charId);
                    pendingMemberAdds.Add(m);
                    return m;
                });
            ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.Guild>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) =>
                {
                    lock (this._sync)
                    {
                        return this._guilds.TryGetValue(id, out var g) ? g : null;
                    }
                });
            ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.GuildMember>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) =>
                {
                    lock (this._sync)
                    {
                        return this._members.TryGetValue(id, out var m) ? m : null;
                    }
                });
            ctx.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Guild>()))
                .Returns<DataModel.Entities.Guild>(g =>
                {
                    pendingGuildDeletes.Add(g.Id);
                    return ValueTask.FromResult(true);
                });
            ctx.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.GuildMember>()))
                .Returns<DataModel.Entities.GuildMember>(m =>
                {
                    pendingMemberDeletes.Add(m.Id);
                    return ValueTask.FromResult(true);
                });
            ctx.Setup(c => c.GetMemberNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((guildId, _) =>
                {
                    var dict = new Dictionary<Guid, string>();
                    lock (this._sync)
                    {
                        if (this._guilds.TryGetValue(guildId, out var g))
                        {
                            foreach (var m in g.Members)
                            {
                                if (this._characterNames.TryGetValue(m.Id, out var n))
                                {
                                    dict[m.Id] = n;
                                }
                            }
                        }
                    }

                    return ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(dict);
                });
            ctx.Setup(c => c.GuildWithNameExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, CancellationToken>((name, _) =>
                {
                    lock (this._sync)
                    {
                        return ValueTask.FromResult(this._guilds.Values.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)));
                    }
                });
            ctx.Setup(c => c.GetPersistentGuildIdByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, CancellationToken>((name, _) =>
                {
                    lock (this._sync)
                    {
                        var match = this._guilds.Values.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
                        return ValueTask.FromResult(match?.Id);
                    }
                });
            ctx.Setup(c => c.GetPersistentGuildNamesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .Returns<IReadOnlyCollection<Guid>, CancellationToken>((ids, _) =>
                {
                    var dict = new Dictionary<Guid, string>();
                    lock (this._sync)
                    {
                        foreach (var id in ids)
                        {
                            if (this._guilds.TryGetValue(id, out var g) && g.Name is not null)
                            {
                                dict[id] = g.Name;
                            }
                        }
                    }

                    return ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(dict);
                });
            ctx.Setup(c => c.GetAlliancesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((masterGuid, _) =>
                {
                    lock (this._sync)
                    {
                        IEnumerable<DataModel.Entities.Guild> list = this._guilds.Values
                            .Where(g => (g.AllianceGuild as DataModel.Entities.Guild)?.Id == masterGuid)
                            .Cast<DataModel.Entities.Guild>()
                            .ToList();
                        return ValueTask.FromResult(list);
                    }
                });
            return ctx.Object;
        }
    }
}
