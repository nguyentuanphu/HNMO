// <copyright file="MiniGameChangeEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A change during a mini game.
/// </summary>
[Cloneable]
public partial class MiniGameChangeEvent
{
    /// <summary>Gets or sets the index.</summary>
    public int Index { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the message.</summary>
    public LocalizedString Message { get; set; }

    /// <summary>Gets or sets the target which has to be killed.</summary>
    public KillTarget Target { get; set; }

    /// <summary>Gets or sets the minimum level of the target, if there is one.</summary>
    public short? MinimumTargetLevel { get; set; }

    /// <summary>Gets or sets the number of kills.</summary>
    public short NumberOfKills { get; set; }

    /// <summary>Gets or sets a value indicating whether the number of kills is multiplied by the players.</summary>
    public bool MultiplyKillsByPlayers { get; set; }

    /// <summary>Gets or sets the definition of the target.</summary>
    public virtual MonsterDefinition? TargetDefinition { get; set; }

    /// <summary>Gets or sets the area in which monsters appear.</summary>
    [MemberOfAggregate]
    public virtual MonsterSpawnArea? SpawnArea { get; set; }

    /// <summary>Gets the changes of the terrain.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameTerrainChange> TerrainChanges { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => $"{this.Index}: {this.Description}";
}
