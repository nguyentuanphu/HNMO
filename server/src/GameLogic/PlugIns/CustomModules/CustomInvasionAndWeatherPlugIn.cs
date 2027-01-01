// <copyright file="CustomInvasionAndWeatherPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CustomModules;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Periodic plug-in that wires row 111 (<see cref="CustomInvasionRuntime"/> and <see cref="FestivalWeatherRuntime"/>)
/// into every season using <see cref="CustomModulesPackStore"/> (left untouched from AF).
/// Default-OFF and fail-closed unless a verified custom pack enables the switch.
/// </summary>
[PlugIn]
[Display(Name = "Custom Boss Invasion & Festival Weather", Description = "Spawns signed custom boss invasions with restart-safe cooldowns and applies pack-configured festival weather across all four seasons.")]
[Guid("6B8C9B72-7C2E-4D1F-9B51-9A3E5D8C1111")]
public sealed class CustomInvasionAndWeatherPlugIn : IPeriodicTaskPlugIn, IObjectAddedToMapPlugIn, IAttackableGotKilledPlugIn
{
    /// <summary>Default lifetime after which living spawned bosses are removed.</summary>
    public static readonly TimeSpan DefaultBossLifetime = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private readonly CustomModulesPackStore _packStore;
    private readonly CustomInvasionRuntime _invasionRuntime;
    private readonly FestivalWeatherRuntime _weatherRuntime;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _realmKeyResolver;
    private readonly string? _explicitStateFilePath;
    private readonly TimeSpan _bossLifetime;
    private readonly PerServerSchedule _schedule = new();
    private readonly object _sync = new();

    private readonly Dictionary<Monster, ActiveBossRecord> _activeBosses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, HashSet<Monster>> _livingByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warnedMissingKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loadedRealms = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConditionalWeakTable<IGameContext, Dictionary<int, (byte Weather, byte Variation, string Mode)>> _weatherByContext = new();

    /// <summary>Initializes a new instance of the <see cref="CustomInvasionAndWeatherPlugIn"/> class.</summary>
    public CustomInvasionAndWeatherPlugIn()
        : this(CustomModulesPackStore.SharedDefault, null, null, null, null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomInvasionAndWeatherPlugIn"/> class with injectable dependencies for tests.
    /// </summary>
    /// <param name="packStore">Shared pack store.</param>
    /// <param name="stateFilePath">Optional explicit path for persisting last-spawn timestamps across restarts.</param>
    /// <param name="clock">Optional UTC clock.</param>
    /// <param name="realmKeyResolver">Optional realm key resolver.</param>
    /// <param name="bossLifetime">Optional boss lifetime before despawn.</param>
    /// <param name="onBossReward">Optional reward callback invoked strictly once when a spawned boss dies.</param>
    public CustomInvasionAndWeatherPlugIn(
        CustomModulesPackStore packStore,
        string? stateFilePath = null,
        Func<DateTimeOffset>? clock = null,
        Func<string>? realmKeyResolver = null,
        TimeSpan? bossLifetime = null,
        Action<Monster, SignedInvasionDefinition>? onBossReward = null)
    {
        this._packStore = packStore ?? throw new ArgumentNullException(nameof(packStore));
        this._invasionRuntime = new CustomInvasionRuntime(this._packStore);
        this._weatherRuntime = new FestivalWeatherRuntime(this._packStore);
        this._explicitStateFilePath = stateFilePath;
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
        this._realmKeyResolver = realmKeyResolver ?? ResolveCurrentRealmKey;
        this._bossLifetime = bossLifetime is { } life && life > TimeSpan.Zero ? life : DefaultBossLifetime;
        this.OnBossReward = onBossReward;
    }

    /// <summary>Optional hook invoked strictly once per spawned boss death.</summary>
    public Action<Monster, SignedInvasionDefinition>? OnBossReward { get; set; }

    /// <summary>Gets the count of currently tracked living custom invasion bosses.</summary>
    public int LivingBossCount
    {
        get
        {
            lock (this._sync)
            {
                return this._activeBosses.Count;
            }
        }
    }

    /// <summary>Gets the underlying festival weather runtime.</summary>
    public FestivalWeatherRuntime WeatherRuntime => this._weatherRuntime;

    /// <inheritdoc />
    public void ForceStart()
    {
        this._schedule.ForceStart();
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (!this._schedule.TryStartRun(gameContext, TimeSpan.FromMinutes(1)))
        {
            return;
        }

        try
        {
            var nowUtc = this._clock();
            var realmKey = this._realmKeyResolver();
            await this.RunTickAsync(gameContext, realmKey, nowUtc).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"CustomInvasionAndWeatherPlugIn execution failed: {ex}");
        }
        finally
        {
            this._schedule.ScheduleNextRun(gameContext, TickInterval);
        }
    }

    /// <summary>
    /// Runs one tick directly (used by <see cref="ExecuteTaskAsync"/> and integration tests).
    /// </summary>
    /// <param name="gameContext">Target game context.</param>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Number of boss monsters spawned during this tick.</returns>
    public async ValueTask<int> RunTickAsync(GameContext gameContext, string realmKey, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return 0;
        }

        this.EnsureStateLoaded(realmKey);

        await this.DespawnExpiredBossesAsync(nowUtc).ConfigureAwait(false);

        var spawned = await this.EvaluateAndSpawnInvasionsAsync(gameContext, realmKey, nowUtc).ConfigureAwait(false);

        await this.SyncWeatherAsync(gameContext, realmKey, nowUtc).ConfigureAwait(false);

        return spawned;
    }

    /// <inheritdoc />
    public async ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is not Player player || player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            return;
        }

        var mapId = map.Definition.Number;
        if (this._weatherByContext.TryGetValue(player.GameContext, out var states))
        {
            (byte Weather, byte Variation, string Mode) current;
            lock (this._sync)
            {
                if (!states.TryGetValue(mapId, out current) || current.Mode == "clear")
                {
                    return;
                }
            }

            try
            {
                await player.InvokeViewPlugInAsync<IWeatherStatusUpdatePlugIn>(p => p.ShowWeatherAsync(current.Weather, current.Variation)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogDebug(ex, "CustomInvasionAndWeatherPlugIn: failed to send weather on map enter.");
            }
        }
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is Monster monster)
        {
            this.TryGrantBossRewardOnce(monster);
        }

        return ValueTask.CompletedTask;
    }

    private static string ResolveCurrentRealmKey()
    {
        var raw = (HnmoSeasonInstance.Current ?? string.Empty).Trim().ToLowerInvariant();
        return raw switch
        {
            "classic-0.97d" or "0.97d" or "classic" => "classic",
            "s9" or "season9" => "s9",
            "arena" => "arena",
            _ => "s6",
        };
    }

    private static (byte Weather, byte Variation) MapModeToPacketBytes(string clientMode) => clientMode switch
    {
        "rain" => (1, 0),
        "snow" => (2, 0),
        "sunset" => (0, 1),
        "night" => (0, 2),
        "festival-lanterns" => (0, 3),
        _ => (0, 0),
    };

    private string GetStateFilePath(string realmKey)
    {
        if (!string.IsNullOrWhiteSpace(this._explicitStateFilePath))
        {
            return this._explicitStateFilePath;
        }

        var safeRealm = realmKey.Trim().ToLowerInvariant();
        return Path.Combine(AppContext.BaseDirectory, $"custom-invasion-state-{safeRealm}.json");
    }

    private void EnsureStateLoaded(string realmKey)
    {
        lock (this._sync)
        {
            if (!this._loadedRealms.Add(realmKey))
            {
                return;
            }
        }

        var path = this.GetStateFilePath(realmKey);
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var json = File.ReadAllText(path);
            var saved = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(json);
            if (saved is null)
            {
                return;
            }

            foreach (var (key, ts) in saved)
            {
                this._invasionRuntime.SeedLastSpawn(key, ts);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"CustomInvasionAndWeatherPlugIn: failed to read state file '{path}': {ex.Message}");
        }
    }

    private void PersistState(string realmKey)
    {
        var path = this.GetStateFilePath(realmKey);
        try
        {
            var snapshot = this._invasionRuntime.GetLastSpawnsSnapshot();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"CustomInvasionAndWeatherPlugIn: failed to persist state file '{path}': {ex.Message}");
        }
    }

    private bool HasLivingBossForKey(string invasionKey)
    {
        lock (this._sync)
        {
            if (!this._livingByKey.TryGetValue(invasionKey, out var set) || set.Count == 0)
            {
                return false;
            }

            set.RemoveWhere(m => !m.IsAlive || !this._activeBosses.ContainsKey(m));
            return set.Count > 0;
        }
    }

    private void LogMissingOnce(string key, ILogger logger, string message)
    {
        lock (this._sync)
        {
            if (!this._warnedMissingKeys.Add(key))
            {
                return;
            }
        }

        logger.LogWarning("{Message}", message);
    }

    private async ValueTask<int> EvaluateAndSpawnInvasionsAsync(GameContext gameContext, string realmKey, DateTimeOffset nowUtc)
    {
        if (!this._packStore.IsModuleActive(realmKey, CustomInvasionRuntime.ModuleSwitchKey))
        {
            return 0;
        }

        var pack = this._packStore.GetActivePack(realmKey);
        if (pack is null || pack.InvasionsConfig.Count == 0)
        {
            return 0;
        }

        var duePlans = this._invasionRuntime.EvaluateDueInvasions(realmKey, nowUtc);
        if (duePlans.Count == 0)
        {
            return 0;
        }

        var logger = gameContext.LoggerFactory.CreateLogger<CustomInvasionAndWeatherPlugIn>();
        var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
        var totalSpawned = 0;

        for (var i = 0; i < duePlans.Count; i++)
        {
            var plan = duePlans[i];

            // Do not spawn a second wave next to a living wave.
            if (this.HasLivingBossForKey(plan.InvasionKey))
            {
                continue;
            }

            var monsterDef = gameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == plan.MonsterId);
            if (monsterDef is null)
            {
                this.LogMissingOnce(
                    $"missing-monster:{plan.InvasionKey}",
                    logger,
                    $"CustomInvasionAndWeatherPlugIn: skipping monster #{plan.MonsterId} on realm '{realmKey}' because it does not exist in this season.");
                continue;
            }

            var gameMap = maps.FirstOrDefault(m => m.Definition.Number == plan.MapId);
            if (gameMap is null)
            {
                this.LogMissingOnce(
                    $"missing-map:{plan.InvasionKey}",
                    logger,
                    $"CustomInvasionAndWeatherPlugIn: skipping map #{plan.MapId} on realm '{realmKey}' because it does not exist in this season.");
                continue;
            }

            var sourceDef = pack.InvasionsConfig.FirstOrDefault(d => d.MonsterId == plan.MonsterId && d.MapId == plan.MapId)
                ?? new SignedInvasionDefinition
                {
                    MonsterId = plan.MonsterId,
                    MapId = plan.MapId,
                    Scale = plan.Scale,
                    HpMultiplier = plan.HpMultiplier,
                    DamageMultiplier = plan.DamageMultiplier,
                    SpawnCount = plan.SpawnCount,
                };

            var baseHp = Math.Max(1f, monsterDef[Stats.MaximumHealth]);
            var spawnedForPlan = 0;
            for (var n = 0; n < plan.SpawnCount; n++)
            {
                var spawnPoint = gameMap.Terrain.WalkMap[plan.X, plan.Y]
                    ? new Pathfinding.Point((byte)plan.X, (byte)plan.Y)
                    : (gameMap.Terrain.RandomWalkableCoordinate ?? new Pathfinding.Point((byte)plan.X, (byte)plan.Y));

                var area = new MonsterSpawnArea
                {
                    GameMap = gameMap.Definition,
                    MonsterDefinition = monsterDef,
                    SpawnTrigger = SpawnTrigger.OnceAtEventStart,
                    Quantity = 1,
                    X1 = spawnPoint.X,
                    X2 = spawnPoint.X,
                    Y1 = spawnPoint.Y,
                    Y2 = spawnPoint.Y,
                    MaximumHealthOverride = (int)Math.Max(1, Math.Round(baseHp * plan.HpMultiplier)),
                };

                var monster = new Monster(
                    area,
                    monsterDef,
                    gameMap,
                    gameContext.DropGenerator,
                    new BasicMonsterIntelligence(),
                    gameContext.PlugInManager,
                    gameContext.PathFinderPool);

                monster.Initialize();
                ApplyDamageMultiplier(monster, (float)plan.DamageMultiplier);

                await gameMap.AddAsync(monster).ConfigureAwait(false);
                monster.OnSpawn();

                this.TrackSpawnedBoss(monster, plan.InvasionKey, gameMap, sourceDef, nowUtc);
                spawnedForPlan++;
            }

            if (spawnedForPlan > 0)
            {
                totalSpawned += spawnedForPlan;
                await AnnounceWaveAsync(gameContext, plan.AnnouncementEn, plan.AnnouncementVi).ConfigureAwait(false);
            }
        }

        this.PersistState(realmKey);
        return totalSpawned;
    }

    private static void ApplyDamageMultiplier(Monster monster, float multiplier)
    {
        if (Math.Abs(multiplier - 1.0f) < 0.001f)
        {
            return;
        }

        if (monster.Attributes[Stats.MinimumPhysBaseDmg] > 0)
        {
            monster.Attributes.AddElement(new SimpleElement(multiplier, AggregateType.Multiplicate), Stats.MinimumPhysBaseDmg);
        }

        if (monster.Attributes[Stats.MaximumPhysBaseDmg] > 0)
        {
            monster.Attributes.AddElement(new SimpleElement(multiplier, AggregateType.Multiplicate), Stats.MaximumPhysBaseDmg);
        }
    }

    private void TrackSpawnedBoss(Monster monster, string invasionKey, GameMap map, SignedInvasionDefinition def, DateTimeOffset nowUtc)
    {
        var record = new ActiveBossRecord(invasionKey, map, def, nowUtc + this._bossLifetime);
        lock (this._sync)
        {
            this._activeBosses[monster] = record;
            if (!this._livingByKey.TryGetValue(invasionKey, out var set))
            {
                set = new HashSet<Monster>(ReferenceEqualityComparer.Instance);
                this._livingByKey[invasionKey] = set;
            }

            set.Add(monster);
        }

        void OnDied(object? sender, DeathInformation e)
        {
            monster.Died -= OnDied;
            this.TryGrantBossRewardOnce(monster);
        }

        monster.Died += OnDied;
    }

    private void TryGrantBossRewardOnce(Monster monster)
    {
        ActiveBossRecord? record;
        lock (this._sync)
        {
            if (!this._activeBosses.Remove(monster, out record))
            {
                return;
            }

            if (this._livingByKey.TryGetValue(record.InvasionKey, out var set))
            {
                set.Remove(monster);
            }
        }

        this.OnBossReward?.Invoke(monster, record.Definition);
    }

    private async ValueTask DespawnExpiredBossesAsync(DateTimeOffset nowUtc)
    {
        List<(Monster Monster, ActiveBossRecord Record)> expired = [];
        lock (this._sync)
        {
            foreach (var (monster, record) in this._activeBosses)
            {
                if (!monster.IsAlive || nowUtc >= record.ExpiresAtUtc)
                {
                    expired.Add((monster, record));
                }
            }

            foreach (var (monster, record) in expired)
            {
                this._activeBosses.Remove(monster);
                if (this._livingByKey.TryGetValue(record.InvasionKey, out var set))
                {
                    set.Remove(monster);
                }
            }
        }

        foreach (var (monster, record) in expired)
        {
            if (monster.IsAlive)
            {
                await record.Map.RemoveAsync(monster).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask AnnounceWaveAsync(GameContext gameContext, string en, string vi)
    {
        await gameContext.ForEachPlayerAsync(async player =>
        {
            var isVi = player.Culture?.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) == true;
            var msg = isVi ? vi : en;
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(msg, MessageType.GoldenCenter)).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private async ValueTask SyncWeatherAsync(GameContext gameContext, string realmKey, DateTimeOffset nowUtc)
    {
        var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
        var states = this._weatherByContext.GetValue(gameContext, _ => new Dictionary<int, (byte, byte, string)>());
        var changedMaps = new Dictionary<int, (byte Weather, byte Variation)>();

        foreach (var map in maps)
        {
            var mapId = map.Definition.Number;
            var msg = this._weatherRuntime.ResolveActiveWeather(realmKey, mapId, nowUtc);
            var (weatherByte, variationByte) = MapModeToPacketBytes(msg.Mode);

            lock (this._sync)
            {
                var hadPrev = states.TryGetValue(mapId, out var prev);
                var modeChanged = hadPrev
                    ? (prev.Mode != msg.Mode || prev.Weather != weatherByte || prev.Variation != variationByte)
                    : msg.Mode != "clear";

                if (!modeChanged)
                {
                    continue;
                }

                states[mapId] = (weatherByte, variationByte, msg.Mode);
                changedMaps[mapId] = (weatherByte, variationByte);
            }
        }

        if (changedMaps.Count == 0)
        {
            return;
        }

        await gameContext.ForEachPlayerAsync(async player =>
        {
            if (player.CurrentMap is not { } currentMap)
            {
                return;
            }

            if (changedMaps.TryGetValue(currentMap.Definition.Number, out var packet))
            {
                await player.InvokeViewPlugInAsync<IWeatherStatusUpdatePlugIn>(p => p.ShowWeatherAsync(packet.Weather, packet.Variation)).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    private sealed record ActiveBossRecord(
        string InvasionKey,
        GameMap Map,
        SignedInvasionDefinition Definition,
        DateTimeOffset ExpiresAtUtc);
}
