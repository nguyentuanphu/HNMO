// <copyright file="BotGuildMemberCandidate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.Interfaces;

/// <summary>Snapshot of a guild member considered for leadership handoff when a bot guild master is removed.</summary>
/// <param name="CharacterId">Character identifier.</param>
/// <param name="Name">Character name.</param>
/// <param name="IsBot">Whether this member is a bot.</param>
/// <param name="Position">Current guild position.</param>
public sealed record BotGuildMemberCandidate(Guid CharacterId, string Name, bool IsBot, GuildPosition Position);
