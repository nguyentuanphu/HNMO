// <copyright file="CastleSiegePendingReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A pending reward of the castle siege.
/// </summary>
[AggregateRoot]
public class CastleSiegePendingReward
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the character.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the id of the definition of the item.</summary>
    public Guid ItemDefinitionId { get; set; }
}
