// <copyright file="LiveEventParticipantDot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Read-only participant dot in a live event snapshot (no account login or interaction data).</summary>
/// <param name="Name">The character name.</param>
/// <param name="X">The X coordinate.</param>
/// <param name="Y">The Y coordinate.</param>
/// <param name="Alive">Whether the participant is currently alive.</param>
public sealed record LiveEventParticipantDot(string Name, byte X, byte Y, bool Alive);
