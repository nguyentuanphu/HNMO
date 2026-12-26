// <copyright file="MapInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Makes the maps of a running game.</summary>
/// <remarks>
/// Unconfirmed: gates, statues and other things which can be destroyed give experience and drops as monsters do; a character which
/// can't be attacked stands at a random free place of its area. Missing: soccer balls, wandering merchants, and those who come for an event only.
/// </remarks>
public sealed class MapInitializer : IMapInitializer
{
    /// <summary>The stored behaviours of traps.</summary>
    private static readonly Dictionary<string, Func<Trap, INpcIntelligence>> TrapBehaviours = new()
    {
        [nameof(AreaTrapIntelligence)] = x => new AreaTrapIntelligence(x),
        [nameof(RandomAttackInRangeTrapIntelligence)] = x => new RandomAttackInRangeTrapIntelligence(x),
        [nameof(AttackAreaWhenPressedTrapIntelligence)] = x => new AttackAreaWhenPressedTrapIntelligence(x),
        [nameof(AttackSingleWhenPressedTrapIntelligence)] = x => new AttackSingleWhenPressedTrapIntelligence(x),
        [nameof(AttackAreaTargetInDirectionTrapIntelligence)] = x => new AttackAreaTargetInDirectionTrapIntelligence(x),
    };

    private readonly GameContext _gameContext;
    private readonly IRandomizer? _random;
    private readonly ILogger _logger;
    private readonly KillRewards _rewards;
    private readonly KillDrops _drops;

    /// <summary>Initializes a new instance of the <see cref="MapInitializer"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="isExperienceShared">Whether everybody who hurt a monster gets a part of the experience.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public MapInitializer(GameContext gameContext, bool isExperienceShared = false, IRandomizer? random = null)
    {
        this._gameContext = gameContext;
        this._random = random;
        this._logger = gameContext.LoggerFactory.CreateLogger<MapInitializer>();
        this._rewards = new(gameContext, isExperienceShared, random);
        this._drops = new(gameContext, random);
    }

    /// <inheritdoc />
    public GameMap CreateMap(GameMapDefinition definition)
    {
        var logger = this._gameContext.LoggerFactory.CreateLogger<GameMap>();
        var map = definition.BattleZone is { Type: BattleType.Soccer } zone ? new SoccerGameMap(definition, zone, logger: logger) : new GameMap(definition, logger: logger);
        map.GameContext = this._gameContext;
        map.ObjectAdded += e => this._gameContext.PlugInManager.GetPlugInPoint<IObjectAddedToMapPlugIn>()?.ObjectAddedToMapAsync(map, e.Item) ?? default;
        map.ObjectRemoved += e => this._gameContext.PlugInManager.GetPlugInPoint<IObjectRemovedFromMapPlugIn>()?.ObjectRemovedFromMapAsync(map, e.Item) ?? default;
        return map;
    }

    /// <inheritdoc />
    public ValueTask InitializeAsync(GameMap map)
    {
        if (this._gameContext.ConfigurationChangeMediator is not { } mediator)
        {
            return this.SpawnAsync(map, null, x => x.SpawnTrigger == SpawnTrigger.Automatic);
        }

        var population = new MapPopulation(map, this._gameContext, mediator, (area, npcs) => this.InitializeSpawnAsync(map, area, null, npcs.Add));
        map.Population = population;
        return population.StartAsync();
    }

    /// <inheritdoc />
    public ValueTask InitializeNpcsOnEventStartAsync(GameMap map, IEventStateProvider eventState)
        => this.SpawnAsync(map, eventState, x => x.SpawnTrigger is SpawnTrigger.OnceAtEventStart or SpawnTrigger.AutomaticDuringEvent);

    /// <inheritdoc />
    public ValueTask InitializeNpcsOnWaveStartAsync(GameMap map, IEventStateProvider eventState, byte waveNumber)
        => this.SpawnAsync(map, eventState, x => x.WaveNumber == waveNumber && x.SpawnTrigger is (SpawnTrigger.OnceAtWaveStart or SpawnTrigger.AutomaticDuringWave));

    /// <inheritdoc />
    public async ValueTask InitializeSpawnAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider? eventState, Action<NonPlayerCharacter>? prepare = null, Func<Monster, INpcIntelligence>? intelligence = null)
    {
        if (spawnArea.MonsterDefinition is not { IsActive: true } definition)
        {
            return;
        }

        var quantity = this.GetQuantity(map, spawnArea, definition);
        for (var i = 0; i < quantity; i++)
        {
            if (this._gameContext.IsEnded)
            {
                return;
            }

            try
            {
                if (!this.HasValues(definition, map))
                {
                    return;
                }

                await this.SpawnAsync(map, spawnArea, definition, eventState, prepare, intelligence).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                this._logger.LogError(exception, "Monster {Monster} can't come to map {Map}.", definition.Number, map.Definition.Number);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeMonsterAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider eventState, Func<Monster, INpcIntelligence>? intelligence, Action<Monster> prepare)
    {
        if (spawnArea.MonsterDefinition is not { IsActive: true } definition || this._gameContext.IsEnded)
        {
            return;
        }

        try
        {
            if (!this.HasValues(definition, map))
            {
                return;
            }

            var monster = this.CreateMonster(map, spawnArea, definition, eventState, intelligence ?? this.GetIntelligence(definition));
            prepare(monster);
            await monster.SpawnAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "Monster {Monster} can't come to map {Map}.", definition.Number, map.Definition.Number);
        }
    }

    private static string? GetIntelligenceName(MonsterDefinition definition) => definition.IntelligenceTypeName?.Split(',')[0].Split('.')[^1].Trim();

    /// <summary>A monster without health can't fight. It stays away, and the others of the list come. Statues and guards may have no values at all.</summary>
    private bool HasValues(MonsterDefinition definition, GameMap map)
    {
        if (definition.ObjectKind != NpcObjectKind.Monster
            || definition.Attributes.Any(x => x.AttributeDefinition == Stats.MaximumHealth))
        {
            return true;
        }

        this._logger.LogError("Monster {Monster} can't come to map {Map}, because it has no health in the configuration.", definition.Number, map.Definition.Number);
        return false;
    }

    private int GetQuantity(GameMap map, MonsterSpawnArea area, MonsterDefinition definition)
        => area.SpawnTrigger == SpawnTrigger.Automatic
            && definition.ObjectKind == NpcObjectKind.Monster
            && new FeaturePlugInContainer(this._gameContext.PlugInManager).GetPlugIn<MonsterAmountPlugIn>()?.Configuration is { } settings
            ? settings.GetQuantity(map.Definition.Number, area.Quantity)
            : area.Quantity;

    private void LogUnknown(string name, MonsterDefinition definition)
        => this._logger.LogWarning("The behaviour {Name} of monster {Monster} is unknown.", name, definition.Number);

    private async ValueTask SpawnAsync(GameMap map, IEventStateProvider? eventState, Func<MonsterSpawnArea, bool> isWanted)
    {
        foreach (var area in map.Definition.MonsterSpawns.Where(isWanted).ToList())
        {
            await this.InitializeSpawnAsync(map, area, eventState).ConfigureAwait(false);
        }
    }

    private async ValueTask SpawnAsync(GameMap map, MonsterSpawnArea area, MonsterDefinition definition, IEventStateProvider? eventState, Action<NonPlayerCharacter>? prepare, Func<Monster, INpcIntelligence>? intelligence)
    {
        var (realm, clock) = (this._gameContext.Realm, this._gameContext.Clock);
        switch (definition.ObjectKind)
        {
            case NpcObjectKind.PassiveNpc:
                await map.AddAsync(Prepare(new NonPlayerCharacter(area, definition, map) { Position = this.SelectPlace(map, area), Rotation = area.Direction })).ConfigureAwait(false);
                break;
            case NpcObjectKind.Trap:
                Func<Trap, INpcIntelligence>? behaviour = null;
                if (GetIntelligenceName(definition) is { Length: > 0 } trapName && !TrapBehaviours.TryGetValue(trapName, out behaviour))
                {
                    this.LogUnknown(trapName, definition);
                }

                await Prepare(new Trap(area, definition, map, realm, behaviour, clock: clock, randomizer: this._random)).SpawnAsync().ConfigureAwait(false);
                break;
            case NpcObjectKind.Monster or NpcObjectKind.Guard:
                await Prepare(this.CreateMonster(map, area, definition, eventState, intelligence ?? this.GetIntelligence(definition))).SpawnAsync().ConfigureAwait(false);
                break;
            case NpcObjectKind.SoccerBall:
                // It only comes for a match.
                break;
            default:
                await Prepare(new Destructible(area, definition, map, clock, this._random) { Rewards = this._rewards, Drops = this._drops, Event = eventState }).SpawnAsync().ConfigureAwait(false);
                break;
        }

        T Prepare<T>(T npc)
            where T : NonPlayerCharacter
        {
            prepare?.Invoke(npc);
            return npc;
        }
    }

    private Monster CreateMonster(GameMap map, MonsterSpawnArea area, MonsterDefinition definition, IEventStateProvider? eventState, Func<Monster, INpcIntelligence>? intelligence)
        => new(area, definition, map, this._gameContext.Realm, intelligence, this._gameContext.Clock, this._random) { Rewards = this._rewards, Drops = this._drops, Event = eventState };

    /// <summary>Selects how a monster behaves.</summary>
    /// <remarks>Unconfirmed: the stored name can be the name of the type with or without its namespace. An unknown name is logged.</remarks>
    private Func<Monster, INpcIntelligence>? GetIntelligence(MonsterDefinition definition)
    {
        var name = GetIntelligenceName(definition);
        if (name == nameof(BasicMonsterIntelligence))
        {
            return null;
        }

        if (name == nameof(IronKnightIntelligence))
        {
            return x => new IronKnightIntelligence(x);
        }

        if (!string.IsNullOrEmpty(name) && name != nameof(GuardIntelligence))
        {
            this.LogUnknown(name, definition);
            name = null;
        }

        return name == nameof(GuardIntelligence) || definition.ObjectKind == NpcObjectKind.Guard ? x => new GuardIntelligence(x) : null;
    }

    private Point SelectPlace(GameMap map, MonsterSpawnArea area)
    {
        var corner = new Point(area.X1, area.Y1);
        return area.IsPoint() ? corner : map.Terrain.RandomWalkableCoordinate(new(area.X1, area.Y1, area.X2, area.Y2), this._random) ?? corner;
    }
}
