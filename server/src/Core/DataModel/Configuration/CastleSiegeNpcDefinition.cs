// <copyright file="CastleSiegeNpcDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// The definition of an NPC of the castle siege.
/// </summary>
[Cloneable]
public partial class CastleSiegeNpcDefinition
{
    /// <summary>Gets or sets the definition of the NPC.</summary>
    public virtual MonsterDefinition? MonsterDefinition { get; set; }

    /// <summary>Gets or sets the id of the instance.</summary>
    public byte InstanceId { get; set; }

    /// <summary>Gets or sets a value indicating whether the NPC is saved in the database.</summary>
    public bool IsPersistedToDatabase { get; set; }

    /// <summary>Gets or sets the default side.</summary>
    public CastleSiegeJoinSide DefaultSide { get; set; }

    /// <summary>Gets or sets the x-coordinate at which the NPC appears.</summary>
    public byte SpawnX { get; set; }

    /// <summary>Gets or sets the y-coordinate at which the NPC appears.</summary>
    public byte SpawnY { get; set; }

    /// <summary>Gets or sets the direction.</summary>
    public Direction Direction { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.CastleNpcSummary, this.MonsterDefinition, this.InstanceId, this.SpawnX, this.SpawnY);
}
