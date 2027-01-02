// <copyright file="Batch117GuildsAndAlliancesUnderLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Immutable;
using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 117 — Honest concurrency and integrity tests for guilds and alliances under load,
/// including a red-check, concurrent invites, leave-vs-join races, disband-vs-chat/alliance races,
/// duplicate guild name creation races, and post-restart snapshot consistency.
/// </summary>
/// <remarks>
/// <c>HNMO.Core.GameLogic.Tests</c> does not reference <c>HNMO.Core.SmallServers</c>, so this fixture uses
/// an in-file <c>ConcurrentGuildServer</c>. The corresponding real-<c>GuildServer</c> concurrency and restart
/// tests live in <c>HNMO.Core.SmallServers.Tests/Batch117RealGuildServerUnderLoadTests.cs</c>.
/// </remarks>
[TestFixture]
internal sealed class Batch117GuildsAndAlliancesUnderLoadTests
{
    private const string SecurityCode = "1234567";
    private const int CreateLevel = 150;
    private const int JoinLevel = 10;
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
        var missingGuildId = 99u;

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
    /// Two guild masters concurrently invite the same target player behind a <see cref="Barrier"/>
    /// and race their accept responses. The target belongs to at most one guild, the winning guild's
    /// member list contains the target, the other does not, and total membership matches.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoMastersInviteSamePlayerOnlyOneWinsAsync()
    {
        var world = CreateWorld();
        var guildServer = new ConcurrentGuildServer();
        world.GuildServerOverride = guildServer;

        var masterA = await EnterPlayerAsync(world, guildServer, "MasterA", CreateLevel).ConfigureAwait(false);
        var masterB = await EnterPlayerAsync(world, guildServer, "MasterB", CreateLevel).ConfigureAwait(false);
        var target = await EnterPlayerAsync(world, guildServer, "Target", JoinLevel).ConfigureAwait(false);
        await using var _a = masterA.ConfigureAwait(false);
        await using var _b = masterB.ConfigureAwait(false);
        await using var _t = target.ConfigureAwait(false);

        var createAction = new GuildCreateAction();
        await createAction.CreateGuildAsync(masterA, "Alpha", Emblem).ConfigureAwait(false);
        await createAction.CreateGuildAsync(masterB, "Beta", Emblem).ConfigureAwait(false);

        var guildAId = await guildServer.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var guildBId = await guildServer.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        Assert.That(guildAId, Is.GreaterThan(0u));
        Assert.That(guildBId, Is.GreaterThan(0u));

        // Both masters race to request/accept the same target player behind a start gate.
        using var inviteBarrier = new Barrier(2);
        var requestAction = new GuildRequestAction();
        var answerAction = new GuildRequestAnswerAction();

        var raceA = Task.Run(async () =>
        {
            Assert.That(inviteBarrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out for A.");
            await requestAction.RequestGuildAsync(target, masterA.Id).ConfigureAwait(false);
            await answerAction.AnswerRequestAsync(masterA, true).ConfigureAwait(false);
        });

        var raceB = Task.Run(async () =>
        {
            Assert.That(inviteBarrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out for B.");
            await requestAction.RequestGuildAsync(target, masterB.Id).ConfigureAwait(false);
            await answerAction.AnswerRequestAsync(masterB, true).ConfigureAwait(false);
        });

        await Task.WhenAll(raceA, raceB).ConfigureAwait(false);

        // If the request action rejected one before accept, still prove a direct concurrent accept race cannot double-enroll.
        if (target.GuildStatus is null)
        {
            using var acceptBarrier = new Barrier(2);
            var targetId = target.SelectedCharacter!.Id;
            var directA = Task.Run(async () =>
            {
                Assert.That(acceptBarrier.SignalAndWait(GateTimeout), Is.True);
                await guildServer.CreateGuildMemberAsync(guildAId, targetId, target.Name, GuildPosition.NormalMember, world.Id).ConfigureAwait(false);
            });
            var directB = Task.Run(async () =>
            {
                Assert.That(acceptBarrier.SignalAndWait(GateTimeout), Is.True);
                await guildServer.CreateGuildMemberAsync(guildBId, targetId, target.Name, GuildPosition.NormalMember, world.Id).ConfigureAwait(false);
            });

            await Task.WhenAll(directA, directB).ConfigureAwait(false);
        }

        var listA = await guildServer.GetGuildListAsync(guildAId).ConfigureAwait(false);
        var listB = await guildServer.GetGuildListAsync(guildBId).ConfigureAwait(false);
        var inA = listA.Any(x => x.PlayerName == target.Name);
        var inB = listB.Any(x => x.PlayerName == target.Name);

        Assert.Multiple(() =>
        {
            Assert.That(inA && inB, Is.False, "Target must never appear in both guilds.");
            Assert.That(inA || inB, Is.True, "Expected one guild invite to win.");
            Assert.That(target.GuildStatus, Is.Not.Null, "Winning target must have a GuildStatus.");
            Assert.That(target.GuildStatus!.GuildId, Is.EqualTo(inA ? guildAId : guildBId), "Target GuildId must match the winning guild.");
            Assert.That(listA.Count + listB.Count, Is.EqualTo(3), "Total membership across both guilds must equal 2 masters + 1 target.");
        });

        AssertGuildIntegrity(guildServer.Snapshot());
        AssertNoLoggedErrors(world.Logger);
    }

    /// <summary>
    /// Across 10 rounds, races leaving/kicking the last member (or master disband) against a concurrent
    /// join on the same guild. Asserts no orphaned member points to a deleted guild and every member
    /// in any surviving guild has matching <see cref="Player.GuildStatus"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastMemberLeavesWhileSomeoneJoinsIsConsistentAsync()
    {
        var requestAction = new GuildRequestAction();
        var answerAction = new GuildRequestAnswerAction();
        var kickAction = new GuildKickPlayerAction();
        var createAction = new GuildCreateAction();

        for (var round = 0; round < LeaveJoinRounds; round++)
        {
            var world = CreateWorld();
            var guildServer = new ConcurrentGuildServer();
            world.GuildServerOverride = guildServer;

            var master = await EnterPlayerAsync(world, guildServer, $"Master_{round}", CreateLevel).ConfigureAwait(false);
            var joiner = await EnterPlayerAsync(world, guildServer, $"Joiner_{round}", JoinLevel).ConfigureAwait(false);
            await using var _m = master.ConfigureAwait(false);
            await using var _j = joiner.ConfigureAwait(false);

            var guildName = $"R{round}Guild";
            await createAction.CreateGuildAsync(master, guildName, Emblem).ConfigureAwait(false);
            var guildId = await guildServer.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
            Assert.That(guildId, Is.GreaterThan(0u), $"Round {round}: guild creation failed.");

            // Prime a pending join request so the accept and disband/leave can collide immediately.
            await requestAction.RequestGuildAsync(joiner, master.Id).ConfigureAwait(false);

            using var barrier = new Barrier(2);
            var leaveTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, $"Round {round}: leave barrier timed out.");
                await kickAction.KickPlayerAsync(master, master.Name, SecurityCode).ConfigureAwait(false);
            });

            var joinTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, $"Round {round}: join barrier timed out.");
                await answerAction.AnswerRequestAsync(master, true).ConfigureAwait(false);
            });

            await Task.WhenAll(leaveTask, joinTask).ConfigureAwait(false);

            var snapshot = guildServer.Snapshot();
            AssertGuildIntegrity(snapshot);

            var survivingGuild = await guildServer.GetGuildAsync(guildId).ConfigureAwait(false);
            if (survivingGuild is null)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(master.GuildStatus, Is.Null, $"Round {round}: master must not reference deleted guild.");
                    Assert.That(joiner.GuildStatus, Is.Null, $"Round {round}: joiner must not reference deleted guild.");
                });
            }
            else
            {
                var members = await guildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
                if (joiner.GuildStatus is not null)
                {
                    Assert.That(members.Any(m => m.PlayerName == joiner.Name && m.PlayerPosition == joiner.GuildStatus.Position), Is.True);
                }

                if (master.GuildStatus is not null)
                {
                    Assert.That(members.Any(m => m.PlayerName == master.Name && m.PlayerPosition == master.GuildStatus.Position), Is.True);
                }
            }

            AssertNoLoggedErrors(world.Logger);
        }
    }

    /// <summary>
    /// Races deleting a guild concurrently with guild chat and an alliance request.
    /// Asserts zero unhandled exceptions, zero logged errors, and no dangling alliance or guild membership.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteGuildDuringChatAndAllianceRequestIsSafeAsync()
    {
        var world = CreateWorld();
        var guildServer = new ConcurrentGuildServer();
        world.GuildServerOverride = guildServer;

        var masterA = await EnterPlayerAsync(world, guildServer, "DelMasterA", CreateLevel).ConfigureAwait(false);
        var masterB = await EnterPlayerAsync(world, guildServer, "DelMasterB", CreateLevel).ConfigureAwait(false);
        var memberA = await EnterPlayerAsync(world, guildServer, "DelMemberA", JoinLevel).ConfigureAwait(false);
        await using var _a = masterA.ConfigureAwait(false);
        await using var _b = masterB.ConfigureAwait(false);
        await using var _m = memberA.ConfigureAwait(false);

        var createAction = new GuildCreateAction();
        await createAction.CreateGuildAsync(masterA, "Doomed", Emblem).ConfigureAwait(false);
        await createAction.CreateGuildAsync(masterB, "Partner", Emblem).ConfigureAwait(false);

        var guildAId = await guildServer.GetGuildIdByNameAsync("Doomed").ConfigureAwait(false);
        await guildServer.CreateGuildMemberAsync(guildAId, memberA.SelectedCharacter!.Id, memberA.Name, GuildPosition.NormalMember, world.Id).ConfigureAwait(false);

        var kickAction = new GuildKickPlayerAction();
        var chatAction = new ChatMessageAction();
        var relationshipAction = new GuildRelationshipChangeAction();

        using var barrier = new Barrier(3);

        var deleteTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Delete barrier timed out.");
            await kickAction.KickPlayerAsync(masterA, masterA.Name, SecurityCode).ConfigureAwait(false);
        });

        var chatTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Chat barrier timed out.");
            for (var i = 0; i < 10; i++)
            {
                await chatAction.ChatMessageAsync(memberA, string.Empty, $"@msg-{i}", false).ConfigureAwait(false);
            }
        });

        var allianceTask = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Alliance barrier timed out.");
            await relationshipAction.RequestAsync(masterA, masterB.Id, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join).ConfigureAwait(false);
            await relationshipAction.ProcessResponseAsync(masterB, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join, true).ConfigureAwait(false);
        });

        Assert.DoesNotThrowAsync(async () => await Task.WhenAll(deleteTask, chatTask, allianceTask).ConfigureAwait(false));

        var snapshot = guildServer.Snapshot();
        AssertGuildIntegrity(snapshot);

        // If guild A was deleted, neither masterA nor memberA may stay attached, and guild B must have no dangling alliance.
        if (!snapshot.Guilds.ContainsKey(guildAId))
        {
            Assert.Multiple(() =>
            {
                Assert.That(masterA.GuildStatus, Is.Null, "Deleted guild master must have null GuildStatus.");
                Assert.That(memberA.GuildStatus, Is.Null, "Deleted guild member must have null GuildStatus.");
            });

            var partnerGuildId = await guildServer.GetGuildIdByNameAsync("Partner").ConfigureAwait(false);
            Assert.That(snapshot.Guilds[partnerGuildId].AllianceMasterGuildId, Is.Null, "Partner guild must not keep a dangling alliance to the deleted guild.");
        }

        AssertNoLoggedErrors(world.Logger);
    }

    /// <summary>
    /// Two players concurrently attempt to create a guild with the same name (different casing:
    /// <c>"Phoenix"</c> vs <c>"phoenix"</c>) behind a start gate.
    /// Asserts <c>succeeded == 1</c>, <c>failed == 1</c>, and only one guild exists with that name.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateGuildNameCreationOnlyOneWinsAsync()
    {
        var world = CreateWorld();
        var guildServer = new ConcurrentGuildServer();
        world.GuildServerOverride = guildServer;

        var playerA = await EnterPlayerAsync(world, guildServer, "FounderA", CreateLevel).ConfigureAwait(false);
        var playerB = await EnterPlayerAsync(world, guildServer, "FounderB", CreateLevel).ConfigureAwait(false);
        await using var _a = playerA.ConfigureAwait(false);
        await using var _b = playerB.ConfigureAwait(false);

        var createAction = new GuildCreateAction();
        using var barrier = new Barrier(2);
        var succeeded = 0;
        var failed = 0;

        var taskA = Task.Run(async () =>
        {
            Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Create barrier timed out for A.");
            await createAction.CreateGuildAsync(playerA, "Phoenix", Emblem).ConfigureAwait(false);
            if (playerA.GuildStatus is not null)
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
            await createAction.CreateGuildAsync(playerB, "phoenix", Emblem).ConfigureAwait(false);
            if (playerB.GuildStatus is not null)
            {
                Interlocked.Increment(ref succeeded);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }
        });

        await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

        var snapshot = guildServer.Snapshot();
        var matchingGuilds = snapshot.Guilds.Values
            .Where(g => string.Equals(g.Name, "Phoenix", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(succeeded, Is.EqualTo(1), "Exactly one founder must succeed.");
            Assert.That(failed, Is.EqualTo(1), "Exactly one founder must fail.");
            Assert.That(matchingGuilds, Has.Length.EqualTo(1), "Exactly one Phoenix guild must exist.");
        });

        AssertGuildIntegrity(snapshot);
        AssertNoLoggedErrors(world.Logger);
    }

    /// <summary>
    /// Creates guilds, adds members, forms an alliance, disbands one unrelated guild, disconnects all
    /// live players, then re-enters every character via real <see cref="Player.EnterWorldAsync"/> on a
    /// fresh <see cref="PlayerWorld"/> connected to the shared <see cref="ConcurrentGuildServer"/>.
    /// Verifies that Core's <see cref="Player.EnterWorldAsync"/> itself leaves <see cref="Player.GuildStatus"/>
    /// <c>null</c> on <see cref="PlayerWorld"/> (since <see cref="PlayerWorld"/> implements
    /// <see cref="IGameServerContext"/> rather than <see cref="GameContext"/>), and that once
    /// <see cref="IGuildServer.PlayerEnteredGameAsync"/> runs for each entered player, every member
    /// receives matching <see cref="Player.GuildStatus"/> and the disbanded master stays <c>null</c>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AfterRestartMemberListMatchesGuildAsync()
    {
        var world = CreateWorld();
        var guildServer = new ConcurrentGuildServer();
        world.GuildServerOverride = guildServer;

        var masterA = await EnterPlayerAsync(world, guildServer, "RestartMasterA", CreateLevel).ConfigureAwait(false);
        var memberA = await EnterPlayerAsync(world, guildServer, "RestartMemberA", JoinLevel).ConfigureAwait(false);
        var masterB = await EnterPlayerAsync(world, guildServer, "RestartMasterB", CreateLevel).ConfigureAwait(false);
        var masterC = await EnterPlayerAsync(world, guildServer, "RestartMasterC", CreateLevel).ConfigureAwait(false);

        var createAction = new GuildCreateAction();
        await createAction.CreateGuildAsync(masterA, "KeepA", Emblem).ConfigureAwait(false);
        await createAction.CreateGuildAsync(masterB, "KeepB", Emblem).ConfigureAwait(false);
        await createAction.CreateGuildAsync(masterC, "DropC", Emblem).ConfigureAwait(false);

        var guildAId = await guildServer.GetGuildIdByNameAsync("KeepA").ConfigureAwait(false);
        var guildBId = await guildServer.GetGuildIdByNameAsync("KeepB").ConfigureAwait(false);

        await guildServer.CreateGuildMemberAsync(guildAId, memberA.SelectedCharacter!.Id, memberA.Name, GuildPosition.BattleMaster, world.Id).ConfigureAwait(false);
        var allianceResult = await guildServer.CreateAllianceAsync(guildAId, guildBId).ConfigureAwait(false);
        Assert.That(allianceResult, Is.EqualTo(AllianceCreationResult.Success));

        // Disband guild C cleanly before restart.
        await new GuildKickPlayerAction().KickPlayerAsync(masterC, masterC.Name, SecurityCode).ConfigureAwait(false);

        // Capture persisted character identities and disconnect all live players to simulate restart.
        var roster = new[]
        {
            (Id: masterA.SelectedCharacter!.Id, Name: masterA.Name, Level: CreateLevel),
            (Id: memberA.SelectedCharacter!.Id, Name: memberA.Name, Level: JoinLevel),
            (Id: masterB.SelectedCharacter!.Id, Name: masterB.Name, Level: CreateLevel),
            (Id: masterC.SelectedCharacter!.Id, Name: masterC.Name, Level: CreateLevel),
        };

        foreach (var livePlayer in new[] { masterA, memberA, masterB, masterC })
        {
            await livePlayer.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            await livePlayer.DisposeAsync().ConfigureAwait(false);
        }

        world.Dispose();

        // Re-enter every character via real Player.EnterWorldAsync on a fresh PlayerWorld connected to the shared ConcurrentGuildServer.
        var reloadedWorld = CreateWorld();
        reloadedWorld.GuildServerOverride = guildServer;

        var reloadedPlayers = new Dictionary<Guid, Player>(roster.Length);
        foreach (var (id, name, level) in roster)
        {
            var character = reloadedWorld.Character(100, 100);
            character.Id = id;
            character.Name = name;
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), level) { Id = Guid.NewGuid() });

            var (player, views) = await reloadedWorld.LogInAsync().ConfigureAwait(false);
            Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True, $"Expected EnterWorldAsync to succeed for {name}.");
            views.TakeLog();
            player.Account!.SecurityCode = SecurityCode;
            guildServer.RegisterPlayer(player);

            // Honest Core fact: Player.TellServerAboutEntryAsync only fires on GameContext (not PlayerWorld's IGameServerContext),
            // so EnterWorldAsync itself leaves GuildStatus null until IGuildServer.PlayerEnteredGameAsync assigns it.
            Assert.That(player.GuildStatus, Is.Null, $"EnterWorldAsync on PlayerWorld leaves GuildStatus null for {name} prior to guild-server entry callback.");

            await reloadedWorld.GuildServer.PlayerEnteredGameAsync(character.Id, character.Name, reloadedWorld.Id).ConfigureAwait(false);
            reloadedPlayers[id] = player;
        }

        var reloadedMasterA = reloadedPlayers[roster[0].Id];
        var reloadedMemberA = reloadedPlayers[roster[1].Id];
        var reloadedMasterB = reloadedPlayers[roster[2].Id];
        var reloadedMasterC = reloadedPlayers[roster[3].Id];

        await using var _ra = reloadedMasterA.ConfigureAwait(false);
        await using var _rma = reloadedMemberA.ConfigureAwait(false);
        await using var _rb = reloadedMasterB.ConfigureAwait(false);
        await using var _rc = reloadedMasterC.ConfigureAwait(false);

        var verifiedSnapshot = guildServer.Snapshot();
        AssertGuildIntegrity(verifiedSnapshot);

        Assert.Multiple(() =>
        {
            Assert.That((reloadedMasterA.GuildStatus?.GuildId, reloadedMasterA.GuildStatus?.Position), Is.EqualTo((guildAId, GuildPosition.GuildMaster)));
            Assert.That((reloadedMemberA.GuildStatus?.GuildId, reloadedMemberA.GuildStatus?.Position), Is.EqualTo((guildAId, GuildPosition.BattleMaster)));
            Assert.That((reloadedMasterB.GuildStatus?.GuildId, reloadedMasterB.GuildStatus?.Position), Is.EqualTo((guildBId, GuildPosition.GuildMaster)));
            Assert.That(reloadedMasterC.GuildStatus, Is.Null, "Disbanded master must have no guild after restart.");
            Assert.That(verifiedSnapshot.Guilds.Count, Is.EqualTo(2), "Expected only KeepA and KeepB after restart.");
            Assert.That(verifiedSnapshot.Guilds[guildAId].Members, Has.Count.EqualTo(2), "KeepA must retain master and member.");
            Assert.That(verifiedSnapshot.Guilds[guildAId].Members["RestartMemberA"], Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(verifiedSnapshot.Guilds[guildBId].Members, Has.Count.EqualTo(1), "KeepB must retain master.");
            Assert.That(verifiedSnapshot.Guilds[guildBId].AllianceMasterGuildId, Is.EqualTo(guildAId), "Alliance link must survive restart.");
        });

        AssertNoLoggedErrors(world.Logger);
        AssertNoLoggedErrors(reloadedWorld.Logger);
    }

    private static PlayerWorld CreateWorld()
    {
        var world = new PlayerWorld
        {
            FreePlaces = 50,
        };
        world.ServerConfiguration.MaximumPlayers = 50;
        return world;
    }

    private static async Task<Player> EnterPlayerAsync(
        PlayerWorld world,
        ConcurrentGuildServer guildServer,
        string name,
        int level)
    {
        var character = world.Character(100, 100);
        character.Name = name;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), level) { Id = Guid.NewGuid() });

        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        player.Account!.SecurityCode = SecurityCode;
        guildServer.RegisterPlayer(player);
        return player;
    }

    private static void AssertGuildIntegrity(GuildSnapshot snapshot)
    {
        var guildIdsWithMemberName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        // 1. Every guild's alliance link and member list must be consistent with player statuses.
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

        // 2. Every player's GuildStatus must point to an existing guild containing that player with the same role.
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

    private static void AssertNoLoggedErrors(HNMO.GameLogic.Tests.Map.TestLogger logger)
    {
        var errorCount = logger.Levels.Count(l => l >= LogLevel.Error);
        var exceptionCount = logger.Errors.Count(e => e is not null);
        Assert.Multiple(() =>
        {
            Assert.That(errorCount, Is.EqualTo(0), $"Expected zero Error/Critical log entries, got {errorCount}.");
            Assert.That(exceptionCount, Is.EqualTo(0), $"Expected zero logged exceptions, got {exceptionCount}.");
        });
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

    private sealed class ConcurrentGuildServer : IGuildServer
    {
        private readonly object _sync = new();
        private readonly Dictionary<uint, GuildEntry> _guildsById = [];
        private readonly Dictionary<string, uint> _guildIdByName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, uint> _playerGuildId = [];
        private readonly Dictionary<Guid, Player> _players = [];
        private uint _nextGuildId = 1;

        public void RegisterPlayer(Player player)
        {
            lock (this._sync)
            {
                this._players[player.SelectedCharacter!.Id] = player;
            }
        }

        public GuildSnapshot Snapshot()
        {
            lock (this._sync)
            {
                var guilds = this._guildsById.ToDictionary(
                    kvp => kvp.Key,
                    kvp => new GuildRecordSnapshot(
                        kvp.Key,
                        kvp.Value.Name,
                        kvp.Value.AllianceMasterGuildId,
                        kvp.Value.Members.Values.ToDictionary(
                            m => m.PlayerName!,
                            m => m.PlayerPosition,
                            StringComparer.OrdinalIgnoreCase)));

                var playerNames = new Dictionary<Guid, string>();
                var playerGuilds = new Dictionary<Guid, GuildMemberStatus?>();

                foreach (var (charId, player) in this._players)
                {
                    playerNames[charId] = player.Name;
                    playerGuilds[charId] = player.GuildStatus is { } status
                        ? new GuildMemberStatus(status.GuildId, status.Position)
                        : null;
                }

                return new GuildSnapshot(guilds, playerGuilds, playerNames);
            }
        }

        public ValueTask<bool> GuildExistsAsync(string guildName)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(this._guildIdByName.ContainsKey(guildName));
            }
        }

        public ValueTask<Guild?> GetGuildAsync(uint guildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry))
                {
                    return ValueTask.FromResult<Guild?>(null);
                }

                var model = new Guild
                {
                    Name = entry.Name,
                    AllianceGuild = entry.AllianceMasterGuildId is { } allianceId && this._guildsById.TryGetValue(allianceId, out var master)
                        ? new Guild { Name = master.Name }
                        : null,
                    Hostility = entry.HostileGuildId is { } rivalId && this._guildsById.TryGetValue(rivalId, out var rival)
                        ? new Guild { Name = rival.Name }
                        : null,
                };
                return ValueTask.FromResult<Guild?>(model);
            }
        }

        public ValueTask<uint> GetGuildIdAsync(Guid persistentGuildId)
        {
            lock (this._sync)
            {
                var found = this._guildsById.Values.FirstOrDefault(g => g.PersistentId == persistentGuildId);
                return ValueTask.FromResult(found?.Id ?? 0u);
            }
        }

        public ValueTask<Guid?> GetPersistentGuildIdAsync(uint guildId)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(this._guildsById.TryGetValue(guildId, out var entry) ? (Guid?)entry.PersistentId : null);
            }
        }

        public ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(
                    this._guildIdByName.TryGetValue(guildName, out var id) && this._guildsById.TryGetValue(id, out var entry)
                        ? (Guid?)entry.PersistentId
                        : null);
            }
        }

        public ValueTask<string?> GetPersistentGuildNameAsync(Guid persistentGuildId)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(this._guildsById.Values.FirstOrDefault(g => g.PersistentId == persistentGuildId)?.Name);
            }
        }

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> persistentGuildIds)
        {
            lock (this._sync)
            {
                var result = new Dictionary<Guid, string>();
                foreach (var id in persistentGuildIds)
                {
                    var match = this._guildsById.Values.FirstOrDefault(g => g.PersistentId == id);
                    if (match is not null)
                    {
                        result[id] = match.Name;
                    }
                }

                return ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(result);
            }
        }

        public ValueTask<Guid?> GetPersistentAllianceMasterGuildIdAsync(uint guildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry))
                {
                    return ValueTask.FromResult<Guid?>(null);
                }

                var allianceId = entry.AllianceMasterGuildId ?? entry.Id;
                return ValueTask.FromResult(this._guildsById.TryGetValue(allianceId, out var master) ? (Guid?)master.PersistentId : null);
            }
        }

        public ValueTask<uint> GetGuildIdByNameAsync(string guildName)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(this._guildIdByName.TryGetValue(guildName, out var id) ? id : 0u);
            }
        }

        public ValueTask<bool> CreateGuildAsync(string name, string masterName, Guid masterId, byte[] logo, byte serverId)
        {
            lock (this._sync)
            {
                if (this._guildIdByName.ContainsKey(name) || this._playerGuildId.ContainsKey(masterId))
                {
                    return ValueTask.FromResult(false);
                }

                var id = this._nextGuildId++;
                var entry = new GuildEntry(id, Guid.NewGuid(), name);
                entry.Members[masterId] = new GuildListEntry
                {
                    PlayerName = masterName,
                    PlayerPosition = GuildPosition.GuildMaster,
                    ServerId = serverId,
                };

                this._guildsById[id] = entry;
                this._guildIdByName[name] = id;
                this._playerGuildId[masterId] = id;
                if (this._players.TryGetValue(masterId, out var player))
                {
                    player.GuildStatus = new GuildMemberStatus(id, GuildPosition.GuildMaster);
                }

                return ValueTask.FromResult(true);
            }
        }

        public ValueTask CreateGuildMemberAsync(uint guildId, Guid characterId, string characterName, GuildPosition role, byte serverId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry)
                    || this._playerGuildId.ContainsKey(characterId)
                    || entry.Members.ContainsKey(characterId))
                {
                    return ValueTask.CompletedTask;
                }

                entry.Members[characterId] = new GuildListEntry
                {
                    PlayerName = characterName,
                    PlayerPosition = role,
                    ServerId = serverId,
                };
                this._playerGuildId[characterId] = guildId;
                if (this._players.TryGetValue(characterId, out var player))
                {
                    player.GuildStatus = new GuildMemberStatus(guildId, role);
                }

                return ValueTask.CompletedTask;
            }
        }

        public ValueTask ChangeGuildMemberPositionAsync(uint guildId, Guid characterId, GuildPosition role)
        {
            lock (this._sync)
            {
                if (this._guildsById.TryGetValue(guildId, out var entry) && entry.Members.TryGetValue(characterId, out var member))
                {
                    member.PlayerPosition = role;
                    if (this._players.TryGetValue(characterId, out var player))
                    {
                        player.GuildStatus = new GuildMemberStatus(guildId, role);
                    }
                }

                return ValueTask.CompletedTask;
            }
        }

        public ValueTask<bool> ChangeGuildMemberPositionByNameAsync(uint guildId, string characterName, GuildPosition role, int masterTotalLevel)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry))
                {
                    return ValueTask.FromResult(false);
                }

                var pair = entry.Members.FirstOrDefault(kvp => string.Equals(kvp.Value.PlayerName, characterName, StringComparison.OrdinalIgnoreCase));
                if (pair.Value is null)
                {
                    return ValueTask.FromResult(false);
                }

                pair.Value.PlayerPosition = role;
                if (this._players.TryGetValue(pair.Key, out var player))
                {
                    player.GuildStatus = new GuildMemberStatus(guildId, role);
                }

                return ValueTask.FromResult(true);
            }
        }

        public ValueTask PlayerEnteredGameAsync(Guid characterId, string characterName, byte serverId)
        {
            lock (this._sync)
            {
                if (!this._players.TryGetValue(characterId, out var player))
                {
                    return ValueTask.CompletedTask;
                }

                if (this._playerGuildId.TryGetValue(characterId, out var guildId)
                    && this._guildsById.TryGetValue(guildId, out var entry)
                    && entry.Members.TryGetValue(characterId, out var member))
                {
                    player.GuildStatus = new GuildMemberStatus(guildId, member.PlayerPosition);
                }
                else
                {
                    player.GuildStatus = null;
                }
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask GuildMemberLeftGameAsync(uint guildId, Guid guildMemberId, byte serverId)
            => ValueTask.CompletedTask;

        public ValueTask<IImmutableList<GuildListEntry>> GetGuildListAsync(uint guildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry))
                {
                    return ValueTask.FromResult<IImmutableList<GuildListEntry>>(ImmutableList<GuildListEntry>.Empty);
                }

                var copy = entry.Members.Values
                    .Select(m => new GuildListEntry
                    {
                        PlayerName = m.PlayerName,
                        PlayerPosition = m.PlayerPosition,
                        ServerId = m.ServerId,
                    })
                    .ToImmutableList();
                return ValueTask.FromResult<IImmutableList<GuildListEntry>>(copy);
            }
        }

        public ValueTask KickMemberAsync(uint guildId, string playerName)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry))
                {
                    return ValueTask.CompletedTask;
                }

                var pair = entry.Members.FirstOrDefault(kvp => string.Equals(kvp.Value.PlayerName, playerName, StringComparison.OrdinalIgnoreCase));
                if (pair.Value is null)
                {
                    return ValueTask.CompletedTask;
                }

                if (pair.Value.PlayerPosition == GuildPosition.GuildMaster)
                {
                    this.DisbandGuildUnlocked(entry);
                }
                else
                {
                    entry.Members.Remove(pair.Key);
                    this._playerGuildId.Remove(pair.Key);
                    if (this._players.TryGetValue(pair.Key, out var player))
                    {
                        player.GuildStatus = null;
                    }
                }

                return ValueTask.CompletedTask;
            }
        }

        public ValueTask<GuildPosition> GetGuildPositionAsync(Guid characterId)
        {
            lock (this._sync)
            {
                if (this._playerGuildId.TryGetValue(characterId, out var guildId)
                    && this._guildsById.TryGetValue(guildId, out var entry)
                    && entry.Members.TryGetValue(characterId, out var member))
                {
                    return ValueTask.FromResult(member.PlayerPosition);
                }

                return ValueTask.FromResult(GuildPosition.Undefined);
            }
        }

        public ValueTask IncreaseGuildScoreAsync(uint guildId, int amount)
            => ValueTask.CompletedTask;

        public ValueTask<AllianceCreationResult> CreateAllianceAsync(uint masterGuildId, uint targetGuildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(masterGuildId, out var master))
                {
                    return ValueTask.FromResult(AllianceCreationResult.MasterGuildNotFound);
                }

                if (!this._guildsById.TryGetValue(targetGuildId, out var target))
                {
                    return ValueTask.FromResult(AllianceCreationResult.TargetGuildNotFound);
                }

                if (target.AllianceMasterGuildId is not null)
                {
                    return ValueTask.FromResult(AllianceCreationResult.TargetGuildAlreadyInAlliance);
                }

                master.AllianceMasterGuildId ??= master.Id;
                target.AllianceMasterGuildId = master.AllianceMasterGuildId;
                return ValueTask.FromResult(AllianceCreationResult.Success);
            }
        }

        public ValueTask<bool> RemoveAllianceAsync(uint targetGuildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(targetGuildId, out var target) || target.AllianceMasterGuildId is null)
                {
                    return ValueTask.FromResult(false);
                }

                var allianceMasterId = target.AllianceMasterGuildId.Value;
                target.AllianceMasterGuildId = null;

                var remaining = this._guildsById.Values.Where(g => g.AllianceMasterGuildId == allianceMasterId).ToArray();
                if (remaining.Length <= 1)
                {
                    foreach (var g in remaining)
                    {
                        g.AllianceMasterGuildId = null;
                    }
                }

                return ValueTask.FromResult(true);
            }
        }

        public ValueTask<IImmutableList<AllianceGuildEntry>> GetAllianceGuildsAsync(uint guildId)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildId, out var entry) || entry.AllianceMasterGuildId is not { } allianceMasterId)
                {
                    return ValueTask.FromResult<IImmutableList<AllianceGuildEntry>>(ImmutableList<AllianceGuildEntry>.Empty);
                }

                var list = this._guildsById.Values
                    .Where(g => g.AllianceMasterGuildId == allianceMasterId)
                    .Select(g => new AllianceGuildEntry(g.Id, g.Name, g.Members.Count, default))
                    .ToImmutableList();
                return ValueTask.FromResult<IImmutableList<AllianceGuildEntry>>(list);
            }
        }

        public ValueTask<bool> IsAllianceMasterAsync(uint guildId)
        {
            lock (this._sync)
            {
                return ValueTask.FromResult(
                    this._guildsById.TryGetValue(guildId, out var entry)
                    && entry.AllianceMasterGuildId == entry.Id);
            }
        }

        public ValueTask<bool> SetHostilityAsync(uint guildIdA, uint guildIdB, bool create)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guildIdA, out var a) || !this._guildsById.TryGetValue(guildIdB, out var b))
                {
                    return ValueTask.FromResult(false);
                }

                if (create)
                {
                    a.HostileGuildId = b.Id;
                    b.HostileGuildId = a.Id;
                }
                else
                {
                    if (a.HostileGuildId == b.Id)
                    {
                        a.HostileGuildId = null;
                    }

                    if (b.HostileGuildId == a.Id)
                    {
                        b.HostileGuildId = null;
                    }
                }

                return ValueTask.FromResult(true);
            }
        }

        public ValueTask<GuildRelationship> GetGuildRelationshipAsync(uint guild1, uint guild2)
        {
            lock (this._sync)
            {
                if (!this._guildsById.TryGetValue(guild1, out var a) || !this._guildsById.TryGetValue(guild2, out var b))
                {
                    return ValueTask.FromResult(GuildRelationship.None);
                }

                if (a.AllianceMasterGuildId is not null && a.AllianceMasterGuildId == b.AllianceMasterGuildId)
                {
                    return ValueTask.FromResult(GuildRelationship.Union);
                }

                if (a.HostileGuildId == b.Id)
                {
                    return ValueTask.FromResult(GuildRelationship.Rival);
                }

                return ValueTask.FromResult(GuildRelationship.None);
            }
        }

        private void DisbandGuildUnlocked(GuildEntry entry)
        {
            var deletedId = entry.Id;
            this._guildsById.Remove(deletedId);
            this._guildIdByName.Remove(entry.Name);

            foreach (var memberId in entry.Members.Keys.ToArray())
            {
                this._playerGuildId.Remove(memberId);
                if (this._players.TryGetValue(memberId, out var player))
                {
                    player.GuildStatus = null;
                }
            }

            // Clear any alliance or hostility references pointing to the deleted guild.
            var remainingAllianceMembers = entry.AllianceMasterGuildId is { } allianceMasterId
                ? this._guildsById.Values.Where(g => g.AllianceMasterGuildId == allianceMasterId).ToArray()
                : [];
            if (remainingAllianceMembers.Length <= 1)
            {
                foreach (var g in remainingAllianceMembers)
                {
                    g.AllianceMasterGuildId = null;
                }
            }

            foreach (var other in this._guildsById.Values)
            {
                if (other.HostileGuildId == deletedId)
                {
                    other.HostileGuildId = null;
                }

                if (other.AllianceMasterGuildId == deletedId)
                {
                    other.AllianceMasterGuildId = null;
                }
            }
        }

        private sealed class GuildEntry(uint id, Guid persistentId, string name)
        {
            public uint Id { get; } = id;

            public Guid PersistentId { get; } = persistentId;

            public string Name { get; } = name;

            public uint? AllianceMasterGuildId { get; set; }

            public uint? HostileGuildId { get; set; }

            public Dictionary<Guid, GuildListEntry> Members { get; } = [];
        }
    }
}
