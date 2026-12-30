// <copyright file="PlayerFight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>What happens to the health, the mana and the shield of a character in the world.</summary>
/// <remarks>
/// Unconfirmed: every hit wears off the armor, also a miss, after the draw for the reflection; the client is told each value
/// which changes, except for what it sees by the hit itself; a hit is shown to everybody who sees the player.
/// </remarks>
internal sealed class PlayerFight : IDisposable
{
    /// <summary>The effect of the spell of protection. Unconfirmed: another spec only lets it lower the damage.</summary>
    private const short SpellOfProtection = 0x22;

    private static readonly (RegenerationRule Rule, AttributeDefinition Current, AttributeDefinition Maximum, AttributeDefinition Multiplier, AttributeDefinition Absolute, AttributeDefinition KillMultiplier, AttributeDefinition KillAbsolute)[] Recoveries =
    [
        (RegenerationRule.Mana, Stats.CurrentMana, Stats.MaximumMana, Stats.ManaRecoveryMultiplier, Stats.ManaRecoveryAbsolute, Stats.ManaAfterMonsterKillMultiplier, Stats.ManaAfterMonsterKillAbsolute),
        (RegenerationRule.Health, Stats.CurrentHealth, Stats.MaximumHealth, Stats.HealthRecoveryMultiplier, Stats.HealthRecoveryAbsolute, Stats.HealthAfterMonsterKillMultiplier, Stats.HealthAfterMonsterKillAbsolute),
        (RegenerationRule.Ability, Stats.CurrentAbility, Stats.MaximumAbility, Stats.AbilityRecoveryMultiplier, Stats.AbilityRecoveryAbsolute, Stats.AbilityAfterMonsterKillMultiplier, Stats.AbilityAfterMonsterKillAbsolute),
        (RegenerationRule.Shield, Stats.CurrentShield, Stats.MaximumShield, Stats.ShieldRecoveryMultiplier, Stats.ShieldRecoveryAbsolute, Stats.ShieldAfterMonsterKillMultiplier, Stats.ShieldAfterMonsterKillAbsolute),
    ];

    /// <summary>What items and effects change, and what the client shows.</summary>
    private static readonly AttributeDefinition[] ShownLimits = [Stats.MaximumHealth, Stats.MaximumShield, Stats.MaximumMana, Stats.MaximumAbility, Stats.AttackSpeed, Stats.MagicSpeed];

    // It's taken after the gate, and never held while something is awaited.
    private readonly Lock _lock = new();
    private readonly Player _player;
    private readonly ItemAwareAttributeSystem _attributes;
    private readonly IInventoryStorage _inventory;
    private readonly IRandomizer _random;
    private readonly LateDamage _lateDamage;
    private readonly MapPresence _presence;
    private readonly RegenerationTimer _timer;
    private readonly ShieldRecoveryCounter _shieldRecovery;
    private readonly GivenAttribute _hiatus;
    private readonly GivenAttribute _isInSafezone;
    private readonly GivenAttribute _nearbyMembers;
    private volatile DeathInformation? _lastDeath;

    /// <summary>Initializes a new instance of the <see cref="PlayerFight"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="inventory">The bag and the worn items.</param>
    /// <param name="random">The random source.</param>
    public PlayerFight(Player player, ItemAwareAttributeSystem attributes, IInventoryStorage inventory, IRandomizer random)
    {
        var clock = player.GameContext.Clock;
        this._player = player;
        this._attributes = attributes;
        this._inventory = inventory;
        this._random = random;
        this._lateDamage = new(clock, random);
        this._presence = MapPresence.Of(player);
        this._timer = new(clock);
        this.CombatAttributes = new RealmAttributes(player.GameContext.Realm, new CombatAttributes(attributes));
        this.MagicEffects = new(player, attributes, clock, player.Logger);
        this._isInSafezone = new(attributes, Stats.IsInSafezone);
        this._nearbyMembers = new(attributes, Stats.NearbyPartyMemberCount);
        this._hiatus = new(attributes, Stats.ShieldRecoveryHiatus);
        this._shieldRecovery = new(clock, this.CombatAttributes[CombatAttribute.MaximumShield]);

        foreach (var attribute in ShownLimits)
        {
            attributes.GetOrCreateAttribute(attribute).ValueChanged += (_, _) => this.ShowLimit(attribute);
        }

        // Unconfirmed: a character which was stored without health (or non-finite health) lives again.
        var initialHealth = attributes[Stats.CurrentHealth];
        if (!float.IsFinite(initialHealth) || initialHealth < 1f)
        {
            this.Revive();
        }
    }

    /// <summary>Gets the attributes for the formulas of a fight.</summary>
    public ICombatAttributes CombatAttributes { get; }

    /// <summary>Gets the magic effects.</summary>
    public MagicEffectsList MagicEffects { get; }

    /// <summary>Gets what is known about the death, until the player lives again.</summary>
    public DeathInformation? LastDeath => this._lastDeath;

    /// <summary>Gets a value indicating whether the character lives.</summary>
    public bool IsAlive => this._lastDeath is null && float.IsFinite(this._attributes[Stats.CurrentHealth]) && this._attributes[Stats.CurrentHealth] >= 1f;

    /// <summary>Does something which the dead can't do. No death comes in between.</summary>
    /// <param name="action">What has to be done. It must not use the map or the walker.</param>
    /// <returns><c>false</c> if the character is dead.</returns>
    public bool TryWhileAlive(Action action)
    {
        lock (this._lock)
        {
            if (!this.IsAlive)
            {
                return false;
            }

            action();
            return true;
        }
    }

    /// <summary>Takes a hit.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <returns>A task which ends when the hit was shown. What follows a death isn't awaited.</returns>
    public async ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        var responsible = attacker.Kind is CombatantKind.Pet or CombatantKind.SummonedMonster ? attacker.Owner ?? attacker : attacker;
        var killer = (attacker.Kind == CombatantKind.Pet ? responsible : attacker) as IAttacker;
        DeathInformation? death = null;
        var isUnprovoked = false;
        PlayerHitResult result;
        AreaChange? change;

        var invincibility = false;

        // Under the gate the player can neither leave the map nor get an effect in between.
        lock (this._presence.Gate)
        {
            if (this._presence.Map is not { } map)
            {
                return;
            }

            lock (this._lock)
            {
                if (!this.IsAlive)
                {
                    return;
                }

                // 1.0.9 Player.AttackByAsync order: invincibility -> hit -> recoveries -> stun.
                var invincibilityChance = this._attributes[Stats.CastInvincibilityChance];
                if (hit.Hit.TotalDamage > 0 && invincibilityChance > 0 && this._random.NextRandomBool(NormalizeChance(invincibilityChance)))
                {
                    invincibility = true;
                    result = new(0, this._attributes[Stats.CurrentShield], this._attributes[Stats.CurrentMana], false);
                }
                else
                {
                    result = this.Apply(hit.Hit);
                    var remainingHealth = this._attributes[Stats.CurrentHealth];
                    if (!float.IsFinite(remainingHealth) || remainingHealth < 1f)
                    {
                        this._attributes[Stats.CurrentHealth] = 0;
                        death = new(responsible, hit.Hit, [], this._player.Position) { Striker = attacker.Kind };
                        this._lastDeath = death;
                        isUnprovoked = PlayerKilling.IsUnprovoked(this._player, responsible);
                    }
                    else
                    {
                        this.ApplyHitRecoveries();
                    }
                }
            }

            change = map.QueueNotice(this._player, ShowAsync);
            this._presence.Views.Add(() => ShowAsync(this._player));
            if (!invincibility && hit.Hit.ManaToll > 0)
            {
                this.QueueValue(Stats.CurrentMana);
            }
        }

        if (invincibility)
        {
            this._presence.Views.Start();
            if (change is not null)
            {
                await change.ShowAsync().ConfigureAwait(false);
            }

            return;
        }

        this._player.OnHitBy(attacker, hit.Hit);
        if (hit.Hit.TotalDamage > 0)
        {
            this._player.Disturb();
        }

        if (responsible != this._player)
        {
            this._shieldRecovery.OnHit(hit.Hit.ShieldDamage, attacker.Kind);
            this._hiatus.Value = this._shieldRecovery.Hiatus;
        }

        _ = this._player.RunLoggedAsync(async () => await this._lateDamage.ReflectAsync(hit.Hit, attacker, this._player).ConfigureAwait(false));
        this.WearOff(
            ItemWear.SelectArmorSlot(this._random),
            ItemWear.GetArmorLoss(
                this.CombatAttributes[CombatAttribute.DurabilityReductionFactor],
                this._attributes[Stats.WeaponAndArmorDurationIncrease]));
        this._presence.Views.Start();
        PlayerKilling.OnHit(this._player, attacker, hit.Hit);
        if (death is not null)
        {
            PlayerKilling.OnKilled(this._player, responsible, isUnprovoked);
        }

        var hitNotice = this._player.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotHitPlugIn>() is { } plugIn
            ? this._player.RunLoggedAsync(() => plugIn.AttackableGotHitAsync(this._player, attacker, hit.Hit))
            : Task.CompletedTask;
        if (death is not null)
        {
            // It doesn't wait for the clients of the others.
            this._player.BeginDeath(death, hitNotice);
        }

        await hitNotice.ConfigureAwait(false);
        if (change is not null)
        {
            await change.ShowAsync().ConfigureAwait(false);
        }

        async ValueTask ShowAsync(IWorldObserver observer)
        {
            await observer.ShowAsync<IShowHitPlugIn>(x => x.ShowHitAsync(this._player, hit.ShownHit)).ConfigureAwait(false);
            if (result.ShowsShieldBurst)
            {
                await observer.ShowAsync<IShowEffectPlugIn>(x => x.ShowEffectAsync(this._player, EffectType.ShieldBurst)).ConfigureAwait(false);
            }

            if (death is not null)
            {
                await observer.ShowAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(this._player, killer)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Kills the player at once, whatever protects it.</summary>
    /// <returns>A task which ends when the death was shown. What follows it isn't awaited.</returns>
    /// <remarks>Nobody is the killer, and no hit is shown.</remarks>
    public async ValueTask KillInstantlyAsync()
    {
        DeathInformation death;
        AreaChange? change;
        lock (this._presence.Gate)
        {
            if (this._presence.Map is not { } map)
            {
                return;
            }

            lock (this._lock)
            {
                if (!this.IsAlive)
                {
                    return;
                }

                death = new(this._player, new((uint)this._attributes[Stats.CurrentHealth], 0, 0), [], this._player.Position);
                this._attributes[Stats.CurrentHealth] = 0;
                this._lastDeath = death;
            }

            change = map.QueueNotice(this._player, ShowAsync);
            this._presence.Views.Add(() => ShowAsync(this._player));
            this.QueueValue(Stats.CurrentHealth);
        }

        this._presence.Views.Start();
        this._player.BeginDeath(death, Task.CompletedTask);
        if (change is not null)
        {
            await change.ShowAsync().ConfigureAwait(false);
        }

        ValueTask ShowAsync(IWorldObserver observer) => observer.ShowAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(this._player, null));
    }

    /// <summary>Gives health, up to the maximum. The dead stay dead.</summary>
    /// <param name="amount">The health.</param>
    public void Heal(uint amount) => this.Recover(Stats.CurrentHealth, Stats.MaximumHealth, amount);

    /// <summary>Gives back a value, up to its maximum. The dead get nothing.</summary>
    /// <param name="current">The value.</param>
    /// <param name="maximum">Its maximum.</param>
    /// <param name="amount">How much it gets.</param>
    /// <returns><c>false</c> if the character is dead.</returns>
    public bool Recover(AttributeDefinition current, AttributeDefinition maximum, double amount)
    {
        lock (this._lock)
        {
            if (!this.IsAlive)
            {
                return false;
            }

            var value = this._attributes[current];
            this.Change(current, Math.Max(value, (float)Math.Min(this._attributes[maximum], value + amount)));
        }

        this._presence.Views.Start();
        return true;
    }

    /// <summary>Takes a part of the shield, by the shield burn of Season 9.</summary>
    /// <param name="percent">The percentage.</param>
    public void BurnShield(int percent)
    {
        lock (this._lock)
        {
            var shield = this._attributes[Stats.CurrentShield];
            if (this.IsAlive)
            {
                this.Change(Stats.CurrentShield, shield - PlayerHit.GetShieldBurn(shield, percent));
            }
        }

        this._presence.Views.Start();
    }

    /// <summary>Lets mana, health, ability and shield recover for the time since the last call. The dead recover too, but stay dead.</summary>
    /// <param name="alsoElapses">Gets the same time.</param>
    /// <returns>The task.</returns>
    public ValueTask RegenerateAsync(Action<TimeSpan> alsoElapses) => this._timer.RunAsync(elapsed =>
    {
        this.Recover(elapsed);
        alsoElapses(elapsed);
        return default;
    });

    /// <summary>Counts the time without a disturbance of the shield.</summary>
    public void UpdateShieldRecovery()
    {
        this._shieldRecovery.Update();
        this._hiatus.Value = this._shieldRecovery.Hiatus;
    }

    /// <summary>Sets how many members of the party are nearby.</summary>
    /// <param name="count">Their number.</param>
    public void SetNearbyMembers(int count) => this._nearbyMembers.Value = count;

    /// <summary>The player is at another place now.</summary>
    public void OnMoved()
    {
        this._shieldRecovery.OnMoved(
            this._attributes[Stats.IsShieldRecoveryActive],
            this.CombatAttributes[CombatAttribute.CurrentShield],
            this.CombatAttributes[CombatAttribute.MaximumShield]);
        this._hiatus.Value = this._shieldRecovery.Hiatus;
    }

    /// <summary>Notes whether the place of the player is safe.</summary>
    /// <param name="value"><c>true</c>, if it is.</param>
    public void SetIsInSafezone(bool value) => this._isInSafezone.Value = value ? 1 : 0;

    /// <summary>Fills up all values after a new level. The dead stay dead.</summary>
    public void FillUp()
    {
        lock (this._lock)
        {
            foreach (var recovery in Recoveries)
            {
                this.Change(recovery.Current, this._attributes[recovery.Maximum]);
            }
        }
    }

    /// <summary>Gives the player what it recovers for a killed monster. The dead get it too, but stay dead.</summary>
    /// <param name="striker">What struck the blow. Only an own blow counts.</param>
    public void RecoverAfterKill(CombatantKind striker)
    {
        lock (this._lock)
        {
            foreach (var recovery in Recoveries)
            {
                this.Change(recovery.Current, KillRegeneration.Regenerate(this.GetState(recovery.Current, recovery.Maximum, recovery.KillMultiplier, recovery.KillAbsolute), striker));
            }
        }

        this._presence.Views.Start();
    }

    /// <summary>Takes durability from a worn item. Unconfirmed: a part of a point counts at once. The client is told when the whole number changes.</summary>
    /// <param name="slot">The slot, which can be empty.</param>
    /// <param name="loss">The loss.</param>
    public void WearOff(byte slot, double loss)
    {
        if (loss <= 0 || this._inventory.GetItem(slot) is not { } item)
        {
            return;
        }

        if (!item.IsTrainablePet() && this.HasItemDurabilityProtection())
        {
            return;
        }

        if (item.ItemSlot == EquipmentSlots.PetSlot && !item.IsTrainablePet())
        {
            loss = ItemWear.ApplyPetDurationIncrease(loss, this._attributes[Stats.PetDurationIncrease]);
        }

        double old;
        lock (this._inventory.ItemStorage)
        {
            old = item.Durability;
            item.Durability = Math.Max(0, old - loss);
            if (old > 0 && item.Durability <= 0 && item.IsTrainablePet())
            {
                item.PetExperience = PetLevels.GetExperienceWithoutDurability(item);
            }
        }

        if ((int)old != (int)item.Durability)
        {
            this._attributes.Refresh(item);
            this._presence.Views.Add(() => this._player.ShowAsync<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false)));
            this._presence.Views.Start();
        }
    }

    /// <summary>Lets the character live again. Unconfirmed: with everything at its maximum.</summary>
    public void Revive()
    {
        lock (this._lock)
        {
            foreach (var recovery in Recoveries)
            {
                var max = this._attributes[recovery.Maximum];
                if (float.IsFinite(max) && max > 0f)
                {
                    this._attributes[recovery.Current] = max;
                }
                else
                {
                    this._attributes[recovery.Current] = recovery.Current == Stats.CurrentHealth ? 1f : 0f;
                }
            }

            this._lastDeath = null;
        }
    }

    /// <summary>Takes values for a skill, all or nothing.</summary>
    /// <param name="costs">The attributes and the amounts.</param>
    /// <returns><c>false</c>, if there isn't enough, or if the player is dead.</returns>
    public bool TryPay(IReadOnlyList<(AttributeDefinition Attribute, float Amount)> costs)
    {
        lock (this._lock)
        {
            if (!this.IsAlive || costs.Any(x => this._attributes[x.Attribute] < x.Amount))
            {
                return false;
            }

            foreach (var (attribute, amount) in costs)
            {
                this.Change(attribute, this._attributes[attribute] - amount);
            }
        }

        this._presence.Views.Start();
        return true;
    }

    /// <summary>Takes the part of health and mana which an Electric Spike of a party member costs.</summary>
    public void ShareElectricSpike()
    {
        lock (this._lock)
        {
            if (this.IsAlive)
            {
                this.Change(Stats.CurrentHealth, SkillCosts.GetHealthAfterElectricSpike(this._attributes[Stats.CurrentHealth]));
                this.Change(Stats.CurrentMana, SkillCosts.GetManaAfterElectricSpike(this._attributes[Stats.CurrentMana]));
            }
        }

        this._presence.Views.Start();
    }

    /// <summary>Takes away a share of a value. Nothing is rounded.</summary>
    /// <param name="attribute">The value.</param>
    /// <param name="percentage">The share in percent.</param>
    public void TakeShare(AttributeDefinition attribute, float percentage)
    {
        lock (this._lock)
        {
            if (this.IsAlive)
            {
                this.Change(attribute, this._attributes[attribute] * (100 - percentage) / 100);
            }
        }

        this._presence.Views.Start();
    }

    /// <inheritdoc />
    public void Dispose() => this.MagicEffects.Dispose();

    private static double NormalizeChance(float value) => value > 1f ? Math.Clamp(value / 100.0, 0.0, 1.0) : Math.Clamp(value, 0.0, 1.0);

    private bool HasItemDurabilityProtection()
        => this._attributes[Stats.ItemDurabilityProtection] > 0;

    private void ApplyHitRecoveries()
    {
        var hpChance = this._attributes[Stats.FullyRecoverHealthAfterHitChance];
        if (hpChance > 0 && this._random.NextRandomBool(NormalizeChance(hpChance)))
        {
            this.Change(Stats.CurrentHealth, this._attributes[Stats.MaximumHealth]);
        }

        var mpChance = this._attributes[Stats.FullyRecoverManaAfterHitChance];
        if (mpChance > 0 && this._random.NextRandomBool(NormalizeChance(mpChance)))
        {
            this.Change(Stats.CurrentMana, this._attributes[Stats.MaximumMana]);
        }

        var sdChance = this._attributes[Stats.FullyRecoverShieldAfterHitChance];
        if (sdChance > 0 && this._random.NextRandomBool(NormalizeChance(sdChance)))
        {
            this.Change(Stats.CurrentShield, this._attributes[Stats.MaximumShield]);
        }
    }

    private PlayerHitResult Apply(HitInfo hit)
    {
        var realm = this._player.GameContext.Realm;
        var result = PlayerHit.Apply(realm, hit, PlayerVitals.From(this.CombatAttributes), new(this.MagicEffects.HasEffect(SpellOfProtection), null), this._player.CurrentMiniGame is MiniGames.ChaosCastleGame);
        var nextHealth = this._attributes[Stats.CurrentHealth] - result.HealthLoss;
        this._attributes[Stats.CurrentHealth] = float.IsFinite(nextHealth) ? Math.Max(0, nextHealth) : 0;
        if (realm != RealmKind.Classic)
        {
            this._attributes[Stats.CurrentShield] = result.Shield;
        }

        if (hit.ManaToll > 0)
        {
            this._attributes[Stats.CurrentMana] = result.Mana;
        }

        return result;
    }

    private void Recover(TimeSpan elapsed)
    {
        lock (this._lock)
        {
            var conditions = new RegenerationConditions(this._attributes[Stats.IsResting], this._attributes[Stats.IsShieldRecoveryActive], this._attributes[Stats.ShieldRecoveryHiatus]);
            foreach (var recovery in Recoveries)
            {
                var state = this.GetState(recovery.Current, recovery.Maximum, recovery.Multiplier, recovery.Absolute);
                this.Change(recovery.Current, recovery.Rule.Regenerate(state, conditions, elapsed));
            }
        }

        this._presence.Views.Start();
    }

    private ResourceState GetState(AttributeDefinition current, AttributeDefinition maximum, AttributeDefinition multiplier, AttributeDefinition absolute)
        => new(this._attributes[current], this._attributes[maximum], this._attributes[multiplier], this._attributes[absolute]);

    private void Change(AttributeDefinition attribute, float value)
    {
        var old = this._attributes[attribute];
        this._attributes[attribute] = value;
        if (old != this._attributes[attribute])
        {
            this.QueueValue(attribute);
        }
    }

    private void ShowLimit(AttributeDefinition attribute)
    {
        var value = this._attributes[attribute];
        this._player.Show<IUpdateStatsPlugIn>(x => x.UpdateStatsAsync(attribute, value));
    }

    private void QueueValue(AttributeDefinition attribute)
    {
        var value = this._attributes[attribute];
        this._presence.Views.Add(() => this._player.ShowAsync<IUpdateStatsPlugIn>(x => x.UpdateStatsAsync(attribute, value)));
    }
}
