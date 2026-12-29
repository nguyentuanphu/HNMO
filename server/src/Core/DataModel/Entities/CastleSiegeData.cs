// <copyright file="CastleSiegeData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The data of the castle siege.
/// </summary>
[AggregateRoot]
public class CastleSiegeData
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the guild which owns the castle, if there is one.</summary>
    public Guid? OwnerGuildId { get; set; }

    /// <summary>Gets or sets a value indicating whether the castle is occupied.</summary>
    public bool IsOccupied { get; set; }

    /// <summary>Gets or sets the tax for chaos.</summary>
    public byte TaxChaos { get; set; }

    /// <summary>Gets or sets the tax for stores.</summary>
    public byte TaxStore { get; set; }

    /// <summary>Gets or sets the tax for hunting.</summary>
    public int TaxHunt { get; set; }

    /// <summary>Gets or sets a value indicating whether the hunt zone is enabled.</summary>
    public bool IsHuntZoneEnabled { get; set; }

    /// <summary>Gets or sets the money of the tribute.</summary>
    public long TributeMoney { get; set; }

    /// <summary>Gets or sets the number of Lord's Mix uses in the current period.</summary>
    public int LordsMixCount { get; set; }

    /// <summary>Gets or sets the UTC date of the current Lord's Mix period.</summary>
    public DateTime? LordsMixCountDate { get; set; }

    /// <summary>Gets the states of the NPCs.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeNpcState> NpcStates { get; protected set; } = null!;

    /// <summary>Gets the guilds.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeGuild> Guilds { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.IsOccupied ? $"Castle owned by guild {this.OwnerGuildId}" : "Castle unoccupied";
}
