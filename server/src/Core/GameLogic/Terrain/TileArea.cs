// <copyright file="TileArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A rectangle of tiles, including its last column and row.
/// </summary>
/// <param name="X1">The first column.</param>
/// <param name="Y1">The first row.</param>
/// <param name="X2">The last column.</param>
/// <param name="Y2">The last row.</param>
public readonly record struct TileArea(byte X1, byte Y1, byte X2, byte Y2);
