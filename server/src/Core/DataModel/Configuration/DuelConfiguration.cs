// <copyright file="DuelConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The configuration of duels.
/// </summary>
[Cloneable]
public partial class DuelConfiguration
{
    /// <summary>Gets or sets the maximum score.</summary>
    public int MaximumScore { get; set; }

    /// <summary>Gets or sets the fee for the entrance.</summary>
    public int EntranceFee { get; set; }

    /// <summary>Gets or sets the minimum level of characters.</summary>
    public int MinimumCharacterLevel { get; set; }

    /// <summary>Gets or sets the maximum number of spectators in a duel room.</summary>
    public int MaximumSpectatorsPerDuelRoom { get; set; }

    /// <summary>Gets or sets the exit.</summary>
    public virtual ExitGate? Exit { get; set; }

    /// <summary>Gets the areas for duels.</summary>
    [MemberOfAggregate]
    public virtual ICollection<DuelArea> DuelAreas { get; protected set; } = null!;
}
