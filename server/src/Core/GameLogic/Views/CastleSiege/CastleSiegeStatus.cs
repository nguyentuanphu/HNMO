// <copyright file="CastleSiegeStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>How far the siege is.</summary>
/// <param name="State">The state.</param>
/// <param name="StateStart">When the state began, in the time zone of the server. The smallest and the largest date stand for no date.</param>
/// <param name="StateEnd">When the state ends.</param>
/// <param name="BattleStart">When the battle begins, or has begun.</param>
/// <param name="OwnerGuildName">The name of the guild which owns the castle; empty if there is none.</param>
/// <param name="OwnerGuildMasterName">The name of its master; empty if it isn't known.</param>
/// <param name="RemainingTime">The time until the state ends.</param>
public sealed record CastleSiegeStatus(CastleSiegeState State, DateTime StateStart, DateTime StateEnd, DateTime BattleStart, string OwnerGuildName, string OwnerGuildMasterName, TimeSpan RemainingTime);
