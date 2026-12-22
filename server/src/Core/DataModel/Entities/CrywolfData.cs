// <copyright file="CrywolfData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The state of Crywolf.
/// </summary>
[AggregateRoot]
public class CrywolfData
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets a value indicating whether it is occupied.</summary>
    public bool IsOccupied { get; set; }

    /// <summary>Gets or sets a value indicating whether the war is running.</summary>
    public bool IsWarRunning { get; set; }

    /// <summary>Gets or sets the start of the war.</summary>
    public DateTime? WarStart { get; set; }

    /// <summary>Gets or sets the end of the last battle.</summary>
    public DateTime? LastBattleEnd { get; set; }
}
