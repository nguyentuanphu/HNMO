// <copyright file="AttackableNpcBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Somebody who isn't a player and can be attacked. It dies and, if its area says so, comes back after a while.
/// </summary>
/// <remarks>
/// The object isn't usable anymore after <see cref="Dispose()"/>. Whoever disposes it while it lives has to take it off the map;
/// if it's dead at that moment, it leaves the map by itself. Don't dispose it while holding a lock.
/// <para>
/// Unconfirmed: it keeps its number when it comes back; plug-ins of the map only hear of its first appearance; it comes back
/// without magic effects; what doesn't come back stays on the map for a second after its death; only the damage of players counts,
/// and the last hit only with the health which was left; the damage of a player who isn't in memory anymore doesn't count at all,
/// so the shares of the others grow; it leaves the map after its death if its return delay isn't possible; a maximum of health
/// below 1 counts as 1; a fixed place is taken even if nobody can walk there, and so is the first corner of an area without a
/// walkable tile.
/// </para>
/// </remarks>
public abstract class AttackableNpcBase : NonPlayerCharacter, IAttackable, IDisposable
{
    /// <summary>The time between the death and the drops.</summary>
    public static readonly TimeSpan DropDelay = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly IClock _clock;
    private readonly CancellationTokenSource _disposed = new();

    // The order of the first hits matters when the experience is shared.
    // A player who left the game isn't kept in memory.
    private readonly List<(WeakReference<ICombatant> Attacker, long Damage)> _damages = [];
    private readonly MapPresence _presence;
    private readonly MonsterCombatAttributes _combatAttributes;
    private DeathInformation? _lastDeath;
    private int _health;
    private Guid _bossEncounterId;
    private IBossContributionTracker? _bossContributionTracker;

    /// <summary>Initializes a new instance of the <see cref="AttackableNpcBase"/> class. It isn't on the map before <see cref="SpawnAsync"/>.</summary>
    /// <param name="spawnArea">The area where it appears.</param>
    /// <param name="definition">The kind of character.</param>
    /// <param name="map">The map.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    protected AttackableNpcBase(MonsterSpawnArea spawnArea, MonsterDefinition definition, GameMap map, IClock? clock = null, IRandomizer? randomizer = null)
        : base(spawnArea, definition, map)
    {
        this._clock = clock ?? SystemClock.Instance;
        this.Randomizer = randomizer ?? Rand.GetRandomizer();
        this.Attributes = new MonsterAttributeHolder(definition, spawnArea.MaximumHealthOverride);
        this._combatAttributes = new(this);
        this._presence = MapPresence.Of(this);
        this.MagicEffectList = new(this, this.Attributes, this._clock, map.Logger);
    }

    /// <summary>Gets the attributes.</summary>
    public MonsterAttributeHolder Attributes { get; }

    /// <inheritdoc />
    public MagicEffectsList MagicEffectList { get; }

    /// <inheritdoc />
    ICombatAttributes ICombatant.Attributes => this._combatAttributes;

    /// <inheritdoc />
    public virtual CombatantKind Kind => CombatantKind.Monster;

    /// <inheritdoc />
    public virtual ICombatant? Owner => null;

    /// <summary>Gets the health. It's 0 before the first appearance and after a death.</summary>
    public int CurrentHealth
    {
        get
        {
            lock (this._lock)
            {
                return this._health;
            }
        }
    }

    /// <summary>Gets a value indicating whether it is on the map and alive.</summary>
    public bool IsAlive => this.CurrentHealth > 0 && this.IsOnMap;

    /// <inheritdoc />
    public bool IsInSafezone => this.CurrentMap.Terrain.IsSafe(this.Position);

    /// <inheritdoc />
    public bool IsTeleporting => false;

    /// <inheritdoc />
    public bool IsInvisible => false;

    /// <inheritdoc />
    public DeathInformation? LastDeath
    {
        get
        {
            lock (this._lock)
            {
                return this._lastDeath;
            }
        }
    }

    /// <summary>Gets the final boss contribution snapshot captured on death when an opt-in <see cref="IBossContributionTracker"/> is active.</summary>
    public BossContributionSnapshot? LastBossContributionSnapshot { get; private set; }

    /// <summary>Gets the damage of each player in this life, in the order of their first hits, without those who aren't in memory anymore.</summary>
    public IReadOnlyList<DamageDealt<ICombatant>> Damages
    {
        get
        {
            lock (this._lock)
            {
                return this.GetDamages();
            }
        }
    }

    /// <summary>Gets what the killer and others get for its death, if anything.</summary>
    public KillRewards? Rewards { get; init; }

    /// <summary>Gets what it drops after its death, if anything.</summary>
    public KillDrops? Drops { get; init; }

    /// <summary>Gets the event to which it belongs, if there is one.</summary>
    public IEventStateProvider? Event { get; init; }

    /// <summary>Gets or sets until when nobody can hurt it.</summary>
    internal DateTime InvulnerableUntil { get; set; }

    /// <summary>Gets or sets a value indicating whether attacks and effects do nothing at all.</summary>
    internal bool IsUntouchable { get; set; }

    /// <summary>Gets or sets a value indicating whether it can neither be poisoned nor bleed.</summary>
    internal bool IsLifeless { get; set; }

    /// <summary>Gets the clock used by this NPC for combat timers, delays, and respawns.</summary>
    internal IClock Clock => this._clock;

    /// <summary>Gets the random source.</summary>
    protected IRandomizer Randomizer { get; }

    /// <summary>Gets a value indicating whether it is on the map, dead or alive.</summary>
    protected bool IsOnMap => this._presence.Map == this.CurrentMap;

    private int MaximumHealth => Math.Max(1, (int)this.Attributes[Stats.MaximumHealth]);

    /// <summary>Brings it to the map for the first time.</summary>
    /// <remarks>
    /// Unconfirmed: if a plug-in changes the maximum of health when it comes to the map, it begins with the new maximum. Inside of
    /// a view this doesn't work for a plug-in which has to wait, because nobody waits for the plug-ins there.
    /// </remarks>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">It's already on the map.</exception>
    /// <exception cref="ObjectDisposedException">It's disposed.</exception>
    public virtual async ValueTask SpawnAsync()
    {
        ObjectDisposedException.ThrowIf(this._disposed.IsCancellationRequested, this);
        if (this.IsOnMap)
        {
            throw new InvalidOperationException("The monster is already on the map.");
        }

        this.Position = this.SelectPlace();
        this.Revive();
        var health = this.CurrentHealth;
        try
        {
            await this.CurrentMap.AddAsync(this).ConfigureAwait(false);
        }
        finally
        {
            // Even if a plug-in fails, it's on the map.
            var maximum = this.GetStartHealth(this.MaximumHealth);
            lock (this._lock)
            {
                if (this._health == health && !this._disposed.IsCancellationRequested)
                {
                    this._health = maximum;
                }
            }
        }
    }

    /// <inheritdoc />
    public bool HasEffect(short number) => this.MagicEffectList.HasEffect(number);

    /// <inheritdoc />
    public void Heal(uint amount)
    {
        var maximum = this.MaximumHealth;
        lock (this._lock)
        {
            if (this._health > 0)
            {
                this._health = (int)Math.Max(this._health, Math.Min(maximum, (long)this._health + amount));
            }
        }
    }

    /// <inheritdoc />
    public virtual async ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        if (this.IsUntouchable)
        {
            return;
        }

        if (this._clock.UtcNow < this.InvulnerableUntil)
        {
            hit = hit with { Hit = hit.Hit with { HealthDamage = 0, ShieldDamage = 0 }, ElementalDamage = 0 };
        }

        // It's shown what killed it. Unconfirmed: this is the owner for a pet, but the summoned monster itself.
        var killer = (attacker.Kind == CombatantKind.Pet ? attacker.Owner : attacker) as IAttacker;
        var responsible = attacker.Kind is CombatantKind.Pet or CombatantKind.SummonedMonster ? attacker.Owner ?? attacker : attacker;
        DeathInformation? death = null;
        AreaChange? change;

        // Under the gate it can neither leave the map nor come back in between.
        lock (this._presence.Gate)
        {
            lock (this._lock)
            {
                if (this._health <= 0 || !this.IsOnMap)
                {
                    return;
                }

                var damage = (int)Math.Min(this._health, hit.Hit.HealthDamage);
                this._health -= damage;
                this.CountDamage(responsible, damage);
                this.RecordBossContributionLocked(responsible, damage);
                if (this._health == 0)
                {
                    death = new(responsible, hit.Hit, this.GetDamages(), this.Position) { Striker = attacker.Kind };
                    this._lastDeath = death;
                }
            }

            change = this.CurrentMap.QueueNotice(this, ShowAsync);
        }

        this.OnHit(attacker.Kind == CombatantKind.Pet ? responsible : attacker);
        PlayerKilling.OnHit(this, attacker, hit.Hit);
        if (change is not null)
        {
            await change.ShowAsync().ConfigureAwait(false);
        }

        if (death is not null)
        {
            await this.DieAsync(death).ConfigureAwait(false);
        }

        async ValueTask ShowAsync(IWorldObserver observer)
        {
            await observer.ShowAsync<IShowHitPlugIn>(x => x.ShowHitAsync(this, hit.Hit)).ConfigureAwait(false);
            if (death is not null)
            {
                await observer.ShowAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(this, killer)).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Determines whether an effect can work on it.</summary>
    /// <param name="effect">The effect.</param>
    /// <returns><c>true</c> if it can.</returns>
    internal bool Accepts(MagicEffect effect) => !this.IsUntouchable && !(this.IsLifeless && effect is (PoisonMagicEffect or BleedingMagicEffect));

    /// <summary>Sets the health to its maximum, for example after that has changed. The dead stay dead.</summary>
    internal void RestoreHealth()
    {
        var maximum = this.MaximumHealth;
        lock (this._lock)
        {
            if (this._health > 0)
            {
                this._health = maximum;
            }
        }
    }

    /// <summary>Takes away the health above the maximum, for example after that has changed.</summary>
    internal void LimitHealth()
    {
        var maximum = this.MaximumHealth;
        lock (this._lock)
        {
            this._health = Math.Min(this._health, maximum);
        }
    }

    /// <summary>Takes a step, unless it's dead or something else has moved it in between.</summary>
    /// <param name="step">The step.</param>
    /// <returns><c>true</c> if it took the step.</returns>
    protected bool TryStep(WalkingStep step)
    {
        lock (this._lock)
        {
            if (this._health <= 0 || this.Position != step.From)
            {
                return false;
            }

            this.Position = step.To;
            this.Rotation = step.Direction;
            return true;
        }
    }

    /// <summary>Gets the health with which it comes to the map.</summary>
    /// <param name="maximum">The highest health.</param>
    /// <returns>The health.</returns>
    protected virtual int GetStartHealth(int maximum) => maximum;

    /// <summary>Is called when a life begins, already at its new place, but before it is shown. It must not use the map. An error is logged.</summary>
    protected virtual void OnRevived()
    {
    }

    /// <summary>Is called after each hit. It must not wait for anything.</summary>
    /// <param name="attacker">Who fought: the owner of a pet, but a summoned monster itself.</param>
    protected virtual void OnHit(ICombatant attacker)
    {
    }

    /// <summary>Is called once for each death, before it can come back. An error is logged.</summary>
    /// <param name="death">What is known about the death.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnKilledAsync(DeathInformation death) => default;

    /// <summary>Is called when it's time for the drops: at least a second after each death, and after <see cref="OnKilledAsync"/> has ended. An error is logged.</summary>
    /// <param name="death">What is known about the death.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnDropAsync(DeathInformation death) => default;

    /// <summary>Ends everything which still waits.</summary>
    /// <param name="disposing">Always <c>true</c>.</param>
    protected virtual void Dispose(bool disposing)
    {
        // In this order, it can't come back to life in between.
        this._disposed.Cancel();
        lock (this._lock)
        {
            this._health = 0;
        }

        this.MagicEffectList.Dispose();
        this.Attributes.Dispose();
    }

    private Point SelectPlace()
    {
        var area = new TileArea(this.SpawnArea.X1, this.SpawnArea.Y1, this.SpawnArea.X2, this.SpawnArea.Y2);
        return this.SpawnArea.IsPoint()
            ? new Point(area.X1, area.Y1)
            : this.CurrentMap.Terrain.RandomWalkableCoordinate(area, this.Randomizer) ?? new Point(area.X1, area.Y1);
    }

    private void Revive()
    {
        this.Rotation = this.SpawnArea.Direction;
        try
        {
            this.OnRevived();
        }
        catch (Exception exception)
        {
            this.CurrentMap.Logger.LogError(exception, "The beginning of the life of monster {Number} failed.", this.Definition.Number);
        }

        var maximum = this.GetStartHealth(this.MaximumHealth);
        lock (this._lock)
        {
            this._damages.Clear();
            this._lastDeath = null;
            this._health = this._disposed.IsCancellationRequested ? 0 : maximum;
        }
    }

    private List<DamageDealt<ICombatant>> GetDamages()
    {
        var result = new List<DamageDealt<ICombatant>>();
        foreach (var (reference, damage) in this._damages)
        {
            if (reference.TryGetTarget(out var attacker))
            {
                result.Add(new(attacker, (attacker as Player)?.Party, damage));
            }
        }

        return result;
    }

    private void CountDamage(ICombatant attacker, int damage)
    {
        if (attacker.Kind != CombatantKind.Player || damage == 0)
        {
            return;
        }

        var index = this._damages.FindIndex(x => x.Attacker.TryGetTarget(out var known) && known == attacker);
        if (index < 0)
        {
            this._damages.Add((new(attacker), damage));
        }
        else
        {
            this._damages[index] = (this._damages[index].Attacker, this._damages[index].Damage + damage);
        }
    }

    private async ValueTask DieAsync(DeathInformation death)
    {
        this.FinalizeBossContribution(death.Killer);

        // Both times count from the death, no matter how long the plug-ins take.
        var dropTime = this._clock.Delay(DropDelay, this._disposed.Token);
        _ = this.TryStartReturnTime(out var returnTime);
        await this.RunLoggedAsync(this.MagicEffectList.ClearEffectsAfterDeathAsync).ConfigureAwait(false);
        await this.RunLoggedAsync(() => this.OnKilledAsync(death)).ConfigureAwait(false);
        await this.RunLoggedAsync(() => this.CurrentMap.DeathObserver?.OnDeathAsync(this, death) ?? default).ConfigureAwait(false);
        IReadOnlyList<GainedExperience> experience = [];
        await this.RunLoggedAsync(async () => experience = this.Rewards is { } rewards ? await rewards.GiveAsync(this, death).ConfigureAwait(false) : []).ConfigureAwait(false);
        await this.RunLoggedAsync(() => this.Rewards?.TellAsync(this, death) ?? default).ConfigureAwait(false);
        _ = this.RunLoggedAsync(() => this.EndAsync(death, experience, dropTime, returnTime is null));
        if (returnTime is not null)
        {
            _ = this.RunLoggedAsync(() => this.ReturnAsync(returnTime));
        }
    }

    /// <summary>Checks whether it comes back after its death.</summary>
    /// <remarks>Unconfirmed: a monster of an event or a wave comes back as long as that goes on, at the death and at the return.</remarks>
    private bool CanReturn() => this.SpawnArea.SpawnTrigger switch
    {
        SpawnTrigger.Automatic => true,
        SpawnTrigger.AutomaticDuringEvent => this.Event?.IsEventRunning is true,
        SpawnTrigger.AutomaticDuringWave => this.Event?.IsSpawnWaveActive(this.SpawnArea.WaveNumber) is true,
        _ => false,
    };

    private void RecordBossContributionLocked(ICombatant responsible, int damage)
    {
        if (damage <= 0
            || this is not Monster monster
            || responsible is not Player attackerPlayer
            || attackerPlayer.SelectedCharacter is not { } character)
        {
            return;
        }

        var tracker = attackerPlayer.GameContext.BossContributionTracker;
        if (tracker is null
            || !tracker.IsEnabledForSeason(SeasonRegistry.ToFeatureSeasonKey(attackerPlayer.GameContext.Realm))
            || !attackerPlayer.GameContext.BossRules.IsBoss(monster.Definition, monster))
        {
            return;
        }

        if (this._bossEncounterId == Guid.Empty)
        {
            this._bossEncounterId = Guid.NewGuid();
            this._bossContributionTracker = tracker;
            this.LastBossContributionSnapshot = null;
            tracker.BeginEncounter(this._bossEncounterId, this.MaximumHealth);
        }

        var partyId = attackerPlayer.Party?.PartyId ?? Guid.Empty;
        tracker.RecordDamage(
            this._bossEncounterId,
            character.GetId(),
            partyId,
            damage,
            (short)(this.CurrentMap?.Definition.Number ?? 0),
            this.Position.X,
            this.Position.Y,
            this._clock.UtcNow);
    }

    private void FinalizeBossContribution(ICombatant killer)
    {
        Guid encounterId;
        IBossContributionTracker? tracker;
        lock (this._lock)
        {
            encounterId = this._bossEncounterId;
            tracker = this._bossContributionTracker;
            this._bossEncounterId = Guid.Empty;
            this._bossContributionTracker = null;
        }

        if (encounterId == Guid.Empty)
        {
            return;
        }

        tracker ??= (killer as Player)?.GameContext.BossContributionTracker;
        if (tracker is null)
        {
            return;
        }

        if (killer is Player)
        {
            this.LastBossContributionSnapshot = tracker.GetSnapshot(encounterId);
        }

        tracker.EndEncounter(encounterId);
    }

    private bool TryStartReturnTime(out Task? time)
    {
        time = null;
        if (!this.CanReturn())
        {
            return false;
        }

        try
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(this.Definition.RespawnDelay, TimeSpan.Zero);
            time = this._clock.Delay(this.Definition.RespawnDelay, this._disposed.Token);
            return true;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            this.CurrentMap.Logger.LogError(exception, "Monster {Number} can't come back after {Delay}.", this.Definition.Number, this.Definition.RespawnDelay);
            return false;
        }
    }

#pragma warning disable VSTHRD003 // Both wait for a time of the clock, which doesn't need any thread.
    private async ValueTask EndAsync(DeathInformation death, IReadOnlyList<GainedExperience> experience, Task dropTime, bool isLeaving)
    {
        try
        {
            await dropTime.ConfigureAwait(false);
            await (this.Drops?.DropAsync(this, death, experience) ?? default).ConfigureAwait(false);
            await this.OnDropAsync(death).ConfigureAwait(false);
        }
        finally
        {
            if (isLeaving)
            {
                await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask ReturnAsync(Task returnTime)
    {
        await returnTime.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await this.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        var canReturn = this.CanReturn();
        if (canReturn && !this._disposed.IsCancellationRequested)
        {
            var place = this.SelectPlace();
            await this.CurrentMap.ReturnAsync(this, () =>
            {
                this.Position = place;
                this.Revive();
            }).ConfigureAwait(false);
        }

        if (!canReturn || this._disposed.IsCancellationRequested)
        {
            await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
        }
    }
#pragma warning restore VSTHRD003

    private async Task RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (this._disposed.IsCancellationRequested)
        {
            // It isn't needed anymore.
        }
        catch (Exception exception)
        {
            this.CurrentMap.Logger.LogError(exception, "An error after the death of monster {Number}, at its drops or at its return.", this.Definition.Number);
        }
    }

    /// <summary>The attributes for the formulas of a fight. The current health isn't in the attribute system.</summary>
    private sealed class MonsterCombatAttributes(AttackableNpcBase owner) : ICombatAttributes
    {
        private readonly CombatAttributes _attributes = new(owner.Attributes);

        public float this[CombatAttribute attribute]
            => attribute == CombatAttribute.CurrentHealth ? owner.CurrentHealth : this._attributes[attribute];
    }
}
