// <copyright file="KanturuTransitionDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How the players go from Maya to the Nightmare.</summary>
public class KanturuTransitionDefinition
{
    /// <summary>Gets or sets how long the client shows it.</summary>
    public TimeSpan CinematicDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the X of the place to which they go.</summary>
    public byte EntryPointX { get; set; }

    /// <summary>Gets or sets the Y of the place to which they go.</summary>
    public byte EntryPointY { get; set; }

    /// <summary>Gets or sets the time between the way and its animation.</summary>
    public TimeSpan WarpAnimationDelay { get; set; } = TimeSpan.FromMilliseconds(200);
}
