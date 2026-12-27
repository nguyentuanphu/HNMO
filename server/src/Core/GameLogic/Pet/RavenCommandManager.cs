// <copyright file="RavenCommandManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.Pet;

/// <summary>Leads the dark raven of a dark lord.</summary>
/// <remarks>
/// Unconfirmed: a raven which is put on or comes into the world with its owner rests; one without durability takes no order; the first attack
/// comes after one interval; without a chosen target a random monster nearby is attacked; a raven whose chosen target is gone rests; nobody is attacked who
/// couldn't be attacked by the owner, and the other targets of a wide attack are the first ones which are found.
/// </remarks>
public sealed class RavenCommandManager : IPetCommandManager
{
    private const int ViewRange = 7;
    private const int OwnerRange = 15;
    private const int WideRange = 3;
    private const int MaximumOthers = 2;
    private const double WideAttackChance = 0.3;

    private static readonly byte[] ClassNumbers = [16, 17];

    private readonly Lock _lock = new();
    private readonly Player _player;
    private readonly Item _raven;
    private readonly RavenAttributeSystem _attributes;
    private readonly AttackerSurrogate _attacker;
    private readonly PeriodicWork _attacks;

    private bool _isStarted;

    /// <summary>Initializes a new instance of the <see cref="RavenCommandManager"/> class.</summary>
    /// <param name="player">The player, who is in the world.</param>
    /// <param name="raven">The raven, which the player wears.</param>
    public RavenCommandManager(Player player, Item raven)
    {
        this._player = player;
        this._raven = raven;
        this._attributes = new(player.Attributes ?? throw new ArgumentException("The player isn't in the world.", nameof(player)));
        this._attacker = new(player, this._attributes);
        this._attacks = new(player.GameContext.Clock, player.Logger, () => this._attributes.AttackDelay, this.AttackAsync);
    }

    /// <inheritdoc />
    public PetBehaviour Behaviour { get; private set; }

    /// <inheritdoc />
    public IAttackable? Target { get; private set; }

    /// <summary>Gives a player the right one to lead the raven in the right hand, or none without a raven. The same raven goes on with what it does.</summary>
    /// <param name="player">The player.</param>
    public static void Update(Player player)
    {
        var raven = player is { Attributes: not null, SelectedCharacter.CharacterClass: { } kind } && ClassNumbers.Contains(kind.Number)
            && player.Inventory?.GetItem(EquipmentSlots.RightHandSlot) is { } item && item.IsDarkRaven() ? item : null;
        if (raven is not null && player.PetCommandManager is RavenCommandManager current && current._raven == raven)
        {
            return;
        }

        player.PetCommandManager?.Stop();
        player.PetCommandManager = raven is null ? null : new RavenCommandManager(player, raven);
        player.PetCommandManager?.Start();
    }

    /// <inheritdoc />
    public async ValueTask SetBehaviourAsync(PetBehaviour newBehaviour, IAttackable? target)
    {
        lock (this._lock)
        {
            if (!this._isStarted || (newBehaviour != PetBehaviour.Idle && this._raven.Durability <= 0))
            {
                return;
            }

            this.Behaviour = newBehaviour;
            this.Target = newBehaviour == PetBehaviour.AttackTarget ? target : null;
            if (newBehaviour == PetBehaviour.Idle)
            {
                this._attacks.Stop();
            }
            else
            {
                this._attacks.Start();
            }
        }

        await this._player.InvokeViewPlugInAsync<IPetBehaviourChangedViewPlugIn>(x => x.PetBehaviourChangedAsync(this._raven, newBehaviour, target)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Start()
    {
        lock (this._lock)
        {
            this._isStarted = true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (this._lock)
        {
            this._isStarted = false;
            this.Behaviour = PetBehaviour.Idle;
            this.Target = null;
            this._attacks.Stop();
        }
    }

    /// <summary>Notes what the owner has attacked.</summary>
    /// <param name="target">The target.</param>
    internal void OnOwnerAttacked(IAttackable target)
    {
        lock (this._lock)
        {
            if (this.Behaviour == PetBehaviour.AttackWithOwner)
            {
                this.Target = target;
            }
        }
    }

    private async ValueTask AttackAsync()
    {
        if (this._raven.Durability <= 0)
        {
            await this.SetBehaviourAsync(PetBehaviour.Idle, null).ConfigureAwait(false);
            return;
        }

        if (await this.FindTargetAsync().ConfigureAwait(false) is not { } target || !SkillUse.CanAttack(this._player, target, OwnerRange))
        {
            return;
        }

        var isWide = this._player.Random.NextRandomBool(WideAttackChance);
        await this._player.ForEachWorldObserverAsync<IPetAttackViewPlugIn>(
            x => x.ShowPetAttackAnimationAsync(this._player, this._raven, target, isWide ? PetAttackType.RangeAttack : PetAttackType.SingleTarget),
            true).ConfigureAwait(false);
        List<IAttackable> targets = [target];
        if (isWide && target.CurrentMap is { } map)
        {
            targets.AddRange(map.GetAttackablesInRange(target.Position, WideRange)
                .Where(x => x != target && x.Position.EuclideanDistanceTo(target.Position) <= WideRange && SkillUse.CanAttack(this._player, x, OwnerRange))
                .Take(MaximumOthers));
        }

        foreach (var each in targets)
        {
            await this.HitAsync(each).ConfigureAwait(false);
        }
    }

    private async ValueTask<IAttackable?> FindTargetAsync()
    {
        IAttackable? target;
        lock (this._lock)
        {
            if (this.Behaviour == PetBehaviour.AttackRandom)
            {
                return this.SelectMonster();
            }

            target = this.Target;
            if (target is null || this.IsInReach(target))
            {
                return target;
            }

            this.Target = null;
            if (this.Behaviour != PetBehaviour.AttackTarget)
            {
                return null;
            }
        }

        await this.SetBehaviourAsync(PetBehaviour.Idle, null).ConfigureAwait(false);
        return null;
    }

    private bool IsInReach(IAttackable target)
        => target.IsAlive && target.CurrentMap is { } map && map == this._player.CurrentMap && target.Position.EuclideanDistanceTo(this._player.Position) <= OwnerRange;

    private Monster? SelectMonster()
    {
        var monsters = this._player.CurrentMap?.GetAttackablesInRange(this._player.Position, ViewRange).OfType<Monster>()
            .Where(x => x.SummonedBy is null && SkillUse.CanAttack(this._player, x, ViewRange)).ToList() ?? [];
        return monsters.Count == 0 ? null : monsters[this._player.Random.NextInt(0, monsters.Count)];
    }

    private async ValueTask HitAsync(IAttackable target)
    {
        // The one before can have ended everything.
        if (this._player is not { IsAlive: true, CurrentMap: { } map, Attributes: { } attributes } || !target.IsAlive || target.CurrentMap != map)
        {
            return;
        }

        var attack = new Attack(this._player.GameContext.Realm, this._attacker, target, null)
        {
            MapNumber = map.Definition.Number,
            IsDuel = this._player.GetDuelOpponent() == target,
            IsInChaosCastle = this._player.CurrentMiniGame is MiniGames.ChaosCastleGame,
            Adjustments = PlugIns.CombatDamageLimitsPlugIn.GetAdjustments(this._player.GameContext, this._attacker),
        };
        var hit = DamageCalculator.CalculateHit(attack, this._player.Random);
        if (target is SoccerBall)
        {
            hit = hit with { Hit = new(0, 0, hit.Hit.Attributes) };
        }

        await target.TakeHitAsync(hit, this._attacker).ConfigureAwait(false);
        if (this._player.Inventory?.GetItem(EquipmentSlots.RightHandSlot) == this._raven)
        {
            this._player.WearOff(
                this._raven,
                ItemWear.GetPetLoss(hit.Hit.PetDamage, this._player.GameContext.Configuration.HitsPerOneItemDurability, attributes[Stats.TrainablePetDurationIncrease]));
        }
    }
}
