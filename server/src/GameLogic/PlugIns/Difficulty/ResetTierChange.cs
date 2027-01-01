// <copyright file="ResetTierChange.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Difficulty;

using HNMO.GameLogic.PlugIns.ResetOptions;

/// <summary>What a difficulty preset has changed in one reset tier.</summary>
public sealed class ResetTierChange
{
    /// <summary>Gets or sets the lowest reset count of the tier.</summary>
    public int FromResets { get; set; }

    /// <summary>Gets or sets the highest reset count of the tier.</summary>
    public int ToResets { get; set; }

    /// <summary>Gets or sets the level from which the tier counts.</summary>
    public int FromLevel { get; set; }

    /// <summary>Gets or sets the needed level before the preset.</summary>
    public int OldLevel { get; set; }

    /// <summary>Gets or sets the needed level of the preset.</summary>
    public int NewLevel { get; set; }

    /// <summary>Gets or sets the Zen before the preset.</summary>
    public int OldZen { get; set; }

    /// <summary>Gets or sets the Zen of the preset.</summary>
    public int NewZen { get; set; }

    /// <summary>Tells whether this is the tier.</summary>
    /// <param name="tier">The tier.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool IsOf(ResetTier tier) => (tier.FromResets, tier.ToResets, tier.FromLevel) == (this.FromResets, this.ToResets, this.FromLevel);
}
