// <copyright file="InvasionSpawnConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;

/// <summary>A kind of monster of an invasion.</summary>
public class InvasionSpawnConfiguration
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public ushort MonsterId { get; set; }

    /// <summary>Gets or sets how many appear on each map.</summary>
    [Range(1, 254)]
    public ushort Count { get; set; } = 1;

    /// <summary>Gets or sets the numbers of the maps on which they can appear.</summary>
    public IList<ushort> MapIds { get; set; } = [];

    /// <summary>Gets or sets on which of these maps they appear.</summary>
    public SpawnMapStrategy MapStrategy { get; set; }

    /// <summary>Gets or sets the x-coordinate. Without both coordinates each one gets another place.</summary>
    public byte? X { get; set; }

    /// <summary>Gets or sets the y-coordinate.</summary>
    public byte? Y { get; set; }

    /// <summary>Gets or sets a value indicating whether everybody hears who has killed one.</summary>
    public bool AnnounceDeath { get; set; }
}
