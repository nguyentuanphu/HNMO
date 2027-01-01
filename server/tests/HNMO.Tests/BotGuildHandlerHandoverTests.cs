// <copyright file="BotGuildHandlerHandoverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Immutable;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies that purging a bot guild master hands leadership to a real member (online or offline)
/// instead of deleting the player's guild.
/// </summary>
[TestFixture]
public sealed class BotGuildHandlerHandoverTests
{
    [Test]
    public async ValueTask LeaveAsync_BotMasterWithOfflineRealMember_PassesLeadershipBeforeKickAsync()
    {
        var guildPersistentId = Guid.NewGuid();
        const uint runtimeGuildId = 42;
        var (context, guildServerMock) = CreateContext(
            guildPersistentId,
            runtimeGuildId,
            GuildPosition.GuildMaster,
            botNames: ["BotMaster", "BotMate"],
            members:
            [
                new GuildListEntry { PlayerName = "BotMaster", PlayerPosition = GuildPosition.GuildMaster, ServerId = 0xFF },
                new GuildListEntry { PlayerName = "BotMate", PlayerPosition = GuildPosition.BattleMaster, ServerId = 0xFF },
                new GuildListEntry { PlayerName = "RealPlayer", PlayerPosition = GuildPosition.NormalMember, ServerId = 0xFF },
            ],
            passLeadershipResult: true);

        await BotGuildHandler.LeaveAsync(context, "BotMaster").ConfigureAwait(false);

        guildServerMock.Verify(g => g.PassLeadershipAsync(runtimeGuildId, "BotMaster", "RealPlayer"), Times.Once);
        guildServerMock.Verify(g => g.KickMemberAsync(runtimeGuildId, "BotMaster"), Times.Once);
    }

    [Test]
    public async ValueTask LeaveAsync_HandoverFails_DoesNotKickMasterAsync()
    {
        var guildPersistentId = Guid.NewGuid();
        const uint runtimeGuildId = 77;
        var (context, guildServerMock) = CreateContext(
            guildPersistentId,
            runtimeGuildId,
            GuildPosition.GuildMaster,
            botNames: ["BotMaster"],
            members:
            [
                new GuildListEntry { PlayerName = "BotMaster", PlayerPosition = GuildPosition.GuildMaster, ServerId = 0xFF },
                new GuildListEntry { PlayerName = "RealPlayer", PlayerPosition = GuildPosition.NormalMember, ServerId = 0xFF },
            ],
            passLeadershipResult: false);

        await BotGuildHandler.LeaveAsync(context, "BotMaster").ConfigureAwait(false);

        guildServerMock.Verify(g => g.PassLeadershipAsync(runtimeGuildId, "BotMaster", "RealPlayer"), Times.Once);
        guildServerMock.Verify(g => g.KickMemberAsync(It.IsAny<uint>(), It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async ValueTask LeaveAsync_BotOnlyGuild_KicksWithoutHandoverAsync()
    {
        var guildPersistentId = Guid.NewGuid();
        const uint runtimeGuildId = 99;
        var (context, guildServerMock) = CreateContext(
            guildPersistentId,
            runtimeGuildId,
            GuildPosition.GuildMaster,
            botNames: ["BotMaster", "BotMate"],
            members:
            [
                new GuildListEntry { PlayerName = "BotMaster", PlayerPosition = GuildPosition.GuildMaster, ServerId = 0xFF },
                new GuildListEntry { PlayerName = "BotMate", PlayerPosition = GuildPosition.NormalMember, ServerId = 0xFF },
            ],
            passLeadershipResult: true);

        await BotGuildHandler.LeaveAsync(context, "BotMaster").ConfigureAwait(false);

        guildServerMock.Verify(g => g.PassLeadershipAsync(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        guildServerMock.Verify(g => g.KickMemberAsync(runtimeGuildId, "BotMaster"), Times.Once);
    }

    private static (IGameServerContext Context, Mock<IGuildServer> GuildServerMock) CreateContext(
        Guid guildPersistentId,
        uint runtimeGuildId,
        GuildPosition position,
        IReadOnlyCollection<string> botNames,
        IReadOnlyList<GuildListEntry> members,
        bool passLeadershipResult)
    {
        var guildServerMock = new Mock<IGuildServer>();
        guildServerMock.Setup(g => g.GetGuildIdAsync(guildPersistentId)).Returns(new ValueTask<uint>(runtimeGuildId));
        guildServerMock.Setup(g => g.GetGuildListAsync(runtimeGuildId)).Returns(new ValueTask<IImmutableList<GuildListEntry>>(members.ToImmutableList()));
        guildServerMock.Setup(g => g.PassLeadershipAsync(runtimeGuildId, It.IsAny<string>(), It.IsAny<string>())).Returns(new ValueTask<bool>(passLeadershipResult));
        guildServerMock.Setup(g => g.KickMemberAsync(runtimeGuildId, It.IsAny<string>())).Returns(ValueTask.CompletedTask);

        var guildContextMock = new Mock<IGuildServerContext>();
        guildContextMock.Setup(g => g.GetGuildMembershipAsync(It.IsAny<string>()))
            .Returns(new ValueTask<GuildMembership?>(new GuildMembership(Guid.NewGuid(), guildPersistentId, position, null)));

        var playerContextMock = new Mock<IPlayerContext>();
        playerContextMock.Setup(p => p.ReadBotAccountKeysAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<IReadOnlySet<string>>(botNames.ToHashSet(StringComparer.OrdinalIgnoreCase)));

        var providerMock = new Mock<IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewGuildContext()).Returns(guildContextMock.Object);
        providerMock.Setup(p => p.CreateNewPlayerContext(It.IsAny<DataModel.Configuration.GameConfiguration>())).Returns(playerContextMock.Object);

        var contextMock = new Mock<IGameServerContext>();
        contextMock.SetupGet(c => c.GuildServer).Returns(guildServerMock.Object);
        contextMock.SetupGet(c => c.PersistenceContextProvider).Returns(providerMock.Object);
        contextMock.SetupGet(c => c.Configuration).Returns(new DataModel.Configuration.GameConfiguration());
        contextMock.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        return (contextMock.Object, guildServerMock);
    }
}
