// <copyright file="Batch56GuildAtomicTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Deterministic regression tests for Batch #56 Track A Group 1 Points 1 and 2 (atomic alliance/guild removal and role/promotion rollback).</summary>
[TestFixture]
internal sealed class Batch56GuildAtomicTests
{
    /// <summary>
    /// Point 1: Removing an alliance master guild's master rolls back the cleared alliance links when guild deletion fails to save,
    /// leaving both the guild and the alliance intact with zero disband/delete events published.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point1_KickMasterInAllianceRollsBackAllianceWhenGuildDeleteFailsAsync()
    {
        var harness = new AtomicGuildHarness();
        var masterId = Guid.NewGuid();
        var allyMasterId = Guid.NewGuid();
        Assert.That(await harness.Sut.CreateGuildAsync("Alpha", "MasterA", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        Assert.That(await harness.Sut.CreateGuildAsync("Beta", "MasterB", allyMasterId, new byte[32], 1).ConfigureAwait(false), Is.True);

        var alphaId = await harness.Sut.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var betaId = await harness.Sut.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        Assert.That(await harness.Sut.CreateAllianceAsync(alphaId, betaId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        harness.EventTimeline.Clear();
        harness.FailNextDeleteSave = true;

        await harness.Sut.KickMemberAsync(alphaId, "MasterA").ConfigureAwait(false);

        var alliance = await harness.Sut.GetAllianceGuildsAsync(alphaId).ConfigureAwait(false);
        var alphaAfter = await harness.Sut.GetGuildAsync(alphaId).ConfigureAwait(false);
        var betaAfter = await harness.Sut.GetGuildAsync(betaId).ConfigureAwait(false);
        var isAlphaMaster = await harness.Sut.IsAllianceMasterAsync(alphaId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(alphaAfter, Is.Not.Null);
            Assert.That(betaAfter, Is.Not.Null);
            Assert.That(alliance.Select(x => x.Id), Is.EquivalentTo(new[] { alphaId, betaId }));
            Assert.That(isAlphaMaster, Is.True);
            Assert.That(harness.EventTimeline, Is.Empty);
        });
    }

    /// <summary>
    /// Point 1: If clearing alliance links fails before deleting the guild master's guild, neither the guild nor the alliance changes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point1_KickMasterInAllianceAbortsWhenAllianceClearFailsAsync()
    {
        var harness = new AtomicGuildHarness();
        var masterId = Guid.NewGuid();
        var allyMasterId = Guid.NewGuid();
        Assert.That(await harness.Sut.CreateGuildAsync("Alpha", "MasterA", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        Assert.That(await harness.Sut.CreateGuildAsync("Beta", "MasterB", allyMasterId, new byte[32], 1).ConfigureAwait(false), Is.True);

        var alphaId = await harness.Sut.GetGuildIdByNameAsync("Alpha").ConfigureAwait(false);
        var betaId = await harness.Sut.GetGuildIdByNameAsync("Beta").ConfigureAwait(false);
        Assert.That(await harness.Sut.CreateAllianceAsync(alphaId, betaId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));

        harness.EventTimeline.Clear();
        harness.FailAllianceClearSaveCount = 1;

        await harness.Sut.KickMemberAsync(alphaId, "MasterA").ConfigureAwait(false);

        var alliance = await harness.Sut.GetAllianceGuildsAsync(alphaId).ConfigureAwait(false);
        var alphaAfter = await harness.Sut.GetGuildAsync(alphaId).ConfigureAwait(false);
        var isAlphaMaster = await harness.Sut.IsAllianceMasterAsync(alphaId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(alphaAfter, Is.Not.Null);
            Assert.That(alliance.Select(x => x.Id), Is.EquivalentTo(new[] { alphaId, betaId }));
            Assert.That(isAlphaMaster, Is.True);
            Assert.That(harness.EventTimeline, Is.Empty);
        });
    }

    /// <summary>
    /// Point 2: A failed role change or failed absent-master promotion reverts both persistent entity and in-memory roster
    /// and publishes zero role-assignment events.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point2_FailedRoleChangeAndSuccessionRevertInMemoryAndPublishNothingAsync()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        harness.CharacterNames[masterId] = "Chief";
        harness.CharacterNames[memberId] = "MemberOne";

        Assert.That(await harness.Sut.CreateGuildAsync("Guard", "Chief", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Guard").ConfigureAwait(false);
        await harness.Sut.CreateGuildMemberAsync(guildId, memberId, "MemberOne", GuildPosition.NormalMember, 1).ConfigureAwait(false);
        harness.AssignedEvents.Clear();

        // 1. Role change save fails -> reverts in DB entity and in-memory roster, publishes nothing.
        harness.NextSaveResult = false;
        var changed = await harness.Sut.ChangeGuildMemberPositionByNameAsync(guildId, "MemberOne", GuildPosition.AssistantMaster, 400).ConfigureAwait(false);
        var listAfterRoleFail = await harness.Sut.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.False);
            Assert.That(harness.Members[memberId].Status, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(listAfterRoleFail.Single(x => x.PlayerName == "MemberOne").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(harness.AssignedEvents, Is.Empty);
        });

        // 2. Absent master succession save fails -> reverts both roles in DB and in-memory roster, publishes nothing.
        await harness.Sut.GuildMemberLeftGameAsync(guildId, masterId, 1).ConfigureAwait(false);
        harness.NextSaveResult = false;
        var promoted = await harness.Sut.TryPromoteSuccessorIfMasterAbsentAsync(
            guildId,
            DateTime.UtcNow.AddDays(-60),
            TimeSpan.FromDays(30),
            DateTime.UtcNow).ConfigureAwait(false);
        var listAfterSuccessionFail = await harness.Sut.GetGuildListAsync(guildId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(promoted, Is.Null);
            Assert.That(harness.Members[masterId].Status, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(harness.Members[memberId].Status, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(listAfterSuccessionFail.Single(x => x.PlayerName == "Chief").PlayerPosition, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(listAfterSuccessionFail.Single(x => x.PlayerName == "MemberOne").PlayerPosition, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(harness.AssignedEvents, Is.Empty);
        });
    }

    private sealed class AtomicGuildHarness
    {
        private readonly Dictionary<Guid, TestableGuild> _guilds = [];
        private readonly Dictionary<Guid, DataModel.Entities.GuildMember> _members = [];
        private readonly Dictionary<Guid, string> _names = [];

        public AtomicGuildHarness()
        {
            var publisher = new Mock<IGuildChangePublisher>();
            publisher.Setup(p => p.GuildDeletedAsync(It.IsAny<uint>()))
                .Callback<uint>(id => this.EventTimeline.Add($"GuildDeleted({id})"))
                .Returns(ValueTask.CompletedTask);
            publisher.Setup(p => p.AllianceDisbandedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
                .Callback<uint, uint>((m, t) => this.EventTimeline.Add($"AllianceDisbanded({m}, {t})"))
                .Returns(ValueTask.CompletedTask);
            publisher.Setup(p => p.AllianceCreatedAsync(It.IsAny<uint>(), It.IsAny<uint>()))
                .Callback<uint, uint>((m, t) => this.EventTimeline.Add($"AllianceCreated({m}, {t})"))
                .Returns(ValueTask.CompletedTask);
            publisher.Setup(p => p.AssignGuildToPlayerAsync(It.IsAny<byte>(), It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
                .Returns(ValueTask.CompletedTask);
            publisher.Setup(p => p.GuildHostilityChangedAsync(It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<bool>()))
                .Returns(ValueTask.CompletedTask);

            var provider = new Mock<IPersistenceContextProvider>();
            provider.Setup(p => p.CreateNewGuildContext()).Returns(this.CreateContext);
            this.Sut = new GuildServer(publisher.Object, provider.Object, NullLogger<GuildServer>.Instance);
        }

        public GuildServer Sut { get; }

        public List<string> EventTimeline { get; } = [];

        public bool FailNextDeleteSave { get; set; }

        public int FailAllianceClearSaveCount { get; set; }

        private IGuildServerContext CreateContext()
        {
            var pendingDelete = false;
            var ctx = new Mock<IGuildServerContext>();
            ctx.Setup(c => c.Dispose());
            ctx.Setup(c => c.CreateNew<DataModel.Entities.Guild>(It.IsAny<object?[]>()))
                .Returns(() =>
                {
                    var g = new TestableGuild();
                    this._guilds[g.Id] = g;
                    return g;
                });
            ctx.Setup(c => c.CreateNew<DataModel.Entities.GuildMember>(It.IsAny<object?[]>()))
                .Returns<object?[]>(args =>
                {
                    var id = args is { Length: > 0 } && args[0] is Guid g ? g : Guid.NewGuid();
                    var m = new TestableGuildMember(id);
                    this._members[id] = m;
                    return m;
                });
            ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.Guild>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) => this._guilds.TryGetValue(id, out var g) ? g : null);
            ctx.Setup(c => c.GetByIdAsync<DataModel.Entities.GuildMember>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid id, CancellationToken _) => this._members.TryGetValue(id, out var m) ? m : null);
            ctx.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Guild>()))
                .Returns(() =>
                {
                    pendingDelete = true;
                    return ValueTask.FromResult(true);
                });
            ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    if (pendingDelete && this.FailNextDeleteSave)
                    {
                        pendingDelete = false;
                        this.FailNextDeleteSave = false;
                        return new ValueTask<bool>(false);
                    }

                    if (!pendingDelete && this.FailAllianceClearSaveCount > 0)
                    {
                        this.FailAllianceClearSaveCount--;
                        return new ValueTask<bool>(false);
                    }

                    pendingDelete = false;
                    return new ValueTask<bool>(true);
                });
            ctx.Setup(c => c.GetMemberNamesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((_, _) => ValueTask.FromResult<IReadOnlyDictionary<Guid, string>>(this._names));
            ctx.Setup(c => c.GetAlliancesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns<Guid, CancellationToken>((masterGuid, _) =>
                {
                    IEnumerable<DataModel.Entities.Guild> list = this._guilds.Values
                        .Where(g => (g.AllianceGuild as DataModel.Entities.Guild)?.Id == masterGuid)
                        .Cast<DataModel.Entities.Guild>()
                        .ToList();
                    return ValueTask.FromResult(list);
                });
            return ctx.Object;
        }
    }
}
