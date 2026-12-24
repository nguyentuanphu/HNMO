// <copyright file="CastleSiegeGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A gate of the castle. It comes closed.</summary>
public sealed class CastleSiegeGate : CastleSiegeStructure, ICastleSiegeNpc
{
    /// <summary>Initializes a new instance of the <see cref="CastleSiegeGate"/> class.</summary>
    /// <param name="battle">The battle.</param>
    /// <param name="runtime">Its place in the siege.</param>
    /// <param name="spawnArea">Its place on the map, with its highest health.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    /// <param name="startHealth">The health with which it comes.</param>
    /// <param name="defense">Its defense.</param>
    internal CastleSiegeGate(CastleSiegeBattle battle, CastleSiegeNpcRuntime runtime, MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, int startHealth, int defense)
        : base(battle, spawnArea, definition, map, startHealth, defense)
    {
        this.Runtime = runtime;
        this.Area = CastleSiegeRules.GetGateArea(new(spawnArea.X1, spawnArea.Y1));
        var fixedTiles = new HashSet<(byte X, byte Y)>();
        for (int x = this.Area.StartX; x <= this.Area.EndX; x++)
        {
            for (int y = this.Area.StartY; y <= this.Area.EndY; y++)
            {
                if (!map.Terrain.WalkMap[x, y])
                {
                    fixedTiles.Add(((byte)x, (byte)y));
                }
            }
        }

        this.FixedTiles = fixedTiles;
    }

    /// <inheritdoc />
    public CastleSiegeNpcRuntime Runtime { get; }

    /// <summary>Gets a value indicating whether it's open.</summary>
    public bool IsOpen { get; internal set; }

    /// <summary>Gets a value indicating whether nobody can pass it.</summary>
    public bool IsBlocking => this.IsAlive && !this.IsOpen;

    /// <summary>Gets the tiles which it blocks.</summary>
    public (byte StartX, byte StartY, byte EndX, byte EndY) Area { get; }

    /// <inheritdoc />
    public override CombatantKind Kind => CombatantKind.SiegeStructure;

    /// <inheritdoc />
    public override CastleSiegeJoinSide Side => CastleSiegeJoinSide.Defense;

    /// <summary>Gets the tiles of its area on which nobody can walk, also while it's open.</summary>
    internal IReadOnlySet<(byte X, byte Y)> FixedTiles { get; }
}
