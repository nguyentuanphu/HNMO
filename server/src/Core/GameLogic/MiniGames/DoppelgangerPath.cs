// <copyright file="DoppelgangerPath.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The way of the monsters on one map.</summary>
public class DoppelgangerPath
{
    /// <summary>Gets or sets the number of the map.</summary>
    public short MapNumber { get; set; }

    /// <summary>Gets or sets the areas in the order of the way. The last one is the magic circle.</summary>
    public IList<DoppelgangerPathArea> Areas { get; set; } = [];
}
