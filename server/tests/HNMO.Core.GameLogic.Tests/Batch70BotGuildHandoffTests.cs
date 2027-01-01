// <copyright file="Batch70BotGuildHandoffTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Bots;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch #70 Point 5: guild lead handoff order, keeping bot on failure, never deleting real-player guilds, and bot-only deletion.</summary>
[TestFixture]
internal sealed class Batch70BotGuildHandoffTests
{
    /// <summary>Successor order prefers AssistantMaster, then BattleMaster, then alphabetical real member.</summary>
    [Test]
    public void SelectSuccessorPrefersAssistantThenBattleMasterThenName()
    {
        var botMaster = new BotGuildMemberCandidate(Guid.NewGuid(), "BotLead", true, GuildPosition.GuildMaster);
        var normalB = new BotGuildMemberCandidate(Guid.NewGuid(), "Bravo", false, GuildPosition.NormalMember);
        var normalA = new BotGuildMemberCandidate(Guid.NewGuid(), "Alpha", false, GuildPosition.NormalMember);
        var bm = new BotGuildMemberCandidate(Guid.NewGuid(), "ZuluBM", false, GuildPosition.BattleMaster);
        var assist = new BotGuildMemberCandidate(Guid.NewGuid(), "OmegaAssist", false, GuildPosition.AssistantMaster);

        Assert.Multiple(() =>
        {
            Assert.That(BotGuildHandoff.SelectSuccessor([botMaster, normalB, normalA, bm, assist]), Is.EqualTo(assist));
            Assert.That(BotGuildHandoff.SelectSuccessor([botMaster, normalB, normalA, bm]), Is.EqualTo(bm));
            Assert.That(BotGuildHandoff.SelectSuccessor([botMaster, normalB, normalA]), Is.EqualTo(normalA));
            Assert.That(BotGuildHandoff.SelectSuccessor([botMaster]), Is.Null);
        });
    }

    /// <summary>Covers handoff success, transfer failure keeping bot, and bot-only guild deletion.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PrepareBotMasterRemovalHandlesHandoffFailureAndBotOnlyAsync()
    {
        var botMaster = new BotGuildMemberCandidate(Guid.NewGuid(), "BotLead", true, GuildPosition.GuildMaster);
        var realPlayer = new BotGuildMemberCandidate(Guid.NewGuid(), "RealHero", false, GuildPosition.NormalMember);

        var ok = await BotGuildHandoff.PrepareBotMasterRemovalAsync("Heroes", [botMaster, realPlayer], _ => new ValueTask<bool>(true), NullLogger.Instance).ConfigureAwait(false);
        var failed = await BotGuildHandoff.PrepareBotMasterRemovalAsync("Heroes", [botMaster, realPlayer], _ => new ValueTask<bool>(false), NullLogger.Instance).ConfigureAwait(false);
        var botOnly = await BotGuildHandoff.PrepareBotMasterRemovalAsync("Bots", [botMaster], _ => new ValueTask<bool>(false), NullLogger.Instance).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That((ok.CanRemoveBot, ok.DeleteBotOnlyGuild, ok.NewMasterCharacterId), Is.EqualTo((true, false, realPlayer.CharacterId)));
            Assert.That((failed.CanRemoveBot, failed.DeleteBotOnlyGuild), Is.EqualTo((false, false)));
            Assert.That(failed.WarningMessage, Is.Not.Empty);
            Assert.That((botOnly.CanRemoveBot, botOnly.DeleteBotOnlyGuild), Is.EqualTo((true, true)));
        });
    }
}
