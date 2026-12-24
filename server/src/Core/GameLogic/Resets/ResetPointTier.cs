// <copyright file="ResetPointTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

/// <summary>The points for a reset, from some number of resets on.</summary>
public class ResetPointTier
{
    /// <summary>Gets or sets the number of the first reset for which it counts.</summary>
    public int MinimumResetCount { get; set; }

    /// <summary>Gets or sets the points for each of these resets.</summary>
    public int PointsGranted { get; set; }
}
