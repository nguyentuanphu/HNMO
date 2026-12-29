// <copyright file="MuRummyCard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

/// <summary>A single Mu Rummy card (color 1..3, number 1..8).</summary>
/// <param name="Color">Card color (1..3).</param>
/// <param name="Number">Card number (1..8).</param>
public readonly record struct MuRummyCard(int Color, int Number);
