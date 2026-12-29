// <copyright file="GuildServerConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>Concurrency and save-failure reload tests for <see cref="HNMO.GuildServer.GuildServer"/>.</summary>
[TestFixture]
internal sealed class GuildServerConcurrencyTests
{
    /// <summary>Verifies failed member creation reloads the guild record and does not publish or cache the member.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateGuildMemberFailureReloadsGuildAndSkipsRosterAsync()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        harness.CharacterNames[masterId] = "Master";
        harness.CharacterNames[memberId] = "Joiner";
        Assert.That(await harness.Sut.CreateGuildAsync("Wolves", "Master", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Wolves").ConfigureAwait(false);
        var contextsBefore = harness.CreatedContextCount;

        harness.NextSaveResult = false;
        await harness.Sut.CreateGuildMemberAsync(guildId, memberId, "Joiner", GuildPosition.NormalMember, 1).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(harness.CreatedContextCount, Is.GreaterThan(contextsBefore), "Failed save must reload the guild via a fresh context.");
            Assert.That(harness.AssignedEvents.Count(e => e.CharacterName == "Joiner"), Is.Zero);
            var list = await harness.Sut.GetGuildListAsync(guildId).ConfigureAwait(false);
            Assert.That(list.Select(m => m.PlayerName), Does.Not.Contain("Joiner"));
        });
    }

    /// <summary>Verifies failed member kick reloads the guild record and keeps the member on the roster.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KickMemberFailureReloadsGuildAndRetainsMemberAsync()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        harness.CharacterNames[masterId] = "Master";
        harness.CharacterNames[memberId] = "Member";
        Assert.That(await harness.Sut.CreateGuildAsync("Wolves", "Master", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Wolves").ConfigureAwait(false);
        await harness.Sut.CreateGuildMemberAsync(guildId, memberId, "Member", GuildPosition.NormalMember, 1).ConfigureAwait(false);
        var contextsBefore = harness.CreatedContextCount;

        harness.NextSaveResult = false;
        await harness.Sut.KickMemberAsync(guildId, "Member").ConfigureAwait(false);

        var list = await harness.Sut.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(harness.CreatedContextCount, Is.GreaterThan(contextsBefore), "Failed kick must reload the guild via a fresh context.");
            Assert.That(harness.KickedPlayers, Does.Not.Contain("Member"));
            Assert.That(list.Select(m => m.PlayerName), Does.Contain("Member"));
        });
    }

    /// <summary>Verifies failed score increase reloads the guild record and restores the previous score.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IncreaseGuildScoreFailureReloadsAndRestoresScoreAsync()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        harness.CharacterNames[masterId] = "Master";
        Assert.That(await harness.Sut.CreateGuildAsync("Wolves", "Master", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Wolves").ConfigureAwait(false);
        var guildEntity = harness.Guilds.Values.Single(g => g.Name == "Wolves");
        var contextsBefore = harness.CreatedContextCount;

        harness.NextSaveResult = false;
        await harness.Sut.IncreaseGuildScoreAsync(guildId, 25).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(harness.CreatedContextCount, Is.GreaterThan(contextsBefore), "Failed score update must reload the guild via a fresh context.");
            Assert.That(guildEntity.Score, Is.Zero);
        });
    }

    /// <summary>Verifies concurrent guild mutations serialize through the coordination gate and preserve all updates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentMemberAndScoreMutationsSerializeCleanlyAsync()
    {
        var harness = new GuildTestHarness();
        var masterId = Guid.NewGuid();
        harness.CharacterNames[masterId] = "Master";
        Assert.That(await harness.Sut.CreateGuildAsync("Titans", "Master", masterId, new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await harness.Sut.GetGuildIdByNameAsync("Titans").ConfigureAwait(false);
        var guildEntity = harness.Guilds.Values.Single(g => g.Name == "Titans");

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.SavesMayGoOn = gate.Task;

        var tasks = new List<Task>();
        for (var i = 0; i < 8; i++)
        {
            var memberId = Guid.NewGuid();
            var name = $"Member{i}";
            harness.CharacterNames[memberId] = name;
            tasks.Add(harness.Sut.CreateGuildMemberAsync(guildId, memberId, name, GuildPosition.NormalMember, 1).AsTask());
            tasks.Add(harness.Sut.IncreaseGuildScoreAsync(guildId, 10).AsTask());
        }

        gate.SetResult();
        await Task.WhenAll(tasks).ConfigureAwait(false);

        var roster = await harness.Sut.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(roster, Has.Count.EqualTo(9));
            Assert.That(guildEntity.Score, Is.EqualTo(80));
        });
    }
}
