// <copyright file="PlayerKillPenaltyExemptionArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Two players who fight each other, and whether a kill has a penalty.</summary>
/// <param name="killer">The player who attacks.</param>
/// <param name="victim">The player who is attacked.</param>
/// <remarks>Unconfirmed: the names.</remarks>
public class PlayerKillPenaltyExemptionArgs(Player killer, Player victim)
{
    /// <summary>Gets the player who attacks.</summary>
    public Player Killer { get; } = killer;

    /// <summary>Gets the player who is attacked.</summary>
    public Player Victim { get; } = victim;

    /// <summary>Gets or sets a value indicating whether a kill has no penalty. Then the victim has no right of self-defense either.</summary>
    public bool IsExempted { get; set; }
}
