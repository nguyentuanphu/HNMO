// <copyright file="CastleSiegeNpcState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The state of an NPC of the castle siege.
/// </summary>
public class CastleSiegeNpcState
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the id of the instance.</summary>
    public byte InstanceId { get; set; }

    /// <summary>Gets or sets the level of the defense.</summary>
    public byte DefenseLevel { get; set; }

    /// <summary>Gets or sets the level of the regeneration.</summary>
    public byte RegenLevel { get; set; }

    /// <summary>Gets or sets the level of the life.</summary>
    public byte LifeLevel { get; set; }

    /// <summary>Gets or sets the current health points.</summary>
    public int CurrentHp { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"NPC {this.MonsterNumber} #{this.InstanceId} (HP={this.CurrentHp})";
}
