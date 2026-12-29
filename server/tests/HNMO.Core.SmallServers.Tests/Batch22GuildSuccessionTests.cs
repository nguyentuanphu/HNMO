// <copyright file="Batch22GuildSuccessionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.GuildServer;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>Tests for Batch #22 automatic Guild Master succession when the master is absent past the threshold.</summary>
[TestFixture]
public sealed class Batch22GuildSuccessionTests
{
    private GuildTestHarness _harness = null!;

    /// <summary>Creates a fresh harness per test.</summary>
    [SetUp]
    public void SetUp() => this._harness = new GuildTestHarness();

    /// <summary>Succession is skipped when absence is below threshold or when the Guild Master is online.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkipsWhenBelowThresholdOrMasterOnlineAsync()
    {
        var guild = this._harness.SeedDbGuild("Wolves", "Boss", out var masterId);
        this.AddMember(guild, "Officer", GuildPosition.AssistantMaster);
        var guildId = await this._harness.Sut.GetGuildIdAsync(guild.Id);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        var below = await this._harness.Sut.TryPromoteSuccessorIfMasterAbsentAsync(
            guildId,
            now - TimeSpan.FromDays(29),
            GuildServer.DefaultMasterAbsenceThreshold,
            now);
        Assert.That(below, Is.Null);

        await this._harness.Sut.PlayerEnteredGameAsync(masterId, "Boss", 1);
        var online = await this._harness.Sut.TryPromoteSuccessorIfMasterAbsentAsync(
            guildId,
            now - TimeSpan.FromDays(60),
            GuildServer.DefaultMasterAbsenceThreshold,
            now);
        Assert.That(online, Is.Null);
        Assert.That(this._harness.Members[masterId].Status, Is.EqualTo(GuildPosition.GuildMaster));
    }

    /// <summary>Promotes AssistantMaster over BattleMaster and NormalMember when master is offline past threshold.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PromotesHighestRankingSuccessorAsync()
    {
        var guild = this._harness.SeedDbGuild("Hawks", "OldBoss", out var masterId);
        var memberId = this.AddMember(guild, "Zoe", GuildPosition.NormalMember);
        var bmId = this.AddMember(guild, "Alpha", GuildPosition.BattleMaster);
        var amId = this.AddMember(guild, "Bravo", GuildPosition.AssistantMaster);
        var guildId = await this._harness.Sut.GetGuildIdAsync(guild.Id);
        await this._harness.Sut.PlayerEnteredGameAsync(amId, "Bravo", 2);
        this._harness.AssignedEvents.Clear();

        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var promoted = await this._harness.Sut.TryPromoteSuccessorIfMasterAbsentAsync(
            guildId,
            now - GuildServer.DefaultMasterAbsenceThreshold,
            GuildServer.DefaultMasterAbsenceThreshold,
            now);

        Assert.Multiple(() =>
        {
            Assert.That(promoted, Is.EqualTo((amId, "Bravo")));
            Assert.That(this._harness.Members[masterId].Status, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(this._harness.Members[amId].Status, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(this._harness.Members[bmId].Status, Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(this._harness.Members[memberId].Status, Is.EqualTo(GuildPosition.NormalMember));
            Assert.That(this._harness.AssignedEvents, Is.EqualTo(new[] { ((byte)2, "Bravo", guildId, GuildPosition.GuildMaster) }));
        });
    }

    /// <summary>Rolls back DB and in-memory roles cleanly when SaveChangesAsync fails.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveFailureRollsBackRolesAsync()
    {
        var guild = this._harness.SeedDbGuild("Bears", "OldBoss", out var masterId);
        var bmId = this.AddMember(guild, "Captain", GuildPosition.BattleMaster);
        var guildId = await this._harness.Sut.GetGuildIdAsync(guild.Id);
        this._harness.NextSaveResult = false;
        this._harness.AssignedEvents.Clear();

        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var promoted = await this._harness.Sut.TryPromoteSuccessorIfMasterAbsentAsync(
            guildId,
            now - TimeSpan.FromDays(45),
            GuildServer.DefaultMasterAbsenceThreshold,
            now);

        Assert.Multiple(() =>
        {
            Assert.That(promoted, Is.Null);
            Assert.That(this._harness.Members[masterId].Status, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(this._harness.Members[bmId].Status, Is.EqualTo(GuildPosition.BattleMaster));
            Assert.That(this._harness.AssignedEvents, Is.Empty);
        });
    }

    private Guid AddMember(DataModel.Entities.Guild guild, string name, GuildPosition position)
    {
        var id = Guid.NewGuid();
        this._harness.CharacterNames[id] = name;
        var member = new TestableGuildMember(id)
        {
            GuildId = guild.Id,
            Status = position,
        };
        guild.Members.Add(member);
        this._harness.Members[id] = member;
        return id;
    }
}
