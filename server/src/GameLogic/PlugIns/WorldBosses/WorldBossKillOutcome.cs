// <copyright file="WorldBossKillOutcome.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using System.Globalization;
using HNMO.GameLogic.PlugIns.Missions;

/// <summary>
/// A participant who dealt damage to a killed world boss.
/// </summary>
/// <param name="CharacterId">The character identifier.</param>
/// <param name="Login">The account login name.</param>
/// <param name="Name">The character name.</param>
/// <param name="Rank">The 1-based damage rank.</param>
public sealed record WorldBossKillParticipant(string CharacterId, string Login, string Name, int Rank);

/// <summary>
/// The result of a kill: the record for the website and the admin panel, and the rewards which were earned.
/// </summary>
/// <param name="Record">The record.</param>
/// <param name="Rewards">The rewards by character id.</param>
/// <param name="Participants">All participants who dealt damage, ordered by rank.</param>
public sealed record WorldBossKillOutcome(
    WorldBossKillRecord Record,
    IReadOnlyDictionary<string, List<WorldBossOwedReward>> Rewards,
    IReadOnlyList<WorldBossKillParticipant>? Participants = null);
