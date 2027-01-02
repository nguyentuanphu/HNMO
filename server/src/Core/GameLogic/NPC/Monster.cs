// <copyright file="Monster.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// A monster, which walks and attacks. Guards and summoned monsters are monsters, too.
/// </summary>
/// <remarks>
/// It begins to act one move delay after it appeared, unless something else is set. Don't let it appear twice at the same time.
/// Unconfirmed: a frozen monster doesn't walk, but attacks; stunned or asleep it does nothing.
/// Out-of-combat health regenerates after the leash-heal cooldown (including while sleeping), and summoned monsters follow their owner.
/// </remarks>
public class Monster : AttackableNpcBase, IAttacker, ISupportWalk, IMovable, IWalkerSubject
{
    private readonly RealmKind _realm;
    private readonly SkillEffects _effects;
    private readonly INpcIntelligence _intelligence;
    private readonly Walker _walker;
    private readonly NpcHeartbeat _heartbeat;

    // The steps which were taken, but not shown yet.
    private readonly ConcurrentQueue<AreaChange> _steps = [];
    private WalkingStep _firstStep;
    private int _heartbeatStarted;

    /// <summary>Initializes a new instance of the <see cref="Monster"/> class.</summary>
    /// <param name="spawnArea">The area where it appears.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <param name="map">The map.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="intelligence">Creates what decides for it; by default a <see cref="BasicMonsterIntelligence"/>.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    public Monster(
        MonsterSpawnArea spawnArea,
        MonsterDefinition definition,
        GameMap map,
        RealmKind realm,
        Func<Monster, INpcIntelligence>? intelligence = null,
        IClock? clock = null,
        IRandomizer? randomizer = null)
        : base(spawnArea, definition, map, clock, randomizer)
    {
        this._realm = realm;
        this._walker = new(this, false, clock);
        this._effects = new(this.Attributes, clock ?? SystemClock.Instance, this.Randomizer);
        this._heartbeat = new(clock ?? SystemClock.Instance, map.Logger, this.ActAsync);
        this._intelligence = intelligence?.Invoke(this) ?? new BasicMonsterIntelligence(this);
    }

    /// <summary>Gets the player who summoned it, if there is one.</summary>
    public ICombatant? SummonedBy { get; init; }

    /// <inheritdoc />
    public override CombatantKind Kind => this.SummonedBy is null ? CombatantKind.Monster : CombatantKind.SummonedMonster;

    /// <inheritdoc />
    public override ICombatant? Owner => this.SummonedBy;

    /// <summary>Gets whom it's fighting at the moment.</summary>
    public IAttackable? Target => (this._intelligence as BasicMonsterIntelligence)?.Target;

    /// <inheritdoc />
    public bool IsWalking => this._walker.IsWalking;

    /// <inheritdoc />
    public Point WalkTarget => this._walker.WalkTarget;

    /// <inheritdoc />
    public IReadOnlyList<WalkingStep> WalkingSteps => this._walker.Steps;

    /// <summary>Gets the tile where this life began.</summary>
    public Point Origin { get; private set; }

    /// <summary>Gets a value indicating whether it can attack.</summary>
    public bool CanAttack => this.IsAlive && !this.Has(Stats.IsStunned) && !this.Has(Stats.IsAsleep);

    /// <summary>Gets a value indicating whether it can walk.</summary>
    public bool CanWalk => this.CanAttack && !this.Has(Stats.IsFrozen);

    /// <inheritdoc />
    bool IWalkerSubject.IsActive => this.IsAlive;

    /// <summary>Gets or sets what is done after each step which was shown.</summary>
    internal Func<ValueTask>? Stepped { get; set; }

    /// <summary>Gets or sets the time after which it acts for the first time; by default it's the time between two steps.</summary>
    internal TimeSpan? FirstActDelay { get; set; }

    /// <summary>Gets the random source for the decisions.</summary>
    internal IRandomizer Random => this.Randomizer;

    /// <inheritdoc />
    public override async ValueTask SpawnAsync()
    {
        if (this.IsOnMap)
        {
            throw new InvalidOperationException("The monster is already on the map.");
        }

        try
        {
            await base.SpawnAsync().ConfigureAwait(false);
        }
        finally
        {
            // Even if a plug-in fails, it can be on the map. Otherwise this ends by itself.
            System.Threading.Volatile.Write(ref this._heartbeatStarted, 1);
            this._heartbeat.Start(this.FirstActDelay ?? this.Definition.MoveDelay);
        }
    }

    /// <inheritdoc />
    /// <remarks>Nothing happens if it can't walk.</remarks>
    public ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps)
    {
        if (this.CanWalk && !steps.IsEmpty)
        {
            this._firstStep = steps.Span[0];
            this._walker.Start(this._walker.Prepare(target, steps));
        }

        return default;
    }

    /// <summary>Gets the time which a step takes at the current speed.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The time.</returns>
    public TimeSpan GetStepDelay(WalkingStep step) => StepDelays.ForMonster(this.Definition.MoveDelay, this.Attributes[Stats.MovementSpeedFactor], step);

    /// <inheritdoc />
    public async ValueTask MoveAsync(Point target)
    {
        this._walker.Stop();
        await this.CurrentMap.MoveAsync(this, target, MoveType.Instant).ConfigureAwait(false);
    }

    /// <summary>Turns to a target and attacks it.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The task.</returns>
    public async ValueTask AttackAsync(IAttackable target)
    {
        if (!this.CanAttack)
        {
            return;
        }

        this.TurnTo(target);
        await NpcAttack.ExecuteAsync(this, target, this._realm, this._effects, this.Randomizer).ConfigureAwait(false);
    }

    /// <inheritdoc />
    void IWalkerSubject.TakeStep(WalkingStep step)
    {
        // Others see it in the same order in which it is pushed, dies and walks.
        if (this.CurrentMap.QueueStep(this, step == this._firstStep ? MoveNotice.Everybody : MoveNotice.Nobody, () => this.TryStep(step)) is { } change)
        {
            this._steps.Enqueue(change);
        }
    }

    /// <inheritdoc />
    async ValueTask IWalkerSubject.OnStepPerformedAsync(WalkingStep step, TimeSpan delay)
    {
        while (this._steps.TryDequeue(out var change))
        {
            await change.ShowAsync().ConfigureAwait(false);
        }

        await (this.Stepped?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    void IWalkerSubject.OnWalkFailed(Exception exception)
        => this.CurrentMap.Logger.LogError(exception, "The walk of monster {Number} failed.", this.Definition.Number);

    /// <summary>Turns to a target.</summary>
    /// <param name="target">The target.</param>
    internal void TurnTo(IAttackable target)
    {
        if (this.Position != target.Position)
        {
            this.Rotation = this.Position.GetDirectionTo(target.Position);
        }
    }

    /// <summary>Hits a target without the usual animation, and waits until it's done.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The task. An error is logged.</returns>
    internal ValueTask HitAsync(IAttackable target) => NpcAttack.HitAsync(this, target, this._realm, this._effects, this.Randomizer);

    /// <summary>Hits a target with an ordinary attack, without the skill of the monster and without the animation, and waits until it's done.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The task. An error is logged.</returns>
    internal ValueTask HitWithoutSkillAsync(IAttackable target) => NpcAttack.HitAsync(this, target, null, this._realm, this.Randomizer);

    /// <summary>Hits a target with a skill whose animation is shown elsewhere, and waits until it's done. The skill only does damage.</summary>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The task. An error is logged.</returns>
    internal ValueTask HitAsync(IAttackable target, AttackSkill skill) => NpcAttack.HitAsync(this, target, skill, this._realm, this.Randomizer);

    /// <summary>Wakes a sleeping monster immediately when a player enters its view or hits it.</summary>
    internal void WakeUp()
    {
        if (System.Threading.Volatile.Read(ref this._heartbeatStarted) != 0 && this.IsAlive)
        {
            this._heartbeat.Start(TimeSpan.Zero);
        }
    }

    /// <inheritdoc />
    protected override void OnFirstObserverAdded()
    {
        if (this._intelligence is BasicMonsterIntelligence basic && basic.TryWakeFromSleep())
        {
            this.WakeUp();
        }
    }

    /// <inheritdoc />
    protected override void OnRevived()
    {
        this._walker.Stop();
        this._intelligence.Forget();
        (this._intelligence as BasicMonsterIntelligence)?.ResetLastPlayerHit();
        this.Origin = this.Position;
    }

    /// <inheritdoc />
    protected override void OnHit(ICombatant attacker) => this._intelligence.RegisterHit(attacker);

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        this._heartbeat.Dispose();
        this._walker.Dispose();
        base.Dispose(disposing);
    }

    private bool Has(AttributeSystem.AttributeDefinition effect) => this.Attributes[effect] > 0;

    private async ValueTask<TimeSpan?> ActAsync()
    {
        if (this.IsAlive && this.IsOnMap)
        {
            return await this._intelligence.ActAsync().ConfigureAwait(false);
        }

        // Otherwise it would keep a player in memory who has left the game.
        this._intelligence.Forget();
        return this.IsOnMap ? this.Definition.MoveDelay : null;
    }
}
