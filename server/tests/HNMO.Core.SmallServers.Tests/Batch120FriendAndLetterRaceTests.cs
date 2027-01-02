// <copyright file="Batch120FriendAndLetterRaceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.FriendServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Batch 120 — Honest concurrency and integrity tests executed directly against the real
/// <see cref="FriendServer"/> over a thread-safe backing store.
/// Covers simultaneous friend invitations, duplicate same-name requests and concurrent letter
/// delivery, deleting/leaving while invited or receiving letters, and a red-check for the
/// friend/letter integrity checker.
/// </summary>
[TestFixture]
internal sealed class Batch120FriendAndLetterRaceTests
{
    private const int RaceRounds = 10;
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Red-check: proves the friend/letter integrity checker throws <see cref="AssertionException"/>
    /// for duplicate accepted friendships, duplicate pending requests, asymmetric accepted friendships,
    /// and duplicate forwarded letters.
    /// </summary>
    [Test]
    public void FriendAndLetterIntegrityCheckerCatchesViolations()
    {
        // Valid baseline passes.
        var valid = new FriendLetterSnapshot(
            Rows:
            [
                new("Ann", "Ben", Accepted: true, RequestOpen: false),
                new("Ben", "Ann", Accepted: true, RequestOpen: false),
            ],
            DeliveredLetterIds: [Guid.NewGuid(), Guid.NewGuid()]);
        Assert.DoesNotThrow(() => AssertFriendAndLetterIntegrity(valid));

        // (a) Duplicate accepted friendship row.
        var duplicateAccepted = new FriendLetterSnapshot(
            Rows:
            [
                new("Ann", "Ben", Accepted: true, RequestOpen: false),
                new("Ann", "Ben", Accepted: true, RequestOpen: false),
                new("Ben", "Ann", Accepted: true, RequestOpen: false),
            ],
            DeliveredLetterIds: []);
        Assert.Throws<AssertionException>(() => AssertFriendAndLetterIntegrity(duplicateAccepted));

        // (b) Duplicate pending request row.
        var duplicatePending = new FriendLetterSnapshot(
            Rows:
            [
                new("Ann", "Ben", Accepted: false, RequestOpen: true),
                new("Ann", "Ben", Accepted: false, RequestOpen: true),
            ],
            DeliveredLetterIds: []);
        Assert.Throws<AssertionException>(() => AssertFriendAndLetterIntegrity(duplicatePending));

        // (c) Asymmetric accepted friendship (Ann->Ben accepted, Ben->Ann missing).
        var asymmetric = new FriendLetterSnapshot(
            Rows:
            [
                new("Ann", "Ben", Accepted: true, RequestOpen: false),
            ],
            DeliveredLetterIds: []);
        Assert.Throws<AssertionException>(() => AssertFriendAndLetterIntegrity(asymmetric));

        // (d) Duplicate letter delivery.
        var letterId = Guid.NewGuid();
        var duplicateLetter = new FriendLetterSnapshot(
            Rows: [],
            DeliveredLetterIds: [letterId, letterId]);
        Assert.Throws<AssertionException>(() => AssertFriendAndLetterIntegrity(duplicateLetter));
    }

    /// <summary>
    /// Races two simultaneous identical <see cref="FriendServer.FriendRequestAsync"/> calls behind a
    /// <see cref="Barrier"/>. Verifies exactly one returns <c>true</c> and no duplicate request row is created.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoSimultaneousFriendInvitationsOnlyOneCreatesRowAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var store = new ThreadSafeFriendStore();
            var server = store.CreateFriendServer();
            await server.PlayerEnteredGameAsync(1, store.EnsureCharacter("Ann"), "Ann").ConfigureAwait(false);
            await server.PlayerEnteredGameAsync(2, store.EnsureCharacter("Ben"), "Ben").ConfigureAwait(false);

            using var barrier = new Barrier(2);
            var first = false;
            var second = false;

            var taskA = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Barrier timed out for A.");
                first = await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });

            var taskB = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True, "Barrier timed out for B.");
                second = await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });

            await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

            var rows = store.SnapshotRows();
            Assert.Multiple(() =>
            {
                Assert.That(first ^ second, Is.True, "Exactly one simultaneous FriendRequestAsync call should create a row.");
                Assert.That(rows, Has.Count.EqualTo(1), "Exactly one pending request row must exist for (Ann, Ben).");
            });

            AssertFriendAndLetterIntegrity(store.CaptureSnapshot());
        }
    }

    /// <summary>
    /// Races duplicate same-name friend invitations alongside concurrently forwarding distinct
    /// letters behind a <see cref="Barrier"/>. Verifies no duplicate friend rows and no lost letters.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameNameFriendAddAndConcurrentLettersRemainConsistentAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var store = new ThreadSafeFriendStore();
            var server = store.CreateFriendServer();
            await server.PlayerEnteredGameAsync(1, store.EnsureCharacter("Ann"), "Ann").ConfigureAwait(false);
            await server.PlayerEnteredGameAsync(2, store.EnsureCharacter("Ben"), "Ben").ConfigureAwait(false);

            var letter1 = new LetterHeader { Id = Guid.NewGuid(), SenderName = "Ann", ReceiverName = "Ben", Subject = $"L1-{round}" };
            var letter2 = new LetterHeader { Id = Guid.NewGuid(), SenderName = "Ann", ReceiverName = "Ben", Subject = $"L2-{round}" };

            using var barrier = new Barrier(4);
            var reqA = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });
            var reqB = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });
            var send1 = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.ForwardLetterAsync(letter1).ConfigureAwait(false);
            });
            var send2 = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.ForwardLetterAsync(letter2).ConfigureAwait(false);
            });

            await Task.WhenAll(reqA, reqB, send1, send2).ConfigureAwait(false);

            var snapshot = store.CaptureSnapshot();
            Assert.Multiple(() =>
            {
                Assert.That(snapshot.Rows, Has.Count.EqualTo(1), "Duplicate same-name friend requests must collapse to 1 row.");
                Assert.That(snapshot.DeliveredLetterIds, Is.EquivalentTo(new[] { letter1.Id, letter2.Id }), "Both distinct letters must be delivered without loss.");
            });

            AssertFriendAndLetterIntegrity(snapshot);
        }
    }

    /// <summary>
    /// Races deleting a friend against inviting that same friend behind a <see cref="Barrier"/>.
    /// Verifies no unhandled exception and consistent friendship state.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteFriendWhileBeingInvitedIsConsistentAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var store = new ThreadSafeFriendStore();
            var server = store.CreateFriendServer();
            await server.PlayerEnteredGameAsync(1, store.EnsureCharacter("Ann"), "Ann").ConfigureAwait(false);
            await server.PlayerEnteredGameAsync(2, store.EnsureCharacter("Ben"), "Ben").ConfigureAwait(false);

            using var barrier = new Barrier(2);
            var inviteTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });

            var deleteTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.DeleteFriendAsync("Ann", "Ben").ConfigureAwait(false);
            });

            await Task.WhenAll(inviteTask, deleteTask).ConfigureAwait(false);

            var snapshot = store.CaptureSnapshot();
            Assert.That(snapshot.Rows.Count, Is.LessThanOrEqualTo(1), "At most one row should remain after invite vs delete.");
            AssertFriendAndLetterIntegrity(snapshot);
        }
    }

    /// <summary>
    /// Races leaving the game against receiving a friend invitation and a forwarded letter behind a
    /// <see cref="Barrier"/>. Verifies no unhandled exception and consistent friendship/letter state.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerLeavesWhileInvitedAndReceivingLetterIsConsistentAsync()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var store = new ThreadSafeFriendStore();
            var server = store.CreateFriendServer();
            await server.PlayerEnteredGameAsync(1, store.EnsureCharacter("Ann"), "Ann").ConfigureAwait(false);
            var benId = store.EnsureCharacter("Ben");
            await server.PlayerEnteredGameAsync(2, benId, "Ben").ConfigureAwait(false);

            var letter = new LetterHeader { Id = Guid.NewGuid(), SenderName = "Ann", ReceiverName = "Ben", Subject = $"Bye-{round}" };

            using var barrier = new Barrier(3);
            var inviteTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false);
            });
            var letterTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.ForwardLetterAsync(letter).ConfigureAwait(false);
            });
            var leaveTask = Task.Run(async () =>
            {
                Assert.That(barrier.SignalAndWait(GateTimeout), Is.True);
                await server.PlayerLeftGameAsync(benId, "Ben").ConfigureAwait(false);
            });

            await Task.WhenAll(inviteTask, letterTask, leaveTask).ConfigureAwait(false);

            var snapshot = store.CaptureSnapshot();
            Assert.Multiple(() =>
            {
                Assert.That(server.OnlineFriends.ContainsKey("Ben"), Is.False, "Ben must be removed from OnlineFriends after leaving.");
                Assert.That(snapshot.DeliveredLetterIds, Is.EquivalentTo(new[] { letter.Id }));
            });

            AssertFriendAndLetterIntegrity(snapshot);
        }
    }

    private static void AssertFriendAndLetterIntegrity(FriendLetterSnapshot snapshot)
    {
        var seenPairs = new HashSet<(string CharacterName, string FriendName)>();
        var acceptedPairs = new HashSet<(string CharacterName, string FriendName)>();

        foreach (var row in snapshot.Rows)
        {
            var pair = (row.CharacterName, row.FriendName);
            if (!seenPairs.Add(pair))
            {
                Assert.Fail($"Duplicate friend row detected for ({row.CharacterName}, {row.FriendName}).");
            }

            if (row.Accepted)
            {
                acceptedPairs.Add(pair);
            }
        }

        foreach (var (characterName, friendName) in acceptedPairs)
        {
            if (!acceptedPairs.Contains((friendName, characterName)))
            {
                Assert.Fail($"Asymmetric accepted friendship detected: ({characterName}, {friendName}) is accepted without matching reverse row.");
            }
        }

        var seenLetters = new HashSet<Guid>();
        foreach (var letterId in snapshot.DeliveredLetterIds)
        {
            if (!seenLetters.Add(letterId))
            {
                Assert.Fail($"Duplicate letter delivery detected for letter id {letterId}.");
            }
        }
    }

    private sealed record FriendRowSnapshot(string CharacterName, string FriendName, bool Accepted, bool RequestOpen);

    private sealed record FriendLetterSnapshot(IReadOnlyList<FriendRowSnapshot> Rows, IReadOnlyList<Guid> DeliveredLetterIds);

    private sealed class ThreadSafeFriendStore
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, Guid> _characterIds = new(StringComparer.Ordinal);
        private readonly List<FriendViewItem> _rows = [];
        private readonly ConcurrentQueue<Guid> _deliveredLetterIds = new();

        public Guid EnsureCharacter(string name)
        {
            lock (this._lock)
            {
                if (!this._characterIds.TryGetValue(name, out var id))
                {
                    id = Guid.NewGuid();
                    this._characterIds[name] = id;
                }

                return id;
            }
        }

        public FriendServer CreateFriendServer()
        {
            var notifierMock = new Mock<IFriendNotifier>();
            notifierMock
                .Setup(n => n.ForwardLetterAsync(It.IsAny<LetterHeader>()))
                .Callback<LetterHeader>(letter => this._deliveredLetterIds.Enqueue(letter.Id))
                .Returns(ValueTask.CompletedTask);
            notifierMock
                .Setup(n => n.FriendRequestAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .Returns(ValueTask.CompletedTask);
            notifierMock
                .Setup(n => n.FriendOnlineStateChangedAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .Returns(ValueTask.CompletedTask);
            notifierMock
                .Setup(n => n.InitializeMessengerAsync(It.IsAny<int>(), It.IsAny<MessengerInitializationData>()))
                .Returns(ValueTask.CompletedTask);

            var chatMock = new Mock<IChatServer>();
            var persistenceMock = new Mock<IPersistenceContextProvider>();
            persistenceMock.Setup(p => p.CreateNewFriendServerContext()).Returns(this.BuildContext);

            return new FriendServer(
                notifierMock.Object,
                chatMock.Object,
                persistenceMock.Object,
                NullLogger<FriendServer>.Instance);
        }

        public IReadOnlyList<FriendRowSnapshot> SnapshotRows()
        {
            lock (this._lock)
            {
                return [.. this._rows.Select(r => new FriendRowSnapshot(r.CharacterName, r.FriendName, r.Accepted, r.RequestOpen))];
            }
        }

        public FriendLetterSnapshot CaptureSnapshot()
        {
            return new FriendLetterSnapshot(this.SnapshotRows(), [.. this._deliveredLetterIds]);
        }

        private IFriendServerContext BuildContext()
        {
            var ctx = new Mock<IFriendServerContext>();
            ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            ctx.Setup(c => c.GetFriendByNamesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    lock (this._lock)
                    {
                        var match = this._rows.FirstOrDefault(r => r.CharacterName == charName && r.FriendName == friendName);
                        return ValueTask.FromResult<Friend?>(match);
                    }
                });
            ctx.Setup(c => c.CreateNewFriendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    lock (this._lock)
                    {
                        var item = new FriendViewItem
                        {
                            CharacterName = charName,
                            FriendName = friendName,
                            Id = Guid.NewGuid(),
                            CharacterId = this.EnsureCharacter(charName),
                            FriendId = this.EnsureCharacter(friendName),
                        };
                        this._rows.Add(item);
                        return ValueTask.FromResult<Friend>(item);
                    }
                });
            ctx.Setup(c => c.DeleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((charName, friendName, _) =>
                {
                    lock (this._lock)
                    {
                        this._rows.RemoveAll(r => r.CharacterName == charName && r.FriendName == friendName);
                    }
                })
                .Returns(ValueTask.CompletedTask);
            ctx.Setup(c => c.GetFriendsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    lock (this._lock)
                    {
                        IEnumerable<FriendViewItem> list = this._rows.Where(r => r.CharacterId == charId).ToArray();
                        return ValueTask.FromResult(list);
                    }
                });
            ctx.Setup(c => c.GetFriendNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    lock (this._lock)
                    {
                        IEnumerable<string> list = this._rows.Where(r => r.CharacterId == charId && r.Accepted).Select(r => r.FriendName).ToArray();
                        return ValueTask.FromResult(list);
                    }
                });
            ctx.Setup(c => c.GetOpenFriendRequesterNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((charId, _) =>
                {
                    lock (this._lock)
                    {
                        IEnumerable<string> list = this._rows.Where(r => r.FriendId == charId && r.RequestOpen).Select(r => r.CharacterName).ToArray();
                        return ValueTask.FromResult(list);
                    }
                });
            return ctx.Object;
        }
    }
}
