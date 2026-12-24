// <copyright file="CastleSiegeBattle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Pathfinding;

/// <summary>The battle for the castle: everything which stands on the map from <see cref="CastleSiegeState.Ready"/> on, and who fights there.</summary>
/// <remarks>
/// Unconfirmed: it only takes place on the server which stores the siege; everything goes away at the end of the cycle, also the gates,
/// because without their levers they would lock the castle. A battle which was interrupted by a restart of the server begins with the stored health.
/// </remarks>
public sealed partial class CastleSiegeBattle
{
    /// <summary>How near a player must be to use something.</summary>
    public const int UseRange = 3;

    private readonly CastleSiegeContext _siege;
    private readonly IGameContext _gameContext;

    // Whatever changes the battle takes turns. The turn of the context may be taken within it, but not the other way round.
    private readonly SemaphoreSlim _turn = new(1);
    private volatile IReadOnlyList<Placed> _placed = [];
    private volatile GameMap? _map;
    private bool _isRunning;
    private DateTime _lastStep;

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

    /// <summary>Gets everything which was set up for the battle and still stands.</summary>
    public IReadOnlyList<NonPlayerCharacter> Npcs => [.. this._placed.Select(x => x.Npc).Where(x => x is not IAttackable { IsAlive: false }), .. this._lifeStones.Values.Where(x => x.IsAlive)];

    /// <summary>Gets the clock.</summary>
    internal IClock Clock => this._gameContext.Clock;

    private CastleSiegeConfiguration Settings => this._siege.Configuration!;

    private IEnumerable<CastleSiegeGate> Gates => this._placed.Select(x => x.Npc).OfType<CastleSiegeGate>().Where(x => x.IsAlive);

    /// <summary>Goes on with the battle. It's called each second.</summary>
    /// <returns>The task.</returns>
    public ValueTask UpdateAsync() => this.TakeTurnAsync(async () =>
    {
        var now = this.Clock.UtcNow;
        var elapsed = now - this._lastStep;
        this._lastStep = now;
        if (this._isRunning && !this._siege.IsEventRunning)
        {
            await this.FinishAsync().ConfigureAwait(false);
        }

        if (this._siege.State is not (CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End) || !this._siege.IsStoring)
        {
            await this.RemoveAsync().ConfigureAwait(false);
            return;
        }

        if (this._map is null)
        {
            await this.SetUpAsync().ConfigureAwait(false);
        }

        if (this._map is not { } map)
        {
            return;
        }

        if (this._siege.IsEventRunning && !this._isRunning)
        {
            this._isRunning = true;
            this._presence.Clear();
            this._crown.Reset();
            (elapsed, this._nextMiniMap) = (TimeSpan.Zero, now);
        }

        await this.RefreshMembersAsync(map).ConfigureAwait(false);
        if (this._isRunning)
        {
            this.CountPresence(elapsed);
            await this.UpdateCrownAsync(elapsed).ConfigureAwait(false);
            this.UpdateLifeStones(now);
            foreach (var statue in this._placed.Select(x => x.Npc).OfType<CastleSiegeStatue>())
            {
                statue.Regenerate();
            }

            await this.ShowMiniMapAsync(now).ConfigureAwait(false);
        }
    });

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

    /// <summary>Determines whether a closed gate is in the way of a teleport.</summary>
    /// <param name="map">The map.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <returns><c>true</c> if the teleport isn't possible.</returns>
    public bool IsTeleportBlocked(GameMap map, Point from, Point to) => this.IsRunning && map == this._map && this.Gates.Any(x => !x.IsOpen && CastleSiegeRules.IsBetween(x.Area, from, to));

    /// <summary>Selects the place to which a dead player comes back.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The place, or <c>null</c> if the siege has nothing to do with it.</returns>
    /// <remarks>Unconfirmed: also players without a side come to the place of the attackers.</remarks>
    public ExitGate? GetSpawnGate(Player player)
        => this.IsRunning && player.CurrentMap == this._map
            ? this.CreateGate(this.GetSide(player) == CastleSiegeJoinSide.Defense ? this.Settings.DefenseRespawnArea : this.Settings.AttackRespawnArea)
            : null;

    /// <summary>Shows a player who enters the map how the battle stands.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowStateAsync(Player player)
    {
        this._siege.ShowTaxRates(player);
        if (this._map is not { } map || player.CurrentMap != map)
        {
            return;
        }

        await this.RefreshAsync(player, true).ConfigureAwait(false);
        foreach (var gate in this.Gates)
        {
            ShowGate(player, gate, gate.IsOpen);
        }

        this.ShowCrown(player);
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

        if (this._placed.FirstOrDefault(x => x.Npc == structure) is { } placed)
        {
            await this._siege.StoreHealthAsync([(structure.Definition.Number, placed.InstanceId, 0)]).ConfigureAwait(false);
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
        => this._placed.FirstOrDefault(x => x.Npc.Definition.Number == number && x.InstanceId == instanceId && x.Npc is not IAttackable { IsAlive: false })?.Npc;

    private static bool AreEnemies(CastleSiegeJoinSide side, CastleSiegeJoinSide other) => side != CastleSiegeJoinSide.None && other != CastleSiegeJoinSide.None && side != other;

    private static bool IsAttacker(CastleSiegeJoinSide side) => side is CastleSiegeJoinSide.Attack1 or CastleSiegeJoinSide.Attack2 or CastleSiegeJoinSide.Attack3;

    private static void ShowGate(Player player, CastleSiegeGate gate, bool isOpen)
    {
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateStateAsync(isOpen, gate.Id));
        player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(TerrainAttributeType.Blocked, !isOpen, [gate.Area]));
    }

    private bool IsNear(Player player, NonPlayerCharacter npc) => player.IsAlive && player.CurrentMap == this._map && Skills.SkillUse.IsNear(player.Position, npc.Position, UseRange);

    private ExitGate? CreateGate(CastleSiegeZoneDefinition? area)
        => area is null || this._map is not { } map ? null : new() { Map = map.Definition, X1 = area.X1, Y1 = area.Y1, X2 = area.X2, Y2 = area.Y2 };

    private void ShowOnMap(Action<Player> show)
    {
        foreach (var player in this._map?.GetObjects().OfType<Player>() ?? [])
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
                gate.CurrentMap.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, (byte)TerrainAttributeType.Blocked, isBlocked);
            }
        }
    }

    private async ValueTask SetUpAsync()
    {
        if (this.Settings.CastleSiegeMapDefinition is not { } definition || await this._gameContext.GetMapAsync(definition).ConfigureAwait(false) is not { } map)
        {
            return;
        }

        await this._siege.EnsureStructuresAsync().ConfigureAwait(false);
        var placed = new List<Placed>();
        foreach (var place in this.Settings.NpcDefinitions.Where(x => x.MonsterDefinition is not null))
        {
            if (this.Create(map, place) is { } npc)
            {
                placed.Add(new(npc, place.InstanceId));
            }
        }

        (this._map, this._placed) = (map, placed);
        foreach (var npc in placed.Select(x => x.Npc))
        {
            if (npc is not CastleSiegeStructure structure)
            {
                await map.AddAsync(npc).ConfigureAwait(false);
                continue;
            }

            await structure.SpawnAsync().ConfigureAwait(false);
            if (npc is CastleSiegeGate gate)
            {
                this.Block(gate, true);
                this.ShowOnMap(x => ShowGate(x, gate, false));
            }
        }
    }

    private NonPlayerCharacter? Create(GameMap map, CastleSiegeNpcDefinition place)
    {
        var (definition, position) = (place.MonsterDefinition!, new Point(place.SpawnX, place.SpawnY));
        if (definition.Number is not (CastleSiegeRules.GateNumber or CastleSiegeRules.StatueNumber))
        {
            return new(CastleSiegeRules.CreateSpawnArea(definition, map.Definition, position, place.Direction), definition, map) { Position = position, Rotation = place.Direction };
        }

        if (this._siege.GetStructure(definition.Number, place.InstanceId) is not { CurrentHp: > 0 } state)
        {
            return null;
        }

        int GetValue(CastleSiegeUpgradeType type, byte level) => CastleSiegeRules.GetUpgrades(this.Settings, definition.Number, type)?.FirstOrDefault(x => x.Level == level)?.Value ?? 0;
        var area = CastleSiegeRules.CreateSpawnArea(definition, map.Definition, position, place.Direction, CastleSiegeRules.GetMaximumHealth(this.Settings, definition.Number, state.LifeLevel));
        var defense = GetValue(CastleSiegeUpgradeType.Defense, state.DefenseLevel);
        return definition.Number == CastleSiegeRules.GateNumber
            ? new CastleSiegeGate(this, area, definition, map, state.CurrentHp, defense)
            : new CastleSiegeStatue(this, area, definition, map, state.CurrentHp, defense, GetValue(CastleSiegeUpgradeType.Regen, state.RegenLevel));
    }

    private async ValueTask FinishAsync()
    {
        this._isRunning = false;
        this.ClearCrown();
        this._crown.Reset();
        await this.DestroyLifeStonesAsync().ConfigureAwait(false);
        await this.RemoveEffectsAsync().ConfigureAwait(false);
        await this.StoreHealthAsync().ConfigureAwait(false);
        await this.RewardAsync().ConfigureAwait(false);
    }

    private ValueTask StoreHealthAsync()
        => this._siege.StoreHealthAsync([.. this._placed.Where(x => x.Npc is CastleSiegeStructure).Select(x => (x.Npc.Definition.Number, x.InstanceId, ((CastleSiegeStructure)x.Npc).CurrentHealth))]);

    private async ValueTask RemoveAsync()
    {
        if (this._map is not { } map)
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

        foreach (var (npc, _) in this._placed)
        {
            (npc as IDisposable)?.Dispose();
            await map.RemoveAsync(npc).ConfigureAwait(false);
        }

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

    private sealed record Placed(NonPlayerCharacter Npc, byte InstanceId);
}
