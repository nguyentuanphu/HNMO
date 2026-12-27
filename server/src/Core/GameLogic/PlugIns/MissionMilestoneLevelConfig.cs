// <copyright file="MissionMilestoneLevelConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Defines a level milestone coin reward.</summary>
public class MissionMilestoneLevelConfig
{
    /// <summary>Gets or sets the required character level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the coins awarded upon reaching the level.</summary>
    public int Coins { get; set; }
}
