// <copyright file="CastleSiegeStatue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>A guardian statue, which recovers by itself.</summary>
public sealed class CastleSiegeStatue : CastleSiegeStructure
{
    private readonly int _regenerationPercent;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeStatue"/> class.</summary>
    /// <param name="battle">The battle.</param>
    /// <param name="spawnArea">Its place, with its highest health.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    /// <param name="startHealth">The health with which it comes.</param>
    /// <param name="defense">Its defense.</param>
    /// <param name="regenerationPercent">The part of the highest health which it recovers each second.</param>
    internal CastleSiegeStatue(CastleSiegeBattle battle, MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, int startHealth, int defense, int regenerationPercent)
        : base(battle, spawnArea, definition, map, startHealth, defense)
    {
        this._regenerationPercent = regenerationPercent;
    }

    /// <inheritdoc />
    public override CombatantKind Kind => CombatantKind.SiegeStructure;

    /// <inheritdoc />
    public override CastleSiegeJoinSide Side => CastleSiegeJoinSide.Defense;

    /// <summary>Recovers.</summary>
    internal void Regenerate() => this.Heal((uint)CastleSiegeRules.GetRegeneration(this.MaximumHealth, this._regenerationPercent));
}
