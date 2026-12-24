// <copyright file="CastleSiegeStructure.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;

/// <summary>Something of the castle siege which can be destroyed.</summary>
public abstract class CastleSiegeStructure : AttackableNpcBase
{
    private readonly CastleSiegeBattle _battle;
    private readonly int _startHealth;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeStructure"/> class.</summary>
    /// <param name="battle">The battle.</param>
    /// <param name="spawnArea">Its place, with its highest health.</param>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    /// <param name="startHealth">The health with which it comes.</param>
    /// <param name="defense">Its defense.</param>
    private protected CastleSiegeStructure(CastleSiegeBattle battle, MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, int startHealth, int defense)
        : base(spawnArea, definition, map, battle.Clock)
    {
        this._battle = battle;
        this._startHealth = startHealth;
        this.Attributes.AddElement(new SimpleElement(defense - this.Attributes[Stats.DefenseBase], AggregateType.AddRaw), Stats.DefenseBase);
    }

    /// <summary>Gets the side to which it belongs.</summary>
    public abstract CastleSiegeJoinSide Side { get; }

    /// <summary>Gets the highest health.</summary>
    public int MaximumHealth => (int)this.Attributes[Stats.MaximumHealth];

    /// <inheritdoc />
    /// <remarks>Only the players of another side can hurt it, and their pets and summoned monsters.</remarks>
    public override ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
        => (attacker as Player ?? attacker.Owner as Player) is { } player && this._battle.IsEnemy(player, this) is true ? base.TakeHitAsync(hit, attacker) : default;

    /// <summary>Takes over what was bought or repaired. The health can only grow.</summary>
    /// <param name="maximumHealth">The highest health.</param>
    /// <param name="health">The health.</param>
    /// <param name="defense">The defense.</param>
    internal void Improve(int maximumHealth, int health, int defense)
    {
        this.Attributes.AddElement(new SimpleElement(maximumHealth - this.Attributes[Stats.MaximumHealth], AggregateType.AddRaw), Stats.MaximumHealth);
        this.Attributes.AddElement(new SimpleElement(defense - this.Attributes[Stats.DefenseBase], AggregateType.AddRaw), Stats.DefenseBase);
        this.Heal((uint)Math.Max(0, health - this.CurrentHealth));
    }

    /// <inheritdoc />
    protected override int GetStartHealth(int maximum) => Math.Min(maximum, this._startHealth);

    /// <inheritdoc />
    protected override ValueTask OnKilledAsync(DeathInformation death) => this._battle.OnDestroyedAsync(this);
}
