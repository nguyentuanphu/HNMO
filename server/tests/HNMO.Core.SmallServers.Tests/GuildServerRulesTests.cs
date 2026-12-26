// <copyright file="GuildServerRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Collections.Generic;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Moq;
using NUnit.Framework;

/// <summary>Rules of the guild server which the vectors don't have.</summary>
[TestFixture]
public sealed class GuildServerRulesTests
{
    private GuildTestHarness _harness = null!;

    [SetUp]
    public void SetUp() => this._harness = new GuildTestHarness();

    [Test]
    public async Task UnknownGuildHasNoNumberAsync()
    {
        Assert.That(await this._harness.Sut.GetGuildIdAsync(Guid.NewGuid()), Is.Zero);
        Assert.That(await this._harness.Sut.IsAllianceMasterAsync(1), Is.False);
    }

    /// <summary>What is in the memory isn't asked of the database again.</summary>
    [Test]
    public async Task LoadedGuildNeedsNoDatabaseAsync()
    {
        var guild = this._harness.SeedDbGuild("Ravens", "Ann", out var ann);
        var id = await this._harness.Sut.GetGuildIdAsync(guild.Id);
        var list = await this._harness.Sut.GetGuildListAsync(id);
        Assert.That(list.Select(x => (x.PlayerName, x.PlayerPosition, x.ServerId)), Is.EqualTo(new[] { ("Ann", GuildPosition.GuildMaster, GuildServer.OfflineServerId) }));
        this._harness.CreatedContextCount = 0;
        Assert.That(await this._harness.Sut.GetPersistentGuildIdByNameAsync("rAVENS"), Is.EqualTo(guild.Id));
        await this._harness.Sut.PlayerEnteredGameAsync(ann, "Ann", 1);
        Assert.That(this._harness.CreatedContextCount, Is.Zero);
        Assert.That(this._harness.AssignedEvents, Is.EqualTo(new[] { ((byte)1, "Ann", id, GuildPosition.GuildMaster) }));
    }

    /// <summary>A membership without a guild is deleted, and that is saved.</summary>
    [Test]
    public async Task MembershipWithoutGuildIsDeletedAsync()
    {
        var id = Guid.NewGuid();
        this._harness.Members[id] = new TestableGuildMember(id) { GuildId = Guid.NewGuid() };
        await this._harness.Sut.PlayerEnteredGameAsync(id, "Ann", 1);
        Assert.That((this._harness.Members.Count, this._harness.SaveCallCount), Is.EqualTo((0, 1)));
    }

    /// <summary>The master of a guild which isn't the main one of its alliance takes only this guild out of it.</summary>
    [Test]
    public async Task MasterOfAllyLeavesAsync()
    {
        var (main, first, second) = await this.CreateAllianceAsync();
        Assert.That(new[] { await this._harness.Sut.IsAllianceMasterAsync(main), await this._harness.Sut.IsAllianceMasterAsync(first) }, Is.EqualTo(new[] { true, false }));
        this._harness.EventTimeline.Clear();
        await this._harness.Sut.KickMemberAsync(first, "Ben");
        Assert.That(this._harness.EventTimeline, Is.EqualTo(new[] { $"AllianceDisbanded({main}, {first})", $"GuildDeleted({first})" }));
        Assert.That((await this._harness.Sut.GetAllianceGuildsAsync(second)).Select(x => x.Id), Is.EqualTo(new[] { main, second }));
    }

    /// <summary>The guilds of an alliance are loaded together, once, and the main guild is the first of them.</summary>
    [Test]
    public async Task AllianceIsLoadedOnceAsync()
    {
        var main = this._harness.SeedDbGuild("Main", "Ann", out _);
        var ally = this._harness.SeedDbGuild("Ally", "Ben", out _);
        main.AllianceGuild = main;
        ally.AllianceGuild = main;
        var allyId = await this._harness.Sut.GetGuildIdAsync(ally.Id);
        var mainId = await this._harness.Sut.GetGuildIdByNameAsync("Main");
        Assert.That(mainId, Is.GreaterThan(allyId));
        for (var i = 0; i < 2; i++)
        {
            Assert.That((await this._harness.Sut.GetAllianceGuildsAsync(allyId)).Select(x => x.Id), Is.EqualTo(new[] { mainId, allyId }));
        }

        Assert.That(this._harness.AllianceQueryCount, Is.EqualTo(1));
    }

    /// <summary>A rivalry which can't be stored for one of both isn't told to anyone.</summary>
    /// <param name="goodSaves">The number of saves until one fails.</param>
    /// <param name="create">Whether the rivalry begins.</param>
    /// <param name="expected">The result.</param>
    [TestCase(0, true, false)]
    [TestCase(1, true, false)]
    [TestCase(2, true, true)]
    [TestCase(0, false, false)]
    [TestCase(1, false, false)]
    [TestCase(2, false, true)]
    public async Task RivalryNeedsBothSavesAsync(int goodSaves, bool create, bool expected)
    {
        var (red, blue) = (await this.CreateGuildAsync("Red", "Ann"), await this.CreateGuildAsync("Blue", "Ben"));
        if (!create)
        {
            await this._harness.Sut.SetHostilityAsync(red, blue, true);
            this._harness.HostilityEvents.Clear();
        }

        this._harness.GoodSaves = goodSaves;
        Assert.That(await this._harness.Sut.SetHostilityAsync(red, blue, create), Is.EqualTo(expected));
        Assert.That(this._harness.HostilityEvents.Select(x => (x.A, x.B, x.Created)), Is.EqualTo(expected ? new[] { (red, blue, create) } : []));
    }

    /// <summary>Only the others count for the limits, so a member can get again what they already are.</summary>
    [Test]
    public async Task OwnPositionDoesNotCountAsync()
    {
        var guild = await this.CreateGuildAsync("Lions", "Ann");
        foreach (var (name, position) in new[] { ("Ben", GuildPosition.AssistantMaster), ("Cid", GuildPosition.BattleMaster), ("Dan", GuildPosition.NormalMember), ("Eve", GuildPosition.NormalMember) })
        {
            await this._harness.Sut.CreateGuildMemberAsync(guild, Guid.NewGuid(), name, position, 1);
        }

        Assert.That(await this._harness.Sut.ChangeGuildMemberPositionByNameAsync(guild, "ben", GuildPosition.AssistantMaster, 0), Is.True);
        Assert.That(await this._harness.Sut.ChangeGuildMemberPositionByNameAsync(guild, "Cid", GuildPosition.BattleMaster, 0), Is.True, "One is allowed.");
        Assert.That(await this._harness.Sut.ChangeGuildMemberPositionByNameAsync(guild, "Dan", GuildPosition.BattleMaster, 199), Is.False);
        Assert.That(await this._harness.Sut.ChangeGuildMemberPositionByNameAsync(guild, "Dan", GuildPosition.BattleMaster, 200), Is.True, "Two are allowed.");
        Assert.That(await this._harness.Sut.ChangeGuildMemberPositionByNameAsync(guild, "Eve", GuildPosition.BattleMaster, 200), Is.False);
    }

    /// <summary>A change of alliances or rivalries begins when the one before is stored.</summary>
    /// <param name="next">The second change.</param>
    [TestCase("remove")]
    [TestCase("disband")]
    [TestCase("list")]
    [TestCase("relationship")]
    [TestCase("enter")]
    public async Task OneAfterTheOtherAsync(string next)
    {
        var (main, first, second) = await this.CreateAllianceAsync();
        var saved = new TaskCompletionSource();
        this._harness.SavesMayGoOn = saved.Task;
        var change = this._harness.Sut.SetHostilityAsync(first, second, true).AsTask();
        var other = next switch
        {
            "remove" => this._harness.Sut.RemoveAllianceAsync(first).AsTask(),
            "disband" => this._harness.Sut.DisbandAllianceAsync(main).AsTask(),
            "list" => this._harness.Sut.GetAllianceGuildsAsync(main).AsTask(),
            "relationship" => this._harness.Sut.GetGuildRelationshipAsync(first, main).AsTask(),
            _ => this._harness.Sut.PlayerEnteredGameAsync(Guid.NewGuid(), "Fay", 1).AsTask(),
        };
        Assert.That((await this._harness.Sut.GetGuildAsync(first))!.AllianceGuild, Is.Not.Null, "It hasn't begun.");
        Assert.That((change.IsCompleted, other.IsCompleted), Is.EqualTo((false, false)));
        saved.SetResult();
        await Task.WhenAll(change, other).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.That((await this._harness.Sut.GetGuildAsync(first))!.AllianceGuild, next is "remove" or "disband" ? Is.Null : Is.Not.Null);
    }

    /// <summary>An alliance always starts with the main guild and orders the rest by their numbers.</summary>
    [Test]
    public async Task AllianceOrderPutMasterFirstThenRuntimeIdsAsync()
    {
        await this._harness.Sut.CreateGuildAsync("Ally1", "A1", Guid.NewGuid(), new byte[32], 1);
        await this._harness.Sut.CreateGuildAsync("Ally2", "A2", Guid.NewGuid(), new byte[32], 1);
        await this._harness.Sut.CreateGuildAsync("Master", "M1", Guid.NewGuid(), new byte[32], 1);
        var ally1 = await this._harness.Sut.GetGuildIdByNameAsync("Ally1");
        var ally2 = await this._harness.Sut.GetGuildIdByNameAsync("Ally2");
        var master = await this._harness.Sut.GetGuildIdByNameAsync("Master");
        Assert.That(await this._harness.Sut.CreateAllianceAsync(master, ally2), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await this._harness.Sut.CreateAllianceAsync(master, ally1), Is.EqualTo(AllianceCreationResult.Success));
        var guilds = await this._harness.Sut.GetAllianceGuildsAsync(ally2);
        Assert.That(guilds.Select(x => x.Id), Is.EqualTo(new[] { master, ally1, ally2 }));
    }

    /// <summary>Leaving or ending an alliance updates hostilities for every former partner.</summary>
    [Test]
    public async Task HostilityUpdatesWhenAllianceMemberLeavesOrDisbandsAsync()
    {
        await this._harness.Sut.CreateGuildAsync("Main", "M1", Guid.NewGuid(), new byte[32], 1);
        await this._harness.Sut.CreateGuildAsync("First", "F1", Guid.NewGuid(), new byte[32], 1);
        await this._harness.Sut.CreateGuildAsync("Second", "S1", Guid.NewGuid(), new byte[32], 1);
        await this._harness.Sut.CreateGuildAsync("Enemy", "E1", Guid.NewGuid(), new byte[32], 1);
        var main = await this._harness.Sut.GetGuildIdByNameAsync("Main");
        var first = await this._harness.Sut.GetGuildIdByNameAsync("First");
        var second = await this._harness.Sut.GetGuildIdByNameAsync("Second");
        var enemy = await this._harness.Sut.GetGuildIdByNameAsync("Enemy");
        Assert.That(await this._harness.Sut.CreateAllianceAsync(main, first), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await this._harness.Sut.CreateAllianceAsync(main, second), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await this._harness.Sut.SetHostilityAsync(first, enemy, true), Is.True);
        this._harness.HostilityEvents.Clear();

        Assert.That(await this._harness.Sut.RemoveAllianceAsync(first), Is.True);
        Assert.That((await this._harness.Sut.GetGuildAsync(first))!.AllianceGuild, Is.Null);
        Assert.That((await this._harness.Sut.GetGuildAsync(second))!.AllianceGuild, Is.Not.Null);
        Assert.That(await this._harness.Sut.GetGuildRelationshipAsync(main, enemy), Is.EqualTo(GuildRelationship.None));
        Assert.That(await this._harness.Sut.GetGuildRelationshipAsync(first, enemy), Is.EqualTo(GuildRelationship.Rival));
        Assert.That(this._harness.HostilityEvents.Any(e => !e.Created && e.GroupA.Contains(main) && e.GroupB.Contains(enemy)), Is.True);

        Assert.That(await this._harness.Sut.SetHostilityAsync(main, enemy, true), Is.True);
        this._harness.HostilityEvents.Clear();
        Assert.That(await this._harness.Sut.DisbandAllianceAsync(main), Is.True);
        Assert.That((await this._harness.Sut.GetGuildAsync(main))!.AllianceGuild, Is.Null);
        Assert.That((await this._harness.Sut.GetGuildAsync(second))!.AllianceGuild, Is.Null);
        Assert.That(await this._harness.Sut.GetGuildRelationshipAsync(second, enemy), Is.EqualTo(GuildRelationship.None));
        Assert.That(await this._harness.Sut.GetGuildRelationshipAsync(main, enemy), Is.EqualTo(GuildRelationship.Rival));
        Assert.That(this._harness.HostilityEvents.Any(e => !e.Created && e.GroupA.Contains(second) && e.GroupB.Contains(enemy)), Is.True);
    }

    /// <summary>All members of two alliances are rivals as long as two of them are.</summary>
    [Test]
    public void AlliancesAreRivals()
    {
        var guilds = Enumerable.Range(1, 6).Select(x => CreateRecord((uint)x)).ToList();
        SetAlliance(0, 0, 1, 2);
        SetAlliance(3, 3, 4);
        guilds[2].Entity.Hostility = guilds[4].Entity;
        (uint, uint)[] expected = [(1, 4), (1, 5), (2, 4), (2, 5), (3, 4), (3, 5)];
        Assert.That(AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(guilds), Is.EquivalentTo(expected));
        guilds.Reverse();
        Assert.That(AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(guilds), Is.EquivalentTo(expected), "The lower number is always the first.");
        guilds.Reverse();
        Assert.That(AllianceRivalryEvaluator.CollectGroupRuntimeIds(guilds[1], guilds), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(AllianceRivalryEvaluator.CollectGroupRuntimeIds(guilds[5], guilds), Is.EqualTo(new[] { 6 }));
        Assert.That(AllianceRivalryEvaluator.CollectGroupRuntimeIds(guilds[1], []), Is.EqualTo(new[] { 2 }), "It's always in its own group.");
        Assert.That(GetRelationship(0, 1), Is.EqualTo(GuildRelationship.Union));
        Assert.That(GetRelationship(0, 5), Is.EqualTo(GuildRelationship.None));
        Assert.That(GetRelationship(0, 0), Is.EqualTo(GuildRelationship.None));
        guilds[5].Entity.Hostility = guilds[1].Entity;
        Assert.That((GetRelationship(0, 5), GetRelationship(5, 0), GetRelationship(5, 3)), Is.EqualTo((GuildRelationship.Rival, GuildRelationship.Rival, GuildRelationship.None)), "It's enough if one of both has the other.");

        GuildRelationship GetRelationship(int left, int right) => AllianceRivalryEvaluator.ComputeRelationship(guilds[left], guilds[right], guilds);

        void SetAlliance(int main, params int[] members)
        {
            foreach (var member in members)
            {
                guilds[member].Entity.AllianceGuild = guilds[main].Entity;
            }
        }
    }

    /// <summary>Only what has changed is told, first the ends and then the beginnings.</summary>
    [Test]
    public async Task ChangesOfRivalriesAreToldAsync()
    {
        var guilds = Enumerable.Range(1, 4).Select(x => CreateRecord((uint)x)).ToList();
        guilds[0].Entity.Hostility = guilds[1].Entity;
        guilds[2].Entity.Hostility = guilds[3].Entity;
        var before = AllianceRivalryEvaluator.CaptureCanonicalRivalPairs(guilds);
        guilds[2].Entity.Hostility = guilds[0].Entity;
        var events = new List<string>();
        var publisher = new Mock<IGuildChangePublisher>();
        publisher.Setup(x => x.GuildHostilityChangedAsync(It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<uint>(), It.IsAny<IReadOnlyList<uint>>(), It.IsAny<bool>()))
            .Callback<uint, IReadOnlyList<uint>, uint, IReadOnlyList<uint>, bool>((a, groupA, b, groupB, created) => events.Add($"{a} [{string.Join(',', groupA)}] {b} [{string.Join(',', groupB)}] {created}"));
        await AllianceRivalryEvaluator.ReconcileAndPublishAsync(before, guilds, publisher.Object);
        Assert.That(events, Is.EqualTo(new[] { "3 [3] 4 [4] False", "1 [1] 3 [3] True" }));
    }

    /// <summary>Every game server hears of a change. Only the position of a player is for one server.</summary>
    [Test]
    public async Task EveryServerHearsOfChangesAsync()
    {
        var servers = new Dictionary<byte, Mock<IGameServer>> { [0] = new(), [3] = new() };
        var publisher = new GuildChangeToGameServerPublisher(servers.ToDictionary(x => (int)x.Key, x => x.Value.Object));
        var status = new GuildMemberStatus(1, GuildPosition.NormalMember);
        uint[] groupA = [1, 2];
        uint[] groupB = [3];
        await publisher.GuildPlayerKickedAsync("Ann");
        await publisher.GuildDeletedAsync(4);
        await publisher.AllianceCreatedAsync(5, 6);
        await publisher.AllianceDisbandedAsync(7, 8);
        await publisher.GuildHostilityChangedAsync(1, groupA, 3, groupB, true);
        await publisher.AssignGuildToPlayerAsync(3, "Ben", status);
        await publisher.AssignGuildToPlayerAsync(1, "Cid", status);
        foreach (var (id, server) in servers)
        {
            server.Verify(x => x.GuildPlayerKickedAsync("Ann"), Times.Once);
            server.Verify(x => x.GuildDeletedAsync(4), Times.Once);
            server.Verify(x => x.AllianceCreatedAsync(5, 6), Times.Once);
            server.Verify(x => x.AllianceDisbandedAsync(7, 8), Times.Once);
            server.Verify(x => x.GuildHostilityChangedAsync(1, groupA, 3, groupB, true), Times.Once);
            server.Verify(x => x.AssignGuildToPlayerAsync("Ben", status), id == 3 ? Times.Once : Times.Never);
            server.VerifyNoOtherCalls();
        }
    }

    private static ResidentGuildRecord CreateRecord(uint id) => new(id, new TestableGuild(), Mock.Of<IGuildServerContext>());

    private async Task<uint> CreateGuildAsync(string name, string master)
    {
        Assert.That(await this._harness.Sut.CreateGuildAsync(name, master, Guid.NewGuid(), new byte[32], 1), Is.True);
        return await this._harness.Sut.GetGuildIdByNameAsync(name);
    }

    private async Task<(uint Main, uint First, uint Second)> CreateAllianceAsync()
    {
        var result = (Main: await this.CreateGuildAsync("Main", "Ann"), First: await this.CreateGuildAsync("First", "Ben"), Second: await this.CreateGuildAsync("Second", "Cid"));
        await this._harness.Sut.CreateAllianceAsync(result.Main, result.First);
        await this._harness.Sut.CreateAllianceAsync(result.Main, result.Second);
        return result;
    }
}
