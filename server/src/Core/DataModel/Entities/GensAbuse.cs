// <copyright file="GensAbuse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The kills of a victim by a killer.
/// </summary>
[AggregateRoot]
public class GensAbuse
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the killer.</summary>
    public Guid KillerId { get; set; }

    /// <summary>Gets or sets the id of the victim.</summary>
    public Guid VictimId { get; set; }

    /// <summary>Gets or sets the number of kills.</summary>
    public int KillCount { get; set; }

    /// <summary>Gets or sets the time of the last kill.</summary>
    public DateTime LastKillAt { get; set; }
}
