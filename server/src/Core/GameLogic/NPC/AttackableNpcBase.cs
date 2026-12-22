// <copyright file="AttackableNpcBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// Somebody who isn't a player and can be attacked. It dies and, if its area says so, comes back after a while.
/// </summary>
/// <remarks>
/// Unconfirmed: it keeps its number when it comes back, what doesn't come back stays on the map for a second after its
/// death, and a last hit only counts with the health which was left.
/// </remarks>
public abstract class AttackableNpcBase : NonPlayerCharacter, IAttackable, IDisposable
{
    /// <summary>The time between the death and the drops.</summary>
    public static readonly TimeSpan DropDelay = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly IClock _clock;
    private readonly CancellationTokenSource _disposed = new();

    // The order of the first hits matters when the experience is shared.
    private readonly List<DamageDealt<ICombatant>> _damages = [];
    private int _health;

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
        this.CombatAttributes = new CombatAttributes(this.Attributes);
    }

    /// <summary>Gets the attributes.</summary>
    public MonsterAttributeHolder Attributes { get; }

    /// <inheritdoc />
    ICombatAttributes ICombatant.Attributes => this.CombatAttributes;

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

    /// <inheritdoc />
    public bool IsAlive => this.CurrentHealth > 0;

    /// <inheritdoc />
    public bool IsInSafezone => this.CurrentMap.Terrain.SafezoneMap[this.Position.X, this.Position.Y];

    /// <inheritdoc />
    public bool IsTeleporting => false;

    /// <inheritdoc />
    public DeathInformation? LastDeath { get; private set; }

    /// <summary>Gets the damage of each player in this life, in the order of their first hits.</summary>
    public IReadOnlyList<DamageDealt<ICombatant>> Damages
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._damages];
            }
        }
    }

    /// <summary>Gets the attributes as the formulas of a fight read them.</summary>
    protected CombatAttributes CombatAttributes { get; }

    /// <summary>Gets the random source.</summary>
    protected IRandomizer Randomizer { get; }

    private int MaximumHealth => Math.Max(1, (int)this.Attributes[Stats.MaximumHealth]);

    /// <summary>Brings it to the map for the first time.</summary>
    /// <returns>The task.</returns>
    public async ValueTask SpawnAsync()
    {
        this.Position = this.SelectPlace();
        this.Rotation = this.SpawnArea.Direction;
        this.Revive();
        await this.CurrentMap.AddAsync(this).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public virtual bool HasEffect(short number) => false;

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
    public async ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        var responsible = attacker.Kind is CombatantKind.Pet or CombatantKind.SummonedMonster ? attacker.Owner ?? attacker : attacker;
        DeathInformation? death = null;
        lock (this._lock)
        {
            if (this._health <= 0)
            {
                return;
            }

            var damage = (int)Math.Min(this._health, hit.Hit.HealthDamage);
            this._health -= damage;
            this.CountDamage(responsible, damage);
            if (this._health == 0)
            {
                death = new(responsible, hit.Hit, [.. this._damages]);
                this.LastDeath = death;
            }
        }

        await this.ForEachWorldObserverAsync<IShowHitPlugIn>(x => x.ShowHitAsync(this, hit.Hit), false).ConfigureAwait(false);
        if (death is not null)
        {
            await this.DieAsync(death, attacker as IAttacker).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Is called once for each death, after it was shown. An error is logged.</summary>
    /// <param name="death">What is known about the death.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnKilledAsync(DeathInformation death) => default;

    /// <summary>Is called a second after each death, when it's time for the drops. An error is logged.</summary>
    /// <param name="death">What is known about the death.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnDropAsync(DeathInformation death) => default;

    /// <summary>Ends everything which still waits.</summary>
    /// <param name="disposing">Always <c>true</c>.</param>
    protected virtual void Dispose(bool disposing)
    {
        this._disposed.Cancel();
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
        var maximum = this.MaximumHealth;
        lock (this._lock)
        {
            this._damages.Clear();
            this._health = maximum;
        }
    }

    private void CountDamage(ICombatant attacker, int damage)
    {
        if (attacker.Kind != CombatantKind.Player || damage == 0)
        {
            return;
        }

        var index = this._damages.FindIndex(x => x.Attacker == attacker);
        if (index < 0)
        {
            this._damages.Add(new(attacker, null, damage));
        }
        else
        {
            this._damages[index] = this._damages[index] with { Damage = this._damages[index].Damage + damage };
        }
    }

    private async ValueTask DieAsync(DeathInformation death, IAttacker? killer)
    {
        await this.ForEachWorldObserverAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(this, killer), false).ConfigureAwait(false);
        var isReturning = this.SpawnArea.SpawnTrigger == SpawnTrigger.Automatic;
        _ = this.RunLoggedAsync(async () =>
        {
            await this._clock.Delay(DropDelay, this._disposed.Token).ConfigureAwait(false);
            await this.RunLoggedAsync(() => this.OnDropAsync(death)).ConfigureAwait(false);
            if (!isReturning)
            {
                await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
            }
        });
        if (isReturning)
        {
            _ = this.RunLoggedAsync(this.ReturnAsync);
        }

        await this.RunLoggedAsync(() => this.OnKilledAsync(death)).ConfigureAwait(false);
    }

    private async ValueTask ReturnAsync()
    {
        await this._clock.Delay(this.Definition.RespawnDelay, this._disposed.Token).ConfigureAwait(false);

        // It moves while it's still dead, so that nobody can hit it on the way. If it isn't on the map anymore, it stays away.
        if (await this.CurrentMap.MoveAsync(this, this.SelectPlace(), MoveType.Teleport, MoveNotice.Nobody).ConfigureAwait(false))
        {
            this.Rotation = this.SpawnArea.Direction;
            this.Revive();
            await this.ForEachWorldObserverAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([this], true), false).ConfigureAwait(false);
        }
    }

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
            this.CurrentMap.Logger.LogError(exception, "An error after the death of monster {Number}.", this.Definition.Number);
        }
    }
}
