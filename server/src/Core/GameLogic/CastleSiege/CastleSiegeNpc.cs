// <copyright file="CastleSiegeNpc.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Something of the castle siege which can't be destroyed: the crown, a switch, a lever or a machine.</summary>
public sealed class CastleSiegeNpc : NonPlayerCharacter, ICastleSiegeNpc
{
    /// <summary>Initializes a new instance of the <see cref="CastleSiegeNpc"/> class.</summary>
    /// <param name="runtime">Its place in the siege.</param>
    /// <param name="spawnArea">Its place on the map.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    internal CastleSiegeNpc(CastleSiegeNpcRuntime runtime, MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map)
        : base(spawnArea, definition, map)
    {
        this.Runtime = runtime;
        this.Position = new(spawnArea.X1, spawnArea.Y1);
        this.Rotation = spawnArea.Direction;
    }

    /// <inheritdoc />
    public CastleSiegeNpcRuntime Runtime { get; }
}
