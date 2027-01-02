// <copyright file="CustomInvasionAndWeatherPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CustomModules;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Periodic plug-in that wires row 111 (<see cref="CustomInvasionRuntime"/> and <see cref="FestivalWeatherRuntime"/>)
/// into every season and every game server instance using <see cref="CustomModulesPackStore"/> (left untouched from AF).
/// Default-OFF and fail-closed unless a verified custom pack enables the switch.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.CustomInvasionAndWeatherPlugIn_Name),
    Description = nameof(PlugInResources.CustomInvasionAndWeatherPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("6B8C9B72-7C2E-4D1F-9B51-9A3E5D8C1111")]
public sealed class CustomInvasionAndWeatherPlugIn : IPeriodicTaskPlugIn, IObjectAddedToMapPlugIn, IAttackableGotKilledPlugIn
{
    /// <summary>Default lifetime after which living spawned bosses are removed.</summary>
    public static readonly TimeSpan DefaultBossLifetime = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private readonly CustomModulesPackStore _packStore;
    private readonly FestivalWeatherRuntime _weatherRuntime;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _realmKeyResolver;
    private readonly string? _explicitStateFilePath;
    private readonly TimeSpan _bossLifetime;
    private readonly PerServerSchedule _schedule = new();
    private readonly ConditionalWeakTable<IGameContext, ServerState> _states = new();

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
    /// <param name="onBossReward">Optional additional hook invoked strictly once when a spawned boss dies (built-in reward still runs).</param>
    internal CustomInvasionAndWeatherPlugIn(
        CustomModulesPackStore packStore,
        string? stateFilePath = null,
        Func<DateTimeOffset>? clock = null,
        Func<string>? realmKeyResolver = null,
        TimeSpan? bossLifetime = null,
        Action<Monster, SignedInvasionDefinition>? onBossReward = null)
    {
        this._packStore = packStore ?? throw new ArgumentNullException(nameof(packStore));
        this._weatherRuntime = new FestivalWeatherRuntime(this._packStore);
        this._explicitStateFilePath = stateFilePath;
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
        this._realmKeyResolver = realmKeyResolver ?? ResolveCurrentRealmKey;
        this._bossLifetime = bossLifetime is { } life && life > TimeSpan.Zero ? life : DefaultBossLifetime;
        this.OnBossReward = onBossReward;
    }

    /// <summary>Optional extra hook invoked strictly once per spawned boss death after the built-in reward.</summary>
    public Action<Monster, SignedInvasionDefinition>? OnBossReward { get; set; }

    /// <summary>Gets the underlying festival weather runtime.</summary>
    public FestivalWeatherRuntime WeatherRuntime => this._weatherRuntime;

    /// <summary>Returns the count of currently tracked living custom invasion bosses for <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">Target game server context.</param>
    /// <returns>Number of living bosses tracked on that server.</returns>
    public int GetLivingBossCount(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var state = this.GetOrCreateState(gameContext);
        lock (state.Sync)
        {
            return state.ActiveBosses.Count;
        }
    }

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

        var logger = gameContext.LoggerFactory.CreateLogger<CustomInvasionAndWeatherPlugIn>();
        try
        {
            var nowUtc = this._clock();
            var realmKey = this._realmKeyResolver();
            await this.RunTickAsync(gameContext, realmKey, nowUtc).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CustomInvasionAndWeatherPlugIn execution failed.");
        }
        finally
        {
            this._schedule.ScheduleNextRun(gameContext, TickInterval);
        }
    }

    /// <summary>
    /// Runs one tick directly for a specific game server (used by <see cref="ExecuteTaskAsync"/> and integration tests).
    /// </summary>
    /// <param name="gameContext">Target game context.</param>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Number of boss monsters spawned during this tick on this server.</returns>
    public async ValueTask<int> RunTickAsync(GameContext gameContext, string realmKey, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return 0;
        }

        var state = this.GetOrCreateState(gameContext);
        var logger = gameContext.LoggerFactory.CreateLogger<CustomInvasionAndWeatherPlugIn>();
        this.EnsureStateLoaded(state, gameContext, realmKey, logger);

        await this.DespawnExpiredBossesAsync(state, nowUtc).ConfigureAwait(false);

        var spawned = await this.EvaluateAndSpawnInvasionsAsync(state, gameContext, realmKey, nowUtc, logger).ConfigureAwait(false);

        await this.SyncWeatherAsync(state, gameContext, realmKey, nowUtc).ConfigureAwait(false);

        return spawned;
    }

    /// <inheritdoc />
    public async ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is not Player player || player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            return;
        }

        if (!this._states.TryGetValue(player.GameContext, out var state))
        {
            return;
        }

        var mapId = map.Definition.Number;
        (byte Weather, byte Variation, string Mode) current;
        lock (state.Sync)
        {
            if (!state.WeatherByMap.TryGetValue(mapId, out current) || current.Mode == "clear")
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

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is Monster monster && monster.CurrentMap is not null)
        {
            await this.TryGrantBossRewardOnceAsync(monster, killer).ConfigureAwait(false);
        }
    }

    /// <summary>Computes the built-in Zen bonus awarded for defeating a custom invasion boss.</summary>
    /// <param name="definition">The boss invasion definition.</param>
    /// <returns>Clamped Zen bonus (50,000 .. 2,000,000).</returns>
    public static int ComputeBossZenReward(SignedInvasionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var scaled = (int)Math.Round(100_000.0 * Math.Clamp(definition.HpMultiplier, 0.5, 20.0));
        return Math.Clamp(scaled, 50_000, 2_000_000);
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

    private static string ResolveServerTag(IGameContext gameContext)
    {
        if (gameContext is IGameServerContext gsc)
        {
            return gsc.Id.ToString(CultureInfo.InvariantCulture);
        }

        return $"ctx-{RuntimeHelpers.GetHashCode(gameContext)}";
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

    private static async ValueTask AnnounceWaveAsync(GameContext gameContext, string en, string vi)
    {
        await gameContext.ForEachPlayerAsync(async player =>
        {
            var isVi = player.Culture?.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) == true;
            var msg = isVi ? vi : en;
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(msg, MessageType.GoldenCenter)).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private ServerState GetOrCreateState(IGameContext gameContext)
        => this._states.GetValue(gameContext, _ => new ServerState(new CustomInvasionRuntime(this._packStore)));

    private string GetStateFilePath(IGameContext gameContext, string realmKey)
    {
        if (!string.IsNullOrWhiteSpace(this._explicitStateFilePath))
        {
            return this._explicitStateFilePath;
        }

        var safeRealm = realmKey.Trim().ToLowerInvariant();
        var serverTag = ResolveServerTag(gameContext);
        return Path.Combine(HnmoSaveFolder.Default.Directory, $"custom-invasion-state-{safeRealm}-{serverTag}.json");
    }

    private void EnsureStateLoaded(ServerState state, IGameContext gameContext, string realmKey, ILogger logger)
    {
        lock (state.Sync)
        {
            if (state.StateLoaded)
            {
                return;
            }

            state.StateLoaded = true;
        }

        var path = this.GetStateFilePath(gameContext, realmKey);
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
                state.InvasionRuntime.SeedLastSpawn(key, ts);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CustomInvasionAndWeatherPlugIn: failed to read state file {Path}.", path);
        }
    }

    private void PersistState(ServerState state, IGameContext gameContext, string realmKey, ILogger logger)
    {
        var path = this.GetStateFilePath(gameContext, realmKey);
        try
        {
            var snapshot = state.InvasionRuntime.GetLastSpawnsSnapshot();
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
            logger.LogWarning(ex, "CustomInvasionAndWeatherPlugIn: failed to persist state file {Path}.", path);
        }
    }

    private static bool HasLivingBossForKey(ServerState state, string invasionKey)
    {
        lock (state.Sync)
        {
            if (!state.LivingByKey.TryGetValue(invasionKey, out var set) || set.Count == 0)
            {
                return false;
            }

            set.RemoveWhere(m => !m.IsAlive || !state.ActiveBosses.ContainsKey(m));
            return set.Count > 0;
        }
    }

    private static void LogMissingOnce(ServerState state, string key, ILogger logger, string message)
    {
        lock (state.Sync)
        {
            if (!state.WarnedMissingKeys.Add(key))
            {
                return;
            }
        }

        logger.LogWarning("{Message}", message);
    }

    private async ValueTask<int> EvaluateAndSpawnInvasionsAsync(
        ServerState state,
        GameContext gameContext,
        string realmKey,
        DateTimeOffset nowUtc,
        ILogger logger)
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

        var duePlans = state.InvasionRuntime.EvaluateDueInvasions(realmKey, nowUtc);
        if (duePlans.Count == 0)
        {
            return 0;
        }

        var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
        var totalSpawned = 0;

        for (var i = 0; i < duePlans.Count; i++)
        {
            var plan = duePlans[i];

            // Do not spawn a second wave next to a living wave on this server.
            if (HasLivingBossForKey(state, plan.InvasionKey))
            {
                continue;
            }

            var monsterDef = gameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == plan.MonsterId);
            if (monsterDef is null)
            {
                LogMissingOnce(
                    state,
                    $"missing-monster:{plan.InvasionKey}",
                    logger,
                    $"CustomInvasionAndWeatherPlugIn: skipping monster #{plan.MonsterId} on realm '{realmKey}' because it does not exist in this season.");
                continue;
            }

            var gameMap = maps.FirstOrDefault(m => m.Definition.Number == plan.MapId);
            if (gameMap is null)
            {
                LogMissingOnce(
                    state,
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

                this.TrackSpawnedBoss(state, gameContext, monster, plan.InvasionKey, gameMap, sourceDef, nowUtc);
                spawnedForPlan++;
            }

            if (spawnedForPlan > 0)
            {
                totalSpawned += spawnedForPlan;
                await AnnounceWaveAsync(gameContext, plan.AnnouncementEn, plan.AnnouncementVi).ConfigureAwait(false);
            }
        }

        this.PersistState(state, gameContext, realmKey, logger);
        return totalSpawned;
    }

    private void TrackSpawnedBoss(
        ServerState state,
        GameContext gameContext,
        Monster monster,
        string invasionKey,
        GameMap map,
        SignedInvasionDefinition def,
        DateTimeOffset nowUtc)
    {
        var record = new ActiveBossRecord(gameContext, invasionKey, map, def, nowUtc + this._bossLifetime);
        lock (state.Sync)
        {
            state.ActiveBosses[monster] = record;
            if (!state.LivingByKey.TryGetValue(invasionKey, out var set))
            {
                set = new HashSet<Monster>(ReferenceEqualityComparer.Instance);
                state.LivingByKey[invasionKey] = set;
            }

            set.Add(monster);
        }

        void OnDied(object? sender, DeathInformation e)
        {
            monster.Died -= OnDied;
            var killer = map.GetObject(e.KillerId) as IAttacker;
            _ = this.TryGrantBossRewardOnceAsync(monster, killer);
        }

        monster.Died += OnDied;
    }

    private async ValueTask TryGrantBossRewardOnceAsync(Monster monster, IAttacker? killer)
    {
        if (killer?.GetResponsiblePlayer() is not { } responsible)
        {
            return;
        }

        if (!this._states.TryGetValue(responsible.GameContext, out var state))
        {
            return;
        }

        ActiveBossRecord? record;
        lock (state.Sync)
        {
            if (!state.ActiveBosses.Remove(monster, out record))
            {
                return;
            }

            if (state.LivingByKey.TryGetValue(record.InvasionKey, out var set))
            {
                set.Remove(monster);
            }
        }

        // Built-in real reward: killer + live non-bot party members on the same map share the bonus Zen.
        if (!BotFairnessRules.IsBot(responsible))
        {
            var recipients = responsible.Party is { } party
                ? party.PartyList.OfType<Player>()
                    .Where(p => !BotFairnessRules.IsBot(p) && ReferenceEquals(p.CurrentMap, record.Map))
                    .ToList()
                : new List<Player> { responsible };

            if (recipients.Count == 0)
            {
                recipients.Add(responsible);
            }

            var totalZen = ComputeBossZenReward(record.Definition);
            var share = Math.Max(1, totalZen / recipients.Count);
            foreach (var recipient in recipients)
            {
                if (!recipient.TryAddMoney(share))
                {
                    continue;
                }

                var isVi = recipient.Culture?.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) == true;
                var notice = isVi
                    ? $"Thưởng tiêu diệt Boss xâm lăng: +{share:N0} Zen!"
                    : $"Custom boss invasion reward: +{share:N0} Zen!";
                try
                {
                    await recipient.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(notice, MessageType.BlueNormal)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    recipient.Logger.LogDebug(ex, "CustomInvasionAndWeatherPlugIn: failed to notify boss reward.");
                }
            }
        }

        this.OnBossReward?.Invoke(monster, record.Definition);
    }

    private async ValueTask DespawnExpiredBossesAsync(ServerState state, DateTimeOffset nowUtc)
    {
        List<(Monster Monster, ActiveBossRecord Record)> expired = [];
        lock (state.Sync)
        {
            foreach (var (monster, record) in state.ActiveBosses)
            {
                if (!monster.IsAlive || nowUtc >= record.ExpiresAtUtc)
                {
                    expired.Add((monster, record));
                }
            }

            foreach (var (monster, record) in expired)
            {
                state.ActiveBosses.Remove(monster);
                if (state.LivingByKey.TryGetValue(record.InvasionKey, out var set))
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

    private async ValueTask SyncWeatherAsync(ServerState state, GameContext gameContext, string realmKey, DateTimeOffset nowUtc)
    {
        var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
        var changedMaps = new Dictionary<int, (byte Weather, byte Variation)>();

        foreach (var map in maps)
        {
            var mapId = map.Definition.Number;
            var msg = this._weatherRuntime.ResolveActiveWeather(realmKey, mapId, nowUtc);
            var (weatherByte, variationByte) = MapModeToPacketBytes(msg.Mode);

            lock (state.Sync)
            {
                var hadPrev = state.WeatherByMap.TryGetValue(mapId, out var prev);
                var modeChanged = hadPrev
                    ? (prev.Mode != msg.Mode || prev.Weather != weatherByte || prev.Variation != variationByte)
                    : msg.Mode != "clear";

                if (!modeChanged)
                {
                    continue;
                }

                state.WeatherByMap[mapId] = (weatherByte, variationByte, msg.Mode);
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

    private sealed class ServerState(CustomInvasionRuntime invasionRuntime)
    {
        public object Sync { get; } = new();

        public CustomInvasionRuntime InvasionRuntime { get; } = invasionRuntime;

        public Dictionary<Monster, ActiveBossRecord> ActiveBosses { get; } = new(ReferenceEqualityComparer.Instance);

        public Dictionary<string, HashSet<Monster>> LivingByKey { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> WarnedMissingKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<int, (byte Weather, byte Variation, string Mode)> WeatherByMap { get; } = new();

        public bool StateLoaded { get; set; }
    }

    private sealed record ActiveBossRecord(
        GameContext Context,
        string InvasionKey,
        GameMap Map,
        SignedInvasionDefinition Definition,
        DateTimeOffset ExpiresAtUtc);
}
