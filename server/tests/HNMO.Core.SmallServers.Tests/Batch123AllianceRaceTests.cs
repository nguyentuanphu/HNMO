// <copyright file="Batch123AllianceRaceTests.cs" company="HNMO">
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
/// Batch 123 — Deterministic alliance concurrency, disband-race, and save-failure tests executed
/// directly against the real <see cref="GuildServer"/> over a commit-only transactional backing store.
/// </summary>
[TestFixture]
internal sealed class Batch123AllianceRaceTests
{
    private const byte GameServerId = 1;
    private static readonly byte[] Emblem = [.. Enumerable.Range(0, 32).Select(x => (byte)x)];
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Red-check: proves <see cref="AssertAllianceIntegrity"/> catches a dangling alliance link,
    /// an asymmetric alliance link, a duplicate alliance entry, and an alliance pointing to a
    /// disbanded/missing guild.
    /// </summary>
    [Test]
    public void AllianceIntegrityCheckerCatchesViolations()
    {
        var masterId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var missingMasterId = Guid.NewGuid();

        // (a) Dangling alliance link: member references a master guild that has no alliance entry for it.
        var danglingSnapshot = new AllianceSnapshot(
            Guilds: new Dictionary<uint, AllianceGuildState>
            {
                [1u] = new(1u, masterId, "Master", AllianceMasterGuid: masterId, IsAllianceMaster: true, ListedAllyIds: [1u]),
                [2u] = new(2u, memberId, "Member", AllianceMasterGuid: masterId, IsAllianceMaster: false, ListedAllyIds: [2u]),
            },
            CommittedAllianceMasters: new Dictionary<Guid, Guid?>
            {
                [masterId] = masterId,
                [memberId] = masterId,
            });
        Assert.Throws<AssertionException>(() => AssertAllianceIntegrity(danglingSnapshot));

        // (b) Asymmetric alliance link: master lists member, but member's AllianceMasterGuid does not match.
        var asymmetricSnapshot = new AllianceSnapshot(
            Guilds: new Dictionary<uint, AllianceGuildState>
            {
                [1u] = new(1u, masterId, "Master", AllianceMasterGuid: masterId, IsAllianceMaster: true, ListedAllyIds: [1u, 2u]),
                [2u] = new(2u, memberId, "Member", AllianceMasterGuid: null, IsAllianceMaster: false, ListedAllyIds: []),
            },
            CommittedAllianceMasters: new Dictionary<Guid, Guid?>
            {
                [masterId] = masterId,
                [memberId] = null,
            });
        Assert.Throws<AssertionException>(() => AssertAllianceIntegrity(asymmetricSnapshot));

        // (c) Duplicate alliance entry in GetAllianceGuildsAsync output.
        var duplicateSnapshot = new AllianceSnapshot(
            Guilds: new Dictionary<uint, AllianceGuildState>
            {
                [1u] = new(1u, masterId, "Master", AllianceMasterGuid: masterId, IsAllianceMaster: true, ListedAllyIds: [1u, 2u, 2u]),
                [2u] = new(2u, memberId, "Member", AllianceMasterGuid: masterId, IsAllianceMaster: false, ListedAllyIds: [1u, 2u]),
            },
            CommittedAllianceMasters: new Dictionary<Guid, Guid?>
            {
                [masterId] = masterId,
                [memberId] = masterId,
            });
        Assert.Throws<AssertionException>(() => AssertAllianceIntegrity(duplicateSnapshot));

        // (d) Alliance pointing to a disbanded/missing guild.
        var missingGuildSnapshot = new AllianceSnapshot(
            Guilds: new Dictionary<uint, AllianceGuildState>
            {
                [2u] = new(2u, memberId, "Survivor", AllianceMasterGuid: missingMasterId, IsAllianceMaster: false, ListedAllyIds: [2u]),
            },
            CommittedAllianceMasters: new Dictionary<Guid, Guid?>
            {
                [memberId] = missingMasterId,
            });
        Assert.Throws<AssertionException>(() => AssertAllianceIntegrity(missingGuildSnapshot));
    }

    /// <summary>
    /// Forces two concurrent <see cref="GuildServer.CreateAllianceAsync"/> calls against the same
    /// target guild behind the store's <c>SaveGate</c> and verifies a consistent, single-master,
    /// symmetric alliance graph with exact winning/losing return values.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoAlliancesInvitedAtOnceAreConsistentAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("AllyMasterA");
        var masterBId = store.RegisterCharacter("AllyMasterB");
        var targetId = store.RegisterCharacter("AllyTarget");

        Assert.That(await server.CreateGuildAsync("Alpha", "AllyMasterA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Beta", "AllyMasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Target", "AllyTarget", targetId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        var guildTargetId = await server.GetGuildIdByNameAsync("Target").ConfigureAwait(false);
        Assert.That(guildAId, Is.GreaterThan(0u));
        Assert.That(guildBId, Is.GreaterThan(0u));
        Assert.That(guildTargetId, Is.GreaterThan(0u));

        using var barrier = new Barrier(2);
        var saveStarted = store.ArmSaveGate();

        var taskA = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Alliance barrier timed out for A.");
            return await server.CreateAllianceAsync(guildAId, guildTargetId).ConfigureAwait(false);
        });

        var taskB = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Alliance barrier timed out for B.");
            return await server.CreateAllianceAsync(guildBId, guildTargetId).ConfigureAwait(false);
        });

        // Hold the first invite inside SaveChangesAsync so the second invite overlaps deterministically.
        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        var results = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
        var resultA = results[0];
        var resultB = results[1];

        var alliesA = await server.GetAllianceGuildsAsync(guildAId).ConfigureAwait(false);
        var alliesB = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);
        var alliesTarget = await server.GetAllianceGuildsAsync(guildTargetId).ConfigureAwait(false);

        var aWon = alliesA.Any(x => x.Id == guildTargetId);
        var bWon = alliesB.Any(x => x.Id == guildTargetId);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r == AllianceCreationResult.Success), Is.EqualTo(1), "Exactly one alliance invite must succeed.");
            Assert.That(results.Count(r => r == AllianceCreationResult.TargetGuildAlreadyInAlliance), Is.EqualTo(1), "The losing invite must return TargetGuildAlreadyInAlliance.");
            Assert.That(aWon && bWon, Is.False, "Target guild must never belong to both alliances.");
            Assert.That(aWon || bWon, Is.True, "Target guild must belong to exactly one winning alliance.");
            Assert.That(aWon ? resultA : resultB, Is.EqualTo(AllianceCreationResult.Success), "Winning result must match the master guild allied with Target.");
            Assert.That(aWon ? resultB : resultA, Is.EqualTo(AllianceCreationResult.TargetGuildAlreadyInAlliance), "Losing result must be TargetGuildAlreadyInAlliance.");
            Assert.That(alliesTarget.Select(x => x.Id), Is.EquivalentTo(aWon ? new[] { guildAId, guildTargetId } : new[] { guildBId, guildTargetId }));
            Assert.That(aWon ? alliesB : alliesA, Is.Empty, "Losing master guild must not retain a solo alliance.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildBId, guildTargetId]).ConfigureAwait(false);
        AssertAllianceIntegrity(snapshot);
    }

    /// <summary>
    /// Forces <see cref="GuildServer.KickMemberAsync"/> (disbanding the target guild) concurrently with
    /// <see cref="GuildServer.CreateAllianceAsync"/> behind the store's <c>SaveGate</c> and verifies
    /// there is no dangling alliance pointing to the disbanded guild and the return value is clean.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisbandGuildWhileAllianceInviteInFlightIsConsistentAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("DisbandMasterA");
        var targetMasterId = store.RegisterCharacter("DisbandTargetMaster");

        Assert.That(await server.CreateGuildAsync("Survivor", "DisbandMasterA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Doomed", "DisbandTargetMaster", targetMasterId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Survivor").ConfigureAwait(false);
        var guildTargetId = await server.GetGuildIdByNameAsync("Doomed").ConfigureAwait(false);
        Assert.That(guildAId, Is.GreaterThan(0u));
        Assert.That(guildTargetId, Is.GreaterThan(0u));

        using var barrier = new Barrier(2);
        var saveStarted = store.ArmSaveGate();

        var disbandTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Disband barrier timed out.");
            await server.KickMemberAsync(guildTargetId, "DisbandTargetMaster").ConfigureAwait(false);
        });

        var inviteTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out.");
            return await server.CreateAllianceAsync(guildAId, guildTargetId).ConfigureAwait(false);
        });

        // Hold whichever operation commits first inside SaveChangesAsync so the other overlaps deterministically.
        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        AllianceCreationResult inviteResult = AllianceCreationResult.Error;
        Assert.DoesNotThrowAsync(async () =>
        {
            await disbandTask.ConfigureAwait(false);
            inviteResult = await inviteTask.ConfigureAwait(false);
        });

        var survivingAllies = await server.GetAllianceGuildsAsync(guildAId).ConfigureAwait(false);
        var targetGuild = await server.GetGuildAsync(guildTargetId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(targetGuild, Is.Null, "Disbanded target guild must no longer exist.");
            Assert.That(survivingAllies, Is.Empty, "Surviving guild must not retain a dangling or solo alliance after target disbands.");
            Assert.That(
                inviteResult,
                Is.EqualTo(AllianceCreationResult.TargetGuildNotFound).Or.EqualTo(AllianceCreationResult.Success),
                "CreateAllianceAsync must return TargetGuildNotFound if disband won, or Success if it committed before disband cleaned it up.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildTargetId]).ConfigureAwait(false);
        AssertAllianceIntegrity(snapshot);

        // Restart into a fresh GuildServer over the exact same committed store.
        var restartedServer = store.CreateGuildServer();
        await restartedServer.PlayerEnteredGameAsync(masterAId, "DisbandMasterA", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(targetMasterId, "DisbandTargetMaster", GameServerId).ConfigureAwait(false);

        var restartedGuildAId = await restartedServer.GetGuildIdByNameAsync("Survivor").ConfigureAwait(false);
        var restartedGuildTargetId = await restartedServer.GetGuildIdByNameAsync("Doomed").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(restartedGuildAId, Is.GreaterThan(0u), "Surviving guild must reload after restart.");
            Assert.That(restartedGuildTargetId, Is.EqualTo(0u), "Disbanded guild must not reappear after restart.");
        });

        var restartedSnapshot = await store.SnapshotAsync(restartedServer, [restartedGuildAId]).ConfigureAwait(false);
        AssertAllianceIntegrity(restartedSnapshot);
        AssertSnapshotsMatch(snapshot, restartedSnapshot);
    }

    /// <summary>
    /// Forces two distinct guilds to join the same existing master guild's alliance concurrently
    /// behind the store's <c>SaveGate</c>, then restarts into a brand-new <see cref="GuildServer"/>
    /// over the same committed store and verifies the post-restart alliance state equals the live
    /// state shown to players.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoGuildsJoinSameAllianceAtOnceMatchAfterRestartAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterMId = store.RegisterCharacter("JoinMasterM");
        var masterBId = store.RegisterCharacter("JoinMasterB");
        var masterCId = store.RegisterCharacter("JoinMasterC");

        Assert.That(await server.CreateGuildAsync("Master", "JoinMasterM", masterMId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Bravo", "JoinMasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Charlie", "JoinMasterC", masterCId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildMId = await server.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Bravo").ConfigureAwait(false);
        var guildCId = await server.GetGuildIdByNameAsync("Charlie").ConfigureAwait(false);
        Assert.That(guildMId, Is.GreaterThan(0u));
        Assert.That(guildBId, Is.GreaterThan(0u));
        Assert.That(guildCId, Is.GreaterThan(0u));

        using var barrier = new Barrier(2);
        var saveStarted = store.ArmSaveGate();

        var taskB = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Join barrier timed out for Bravo.");
            return await server.CreateAllianceAsync(guildMId, guildBId).ConfigureAwait(false);
        });

        var taskC = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Join barrier timed out for Charlie.");
            return await server.CreateAllianceAsync(guildMId, guildCId).ConfigureAwait(false);
        });

        // Hold the first join inside SaveChangesAsync so the second join overlaps deterministically.
        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        var results = await Task.WhenAll(taskB, taskC).ConfigureAwait(false);
        var resultB = results[0];
        var resultC = results[1];

        var alliesM = await server.GetAllianceGuildsAsync(guildMId).ConfigureAwait(false);
        var alliesB = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);
        var alliesC = await server.GetAllianceGuildsAsync(guildCId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(resultB, Is.EqualTo(AllianceCreationResult.Success), "Bravo must join the alliance.");
            Assert.That(resultC, Is.EqualTo(AllianceCreationResult.Success), "Charlie must join the alliance.");
            Assert.That(alliesM.Select(x => x.Id), Is.EquivalentTo(new[] { guildMId, guildBId, guildCId }));
            Assert.That(alliesB.Select(x => x.Id), Is.EquivalentTo(new[] { guildMId, guildBId, guildCId }));
            Assert.That(alliesC.Select(x => x.Id), Is.EquivalentTo(new[] { guildMId, guildBId, guildCId }));
        });

        var liveSnapshot = await store.SnapshotAsync(server, [guildMId, guildBId, guildCId]).ConfigureAwait(false);
        AssertAllianceIntegrity(liveSnapshot);

        // Restart into a brand-new GuildServer over the exact same committed store.
        var restartedServer = store.CreateGuildServer();
        await restartedServer.PlayerEnteredGameAsync(masterMId, "JoinMasterM", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(masterBId, "JoinMasterB", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(masterCId, "JoinMasterC", GameServerId).ConfigureAwait(false);

        var restartedGuildMId = await restartedServer.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var restartedGuildBId = await restartedServer.GetGuildIdByNameAsync("Bravo").ConfigureAwait(false);
        var restartedGuildCId = await restartedServer.GetGuildIdByNameAsync("Charlie").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(restartedGuildMId, Is.GreaterThan(0u));
            Assert.That(restartedGuildBId, Is.GreaterThan(0u));
            Assert.That(restartedGuildCId, Is.GreaterThan(0u));
        });

        var restartedSnapshot = await store.SnapshotAsync(restartedServer, [restartedGuildMId, restartedGuildBId, restartedGuildCId]).ConfigureAwait(false);
        AssertAllianceIntegrity(restartedSnapshot);
        AssertSnapshotsMatch(liveSnapshot, restartedSnapshot);
    }

    /// <summary>
    /// Forms an alliance between master guild <c>M</c> and guild <c>B</c>, then races
    /// <see cref="GuildServer.RemoveAllianceAsync"/> for <c>M</c> against
    /// <see cref="GuildServer.CreateAllianceAsync"/> for <c>C</c> joining <c>M</c> behind the
    /// store's <c>SaveGate</c>. Restarts into a fresh <see cref="GuildServer"/> and verifies the
    /// post-restart alliance state equals the live state shown to players.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterLeavesAllianceWhileAnotherGuildJoinsMatchesAfterRestartAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterMId = store.RegisterCharacter("RaceMasterM");
        var masterBId = store.RegisterCharacter("RaceMasterB");
        var masterCId = store.RegisterCharacter("RaceMasterC");

        Assert.That(await server.CreateGuildAsync("Master", "RaceMasterM", masterMId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Bravo", "RaceMasterB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Charlie", "RaceMasterC", masterCId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildMId = await server.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Bravo").ConfigureAwait(false);
        var guildCId = await server.GetGuildIdByNameAsync("Charlie").ConfigureAwait(false);
        Assert.That(guildMId, Is.GreaterThan(0u));
        Assert.That(guildBId, Is.GreaterThan(0u));
        Assert.That(guildCId, Is.GreaterThan(0u));

        Assert.That(await server.CreateAllianceAsync(guildMId, guildBId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        using var barrier = new Barrier(2);
        var saveStarted = store.ArmSaveGate();

        var leaveTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Leave barrier timed out for Master.");
            return await server.RemoveAllianceAsync(guildMId).ConfigureAwait(false);
        });

        var joinTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Join barrier timed out for Charlie.");
            return await server.CreateAllianceAsync(guildMId, guildCId).ConfigureAwait(false);
        });

        // Hold whichever operation commits first inside SaveChangesAsync so the other overlaps deterministically.
        await saveStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(false);
        store.ReleaseSaveGate();

        var removed = await leaveTask.ConfigureAwait(false);
        var joinResult = await joinTask.ConfigureAwait(false);

        var alliesM = await server.GetAllianceGuildsAsync(guildMId).ConfigureAwait(false);
        var alliesB = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);
        var alliesC = await server.GetAllianceGuildsAsync(guildCId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.True, "Master RemoveAllianceAsync must succeed.");
            Assert.That(joinResult, Is.EqualTo(AllianceCreationResult.Success), "Charlie CreateAllianceAsync must succeed either before disband or after forming a new alliance.");
            Assert.That(alliesB, Is.Empty, "Bravo must never remain allied after Master left the alliance.");

            if (alliesM.Count == 0)
            {
                // Charlie joined first, then Master disbanded {M, B, C}.
                Assert.That(alliesC, Is.Empty, "Charlie must not remain allied when Master disbanded after Charlie joined.");
            }
            else
            {
                // Master disbanded {M, B} first, then Charlie joined to form {M, C}.
                Assert.That(alliesM.Select(x => x.Id), Is.EquivalentTo(new[] { guildMId, guildCId }));
                Assert.That(alliesC.Select(x => x.Id), Is.EquivalentTo(new[] { guildMId, guildCId }));
            }
        });

        var liveSnapshot = await store.SnapshotAsync(server, [guildMId, guildBId, guildCId]).ConfigureAwait(false);
        AssertAllianceIntegrity(liveSnapshot);

        // Restart into a brand-new GuildServer over the exact same committed store.
        var restartedServer = store.CreateGuildServer();
        await restartedServer.PlayerEnteredGameAsync(masterMId, "RaceMasterM", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(masterBId, "RaceMasterB", GameServerId).ConfigureAwait(false);
        await restartedServer.PlayerEnteredGameAsync(masterCId, "RaceMasterC", GameServerId).ConfigureAwait(false);

        var restartedGuildMId = await restartedServer.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var restartedGuildBId = await restartedServer.GetGuildIdByNameAsync("Bravo").ConfigureAwait(false);
        var restartedGuildCId = await restartedServer.GetGuildIdByNameAsync("Charlie").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(restartedGuildMId, Is.GreaterThan(0u));
            Assert.That(restartedGuildBId, Is.GreaterThan(0u));
            Assert.That(restartedGuildCId, Is.GreaterThan(0u));
        });

        var restartedSnapshot = await store.SnapshotAsync(restartedServer, [restartedGuildMId, restartedGuildBId, restartedGuildCId]).ConfigureAwait(false);
        AssertAllianceIntegrity(restartedSnapshot);
        AssertSnapshotsMatch(liveSnapshot, restartedSnapshot);
    }

    /// <summary>
    /// Verifies that when <see cref="IGuildServerContext.SaveChangesAsync"/> fails during
    /// <see cref="GuildServer.CreateAllianceAsync"/>, the call returns <see cref="AllianceCreationResult.Error"/>,
    /// zero dangling alliance is persisted, and alliance integrity holds.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateAllianceSaveFailureLeavesStoreUntouchedAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("SaveFailAllyA");
        var masterBId = store.RegisterCharacter("SaveFailAllyB");

        Assert.That(await server.CreateGuildAsync("Alpha", "SaveFailAllyA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Beta", "SaveFailAllyB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        var guildAGuid = await server.GetPersistentGuildIdAsync(guildAId).ConfigureAwait(false);
        var guildBGuid = await server.GetPersistentGuildIdAsync(guildBId).ConfigureAwait(false);
        Assert.That(guildAGuid, Is.Not.Null);
        Assert.That(guildBGuid, Is.Not.Null);

        store.FailNextSave = true;
        var result = await server.CreateAllianceAsync(guildAId, guildBId).ConfigureAwait(false);

        var alliesA = await server.GetAllianceGuildsAsync(guildAId).ConfigureAwait(false);
        var alliesB = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(AllianceCreationResult.Error), "Save failure must return AllianceCreationResult.Error.");
            Assert.That(alliesA, Is.Empty, "Master guild must not expose an alliance after save failure.");
            Assert.That(alliesB, Is.Empty, "Target guild must not expose an alliance after save failure.");
            Assert.That(store.GetCommittedAllianceMaster(guildAGuid!.Value), Is.Null, "Store must not persist alliance master on Alpha after save failure.");
            Assert.That(store.GetCommittedAllianceMaster(guildBGuid!.Value), Is.Null, "Store must not persist alliance master on Beta after save failure.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildBId]).ConfigureAwait(false);
        AssertAllianceIntegrity(snapshot);
    }

    /// <summary>
    /// Verifies that when the first save in <see cref="GuildServer.CreateAllianceAsync"/> (master self-link)
    /// succeeds and the second save (target guild link) fails, the master guild's alliance is rolled back
    /// so it is never left in a solo 1-guild alliance.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateAllianceSecondSaveFailureRollsBackMasterAllianceAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterAId = store.RegisterCharacter("SecondSaveFailA");
        var masterBId = store.RegisterCharacter("SecondSaveFailB");

        Assert.That(await server.CreateGuildAsync("Alpha", "SecondSaveFailA", masterAId, Emblem, GameServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync("Beta", "SecondSaveFailB", masterBId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildAId = await server.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var guildBId = await server.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        var guildAGuid = await server.GetPersistentGuildIdAsync(guildAId).ConfigureAwait(false);
        var guildBGuid = await server.GetPersistentGuildIdAsync(guildBId).ConfigureAwait(false);
        Assert.That(guildAGuid, Is.Not.Null);
        Assert.That(guildBGuid, Is.Not.Null);

        store.FailOnSaveNumber = store.SaveCallCount + 2;
        var result = await server.CreateAllianceAsync(guildAId, guildBId).ConfigureAwait(false);

        var alliesA = await server.GetAllianceGuildsAsync(guildAId).ConfigureAwait(false);
        var alliesB = await server.GetAllianceGuildsAsync(guildBId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(AllianceCreationResult.Error), "Second save failure must return AllianceCreationResult.Error.");
            Assert.That(alliesA, Is.Empty, "Master guild must not retain a solo alliance after target save failure.");
            Assert.That(alliesB, Is.Empty, "Target guild must not expose an alliance after target save failure.");
            Assert.That(store.GetCommittedAllianceMaster(guildAGuid!.Value), Is.Null, "Store must roll back alliance master on Alpha after target save failure.");
            Assert.That(store.GetCommittedAllianceMaster(guildBGuid!.Value), Is.Null, "Store must not persist alliance master on Beta after target save failure.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildAId, guildBId]).ConfigureAwait(false);
        AssertAllianceIntegrity(snapshot);
    }

    /// <summary>
    /// Verifies that attempting to create a self-alliance returns <see cref="AllianceCreationResult.Error"/>
    /// and leaves the guild without any alliance state.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateSelfAllianceReturnsErrorAndLeavesStoreUntouchedAsync()
    {
        var store = new ThreadSafeGuildStore();
        var server = store.CreateGuildServer();

        var masterId = store.RegisterCharacter("SelfAllyMaster");
        Assert.That(await server.CreateGuildAsync("Solo", "SelfAllyMaster", masterId, Emblem, GameServerId).ConfigureAwait(false), Is.True);

        var guildId = await server.GetGuildIdByNameAsync("Solo").ConfigureAwait(false);
        var guildGuid = await server.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false);
        Assert.That(guildGuid, Is.Not.Null);

        var result = await server.CreateAllianceAsync(guildId, guildId).ConfigureAwait(false);
        var allies = await server.GetAllianceGuildsAsync(guildId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(AllianceCreationResult.Error), "Self-alliance must return AllianceCreationResult.Error.");
            Assert.That(allies, Is.Empty, "Guild must not form an alliance with itself.");
            Assert.That(store.GetCommittedAllianceMaster(guildGuid!.Value), Is.Null, "Store must not persist a self-alliance.");
        });

        var snapshot = await store.SnapshotAsync(server, [guildId]).ConfigureAwait(false);
        AssertAllianceIntegrity(snapshot);
    }

    private static void AssertSnapshotsMatch(AllianceSnapshot live, AllianceSnapshot restarted)
    {
        var liveByPersistentId = live.Guilds.Values.ToDictionary(g => g.PersistentId);
        var restartedByPersistentId = restarted.Guilds.Values.ToDictionary(g => g.PersistentId);

        Assert.That(
            restartedByPersistentId.Keys,
            Is.EquivalentTo(liveByPersistentId.Keys),
            "Surviving guilds after restart must match the guilds visible live.");

        foreach (var (persistentId, liveGuild) in liveByPersistentId)
        {
            var restartedGuild = restartedByPersistentId[persistentId];
            var liveAllyPersistentIds = liveGuild.ListedAllyIds.Select(id => live.Guilds[id].PersistentId).ToList();
            var restartedAllyPersistentIds = restartedGuild.ListedAllyIds.Select(id => restarted.Guilds[id].PersistentId).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(restartedGuild.Name, Is.EqualTo(liveGuild.Name), $"Guild {persistentId} name changed after restart.");
                Assert.That(restartedGuild.AllianceMasterGuid, Is.EqualTo(liveGuild.AllianceMasterGuid), $"Guild {liveGuild.Name} AllianceMasterGuid changed after restart.");
                Assert.That(restartedGuild.IsAllianceMaster, Is.EqualTo(liveGuild.IsAllianceMaster), $"Guild {liveGuild.Name} IsAllianceMaster changed after restart.");
                Assert.That(restartedAllyPersistentIds, Is.EquivalentTo(liveAllyPersistentIds), $"Guild {liveGuild.Name} alliance membership changed after restart.");
            });
        }
    }

    private static void AssertAllianceIntegrity(AllianceSnapshot snapshot)
    {
        var guildsByPersistentId = snapshot.Guilds.Values.ToDictionary(g => g.PersistentId);

        foreach (var (guildId, guild) in snapshot.Guilds)
        {
            var seenAllyIds = new HashSet<uint>();
            foreach (var allyId in guild.ListedAllyIds)
            {
                Assert.That(
                    seenAllyIds.Add(allyId),
                    Is.True,
                    $"Guild {guildId} ({guild.Name}) contains duplicate alliance entry {allyId}.");

                Assert.That(
                    snapshot.Guilds.TryGetValue(allyId, out var ally),
                    Is.True,
                    $"Guild {guildId} ({guild.Name}) lists missing/disbanded guild {allyId} in its alliance.");

                Assert.That(
                    guild.AllianceMasterGuid,
                    Is.Not.Null,
                    $"Guild {guildId} ({guild.Name}) lists ally {allyId} but has null AllianceMasterGuid.");

                Assert.That(
                    ally!.AllianceMasterGuid,
                    Is.EqualTo(guild.AllianceMasterGuid),
                    $"Asymmetric alliance: guild {guildId} ({guild.Name}) lists ally {allyId} ({ally.Name}), but their alliance masters differ ({guild.AllianceMasterGuid} vs {ally.AllianceMasterGuid}).");
            }

            if (guild.AllianceMasterGuid is { } masterGuid)
            {
                Assert.That(
                    guildsByPersistentId.TryGetValue(masterGuid, out var masterGuild),
                    Is.True,
                    $"Guild {guildId} ({guild.Name}) has a dangling alliance pointing to missing/disbanded master guild {masterGuid}.");

                Assert.That(
                    masterGuild!.IsAllianceMaster,
                    Is.True,
                    $"Guild {guildId} ({guild.Name}) points to alliance master {masterGuild.Id} ({masterGuild.Name}), which does not report itself as master.");

                Assert.That(
                    masterGuild.ListedAllyIds,
                    Does.Contain(guildId),
                    $"Dangling alliance: guild {guildId} ({guild.Name}) points to master {masterGuild.Id} ({masterGuild.Name}), which omits it from its alliance list.");

                Assert.That(
                    guild.ListedAllyIds,
                    Does.Contain(masterGuild.Id),
                    $"Asymmetric alliance: guild {guildId} ({guild.Name}) omits its own master {masterGuild.Id} ({masterGuild.Name}) from its alliance list.");

                Assert.That(
                    guild.ListedAllyIds,
                    Has.Count.GreaterThanOrEqualTo(2),
                    $"Guild {guildId} ({guild.Name}) has a solo alliance with fewer than 2 guilds.");
            }
            else
            {
                Assert.That(
                    guild.IsAllianceMaster,
                    Is.False,
                    $"Guild {guildId} ({guild.Name}) has no alliance master yet reports IsAllianceMaster = true.");
                Assert.That(
                    guild.ListedAllyIds,
                    Is.Empty,
                    $"Guild {guildId} ({guild.Name}) has no alliance master yet lists allies.");
            }

            Assert.That(
                snapshot.CommittedAllianceMasters.TryGetValue(guild.PersistentId, out var committedMaster),
                Is.True,
                $"Committed store is missing guild {guild.PersistentId} ({guild.Name}).");
            Assert.That(
                committedMaster,
                Is.EqualTo(guild.AllianceMasterGuid),
                $"Guild {guildId} ({guild.Name}) memory alliance master ({guild.AllianceMasterGuid}) diverges from committed store ({committedMaster}).");
        }
    }

    private sealed record AllianceGuildState(
        uint Id,
        Guid PersistentId,
        string Name,
        Guid? AllianceMasterGuid,
        bool IsAllianceMaster,
        IReadOnlyList<uint> ListedAllyIds);

    private sealed record AllianceSnapshot(
        IReadOnlyDictionary<uint, AllianceGuildState> Guilds,
        IReadOnlyDictionary<Guid, Guid?> CommittedAllianceMasters);

    private sealed class ThreadSafeGuildStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, StoredGuild> _guilds = [];
        private readonly Dictionary<Guid, DataModel.Entities.GuildMember> _members = [];
        private readonly Dictionary<Guid, string> _characterNames = [];
        private readonly Dictionary<Guid, Guid?> _committedAllianceMasters = [];
        private int _saveCallCount;
        private bool _failNextSave;
        private int? _failOnSaveNumber;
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

        public int? FailOnSaveNumber
        {
            get
            {
                lock (this._sync)
                {
                    return this._failOnSaveNumber;
                }
            }

            set
            {
                lock (this._sync)
                {
                    this._failOnSaveNumber = value;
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

        public Guid? GetCommittedAllianceMaster(Guid guildId)
        {
            lock (this._sync)
            {
                return this._committedAllianceMasters.TryGetValue(guildId, out var masterId) ? masterId : null;
            }
        }

        public GuildServer CreateGuildServer()
        {
            var publisher = new Mock<IGuildChangePublisher>();
            publisher
                .Setup(p => p.AssignGuildToPlayerAsync(It.IsAny<byte>(), It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.GuildPlayerKickedAsync(It.IsAny<string>()))
                .Returns(ValueTask.CompletedTask);
            publisher
                .Setup(p => p.GuildDeletedAsync(It.IsAny<uint>()))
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

        public async ValueTask<AllianceSnapshot> SnapshotAsync(GuildServer server, IReadOnlyCollection<uint> candidateGuildIds)
        {
            var guilds = new Dictionary<uint, AllianceGuildState>();
            foreach (var guildId in candidateGuildIds)
            {
                var guild = await server.GetGuildAsync(guildId).ConfigureAwait(false);
                if (guild is null)
                {
                    continue;
                }

                var persistentId = await server.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false);
                if (persistentId is not { } selfGuid)
                {
                    continue;
                }

                var allies = await server.GetAllianceGuildsAsync(guildId).ConfigureAwait(false);
                var isMaster = await server.IsAllianceMasterAsync(guildId).ConfigureAwait(false);
                var allianceMasterGuid = (guild.AllianceGuild as DataModel.Entities.Guild)?.Id switch
                {
                    { } id when id != Guid.Empty => id,
                    _ => (Guid?)null,
                };

                guilds[guildId] = new AllianceGuildState(
                    guildId,
                    selfGuid,
                    guild.Name ?? string.Empty,
                    allianceMasterGuid,
                    isMaster,
                    allies.Select(a => a.Id).ToList());
            }

            lock (this._sync)
            {
                return new AllianceSnapshot(
                    guilds,
                    new Dictionary<Guid, Guid?>(this._committedAllianceMasters));
            }
        }

        private static Guid? ExtractAllianceMasterId(DataModel.Entities.Guild entity)
        {
            return (entity.AllianceGuild as DataModel.Entities.Guild)?.Id switch
            {
                { } id when id != Guid.Empty => id,
                _ => null,
            };
        }

        private IGuildServerContext CreateGuildContext()
        {
            var trackedGuilds = new Dictionary<Guid, TestableGuild>();
            var initialAllianceMasters = new Dictionary<Guid, Guid?>();
            var pendingGuildAdds = new List<TestableGuild>();
            var pendingMemberAdds = new List<DataModel.Entities.GuildMember>();
            var pendingGuildDeletes = new List<Guid>();
            var pendingMemberDeletes = new List<Guid>();

            TestableGuild MaterializeGuildLocked(Guid id)
            {
                if (trackedGuilds.TryGetValue(id, out var existing))
                {
                    return existing;
                }

                var stored = this._guilds[id];
                var clone = new TestableGuild
                {
                    Id = stored.Id,
                    Name = stored.Name,
                    Logo = stored.Logo,
                    Score = stored.Score,
                };

                foreach (var member in stored.Members)
                {
                    clone.Members.Add(new TestableGuildMember(member.Id)
                    {
                        GuildId = member.GuildId,
                        Status = member.Status,
                    });
                }

                trackedGuilds[id] = clone;
                var masterId = this._committedAllianceMasters.TryGetValue(id, out var m) ? m : null;
                initialAllianceMasters[id] = masterId;

                if (masterId is { } allianceMasterId)
                {
                    if (allianceMasterId == id)
                    {
                        clone.AllianceGuild = clone;
                    }
                    else if (this._guilds.ContainsKey(allianceMasterId))
                    {
                        clone.AllianceGuild = MaterializeGuildLocked(allianceMasterId);
                    }
                    else
                    {
                        clone.AllianceGuild = new TestableGuild { Id = allianceMasterId };
                    }
                }

                return clone;
            }

            var ctx = new Mock<IGuildServerContext>();
            ctx.Setup(c => c.Dispose()).Callback(() =>
            {
                pendingGuildAdds.Clear();
                pendingMemberAdds.Clear();
                pendingGuildDeletes.Clear();
                pendingMemberDeletes.Clear();
                trackedGuilds.Clear();
                initialAllianceMasters.Clear();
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
                        var failForNumber = this._failOnSaveNumber is { } targetSave && this._saveCallCount == targetSave;
                        if (this._failNextSave || failForNumber)
                        {
                            this._failNextSave = false;
                            if (failForNumber)
                            {
                                this._failOnSaveNumber = null;
                            }

                            pendingGuildAdds.Clear();
                            pendingMemberAdds.Clear();
                            pendingGuildDeletes.Clear();
                            pendingMemberDeletes.Clear();
                            return false;
                        }

                        var deletedSet = pendingGuildDeletes.ToHashSet();
                        foreach (var id in pendingGuildDeletes)
                        {
                            this._guilds.Remove(id);
                            this._committedAllianceMasters.Remove(id);
                        }

                        foreach (var id in pendingMemberDeletes)
                        {
                            this._members.Remove(id);
                        }

                        foreach (var g in pendingGuildAdds)
                        {
                            var stored = new StoredGuild(g.Id, g.Name ?? string.Empty, g.Logo, g.Score);
                            if (g.Members is not null)
                            {
                                foreach (var m in g.Members)
                                {
                                    stored.Members.Add(new TestableGuildMember(m.Id)
                                    {
                                        GuildId = m.GuildId,
                                        Status = m.Status,
                                    });
                                }
                            }

                            this._guilds[g.Id] = stored;
                            this._committedAllianceMasters[g.Id] = ExtractAllianceMasterId(g);
                            initialAllianceMasters[g.Id] = this._committedAllianceMasters[g.Id];
                        }

                        foreach (var m in pendingMemberAdds)
                        {
                            this._members[m.Id] = new TestableGuildMember(m.Id)
                            {
                                GuildId = m.GuildId,
                                Status = m.Status,
                            };

                            if (this._guilds.TryGetValue(m.GuildId, out var storedGuild)
                                && storedGuild.Members.All(existing => existing.Id != m.Id))
                            {
                                storedGuild.Members.Add(new TestableGuildMember(m.Id)
                                {
                                    GuildId = m.GuildId,
                                    Status = m.Status,
                                });
                            }
                        }

                        foreach (var (id, tracked) in trackedGuilds)
                        {
                            if (deletedSet.Contains(id) || !this._guilds.ContainsKey(id))
                            {
                                continue;
                            }

                            var currentMasterId = ExtractAllianceMasterId(tracked);
                            var initialMasterId = initialAllianceMasters.TryGetValue(id, out var prior) ? prior : null;
                            if (currentMasterId != initialMasterId)
                            {
                                this._committedAllianceMasters[id] = currentMasterId;
                                initialAllianceMasters[id] = currentMasterId;
                            }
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
                    trackedGuilds[g.Id] = g;
                    initialAllianceMasters[g.Id] = null;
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
                        if (trackedGuilds.TryGetValue(id, out var existing))
                        {
                            return existing;
                        }

                        return this._guilds.ContainsKey(id) ? MaterializeGuildLocked(id) : null;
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
                            if (this._guilds.TryGetValue(id, out var g))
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
                        IEnumerable<DataModel.Entities.Guild> list = this._guilds.Keys
                            .Where(id => this._committedAllianceMasters.TryGetValue(id, out var m) && m == masterGuid)
                            .Select(MaterializeGuildLocked)
                            .Cast<DataModel.Entities.Guild>()
                            .ToList();
                        return ValueTask.FromResult(list);
                    }
                });
            return ctx.Object;
        }

        private sealed class StoredGuild
        {
            public StoredGuild(Guid id, string name, byte[]? logo, int score)
            {
                this.Id = id;
                this.Name = name;
                this.Logo = logo;
                this.Score = score;
            }

            public Guid Id { get; }

            public string Name { get; }

            public byte[]? Logo { get; }

            public int Score { get; }

            public List<DataModel.Entities.GuildMember> Members { get; } = [];
        }
    }
}
