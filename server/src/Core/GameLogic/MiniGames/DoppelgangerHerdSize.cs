// <copyright file="DoppelgangerHerdSize.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How large the herds are from a time on.</summary>
public class DoppelgangerHerdSize
{
    /// <summary>Gets or sets the time after the beginning.</summary>
    public TimeSpan StartsAfter { get; set; }

    /// <summary>Gets or sets the number of monsters for one player. Each further player adds one.</summary>
    public int BaseCount { get; set; }
}
