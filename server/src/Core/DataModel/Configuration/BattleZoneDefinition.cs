// <copyright file="BattleZoneDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// The definition of a battle zone.
/// </summary>
[Cloneable]
public partial class BattleZoneDefinition
{
    /// <summary>Gets or sets the type of the battle.</summary>
    public BattleType Type { get; set; }

    /// <summary>Gets or sets the x-coordinate of the spawn point of the left team, if there is one.</summary>
    public byte? LeftTeamSpawnPointX { get; set; }

    /// <summary>Gets or sets the y-coordinate of the spawn point of the left team.</summary>
    public byte LeftTeamSpawnPointY { get; set; }

    /// <summary>Gets or sets the x-coordinate of the spawn point of the right team, if there is one.</summary>
    public byte? RightTeamSpawnPointX { get; set; }

    /// <summary>Gets or sets the y-coordinate of the spawn point of the right team.</summary>
    public byte RightTeamSpawnPointY { get; set; }

    /// <summary>Gets or sets the ground.</summary>
    [MemberOfAggregate]
    public virtual Rectangle? Ground { get; set; }

    /// <summary>Gets or sets the left goal.</summary>
    [MemberOfAggregate]
    public virtual Rectangle? LeftGoal { get; set; }

    /// <summary>Gets or sets the right goal.</summary>
    [MemberOfAggregate]
    public virtual Rectangle? RightGoal { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.BattleZoneSummary, this.Type.GetEnumCaption());
}
