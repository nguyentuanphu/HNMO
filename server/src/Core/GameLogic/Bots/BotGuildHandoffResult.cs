// <copyright file="BotGuildHandoffResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Decision produced before removing a bot that leads a guild.</summary>
/// <param name="CanRemoveBot">True when the bot may safely be removed (either handed off or bot-only guild).</param>
/// <param name="DeleteBotOnlyGuild">True only when zero real players are in the guild so the guild goes with its bot master.</param>
/// <param name="NewMasterCharacterId">Character ID promoted to guild master when handed off.</param>
/// <param name="NewMasterName">Character name promoted to guild master when handed off.</param>
/// <param name="WarningMessage">Warning logged if handoff failed and the bot must stay.</param>
public sealed record BotGuildHandoffResult(
    bool CanRemoveBot,
    bool DeleteBotOnlyGuild,
    Guid? NewMasterCharacterId,
    string? NewMasterName,
    string WarningMessage);
