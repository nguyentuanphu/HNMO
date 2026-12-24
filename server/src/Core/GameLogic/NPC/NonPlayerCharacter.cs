// <copyright file="NonPlayerCharacter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// Somebody on a map who isn't a player.
/// </summary>
/// <param name="spawnArea">The area where it appears.</param>
/// <param name="definition">The kind of character.</param>
/// <param name="map">The map.</param>
public class NonPlayerCharacter(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map) : ObservableObject, ILocateable, ISupportIdUpdate, IRotatable
{
    /// <summary>Gets the area where it appears.</summary>
    public MonsterSpawnArea SpawnArea { get; } = spawnArea;

    /// <summary>Gets the kind of character.</summary>
    public MonsterDefinition Definition { get; } = definition;

    /// <inheritdoc cref="ISupportIdUpdate.Id" />
    public ushort Id { get; set; }

    /// <summary>Gets the map.</summary>
    public GameMap CurrentMap { get; } = map;

    /// <inheritdoc />
    GameMap? ILocateable.CurrentMap => this.CurrentMap;

    /// <inheritdoc />
    public Point Position { get; set; }

    /// <inheritdoc />
    public Direction Rotation { get; set; }

    /// <summary>Gets or sets a value indicating whether no client knows about it. It has to be set before it comes to the map.</summary>
    internal bool IsHidden { get; set; }
}
