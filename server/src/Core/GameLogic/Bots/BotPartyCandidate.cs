// <copyright file="BotPartyCandidate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>A bot which could be in a party.</summary>
/// <param name="Bot">The bot.</param>
/// <param name="Build">What it becomes.</param>
/// <param name="Level">Its level, with those of its resets.</param>
public sealed record BotPartyCandidate(Player Bot, BotBuild Build, double Level);
