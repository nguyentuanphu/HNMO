// <copyright file="GuildConcurrencyRaceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Regression tests for guild concurrency races:
/// (1) two guild masters accepting the same player concurrently;
/// (2) two players creating a guild with the same name concurrently (exact or different case);
/// (3) one player creating two guilds concurrently.
/// </summary>
[TestFixture]
public class GuildConcurrencyRaceTests : GuildTestBase
{
    [Test]
    public async Task TwoGuildMastersAcceptSamePlayerConcurrently_PlayerJoinsOnlyOneGuildAsync()
    {
        var master2Id = Guid.NewGuid();
        var recruitId = Guid.NewGuid();

        await this.GuildServer.PlayerEnteredGameAsync(this.GuildMaster.Id, this.GuildMaster.Name, 0).ConfigureAwait(false);
        await this.GuildServer.CreateGuildAsync("SecondGuild", "MasterTwo", master2Id, new byte[32], 0).ConfigureAwait(false);
        var guild1Id = await this.GuildServer.GetGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        var guild2Id = await this.GuildServer.GetGuildIdByNameAsync("SecondGuild").ConfigureAwait(false);
        Assert.That(guild1Id, Is.Not.Zero);
        Assert.That(guild2Id, Is.Not.Zero);
        Assert.That(guild1Id, Is.Not.EqualTo(guild2Id));

        var joinResults = await Task.WhenAll(
            this.GuildServer.CreateGuildMemberAsync(guild1Id, recruitId, "Recruit", GuildPosition.NormalMember, 0).AsTask(),
            this.GuildServer.CreateGuildMemberAsync(guild2Id, recruitId, "Recruit", GuildPosition.NormalMember, 0).AsTask()).ConfigureAwait(false);

        Assert.That(joinResults.Count(r => r), Is.EqualTo(1), "Exactly one guild join must succeed.");
        Assert.That(joinResults.Count(r => !r), Is.EqualTo(1), "The losing guild join must return false.");

        var guild1Members = (await this.GuildServer.GetGuildListAsync(guild1Id).ConfigureAwait(false)).ToList();
        var guild2Members = (await this.GuildServer.GetGuildListAsync(guild2Id).ConfigureAwait(false)).ToList();
        var memberships = guild1Members.Count(m => m.PlayerName == "Recruit")
                        + guild2Members.Count(m => m.PlayerName == "Recruit");

        Assert.That(memberships, Is.EqualTo(1), "A character must never end up in two guilds simultaneously.");
    }

    [TestCase("RaceGuild", "RaceGuild")]
    [TestCase("RaceGuild", "raceguild")]
    public async Task TwoPlayersCreateSameGuildNameConcurrently_ExactlyOneSucceedsAsync(string firstName, string secondName)
    {
        var results = await Task.WhenAll(
            this.GuildServer.CreateGuildAsync(firstName, "Alice", Guid.NewGuid(), new byte[32], 0).AsTask(),
            this.GuildServer.CreateGuildAsync(secondName, "Bob", Guid.NewGuid(), new byte[32], 0).AsTask()).ConfigureAwait(false);

        Assert.That(results.Count(r => r), Is.EqualTo(1), "Exactly one guild creation with the same name must succeed.");
        Assert.That(results.Count(r => !r), Is.EqualTo(1), "The losing creator must receive false cleanly.");
    }

    [Test]
    public async Task SamePlayerCreatesTwoGuildsConcurrently_ExactlyOneSucceedsAsync()
    {
        var masterId = Guid.NewGuid();
        var results = await Task.WhenAll(
            this.GuildServer.CreateGuildAsync("AlphaGuild", "Alice", masterId, new byte[32], 0).AsTask(),
            this.GuildServer.CreateGuildAsync("BetaGuild", "Alice", masterId, new byte[32], 0).AsTask()).ConfigureAwait(false);

        Assert.That(results.Count(r => r), Is.EqualTo(1));
        Assert.That(results.Count(r => !r), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CreateGuildMember_WhenSaveFailsOrThrows_RollsBackMemberAndDoesNotAssignAsync(bool shouldThrow)
    {
        var guild = new HNMO.Persistence.BasicModel.Guild
        {
            Name = "FailSaveGuild",
            Logo = new byte[32],
        };
        var masterId = Guid.NewGuid();
        var recruitId = Guid.NewGuid();

        var guildContextMock = new Moq.Mock<HNMO.Persistence.IGuildServerContext>();
        guildContextMock.Setup(c => c.GuildWithNameExistsAsync(Moq.It.IsAny<string>())).Returns(ValueTask.FromResult(false));
        guildContextMock.Setup(c => c.CreateNew<HNMO.DataModel.Entities.Guild>()).Returns(guild);
        guildContextMock.Setup(c => c.CreateNew<HNMO.DataModel.Entities.GuildMember>(Moq.It.IsAny<object[]>()))
            .Returns((object[] args) => new HNMO.Persistence.BasicModel.GuildMember
            {
                Id = args.Length > 0 && args[0] is Guid id ? id : Guid.Empty,
            });
        guildContextMock.Setup(c => c.CreateNew<HNMO.DataModel.Entities.GuildMember>())
            .Returns(() => new HNMO.Persistence.BasicModel.GuildMember());

        var failSaves = false;
        guildContextMock.Setup(c => c.SaveChangesAsync(Moq.It.IsAny<System.Threading.CancellationToken>()))
            .Returns(() =>
            {
                if (!failSaves)
                {
                    return ValueTask.FromResult(true);
                }

                if (shouldThrow)
                {
                    throw new InvalidOperationException("simulated save failure");
                }

                return ValueTask.FromResult(false);
            });

        var providerMock = new Moq.Mock<HNMO.Persistence.IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewGuildContext()).Returns(guildContextMock.Object);
        var publisherMock = new Moq.Mock<HNMO.GuildServer.IGuildChangePublisher>();
        var server = new HNMO.GuildServer.GuildServer(
            publisherMock.Object,
            providerMock.Object,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HNMO.GuildServer.GuildServer>.Instance);

        var created = await server.CreateGuildAsync("FailSaveGuild", "Master", masterId, new byte[32], 0).ConfigureAwait(false);
        Assert.That(created, Is.True);
        var guildId = await server.GetGuildIdByNameAsync("FailSaveGuild").ConfigureAwait(false);
        Assert.That(guildId, Is.Not.Zero);

        failSaves = true;
        var joined = await server.CreateGuildMemberAsync(guildId, recruitId, "Recruit", GuildPosition.NormalMember, 0).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(joined, Is.False, "Failed member save must return false.");
            Assert.That(guild.Members.Any(m => m.Id == recruitId), Is.False, "Failed member must be removed from Guild.Members.");
            guildContextMock.Verify(
                c => c.Detach(Moq.It.Is<object>(o => o is HNMO.DataModel.Entities.GuildMember && ((HNMO.DataModel.Entities.GuildMember)o).Id == recruitId)),
                Moq.Times.Once);
            publisherMock.Verify(
                p => p.AssignGuildToPlayerAsync(Moq.It.IsAny<byte>(), "Recruit", Moq.It.IsAny<GuildMemberStatus>()),
                Moq.Times.Never);
        });
    }
}
