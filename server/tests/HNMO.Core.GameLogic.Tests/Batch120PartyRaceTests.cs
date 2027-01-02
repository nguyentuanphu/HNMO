// <copyright file="Batch120PartyRaceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Tests.Players;
using Party = HNMO.GameLogic.Party;

/// <summary>
/// Batch 120 — Honest concurrency and integrity tests for the real <see cref="PartyManager"/>,
/// <see cref="Party"/>, <see cref="PartyRequestAction"/>, and <see cref="PartyResponseAction"/>.
/// Covers concurrent invitations to the same target, leaving/disconnecting while being invited,
/// same-leader double-invite / concurrent create-party races, and a red-check for the party
/// integrity checker.
/// </summary>
[TestFixture]
internal sealed class Batch120PartyRaceTests
{
    private const int RaceRounds = 10;
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Red-check: proves the party integrity checker throws <see cref="AssertionException"/> when
    /// a player appears in two parties, a party contains a ghost member whose <see cref="Player.Party"/>
    /// disagrees, an orphaned closed party still holds members or is referenced by a player, or a party
    /// contains duplicate member entries.
    /// </summary>
    [Test]
    public void PartyIntegrityCheckerCatchesViolations()
    {
        const ushort p1 = 1;
        const ushort p2 = 2;
        var partyA = Guid.NewGuid();
        var partyB = Guid.NewGuid();

        // Valid baseline passes.
        var valid = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: false, Members: [new(p1, IsOfflinePlaceholder: false, partyA), new(p2, IsOfflinePlaceholder: false, partyA)]),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
                [p2] = partyA,
            });
        Assert.DoesNotThrow(() => AssertPartyIntegrity(valid));

        // (a) Player appears in two parties simultaneously.
        var duplicatedAcrossParties = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: false, Members: [new(p1, IsOfflinePlaceholder: false, partyA)]),
                new PartyRecordSnapshot(partyB, IsClosed: false, Members: [new(p1, IsOfflinePlaceholder: false, partyB)]),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
            });
        Assert.Throws<AssertionException>(() => AssertPartyIntegrity(duplicatedAcrossParties));

        // (b) Ghost member: party lists live player p2, but p2's Party pointer is null.
        var ghostMember = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: false, Members: [new(p1, IsOfflinePlaceholder: false, partyA), new(p2, IsOfflinePlaceholder: false, null)]),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
                [p2] = null,
            });
        Assert.Throws<AssertionException>(() => AssertPartyIntegrity(ghostMember));

        // (c) Orphaned closed party: closed party still retains members.
        var orphanedClosedWithMembers = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: true, Members: [new(p1, IsOfflinePlaceholder: false, partyA)]),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
            });
        Assert.Throws<AssertionException>(() => AssertPartyIntegrity(orphanedClosedWithMembers));

        // (d) Orphaned closed party: player still points to a closed party.
        var playerPointsToClosed = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: true, Members: []),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
            });
        Assert.Throws<AssertionException>(() => AssertPartyIntegrity(playerPointsToClosed));

        // (e) Duplicate member entry within the same party.
        var duplicateInSameParty = new PartySnapshot(
            Parties:
            [
                new PartyRecordSnapshot(partyA, IsClosed: false, Members: [new(p1, IsOfflinePlaceholder: false, partyA), new(p1, IsOfflinePlaceholder: false, partyA)]),
            ],
            PlayerParties: new Dictionary<ushort, Guid?>
            {
                [p1] = partyA,
            });
        Assert.Throws<AssertionException>(() => AssertPartyIntegrity(duplicateInSameParty));
    }

    /// <summary>
    /// Two party leaders invite the same target player simultaneously behind a <see cref="Barrier"/>.
    /// Verifies the target ends up in at most one party, never duplicated across both parties.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoLeadersInviteSameTargetAtOnceOnlyOneWinsAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var world = new PlayerWorld();
            var players = new List<Player>();
            try
            {
                var leaderA = await EnterPlayerAsync(world, players, $"LA{round}").ConfigureAwait(false);
                var mateA = await EnterPlayerAsync(world, players, $"MA{round}").ConfigureAwait(false);
                var leaderB = await EnterPlayerAsync(world, players, $"LB{round}").ConfigureAwait(false);
                var mateB = await EnterPlayerAsync(world, players, $"MB{round}").ConfigureAwait(false);
                var target = await EnterPlayerAsync(world, players, $"TG{round}").ConfigureAwait(false);

                var partyA = world.PartyManager.CreateParty(leaderA, mateA);
                var partyB = world.PartyManager.CreateParty(leaderB, mateB);
                Assert.That(partyA, Is.Not.Null);
                Assert.That(partyB, Is.Not.Null);

                using var barrier = new Barrier(2);
                var addA = false;
                var addB = false;

                var taskA = Task.Run(() =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Barrier timed out for leader A.");
                    addA = partyA!.Add(target);
                });

                var taskB = Task.Run(() =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Barrier timed out for leader B.");
                    addB = partyB!.Add(target);
                });

                await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(addA && addB, Is.False, "Both parties must never add the same target.");
                    Assert.That(addA || addB, Is.True, "Exactly one party add should succeed.");
                    Assert.That(partyA!.PartyList.Count + partyB!.PartyList.Count, Is.EqualTo(5), "Total members must be 4 + 1 target.");
                    Assert.That(target.Party, Is.SameAs(addA ? partyA : partyB));
                });

                AssertPartyIntegrity(CaptureSnapshot([partyA!, partyB!], players));
            }
            finally
            {
                await DisposeAllAsync(players).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Two party leaders send a <see cref="PartyRequestAction"/> to the same target player simultaneously
    /// behind a <see cref="Barrier"/>, then the target accepts. Verifies the target enters at most one party.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoLeadersSendPartyRequestAtOnceOnlyOneWinsAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var world = new PlayerWorld();
            var players = new List<Player>();
            try
            {
                var leaderA = await EnterPlayerAsync(world, players, $"RA{round}").ConfigureAwait(false);
                var mateA = await EnterPlayerAsync(world, players, $"NA{round}").ConfigureAwait(false);
                var leaderB = await EnterPlayerAsync(world, players, $"RB{round}").ConfigureAwait(false);
                var mateB = await EnterPlayerAsync(world, players, $"NB{round}").ConfigureAwait(false);
                var target = await EnterPlayerAsync(world, players, $"QT{round}").ConfigureAwait(false);

                var partyA = world.PartyManager.CreateParty(leaderA, mateA)!;
                var partyB = world.PartyManager.CreateParty(leaderB, mateB)!;

                using var barrier = new Barrier(2);
                var taskA = Task.Run(async () =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Request barrier timed out for A.");
                    await new PartyRequestAction().HandlePartyRequestAsync(leaderA, target).ConfigureAwait(false);
                });

                var taskB = Task.Run(async () =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Request barrier timed out for B.");
                    await new PartyRequestAction().HandlePartyRequestAsync(leaderB, target).ConfigureAwait(false);
                });

                await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
                await new PartyResponseAction().HandleResponseAsync(target, accepted: true).ConfigureAwait(false);

                var inA = partyA.PartyList.Contains(target);
                var inB = partyB.PartyList.Contains(target);

                Assert.Multiple(() =>
                {
                    Assert.That(inA && inB, Is.False, "Target must never appear in both parties.");
                    Assert.That(target.LastPartyRequester, Is.Null, "Pending requester must be cleared after response.");
                });

                AssertPartyIntegrity(CaptureSnapshot([partyA, partyB], players));
            }
            finally
            {
                await DisposeAllAsync(players).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Races inviting/adding a target player to a party against the target leaving the game or disconnecting
    /// behind a <see cref="Barrier"/>. Verifies party membership matches live player state with no ghost
    /// live member and no orphaned closed party.
    /// </summary>
    /// <param name="disconnect">When <c>true</c>, disposes (disconnects) the target; otherwise removes it to character selection.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TargetLeavesOrDisconnectsWhileBeingInvitedIsConsistentAsync(bool disconnect)
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var world = new PlayerWorld();
            var players = new List<Player>();
            try
            {
                var leader = await EnterPlayerAsync(world, players, $"LV{round}").ConfigureAwait(false);
                var mate = await EnterPlayerAsync(world, players, $"MV{round}").ConfigureAwait(false);
                var target = await EnterPlayerAsync(world, players, $"TV{round}").ConfigureAwait(false);

                var party = world.PartyManager.CreateParty(leader, mate)!;

                using var barrier = new Barrier(2);
                var inviteTask = Task.Run(() =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Invite barrier timed out.");
                    party.Add(target);
                });

                var leaveTask = Task.Run(async () =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Leave barrier timed out.");
                    if (disconnect)
                    {
                        await target.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        await target.RemoveFromGameAsync().ConfigureAwait(false);
                    }
                });

                await Task.WhenAll(inviteTask, leaveTask).ConfigureAwait(false);

                // If the target left to character selection, it must not remain in the party or point to one.
                if (!disconnect)
                {
                    Assert.Multiple(() =>
                    {
                        Assert.That(target.Party, Is.Null, "A player who returned to character selection must have Party == null.");
                        Assert.That(party.PartyList.Contains(target), Is.False, "A player who returned to character selection must not remain in PartyList.");
                    });
                }
                else
                {
                    // If disconnected, the live Player instance itself must not remain as a connected member pointing elsewhere.
                    Assert.That(target.Party, Is.Null, "A disconnected player must have Party == null.");
                    Assert.That(party.PartyList.Contains(target), Is.False, "A disconnected Player object must not remain directly in PartyList.");
                }

                AssertPartyIntegrity(CaptureSnapshot([party], players));
            }
            finally
            {
                await DisposeAllAsync(players).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Races two concurrent <see cref="PartyManager.CreateParty"/> calls for the same leader and target
    /// behind a <see cref="Barrier"/>. Verifies at most one party is created with no duplicate member entries.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameLeaderConcurrentCreatePartyRaceProducesSinglePartyAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var world = new PlayerWorld();
            var players = new List<Player>();
            try
            {
                var leader = await EnterPlayerAsync(world, players, $"CL{round}").ConfigureAwait(false);
                var target = await EnterPlayerAsync(world, players, $"CT{round}").ConfigureAwait(false);

                using var barrier = new Barrier(2);
                Party? first = null;
                Party? second = null;

                var taskA = Task.Run(() =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Create barrier timed out for A.");
                    first = world.PartyManager.CreateParty(leader, target);
                });

                var taskB = Task.Run(() =>
                {
                    Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Create barrier timed out for B.");
                    second = world.PartyManager.CreateParty(leader, target);
                });

                await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

                var created = new[] { first, second }.Where(p => p is not null).Cast<Party>().ToArray();
                Assert.Multiple(() =>
                {
                    Assert.That(created, Has.Length.EqualTo(1), "Exactly one concurrent CreateParty call should succeed.");
                    Assert.That(leader.Party, Is.SameAs(created[0]));
                    Assert.That(target.Party, Is.SameAs(created[0]));
                    Assert.That(created[0].PartyList, Is.EquivalentTo(new[] { leader, target }));
                });

                AssertPartyIntegrity(CaptureSnapshot(created, players));
            }
            finally
            {
                await DisposeAllAsync(players).ConfigureAwait(false);
            }
        }
    }

    private static async Task<Player> EnterPlayerAsync(PlayerWorld world, List<Player> players, string name)
    {
        var character = world.Character();
        character.Name = name;
        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        players.Add(player);
        return player;
    }

    private static async Task DisposeAllAsync(List<Player> players)
    {
        foreach (var player in players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static PartySnapshot CaptureSnapshot(IEnumerable<Party> parties, IReadOnlyList<Player> players)
    {
        var partySnapshots = parties
            .Distinct()
            .Select(p => new PartyRecordSnapshot(
                p.PartyId,
                p.IsClosed,
                [.. p.PartyList.Select(m => m is Player pl
                    ? new PartyMemberSnapshot(pl.Id, IsOfflinePlaceholder: false, pl.Party?.PartyId)
                    : new PartyMemberSnapshot(m.Id, IsOfflinePlaceholder: true, null))]))
            .ToArray();

        var playerParties = players.ToDictionary(p => p.Id, p => p.Party?.PartyId);
        return new PartySnapshot(partySnapshots, playerParties);
    }

    private static void AssertPartyIntegrity(PartySnapshot snapshot)
    {
        var partyMap = snapshot.Parties.ToDictionary(p => p.PartyId);
        var seenLivePlayers = new Dictionary<ushort, Guid>();

        foreach (var party in snapshot.Parties)
        {
            if (party.IsClosed && party.Members.Count > 0)
            {
                Assert.Fail($"Orphaned closed party {party.PartyId} still retains {party.Members.Count} member(s).");
            }

            var memberIdsInParty = new HashSet<ushort>();
            foreach (var member in party.Members)
            {
                if (!memberIdsInParty.Add(member.MemberId))
                {
                    Assert.Fail($"Duplicate member {member.MemberId} detected inside party {party.PartyId}.");
                }

                if (member.IsOfflinePlaceholder)
                {
                    continue;
                }

                if (seenLivePlayers.TryGetValue(member.MemberId, out var otherPartyId))
                {
                    Assert.Fail($"Live player {member.MemberId} appears in both party {otherPartyId} and party {party.PartyId}.");
                }

                seenLivePlayers[member.MemberId] = party.PartyId;

                if (member.PlayerReportedPartyId != party.PartyId)
                {
                    Assert.Fail($"Ghost member {member.MemberId} in party {party.PartyId}: player reports party {member.PlayerReportedPartyId}.");
                }
            }
        }

        foreach (var (playerId, reportedPartyId) in snapshot.PlayerParties)
        {
            if (reportedPartyId is null)
            {
                continue;
            }

            if (!partyMap.TryGetValue(reportedPartyId.Value, out var party))
            {
                Assert.Fail($"Player {playerId} points to missing party {reportedPartyId.Value}.");
            }

            if (party!.IsClosed)
            {
                Assert.Fail($"Player {playerId} points to closed party {reportedPartyId.Value}.");
            }

            if (!party.Members.Any(m => !m.IsOfflinePlaceholder && m.MemberId == playerId))
            {
                Assert.Fail($"Player {playerId} points to party {reportedPartyId.Value}, but is missing from its live member list.");
            }
        }
    }

    private sealed record PartyMemberSnapshot(ushort MemberId, bool IsOfflinePlaceholder, Guid? PlayerReportedPartyId);

    private sealed record PartyRecordSnapshot(Guid PartyId, bool IsClosed, IReadOnlyList<PartyMemberSnapshot> Members);

    private sealed record PartySnapshot(IReadOnlyList<PartyRecordSnapshot> Parties, IReadOnlyDictionary<ushort, Guid?> PlayerParties);
}
