// <copyright file="GensMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A member of the gens.
/// </summary>
[AggregateRoot]
public class GensMember
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the character.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the type of the gens.</summary>
    public GensType Gens { get; set; }

    /// <summary>Gets or sets the contribution.</summary>
    public int Contribution { get; set; }

    /// <summary>Gets or sets the rank.</summary>
    public byte Rank { get; set; }

    /// <summary>Gets or sets the position in the ranking.</summary>
    public int RankingPosition { get; set; }

    /// <summary>Gets or sets the time of joining.</summary>
    public DateTime? JoinedAt { get; set; }

    /// <summary>Gets or sets the time of leaving.</summary>
    public DateTime? LeftAt { get; set; }

    /// <summary>Gets or sets the time at which the reward was claimed.</summary>
    public DateTime? RewardClaimedAt { get; set; }
}
