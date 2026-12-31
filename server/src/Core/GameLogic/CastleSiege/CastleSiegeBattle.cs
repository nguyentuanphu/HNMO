// <copyright file="CastleSiegeBattle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>The battle for the castle: everything which stands on the map from <see cref="CastleSiegeState.Ready"/> on, and who fights there.</summary>
/// <remarks>
/// It only takes place on the server which decides about the siege. A battle which was interrupted by a restart of the server begins with the stored health.
/// The turn of a player comes before the one of the battle, and that one before the turn of the siege, never the other way round.
/// </remarks>
public sealed partial class CastleSiegeBattle
{
    /// <summary>How near a player must be to use a machine.</summary>
    public const int UseRange = 3;

    private static readonly TimeSpan RegenerationInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StoreInterval = TimeSpan.FromMinutes(2);
    private readonly CastleSiegeContext _siege;
    private readonly IGameContext _gameContext;

    // Whatever changes the battle takes turns.
    private readonly SemaphoreSlim _turn = new(1);
    private volatile IReadOnlyList<CastleSiegeNpcRuntime> _placed = [];
    private volatile GameMap? _map;
    private bool _isRunning;
    private DateTime _lastStep;
    private DateTime _nextRegeneration;
    private DateTime _nextStore;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeBattle"/> class.</summary>
    /// <param name="siege">The siege.</param>
    /// <param name="gameContext">The game.</param>
    internal CastleSiegeBattle(CastleSiegeContext siege, IGameContext gameContext)
    {
        this._siege = siege;
        this._gameContext = gameContext;
    }

    /// <summary>Gets a value indicating whether the players fight.</summary>
    public bool IsRunning => this._map is not null && this._siege.IsEventRunning;

    /// <summary>Gets or sets the damage reduction percentage applied between opposing siege sides (0 disables).</summary>
    public int OpposingSideDamageReductionPercent { get; set; } = CastleSiegeRules.DefaultOpposingSideDamageReductionPercent;

    /// <summary>Gets everything which was set up for the battle and still stands.</summary>
    public IReadOnlyList<NonPlayerCharacter> Npcs => [.. this._placed.Where(x => x.IsAlive).Select(x => x.Npc!), .. this._lifeStones.Values.Where(x => x.IsAlive)];

    /// <summary>Gets the clock.</summary>
    internal IClock Clock => this._gameContext.Clock;

    private CastleSiegeConfiguration Settings => this._siege.Configuration!;

    private IEnumerable<CastleSiegeGate> Gates => this._placed.Select(x => x.SpawnedInstance).OfType<CastleSiegeGate>().Where(x => x.IsAlive);

    private bool IsStanding => this._siege.State is CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End && this._siege.IsDeciding;

    /// <summary>Goes on with the battle. It's called each second.</summary>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync()
    {
        IReadOnlyCollection<Guid> rewarded = [];
        await this.TakeTurnAsync(async () =>
        {
            var now = this.Clock.UtcNow;
            var elapsed = now - this._lastStep;
            this._lastStep = now;
            if (this._isRunning && !this._siege.IsEventRunning)
            {
                rewarded = await this.FinishAsync().ConfigureAwait(false);
            }

            if (!this.IsStanding)
            {
                await this.RemoveAsync().ConfigureAwait(false);
                return;
            }

            if (this._map is null)
            {
                await this.SetUpAsync().ConfigureAwait(false);
            }

            if (this._map is { } map)
            {
                await this.GoOnAsync(map, now, elapsed).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        // This needs the turns of the players.
        await this.GiveRewardsAsync(rewarded).ConfigureAwait(false);
    }

    /// <summary>Ends the battle without a result, because the siege was switched off.</summary>
    /// <returns>The task.</returns>
    public ValueTask StopAsync() => this.TakeTurnAsync(async () =>
    {
        this._isRunning = false;
        await this.RemoveAsync().ConfigureAwait(false);
    });

    /// <summary>Determines whether a player may hurt a target, as far as the siege decides about it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <returns><c>null</c> if the siege has nothing to do with it.</returns>
    public bool? IsEnemy(Player player, IAttackable target)
    {
        var side = this.GetSide(player);
        if (target is CastleSiegeStructure structure)
        {
            return this.IsRunning && AreEnemies(side, structure.Side);
        }

        return this.IsRunning && (target as Player ?? target.Owner as Player) is { } other && this.GetSide(other) is not CastleSiegeJoinSide.None and var otherSide && side != CastleSiegeJoinSide.None
            ? AreEnemies(side, otherSide)
            : null;
    }

    /// <summary>Determines whether two combatants fight on opposing sides of an active siege.</summary>
    /// <param name="attacker">The attacking combatant (or pet).</param>
    /// <param name="target">The defending target (or pet).</param>
    /// <returns><c>true</c> if the siege is running and both combatants belong to different participating sides.</returns>
    public bool AreOpposingSides(ICombatant attacker, IAttackable target)
    {
        if (!this.IsRunning)
        {
            return false;
        }

        var attackerPlayer = attacker as Player ?? attacker.Owner as Player;
        var targetPlayer = target as Player ?? target.Owner as Player;
        return attackerPlayer is not null
            && targetPlayer is not null
            && AreEnemies(this.GetSide(attackerPlayer), this.GetSide(targetPlayer));
    }

    /// <summary>Determines whether a closed gate is in the way of a teleport.</summary>
    /// <param name="map">The map.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <returns><c>true</c> if the teleport isn't possible.</returns>
    public bool IsTeleportBlocked(GameMap map, Point from, Point to) => map == this._map && this.Gates.Any(x => !x.IsOpen && CastleSiegeRules.IsBetween(x.Area, from, to));

    /// <summary>Selects the place to which a dead player comes back.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The place, or <c>null</c> if the siege has nothing to do with it. That's also so for players without a side.</returns>
    public ExitGate? GetSpawnGate(Player player) => this.IsRunning && player.CurrentMap == this._map ? this.GetStartGate(this.GetSide(player)) : null;

    /// <summary>Shows a player who enters a map how the battle stands.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowStateAsync(Player player)
    {
        this._siege.ShowTaxRates(player);
        if (this._siege.Configuration?.CastleSiegeMapDefinition is not { } castle || player.CurrentMap is not { } current || current.Definition.Number != castle.Number)
        {
            return;
        }

        if (this._map != current)
        {
            var side = await this._siege.GetSideAsync(player).ConfigureAwait(false);
            player.Show<ICastleSiegeJoinSidePlugIn>(x => x.ShowJoinSideAsync(side));
            return;
        }

        if (this._siege.State is CastleSiegeState.Ready or CastleSiegeState.Start)
        {
            foreach (var gate in this.Gates)
            {
                ShowGate(player, gate, gate.IsOpen, !gate.IsOpen);
            }
        }

        await this.RefreshAsync(player, true).ConfigureAwait(false);
        if (this.IsRunning)
        {
            this.ShowCrown(player);
        }
    }

    /// <summary>Answers to the end of a structure.</summary>
    /// <param name="structure">The structure.</param>
    /// <returns>The task.</returns>
    internal async ValueTask OnDestroyedAsync(CastleSiegeStructure structure)
    {
        if (structure is CastleSiegeGate gate)
        {
            this.Block(gate, false);
            this.ShowOnMap(x => ShowGate(x, gate, true));
        }

        if (structure is ICastleSiegeNpc { Runtime: var runtime })
        {
            await this._siege.StoreHealthAsync([(runtime.Number, runtime.Definition.InstanceId, 0)]).ConfigureAwait(false);
        }
        else if (structure is CastleSiegeLifeStone stone)
        {
            this._lifeStones.TryRemove(new(stone.GuildId, stone));
        }
    }

    /// <summary>Finds something which stands.</summary>
    /// <param name="number">The number of its kind.</param>
    /// <param name="instanceId">The number of the single one.</param>
    /// <returns>The NPC, or <c>null</c>.</returns>
    internal NonPlayerCharacter? Find(short number, byte instanceId)
        => this._placed.FirstOrDefault(x => x.Number == number && x.Definition.InstanceId == instanceId && x.IsAlive)?.Npc;

    /// <summary>Changes the stored state of a gate or a statue, and then the one which stands on the map.</summary>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the single one.</param>
    /// <param name="change">Changes the stored state. It returns <c>null</c> if nothing has changed.</param>
    /// <returns>The task.</returns>
    /// <remarks>The health of the one on the map is stored before, because the price can depend on it.</remarks>
    internal ValueTask ChangeStructureAsync(short number, byte instanceId, Func<ValueTask<CastleSiegeNpcState?>> change) => this.TakeTurnAsync(async () =>
    {
        if (this.Find(number, instanceId) is CastleSiegeStructure standing)
        {
            await this._siege.StoreHealthAsync([(number, instanceId, standing.CurrentHealth)]).ConfigureAwait(false);
        }

        if (await change().ConfigureAwait(false) is not { } state
            || this._map is not { } map
            || this._placed.FirstOrDefault(x => x.Number == number && x.Definition.InstanceId == instanceId) is not { } runtime)
        {
            return;
        }

        if (runtime is { IsAlive: true, SpawnedInstance: CastleSiegeStructure structure } && this.GetValues(state) is var (maximum, defense, regeneration))
        {
            runtime.PersistedState = state;
            structure.Improve(maximum, state.CurrentHp, defense);
            if (structure is CastleSiegeStatue statue)
            {
                statue.RegenerationPercent = regeneration;
            }
        }
        else
        {
            await this.PlaceAsync(map, runtime, state).ConfigureAwait(false);
        }
    });

    private static bool AreEnemies(CastleSiegeJoinSide side, CastleSiegeJoinSide other) => side != CastleSiegeJoinSide.None && other != CastleSiegeJoinSide.None && side != other;

    private static bool IsMachine(short number) => number is AttackMachineNumber or DefenseMachineNumber;

    private static async ValueTask RemoveAsync(CastleSiegeNpcRuntime runtime)
    {
        if (runtime.Npc is { } npc)
        {
            runtime.SpawnedInstance = null;
            (npc as IDisposable)?.Dispose();
            await npc.CurrentMap.RemoveAsync(npc).ConfigureAwait(false);
        }
    }

    private static bool IsAttacker(CastleSiegeJoinSide side) => side is CastleSiegeJoinSide.Attack1 or CastleSiegeJoinSide.Attack2 or CastleSiegeJoinSide.Attack3;

    /// <summary>Shows first which tiles are free or blocked, and then the gate.</summary>
    private static void ShowGate(Player player, CastleSiegeGate gate, bool isOpen, bool areTilesShown = true)
    {
        if (areTilesShown)
        {
            player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(TerrainAttributeType.Blocked, !isOpen, [gate.Area]));
            if (isOpen && gate.FixedTiles.Count > 0)
            {
                player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(TerrainAttributeType.Blocked, true, [.. gate.FixedTiles.Select(tile => (tile.X, tile.Y, tile.X, tile.Y))]));
            }
        }

        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateStateAsync(isOpen, gate.Id));
    }

    private bool IsNear(Player player, NonPlayerCharacter npc) => player.IsAlive && player.CurrentMap == this._map && Skills.SkillUse.IsNear(player.Position, npc.Position, UseRange);

    /// <summary>Gets the place where a side begins and comes back.</summary>
    private ExitGate? GetStartGate(CastleSiegeJoinSide side)
        => side == CastleSiegeJoinSide.None ? null : this.CreateGate(side == CastleSiegeJoinSide.Defense ? this.Settings.DefenseRespawnArea : this.Settings.AttackRespawnArea);

    private ExitGate? CreateGate(CastleSiegeZoneDefinition? area)
        => area is null || this._map is not { } map ? null : new() { Map = map.Definition, X1 = area.X1, Y1 = area.Y1, X2 = area.X2, Y2 = area.Y2 };

    private void ShowOnMap(Action<Player> show)
    {
        foreach (var player in this.GetPlayers())
        {
            show(player);
        }
    }

    private void Block(CastleSiegeGate gate, bool isBlocked)
    {
        var (startX, startY, endX, endY) = gate.Area;
        for (int x = startX; x <= endX; x++)
        {
            for (int y = startY; y <= endY; y++)
            {
                if (!gate.FixedTiles.Contains(((byte)x, (byte)y)))
                {
                    gate.CurrentMap.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, (byte)TerrainAttributeType.Blocked, isBlocked);
                }
            }
        }
    }

    private async ValueTask GoOnAsync(GameMap map, DateTime now, TimeSpan elapsed)
    {
        var isBeginning = this._siege.IsEventRunning && !this._isRunning;
        if (isBeginning)
        {
            this._isRunning = true;
            this._presence.Clear();
            this._crown.Reset();
            (this._begin, this._nextMiniMap) = (now, now);
            foreach (var machine in this._placed.Where(x => IsMachine(x.Number)))
            {
                await this.PlaceAsync(map, machine, null).ConfigureAwait(false);
            }
        }

        await this.RefreshMembersAsync(map).ConfigureAwait(false);
        if (now >= this._nextRegeneration)
        {
            this._nextRegeneration = now + RegenerationInterval;
            foreach (var statue in this._placed.Select(x => x.SpawnedInstance).OfType<CastleSiegeStatue>())
            {
                statue.Regenerate();
            }
        }

        if (this._isRunning)
        {
            if (isBeginning)
            {
                await this.MoveToStartAsync(_ => true).ConfigureAwait(false);
            }

            await this.UpdateCrownAsync(elapsed).ConfigureAwait(false);
            await this.UpdateLifeStonesAsync(now).ConfigureAwait(false);
            this.ShowMiniMap(now);
        }
        else if (now >= this._nextStore)
        {
            await this.StoreHealthAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask SetUpAsync()
    {
        if (this.Settings.CastleSiegeMapDefinition is not { } definition || await this._gameContext.GetMapAsync(definition).ConfigureAwait(false) is not { } map)
        {
            return;
        }

        await this._siege.EnsureStructuresAsync().ConfigureAwait(false);
        var now = this.Clock.UtcNow;
        (this._map, this._nextRegeneration, this._nextStore) = (map, now + RegenerationInterval, now + StoreInterval);
        this._placed = [.. this.Settings.NpcDefinitions.Where(x => x.MonsterDefinition is not null).Select(x => new CastleSiegeNpcRuntime(x))];
        foreach (var runtime in this._placed.Where(x => !IsMachine(x.Number)))
        {
            await this.PlaceAsync(map, runtime, this._siege.GetStructure(runtime.Number, runtime.Definition.InstanceId)).ConfigureAwait(false);
        }
    }

    /// <summary>Sets up an NPC. A destroyed structure doesn't appear.</summary>
    private async ValueTask PlaceAsync(GameMap map, CastleSiegeNpcRuntime runtime, CastleSiegeNpcState? state)
    {
        var place = runtime.Definition;
        var (definition, position) = (place.MonsterDefinition!, new Point(place.SpawnX, place.SpawnY));
        if (!CastleSiegeRules.IsStructure(runtime.Number))
        {
            var npc = new CastleSiegeNpc(runtime, CastleSiegeRules.CreateSpawnArea(definition, map.Definition, position, place.Direction), definition, map);
            runtime.SpawnedInstance = npc;
            await map.AddAsync(npc).ConfigureAwait(false);
            return;
        }

        runtime.PersistedState = state;
        if (state is not { CurrentHp: > 0 })
        {
            return;
        }

        if (this.GetValues(state) is not var (maximum, defense, regeneration))
        {
            this._gameContext.LoggerFactory.CreateLogger<CastleSiegeBattle>().LogWarning(
                "The structure {Number} {Instance} of the castle isn't set up, because the settings have no upgrade for its life level {Life} or its defense level {Defense}.",
                runtime.Number,
                place.InstanceId,
                state.LifeLevel,
                state.DefenseLevel);
            return;
        }

        var area = CastleSiegeRules.CreateSpawnArea(definition, map.Definition, position, place.Direction, maximum);
        CastleSiegeStructure structure = runtime.Number == CastleSiegeRules.GateNumber
            ? new CastleSiegeGate(this, runtime, area, definition, map, state.CurrentHp, defense)
            : new CastleSiegeStatue(this, runtime, area, definition, map, state.CurrentHp, defense) { RegenerationPercent = regeneration };
        runtime.SpawnedInstance = structure;
        await structure.SpawnAsync().ConfigureAwait(false);
        if (structure is CastleSiegeGate gate)
        {
            this.Block(gate, true);
            this.ShowOnMap(x => ShowGate(x, gate, false));
        }
    }

    /// <summary>Gets what the upgrades of a structure give; <c>null</c> if the settings don't have its level of life or defense.</summary>
    private (int MaximumHealth, int Defense, int Regeneration)? GetValues(CastleSiegeNpcState state)
    {
        int? GetValue(CastleSiegeUpgradeType type, byte level) => CastleSiegeRules.GetUpgrades(this.Settings, state.MonsterNumber, type)?.FirstOrDefault(x => x.Level == level)?.Value;
        return GetValue(CastleSiegeUpgradeType.Life, state.LifeLevel) is > 0 and { } maximum && GetValue(CastleSiegeUpgradeType.Defense, state.DefenseLevel) is { } defense
            ? (maximum, defense, state.RegenLevel == 0 ? 0 : GetValue(CastleSiegeUpgradeType.Regen, state.RegenLevel) ?? 0)
            : null;
    }

    /// <summary>Ends the fight. The structures stay for a while.</summary>
    /// <returns>The characters which get a reward.</returns>
    private async ValueTask<IReadOnlyCollection<Guid>> FinishAsync()
    {
        this._isRunning = false;
        foreach (var fighter in this._members.Values)
        {
            this.CountPresence(fighter);
        }

        this.ClearCrown();
        this._crown.Reset();
        await this.DestroyLifeStonesAsync().ConfigureAwait(false);
        await this.RemoveMachinesAsync().ConfigureAwait(false);
        await this.StoreHealthAsync().ConfigureAwait(false);
        var rewarded = await this.StoreRewardsAsync().ConfigureAwait(false);
        await this.IncreaseScoresAsync().ConfigureAwait(false);
        await this.ShowOwnerAsync(this.GetPlayers()).ConfigureAwait(false);
        return rewarded;
    }

    private IReadOnlyCollection<Player> GetPlayers() => [.. this._map?.GetObjects().OfType<Player>() ?? []];

    /// <summary>Shows players who has the castle now.</summary>
    private async ValueTask ShowOwnerAsync(IReadOnlyCollection<Player> players)
    {
        var name = (await this._siege.GetStatusAsync().ConfigureAwait(false)).OwnerGuildName;
        foreach (var player in players)
        {
            player.Show<ICastleSiegeOwnershipChangePlugIn>(x => x.ShowOwnershipChangeAsync(name));
        }
    }

    private ValueTask StoreHealthAsync()
    {
        this._nextStore = this.Clock.UtcNow + StoreInterval;
        return this._siege.StoreHealthAsync([.. this._placed.Where(x => x.SpawnedInstance is CastleSiegeStructure).Select(x => (x.Number, x.Definition.InstanceId, ((CastleSiegeStructure)x.SpawnedInstance!).CurrentHealth))]);
    }

    private async ValueTask RemoveMachinesAsync()
    {
        foreach (var machine in this._placed.Where(x => IsMachine(x.Number)))
        {
            await RemoveAsync(machine).ConfigureAwait(false);
        }
    }

    private async ValueTask RemoveAsync()
    {
        if (this._map is null)
        {
            return;
        }

        this.ClearCrown();
        await this.DestroyLifeStonesAsync().ConfigureAwait(false);
        await this.RemoveEffectsAsync().ConfigureAwait(false);
        foreach (var gate in this.Gates)
        {
            this.Block(gate, false);
            this.ShowOnMap(x => ShowGate(x, gate, true));
        }

        foreach (var runtime in this._placed)
        {
            await RemoveAsync(runtime).ConfigureAwait(false);
        }

        this._crown.Reset();
        this._members.Clear();
        (this._placed, this._map) = ([], null);
    }

    private async ValueTask TakeTurnAsync(Func<ValueTask> work)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            this._turn.Release();
        }
    }
}
