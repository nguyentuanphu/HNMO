// <copyright file="Trap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// A trap. It stands still, can't be attacked and hits those who come near.
/// </summary>
public class Trap : NonPlayerCharacter, IAttacker, IDisposable
{
    private const int LongestExtraDelay = 1000;

    private readonly RealmKind _realm;
    private readonly IRandomizer _randomizer;
    private readonly INpcIntelligence _intelligence;
    private readonly NpcHeartbeat _heartbeat;
    private readonly TrapAttributeHolder _attributes;
    private readonly CombatAttributes _combatAttributes;
    private readonly SkillEffects _effects;

    /// <summary>Initializes a new instance of the <see cref="Trap"/> class.</summary>
    /// <param name="spawnArea">The area. Unconfirmed: the trap stands at its first corner.</param>
    /// <param name="definition">The kind of trap.</param>
    /// <param name="map">The map.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="intelligence">Creates what decides for it; by default a <see cref="AreaTrapIntelligence"/>.</param>
    /// <param name="clock">The clock; by default the one of the system.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    public Trap(
        MonsterSpawnArea spawnArea,
        MonsterDefinition definition,
        GameMap map,
        RealmKind realm,
        Func<Trap, INpcIntelligence>? intelligence = null,
        IClock? clock = null,
        IRandomizer? randomizer = null)
        : base(spawnArea, definition, map)
    {
        this._realm = realm;
        this._randomizer = randomizer ?? Rand.GetRandomizer();
        this._attributes = new(definition);
        this._combatAttributes = new(this._attributes);
        this._effects = new(this._attributes, clock ?? SystemClock.Instance, this._randomizer);
        this._heartbeat = new(clock ?? SystemClock.Instance, map.Logger, this.ActAsync);
        this._intelligence = intelligence?.Invoke(this) ?? new AreaTrapIntelligence(this);
        this.Position = new Point(spawnArea.X1, spawnArea.Y1);
        this.Rotation = spawnArea.Direction;
    }

    /// <inheritdoc />
    public CombatantKind Kind => CombatantKind.Trap;

    /// <inheritdoc />
    public ICombatAttributes Attributes => this._combatAttributes;

    /// <inheritdoc />
    public ICombatant? Owner => null;

    /// <inheritdoc />
    public bool HasEffect(short number) => false;

    /// <summary>Brings it to the map. It acts for the first time after one attack delay and up to one more second.</summary>
    /// <returns>The task.</returns>
    public async ValueTask SpawnAsync()
    {
        if (MapPresence.Of(this).Map is not null)
        {
            throw new InvalidOperationException("The trap is already on the map.");
        }

        try
        {
            await this.CurrentMap.AddAsync(this).ConfigureAwait(false);
        }
        finally
        {
            // Even if a plug-in fails, it can be on the map. Otherwise this ends by itself.
            this._heartbeat.Start(this.Definition.AttackDelay + TimeSpan.FromMilliseconds(this._randomizer.NextInt(0, LongestExtraDelay)));
        }
    }

    /// <summary>Hits somebody.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The task.</returns>
    public ValueTask AttackAsync(IAttackable target) => NpcAttack.ExecuteAsync(this, target, this._realm, this._effects, this._randomizer);

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Ends everything which still waits.</summary>
    /// <param name="disposing">Always <c>true</c>.</param>
    protected virtual void Dispose(bool disposing)
    {
        this._heartbeat.Dispose();
        this._attributes.Dispose();
    }

    private async ValueTask<TimeSpan?> ActAsync()
        => MapPresence.Of(this).Map == this.CurrentMap ? await this._intelligence.ActAsync().ConfigureAwait(false) : null;
}
