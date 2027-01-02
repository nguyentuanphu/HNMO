// <copyright file="PlayerAttack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pet;

/// <summary>The attacks of a character in the world, and what they cost its weapons and ammunition.</summary>
/// <remarks>
/// Unconfirmed: a weapon wears off and ammunition is used after the target has got the hit, also by a miss; the durability of the
/// worn ammunition is its amount, and what is used up stays there without any amount.
/// Pentagrams are wired via <see cref="Pentagram.PentagramService"/> and host damage modifiers via <see cref="PlugIns.CombatDamageLimitsPlugIn"/>.
/// </remarks>
internal sealed class PlayerAttack : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Player _player;
    private readonly IInventoryStorage _inventory;
    private readonly PlayerFight _fight;
    private readonly IRandomizer _random;
    private readonly SkillEffects _effects;
    private readonly GivenAttribute _ammunition;

    /// <summary>Initializes a new instance of the <see cref="PlayerAttack"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="inventory">The bag and the worn items.</param>
    /// <param name="fight">The other side of a fight.</param>
    /// <param name="random">The random source.</param>
    public PlayerAttack(Player player, ItemAwareAttributeSystem attributes, IInventoryStorage inventory, PlayerFight fight, IRandomizer random)
    {
        this._player = player;
        this._inventory = inventory;
        this._fight = fight;
        this._random = random;
        this._effects = new(attributes, player.GameContext.Clock, random);
        inventory.EquippedItemsChanged += this.OnEquippedItemsChanged;
        this._ammunition = new(attributes, Stats.AmmunitionAmount);
        this.CountAmmunition();
    }

    /// <summary>Makes an effect which the player gives to itself.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <returns>The effect; <c>null</c> if it wouldn't last.</returns>
    public MagicEffect? CreateOwnEffect(MagicEffectDefinition definition) => this._effects.CreateOwn(definition, this._player);

    /// <summary>Makes an effect which the player has for a given time.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <param name="duration">How long it lasts.</param>
    /// <returns>The effect; <c>null</c> if there can't be one without a hit.</returns>
    public MagicEffect? CreateOwnEffect(MagicEffectDefinition definition, TimeSpan duration) => this._effects.CreateOwn(definition, this._player, duration);

    /// <summary>Attacks a target.</summary>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill, if there is one.</param>
    /// <param name="isCombo">Whether the skill completed a combo.</param>
    /// <param name="damageFactor">The damage factor of the skill.</param>
    /// <returns>The hit, which can be a miss; <c>null</c> if there was no attack.</returns>
    public async ValueTask<HitResult?> ExecuteAsync(IAttackable target, AttackSkill? skill, bool isCombo, double damageFactor)
    {
        if (!this._fight.IsAlive || !target.IsAlive || this._player.CurrentMap is not { } map || target.CurrentMap != map)
        {
            return null;
        }

        var pentagrams = Pentagram.PentagramService.BuildClash(this._player, target);
        var attack = new Attack(this._player.GameContext.Realm, this._player, target, skill)
        {
            IsCombo = isCombo,
            DamageFactor = damageFactor,
            MapNumber = map.Definition.Number,
            IsDuel = this._player.GetDuelOpponent() == target,
            IsInChaosCastle = this._player.CurrentMiniGame is MiniGames.ChaosCastleGame,
            Pentagrams = pentagrams,
            Adjustments = PlugIns.CombatDamageLimitsPlugIn.GetAdjustments(this._player.GameContext, this._player),
        };
        var hit = DamageCalculator.CalculateHit(attack, this._random) with { IsFromSkill = skill is not null };
        if (target is SoccerBall)
        {
            hit = hit with { Hit = new(0, 0, hit.Hit.Attributes) };
        }

        this._player.RecordLastAttackTarget(target);
        (this._player.PetCommandManager as RavenCommandManager)?.OnOwnerAttacked(target);
        await target.TakeHitAsync(hit, this._player).ConfigureAwait(false);
        if (pentagrams is not null && hit.ElementalDamage > 0 && target is IIdentifiable identifiable)
        {
            this._player.Show<Views.IHnmoPentagramViewPlugIn>(x => x.ShowElementalHitAsync(identifiable.Id, hit.ElementalDamage, (byte)pentagrams.AttackerElement));
        }

        this.UseAmmunition(hit.Hit.Attributes);
        this.WearOff(hit.Hit.PetDamage);
        if (skill is not null)
        {
            await this._effects.ApplyAsync(skill, this._player, target, hit.Hit).ConfigureAwait(false);
        }
        else
        {
            await this._effects.TryApplyAttributeProcsAsync(this._player, target, hit.Hit).ConfigureAwait(false);
        }

        return hit;
    }

    /// <summary>Lets the effect of a skill work on somebody, without an attack.</summary>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if the effect works.</returns>
    public ValueTask<bool> ApplyEffectAsync(IAttackable target, AttackSkill skill) => this._effects.ApplyAsync(skill, this._player, target, default);

    /// <summary>Gets what an effect changes, for effects which work at once.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <returns>The attributes and the values.</returns>
    public IReadOnlyList<(AttributeDefinition Attribute, float Value)> GetEffectValues(MagicEffectDefinition definition) => this._effects.GetValues(definition);

    /// <inheritdoc />
    public void Dispose() => this._inventory.EquippedItemsChanged -= this.OnEquippedItemsChanged;

    private void WearOff(int petDamage)
    {
        if (petDamage > 0)
        {
            var attributes = this._fight.CombatAttributes;
            var durationIncrease = this._player.Attributes is { } raw
                ? Math.Max(0f, raw[Stats.WeaponAndArmorDurationIncrease]) + Math.Max(0f, raw[Stats.WeaponDurationIncrease])
                : 0f;
            var slot = ItemWear.SelectWeaponSlot(attributes[CombatAttribute.HasDoubleWield] > 0, this._random);
            this._fight.WearOff(slot, ItemWear.GetWeaponLoss(petDamage, attributes[CombatAttribute.DurabilityReductionFactor], durationIncrease));
        }
    }

    private void UseAmmunition(DamageAttributes attributes)
    {
        lock (this._lock)
        {
            var used = this._ammunition.Value - ItemWear.GetRemainingAmmunition(this._fight.CombatAttributes, attributes);
            if (this._inventory.EquippedAmmunitionItem is { } item)
            {
                this._fight.WearOff(item.ItemSlot, used);
                this.CountAmmunition();
            }
        }
    }

    private void CountAmmunition() => this._ammunition.Value = (float)(this._inventory.EquippedAmmunitionItem?.Durability ?? 0);

    private void OnEquippedItemsChanged(object? sender, EquippedItemsChangedEventArgs e) => this.CountAmmunition();
}
