// <copyright file="LiveEventMonsterDot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Read-only alive monster dot in a live event snapshot.</summary>
/// <param name="TypeNumber">The monster definition number.</param>
/// <param name="X">The X coordinate.</param>
/// <param name="Y">The Y coordinate.</param>
public sealed record LiveEventMonsterDot(short TypeNumber, byte X, byte Y);
