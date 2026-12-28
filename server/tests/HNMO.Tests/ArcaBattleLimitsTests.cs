// <copyright file="ArcaBattleLimitsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for Arca Battle guild and member limits (i461).</summary>
[TestFixture]
public sealed class ArcaBattleLimitsTests
{
    [Test]
    public void Configuration_HasExpectedArcaLimitsAndPreservesExistingMinimum()
    {
        var cfg = new SeasonNineEventsConfiguration();
        Assert.That(cfg.ArcaBattleMinGuildMembers, Is.EqualTo(10));
        Assert.That(cfg.ArcaBattleMaxGuilds, Is.EqualTo(6));
        Assert.That(cfg.ArcaBattleMaxGuildMembers, Is.EqualTo(30));
    }

    [Test]
    public void TryAdmitArcaParticipant_EnforcesMaxGuildsAndMaxMembersPerGuild()
    {
        var mockContext = new Mock<IGameContext>();
        mockContext.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        mockContext.SetupGet(c => c.Configuration).Returns(new GameConfiguration());
        mockContext.SetupGet(c => c.PersistenceContextProvider).Returns(new Persistence.InMemory.InMemoryPersistenceContextProvider());
        mockContext.SetupGet(c => c.PlugInManager).Returns(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        var context = mockContext.Object;

        var match = new SeasonNineEventsPlugIn.ActiveEventMatch("arca", context, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(30));

        // Admit 6 distinct guilds (1..6), each with 1 member -> all succeed
        for (uint g = 1; g <= 6; g++)
        {
            var p = CreatePlayer(context, $"u_{g}_1", g);
            Assert.That(match.TryAdmitArcaParticipant(p, maxGuilds: 6, maxMembersPerGuild: 30, out var reason), Is.True);
            Assert.That(reason, Is.Null);
        }

        // 7th guild is refused
        var seventh = CreatePlayer(context, "u_7_1", 7);
        Assert.That(match.TryAdmitArcaParticipant(seventh, maxGuilds: 6, maxMembersPerGuild: 30, out var gReason), Is.False);
        Assert.That(gReason, Is.EqualTo("max_guilds"));

        // Guild 1 can admit up to 30 members; 31st member is refused, existing member can re-enter
        for (var m = 2; m <= 30; m++)
        {
            var p = CreatePlayer(context, $"u_1_{m}", 1);
            Assert.That(match.TryAdmitArcaParticipant(p, maxGuilds: 6, maxMembersPerGuild: 30, out _), Is.True);
        }

        var reenter = CreatePlayer(context, "u_1_1", 1);
        Assert.That(match.TryAdmitArcaParticipant(reenter, maxGuilds: 6, maxMembersPerGuild: 30, out _), Is.True);

        var overflow = CreatePlayer(context, "u_1_31", 1);
        Assert.That(match.TryAdmitArcaParticipant(overflow, maxGuilds: 6, maxMembersPerGuild: 30, out var mReason), Is.False);
        Assert.That(mReason, Is.EqualTo("max_members"));
    }

    private static Player CreatePlayer(IGameContext context, string login, uint guildId)
    {
        var player = new Player(context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = login, IsBot = false },
            GuildStatus = new Interfaces.GuildMemberStatus(guildId, Interfaces.GuildPosition.NormalMember),
        };
        return player;
    }
}
