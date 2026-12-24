// <copyright file="CastleSiegeGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A gate of the castle. It comes closed.</summary>
public sealed class CastleSiegeGate : CastleSiegeStructure
{
    /// <summary>Initializes a new instance of the <see cref="CastleSiegeGate"/> class.</summary>
    /// <inheritdoc cref="CastleSiegeStructure(CastleSiegeBattle, MonsterSpawnArea, MonsterDefinition, GameMap, int, int)" />
    internal CastleSiegeGate(CastleSiegeBattle battle, MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, int startHealth, int defense)
        : base(battle, spawnArea, definition, map, startHealth, defense)
    {
        this.Area = CastleSiegeRules.GetGateArea(new(spawnArea.X1, spawnArea.Y1));
    }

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
}
