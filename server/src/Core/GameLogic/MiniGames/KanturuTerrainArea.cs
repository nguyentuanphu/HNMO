// <copyright file="KanturuTerrainArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>A part of the map of the Kanturu event.</summary>
public class KanturuTerrainArea
{
    /// <summary>Gets or sets the lowest X.</summary>
    public byte StartX { get; set; }

    /// <summary>Gets or sets the lowest Y.</summary>
    public byte StartY { get; set; }

    /// <summary>Gets or sets the highest X.</summary>
    public byte EndX { get; set; }

    /// <summary>Gets or sets the highest Y.</summary>
    public byte EndY { get; set; }
}
