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

        await Task.WhenAll(
            this.GuildServer.CreateGuildMemberAsync(guild1Id, recruitId, "Recruit", GuildPosition.NormalMember, 0).AsTask(),
            this.GuildServer.CreateGuildMemberAsync(guild2Id, recruitId, "Recruit", GuildPosition.NormalMember, 0).AsTask()).ConfigureAwait(false);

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
}
