// <copyright file="Batch56FollowUp2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for Batch #56 Follow-up Track 2 (Items 5 and 6):
/// single-transaction alliance leave/disband and idempotent guild score persistence with unknown-outcome recovery.
/// </summary>
[TestFixture]
internal sealed class Batch56FollowUp2Tests
{
    /// <summary>
    /// Item 5: Disbanding a 3-guild alliance saves all affected guilds in one transaction;
    /// a failure leaves all 3 guilds intact in the alliance with zero events published.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_DisbandAllianceSavesAllGuildsInOneTransactionAsync()
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Master", "M1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        await harness.Sut.CreateGuildAsync("AllyA", "A1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        await harness.Sut.CreateGuildAsync("AllyB", "B1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);

        var masterId = await harness.Sut.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var allyAId = await harness.Sut.GetGuildIdByNameAsync("AllyA").ConfigureAwait(false);
        var allyBId = await harness.Sut.GetGuildIdByNameAsync("AllyB").ConfigureAwait(false);
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyAId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyBId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        var masterGuid = (await harness.Sut.GetPersistentGuildIdAsync(masterId).ConfigureAwait(false))!.Value;
        var allyAGuid = (await harness.Sut.GetPersistentGuildIdAsync(allyAId).ConfigureAwait(false))!.Value;
        var allyBGuid = (await harness.Sut.GetPersistentGuildIdAsync(allyBId).ConfigureAwait(false))!.Value;

        harness.EventTimeline.Clear();
        harness.SaveBatches.Clear();
        harness.FailNextSaveAsException = new TimeoutException("simulated DB failure during disband");

        var failed = await harness.Sut.DisbandAllianceAsync(masterId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(failed, Is.False);
            Assert.That(harness.SaveBatches, Has.Count.EqualTo(1));
            Assert.That(harness.SaveBatches[0], Is.EquivalentTo(new[] { masterGuid, allyAGuid, allyBGuid }));
            Assert.That(harness.GetCommittedAllianceMaster(masterGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.GetCommittedAllianceMaster(allyAGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.GetCommittedAllianceMaster(allyBGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.EventTimeline, Is.Empty);
        });

        Assert.That((await harness.Sut.GetAllianceGuildsAsync(masterId).ConfigureAwait(false)).Select(g => g.Id), Is.EquivalentTo(new[] { masterId, allyAId, allyBId }));

        harness.SaveBatches.Clear();
        var succeeded = await harness.Sut.DisbandAllianceAsync(masterId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(succeeded, Is.True);
            Assert.That(harness.SaveBatches, Has.Count.EqualTo(1));
            Assert.That(harness.SaveBatches[0], Is.EquivalentTo(new[] { masterGuid, allyAGuid, allyBGuid }));
            Assert.That(harness.GetCommittedAllianceMaster(masterGuid), Is.Null);
            Assert.That(harness.GetCommittedAllianceMaster(allyAGuid), Is.Null);
            Assert.That(harness.GetCommittedAllianceMaster(allyBGuid), Is.Null);
            Assert.That(harness.EventTimeline, Is.EqualTo(new[] { $"AllianceDisbanded({masterId}, {masterId})" }));
        });
    }

    /// <summary>
    /// Item 5: Removing the last ally of a 2-guild alliance clears both the ally and the master in one transaction;
    /// a failure leaves both guilds allied with zero disband events published.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_RemoveMemberThatDissolvesPairSavesBothInOneTransactionAsync()
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Master", "M1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        await harness.Sut.CreateGuildAsync("Ally", "A1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);

        var masterId = await harness.Sut.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var allyId = await harness.Sut.GetGuildIdByNameAsync("Ally").ConfigureAwait(false);
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        var masterGuid = (await harness.Sut.GetPersistentGuildIdAsync(masterId).ConfigureAwait(false))!.Value;
        var allyGuid = (await harness.Sut.GetPersistentGuildIdAsync(allyId).ConfigureAwait(false))!.Value;

        harness.EventTimeline.Clear();
        harness.SaveBatches.Clear();
        harness.FailNextSaveAsFalse = true;

        var failed = await harness.Sut.RemoveAllianceAsync(allyId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(failed, Is.False);
            Assert.That(harness.SaveBatches, Has.Count.EqualTo(1));
            Assert.That(harness.SaveBatches[0], Is.EquivalentTo(new[] { masterGuid, allyGuid }));
            Assert.That(harness.GetCommittedAllianceMaster(masterGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.GetCommittedAllianceMaster(allyGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.EventTimeline, Is.Empty);
        });

        harness.SaveBatches.Clear();
        var succeeded = await harness.Sut.RemoveAllianceAsync(allyId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(succeeded, Is.True);
            Assert.That(harness.SaveBatches, Has.Count.EqualTo(1));
            Assert.That(harness.SaveBatches[0], Is.EquivalentTo(new[] { masterGuid, allyGuid }));
            Assert.That(harness.GetCommittedAllianceMaster(masterGuid), Is.Null);
            Assert.That(harness.GetCommittedAllianceMaster(allyGuid), Is.Null);
            Assert.That(harness.EventTimeline, Is.EqualTo(new[] { $"AllianceDisbanded({masterId}, {allyId})", $"AllianceDisbanded({masterId}, {masterId})" }));
        });
    }

    /// <summary>
    /// Item 5: Removing one member from a 3-guild alliance saves in one transaction and preserves the remaining 2 allied guilds.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_RemoveOneMemberFromThreeGuildAlliancePreservesRemainingPairAsync()
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Master", "M1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        await harness.Sut.CreateGuildAsync("AllyA", "A1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        await harness.Sut.CreateGuildAsync("AllyB", "B1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);

        var masterId = await harness.Sut.GetGuildIdByNameAsync("Master").ConfigureAwait(false);
        var allyAId = await harness.Sut.GetGuildIdByNameAsync("AllyA").ConfigureAwait(false);
        var allyBId = await harness.Sut.GetGuildIdByNameAsync("AllyB").ConfigureAwait(false);
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyAId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await harness.Sut.CreateAllianceAsync(masterId, allyBId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        var masterGuid = (await harness.Sut.GetPersistentGuildIdAsync(masterId).ConfigureAwait(false))!.Value;
        var allyAGuid = (await harness.Sut.GetPersistentGuildIdAsync(allyAId).ConfigureAwait(false))!.Value;
        var allyBGuid = (await harness.Sut.GetPersistentGuildIdAsync(allyBId).ConfigureAwait(false))!.Value;

        harness.SaveBatches.Clear();
        Assert.That(await harness.Sut.RemoveAllianceAsync(allyAId).ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(harness.SaveBatches, Has.Count.EqualTo(1));
            Assert.That(harness.SaveBatches[0], Is.EquivalentTo(new[] { allyAGuid }));
            Assert.That(harness.GetCommittedAllianceMaster(allyAGuid), Is.Null);
            Assert.That(harness.GetCommittedAllianceMaster(masterGuid), Is.EqualTo(masterGuid));
            Assert.That(harness.GetCommittedAllianceMaster(allyBGuid), Is.EqualTo(masterGuid));
        });
    }

    /// <summary>
    /// Item 6: Retrying an already-applied operation identifier does not double-count the guild score.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_IdempotentScoreIgnoresDuplicateOperationIdAsync()
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Titans", "T1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Titans").ConfigureAwait(false);
        var guildGuid = (await harness.Sut.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false))!.Value;
        var operationId = Guid.NewGuid();

        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);
        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);

        Assert.That(harness.GetCommittedScore(guildGuid), Is.EqualTo(1));
    }

    /// <summary>
    /// Item 6: When a score save commits and then throws an unknown-outcome exception, GuildServer confirms via reload,
    /// marks the operation applied, and ignores a subsequent retry with the same operation ID.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_IdempotentScoreConfirmsCommittedSaveAfterExceptionWithoutDoubleCountAsync()
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Titans", "T1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Titans").ConfigureAwait(false);
        var guildGuid = (await harness.Sut.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false))!.Value;
        var operationId = Guid.NewGuid();

        harness.CommitThenThrowException = new TimeoutException("lost commit acknowledgement");
        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);
        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);

        Assert.That(harness.GetCommittedScore(guildGuid), Is.EqualTo(1));
    }

    /// <summary>
    /// Item 6: When a score save fails definitively (false return or pre-commit exception), the operation is not marked applied,
    /// an exception is surfaced so the caller keeps retrying, and a later retry applies the score exactly once.
    /// </summary>
    /// <param name="throwBeforeCommit">True to throw before commit; false to return false from SaveChangesAsync.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Item6_IdempotentScoreThrowsOnUncommittedFailureAndRetrySucceedsOnceAsync(bool throwBeforeCommit)
    {
        var harness = new TransactionalGuildHarness();
        await harness.Sut.CreateGuildAsync("Titans", "T1", Guid.NewGuid(), new byte[32], 1).ConfigureAwait(false);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Titans").ConfigureAwait(false);
        var guildGuid = (await harness.Sut.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false))!.Value;
        var operationId = Guid.NewGuid();

        if (throwBeforeCommit)
        {
            harness.FailNextSaveAsException = new InvalidOperationException("pre-commit DB error");
        }
        else
        {
            harness.FailNextSaveAsFalse = true;
        }

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false));
        Assert.That(harness.GetCommittedScore(guildGuid), Is.Zero);

        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);
        await harness.Sut.IncreaseGuildScoreAsync(guildId, 1, operationId).ConfigureAwait(false);

        Assert.That(harness.GetCommittedScore(guildGuid), Is.EqualTo(1));
    }

    /// <summary>
    /// Row-isolated transactional stand-in for <see cref="IGuildServerContext"/> that clones committed guild rows per context
    /// and commits all mutations of a context atomically on <see cref="IGuildServerContext.SaveChangesAsync"/>.
    /// </summary>
    private sealed class TransactionalGuildHarness
    {
        private readonly Dictionary<Guid, GuildRow> _committedGuilds = [];
        private readonly Dictionary<Guid, MemberRow> _committedMembers = [];
        private readonly Dictionary<Guid, string> _names = [];

        public TransactionalGuildHarness()
        {
            var publisher = new RecordingPublisher(this.EventTimeline);
            var provider = new FactoryProvider(this.CreateContext);
            this.Sut = new GuildServer(publisher, provider, NullLogger<GuildServer>.Instance);
        }

        public GuildServer Sut { get; }

        public List<string> EventTimeline { get; } = [];

        public List<Guid[]> SaveBatches { get; } = [];

        public bool FailNextSaveAsFalse { get; set; }

        public Exception? FailNextSaveAsException { get; set; }

        public Exception? CommitThenThrowException { get; set; }

        public Guid? GetCommittedAllianceMaster(Guid guildId)
            => this._committedGuilds.TryGetValue(guildId, out var row) ? row.AllianceGuildId : null;

        public int GetCommittedScore(Guid guildId)
            => this._committedGuilds.TryGetValue(guildId, out var row) ? row.Score : 0;

        private IGuildServerContext CreateContext() => new TransactionalGuildContext(this);

        private sealed class GuildRow
        {
            public Guid Id { get; init; }

            public string? Name { get; set; }

            public byte[]? Logo { get; set; }

            public int Score { get; set; }

            public string? Notice { get; set; }

            public Guid? AllianceGuildId { get; set; }

            public Guid? HostilityId { get; set; }
        }

        private sealed class MemberRow
        {
            public Guid Id { get; init; }

            public Guid GuildId { get; set; }

            public GuildPosition Status { get; set; }
        }

        private sealed class FactoryProvider(Func<IGuildServerContext> createGuild) : IPersistenceContextProvider
        {
            public IRepositoryProvider RepositoryProvider => throw new NotSupportedException();

            public IGuildServerContext CreateNewGuildContext() => createGuild();

            public IContext CreateNewContext() => throw new NotSupportedException();

            public IContext CreateNewContext(DataModel.Configuration.GameConfiguration gameConfiguration) => throw new NotSupportedException();

            public IContext CreateNewTradeContext() => throw new NotSupportedException();

            public IPlayerContext CreateNewPlayerContext(DataModel.Configuration.GameConfiguration gameConfiguration) => throw new NotSupportedException();

            public IFriendServerContext CreateNewFriendServerContext() => throw new NotSupportedException();

            public IConfigurationContext CreateNewConfigurationContext() => throw new NotSupportedException();

            public IContext CreateNewTypedContext(Type editType, bool useCache, DataModel.Configuration.GameConfiguration? gameConfiguration = null) => throw new NotSupportedException();
        }

        private sealed class RecordingPublisher(List<string> timeline) : IGuildChangePublisher
        {
            public ValueTask GuildPlayerKickedAsync(string playerName) => default;

            public ValueTask GuildDeletedAsync(uint guildId)
            {
                timeline.Add($"GuildDeleted({guildId})");
                return default;
            }

            public ValueTask AssignGuildToPlayerAsync(byte serverId, string characterName, GuildMemberStatus status) => default;

            public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId)
            {
                timeline.Add($"AllianceCreated({masterGuildId}, {memberGuildId})");
                return default;
            }

            public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId)
            {
                timeline.Add($"AllianceDisbanded({masterGuildId}, {memberGuildId})");
                return default;
            }

            public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => default;
        }

        private sealed class TransactionalGuildContext(TransactionalGuildHarness owner) : IGuildServerContext
        {
            private readonly Dictionary<Guid, TestableGuild> _trackedGuilds = [];
            private readonly Dictionary<Guid, TestableGuildMember> _trackedMembers = [];
            private readonly HashSet<Guid> _newGuildIds = [];
            private readonly HashSet<Guid> _deletedGuildIds = [];

            public bool HasChanges => this._trackedGuilds.Count > 0 || this._trackedMembers.Count > 0;

            public T CreateNew<T>(params object?[] args)
                where T : class
                => (T)this.CreateNew(typeof(T), args);

            public object CreateNew(Type type, params object?[] args)
            {
                if (type == typeof(DataModel.Entities.Guild))
                {
                    var guild = new TestableGuild();
                    this._trackedGuilds[guild.Id] = guild;
                    this._newGuildIds.Add(guild.Id);
                    return guild;
                }

                if (type == typeof(DataModel.Entities.GuildMember))
                {
                    var id = args is { Length: > 0 } && args[0] is Guid g ? g : Guid.NewGuid();
                    var member = new TestableGuildMember(id);
                    this._trackedMembers[id] = member;
                    return member;
                }

                throw new NotSupportedException(type.Name);
            }

            public object CreateNewWithId(Type type, Guid id) => throw new NotSupportedException();

            public void Attach(object item) => throw new NotSupportedException();

            public bool Detach(object item) => false;

            public IDisposable SuspendChangeNotifications() => DummyDisposable.Instance;

            public bool IsSupporting(Type type) => type == typeof(DataModel.Entities.Guild) || type == typeof(DataModel.Entities.GuildMember);

            public ValueTask<bool> DeleteAsync<T>(T obj)
                where T : class
            {
                if (obj is DataModel.Entities.Guild g)
                {
                    this._deletedGuildIds.Add(g.Id);
                    return ValueTask.FromResult(true);
                }

                return ValueTask.FromResult(false);
            }

            public async ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
                where T : class
                => (T?)await this.GetByIdAsync(id, typeof(T), cancellationToken).ConfigureAwait(false);

            public ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default)
            {
                if (type == typeof(DataModel.Entities.Guild))
                {
                    return ValueTask.FromResult<object?>(this.LoadGuild(id));
                }

                if (type == typeof(DataModel.Entities.GuildMember))
                {
                    if (this._trackedMembers.TryGetValue(id, out var existing))
                    {
                        return ValueTask.FromResult<object?>(existing);
                    }

                    if (!owner._committedMembers.TryGetValue(id, out var row))
                    {
                        return ValueTask.FromResult<object?>(null);
                    }

                    var member = new TestableGuildMember(row.Id) { GuildId = row.GuildId, Status = row.Status };
                    this._trackedMembers[id] = member;
                    return ValueTask.FromResult<object?>(member);
                }

                return ValueTask.FromResult<object?>(null);
            }

            public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
                where T : class
                => throw new NotSupportedException();

            public ValueTask<System.Collections.IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                var changedGuildIds = this.CollectChangedGuildIds();
                owner.SaveBatches.Add(changedGuildIds);

                if (owner.FailNextSaveAsException is { } ex)
                {
                    owner.FailNextSaveAsException = null;
                    throw ex;
                }

                if (owner.FailNextSaveAsFalse)
                {
                    owner.FailNextSaveAsFalse = false;
                    return ValueTask.FromResult(false);
                }

                this.CommitToOwner();

                if (owner.CommitThenThrowException is { } postCommitEx)
                {
                    owner.CommitThenThrowException = null;
                    throw postCommitEx;
                }

                return ValueTask.FromResult(true);
            }

            public ValueTask<bool> GuildWithNameExistsAsync(string guildName, CancellationToken cancellationToken = default)
                => ValueTask.FromResult(owner._committedGuilds.Values.Any(g => string.Equals(g.Name, guildName, StringComparison.OrdinalIgnoreCase)));

            public ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName, CancellationToken cancellationToken = default)
                => ValueTask.FromResult(owner._committedGuilds.Values.FirstOrDefault(g => string.Equals(g.Name, guildName, StringComparison.OrdinalIgnoreCase))?.Id);

            public ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
                => ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(
                    owner._committedGuilds.Values
                        .Where(g => guildIds.Contains(g.Id) && g.Name is not null)
                        .ToDictionary(g => g.Id, g => g.Name!));

            public ValueTask<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(Guid guildId, CancellationToken cancellationToken = default)
                => ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(owner._names);

            public ValueTask<IReadOnlyDictionary<Guid, string>> GetGuildMasterNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<GuildMembership?> GetGuildMembershipAsync(string characterName, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<IEnumerable<DataModel.Entities.Guild>> GetAlliancesAsync(Guid allianceMasterId, CancellationToken cancellationToken = default)
            {
                var ids = owner._committedGuilds.Values
                    .Where(g => g.AllianceGuildId == allianceMasterId)
                    .Select(g => g.Id)
                    .ToList();
                var result = new List<DataModel.Entities.Guild>(ids.Count);
                foreach (var id in ids)
                {
                    if (this.LoadGuild(id) is { } loaded)
                    {
                        result.Add(loaded);
                    }
                }

                return ValueTask.FromResult<IEnumerable<DataModel.Entities.Guild>>(result);
            }

            public ValueTask<IEnumerable<DataModel.Entities.Guild>> GetGuildsOrderedByNameAsync(int skip, int count, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<IEnumerable<DataModel.Entities.Guild>> SearchGuildsAsync(string text, int skip, int count, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<IReadOnlyCollection<Guid>> GetAllianceMasterIdsAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<int> CountGuildsAsync(string text, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public ValueTask<GuildStatistics> GetGuildStatisticsAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public void Dispose()
            {
            }

            private TestableGuild? LoadGuild(Guid id)
            {
                if (this._trackedGuilds.TryGetValue(id, out var existing))
                {
                    return existing;
                }

                if (!owner._committedGuilds.TryGetValue(id, out var row))
                {
                    return null;
                }

                var clone = new TestableGuild
                {
                    Id = row.Id,
                    Name = row.Name,
                    Logo = row.Logo,
                    Score = row.Score,
                    Notice = row.Notice,
                };
                this._trackedGuilds[id] = clone;

                foreach (var memberRow in owner._committedMembers.Values.Where(m => m.GuildId == id))
                {
                    var member = new TestableGuildMember(memberRow.Id) { GuildId = memberRow.GuildId, Status = memberRow.Status };
                    this._trackedMembers[member.Id] = member;
                    clone.Members.Add(member);
                }

                if (row.AllianceGuildId is { } allianceId)
                {
                    clone.AllianceGuild = allianceId == id ? clone : this.LoadGuild(allianceId);
                }

                if (row.HostilityId is { } hostilityId)
                {
                    clone.Hostility = this.LoadGuild(hostilityId);
                }

                return clone;
            }

            private Guid[] CollectChangedGuildIds()
            {
                var changed = new List<Guid>();
                foreach (var (id, guild) in this._trackedGuilds)
                {
                    if (this._newGuildIds.Contains(id) || this._deletedGuildIds.Contains(id))
                    {
                        changed.Add(id);
                        continue;
                    }

                    if (!owner._committedGuilds.TryGetValue(id, out var row))
                    {
                        changed.Add(id);
                        continue;
                    }

                    var allianceId = (guild.AllianceGuild as DataModel.Entities.Guild)?.Id;
                    var hostilityId = (guild.Hostility as DataModel.Entities.Guild)?.Id;
                    if (row.Score != guild.Score || row.AllianceGuildId != allianceId || row.HostilityId != hostilityId || row.Notice != guild.Notice)
                    {
                        changed.Add(id);
                    }
                }

                return [.. changed];
            }

            private void CommitToOwner()
            {
                foreach (var id in this._deletedGuildIds)
                {
                    owner._committedGuilds.Remove(id);
                }

                foreach (var (id, guild) in this._trackedGuilds)
                {
                    if (this._deletedGuildIds.Contains(id))
                    {
                        continue;
                    }

                    owner._committedGuilds[id] = new GuildRow
                    {
                        Id = id,
                        Name = guild.Name,
                        Logo = guild.Logo,
                        Score = guild.Score,
                        Notice = guild.Notice,
                        AllianceGuildId = (guild.AllianceGuild as DataModel.Entities.Guild)?.Id,
                        HostilityId = (guild.Hostility as DataModel.Entities.Guild)?.Id,
                    };
                }

                foreach (var (id, member) in this._trackedMembers)
                {
                    owner._committedMembers[id] = new MemberRow
                    {
                        Id = id,
                        GuildId = member.GuildId,
                        Status = member.Status,
                    };
                }

                this._newGuildIds.Clear();
                this._deletedGuildIds.Clear();
            }

            private sealed class DummyDisposable : IDisposable
            {
                public static readonly DummyDisposable Instance = new();

                public void Dispose()
                {
                }
            }
        }
    }
}
