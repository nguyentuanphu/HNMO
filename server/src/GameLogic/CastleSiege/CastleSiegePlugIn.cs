// <copyright file="CastleSiegePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege.NPC;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.PlugIns;

/// <summary>
/// Drives the weekly Castle Siege state cycle.
/// </summary>
/// <remarks>
/// During the battle, the attacks and kills between players of opposing sides are exempted from the player killer penalty.
/// During the battle, players of the same side can't damage each other, and the damage between different sides is reduced
/// (<see cref="CastleSiegeServerConfiguration.OpposingSideDamageReductionPercent"/>).
/// Players can't teleport over a closed gate with a skill.
/// There is one siege for all game servers of a season: the game server of <see cref="CastleSiegeServerConfiguration.GameServerId"/>
/// runs it, and the registrations, taxes, structures and the treasury of the players of all other game servers go to it.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegePlugIn_Name), Description = nameof(PlugInResources.CastleSiegePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B7F62FA9-59E6-49E9-B499-0358A14957CF")]
public class CastleSiegePlugIn : IPeriodicTaskPlugIn, IObjectAddedToMapPlugIn, IObjectRemovedFromMapPlugIn, IPlayerStateChangedPlugIn, IPlayerSpawnGateSelectionPlugIn, IPlayerKillPenaltyExemptionPlugIn, IPlayerTeleportRestrictionPlugIn, IPlayerAttackRestrictionPlugIn,
    ISupportCustomConfiguration<CastleSiegeServerConfiguration>, ISupportDefaultCustomConfiguration
{
    private static readonly CastleSiegeServerConfiguration DefaultConfiguration = new();
    private static readonly TimeSpan EconomySaveInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NpcSaveInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ParticipantUpdateInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MiniMapUpdateInterval = TimeSpan.FromSeconds(3);

    /// <summary>The time after which a game server which doesn't tick (anymore) loses the siege to another one.</summary>
    private static readonly TimeSpan MaximumTickGap = TimeSpan.FromMinutes(1);

    /// <summary>The game contexts of all game servers of the season, with the time of their last tick.</summary>
    private readonly ConditionalWeakTable<IGameContext, StrongBox<DateTime>> _gameContexts = new();
    private readonly SemaphoreSlim _siegeChangeLock = new(1, 1);
    private readonly TimeProvider _timeProvider;

    /// <summary>The one siege of the season.</summary>
    private volatile CastleSiegeContext? _siege;

    private DateTime? _firstTickUtc;
    private int _forceRequestVersion;
    private int _forcedState = (int)CastleSiegeState.Start;

    /// <summary>Gets or sets a test override of the "this program is the Arena" check (<c>null</c> = read <see cref="HnmoSeasonInstance.IsArena"/>).</summary>
    internal static bool? ArenaOverride { get; set; }

    private static bool IsArenaProgram => ArenaOverride ?? HnmoSeasonInstance.IsArena;

    /// <summary>
    /// Initializes a new instance of the <see cref="CastleSiegePlugIn"/> class.
    /// </summary>
    public CastleSiegePlugIn()
        : this(TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CastleSiegePlugIn"/> class.
    /// </summary>
    /// <param name="timeProvider">The time provider.</param>
    internal CastleSiegePlugIn(TimeProvider timeProvider)
    {
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public CastleSiegeServerConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CastleSiegeServerConfiguration();

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext) => this.ExecuteTaskAsync((IGameContext)gameContext);

    /// <inheritdoc />
    public void ForceStart() => this.ForceState(CastleSiegeState.Start);

    /// <inheritdoc />
    public async ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is not Player player || this._siege is not { } context)
        {
            return;
        }

        if (!context.IsRunningOn(player.GameContext) && !context.IsBattleMapInstance(map))
        {
            if (context.IsInitialized)
            {
                await SynchronizePlayerOfOtherServerAsync(player, map, context).ConfigureAwait(false);
            }

            return;
        }

        // Track map changes during the startup snapshot without reading the economy or battle state.
        context.TrackPlayer(player, map);
        if (context.IsInitialized)
        {
            await this.SynchronizePlayerAsync(player, map, context).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject)
    {
        if (removedObject is CastleSiegeLifeStone lifeStone)
        {
            lifeStone.Context.RemoveLifeStone(lifeStone);
            return;
        }

        if (removedObject is not Player player
            || this._siege is not { } context
            || (!context.IsRunningOn(player.GameContext) && !context.IsBattleMapInstance(map)))
        {
            return;
        }

        context.UntrackPlayer(player);
        if (!context.IsInitialized || context.Configuration.CastleSiegeMapDefinition?.Number != map.Definition.Number)
        {
            return;
        }

        CastleSiegeParticipantTracker.StopTracking(
            context,
            player,
            this._timeProvider.GetUtcNow().UtcDateTime);

        // See PlayerStateChangedAsync for why this doesn't take the ExecutionLock.
        context.NpcController.ClearMachineOperator(player);
        await context.ClearPlayerJoinSideAsync(player).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        var context = this.GetContext(player.GameContext);
        if (context is null)
        {
            return;
        }

        if (!context.IsRunningOn(player.GameContext) && !context.IsOnBattleMap(player))
        {
            if (currentState == PlayerState.EnteredWorld && player.CurrentMap is { } otherMap)
            {
                await SynchronizePlayerOfOtherServerAsync(player, otherMap, context).ConfigureAwait(false);
            }

            return;
        }

        if (previousState == PlayerState.NpcDialogOpened
            && currentState == PlayerState.EnteredWorld
            && player.CurrentMap?.Definition.Number == context.Configuration.CastleSiegeMapDefinition?.Number)
        {
            // No ExecutionLock here: this also runs while the siege tick holds the lock, e.g. when
            // attackers are respawned after a Crown capture, and the lock isn't re-entrant.
            context.NpcController.ClearMachineOperator(player);
        }

        if (currentState == PlayerState.EnteredWorld
            && player.CurrentMap is { } map)
        {
            await this.SynchronizePlayerAsync(player, map, context).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        // During the battle, participants respawn in their side's area instead of the map's safezone,
        // so defenders stay behind their gates.
        if (args.Gate is null
            && this.GetContext(player.GameContext) is { CurrentState: CastleSiegeState.Start } context
            && context.GetRespawnGate(context.GetPlayerJoinSide(player)) is { } gate)
        {
            args.Gate = gate;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void CheckAttack(Player attacker, Player defender, CancelEventArgs eventArgs)
    {
        if (this.GetContext(attacker.GameContext) is { } context
            && context.AreOnSameSide(attacker, defender))
        {
            eventArgs.Cancel = true;
        }
    }

    /// <summary>
    /// Gets by how many percent the damage between the sides is reduced during the battle.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>
    /// The percentage; 0 when this game has no siege, when the host switched it off, or when the siege number of the general
    /// combat limits applies instead.
    /// </returns>
    public static int GetDamageReductionBetweenSides(IGameContext gameContext)
    {
        if (CastleSiegeContextResolver.GetPlugIn(gameContext) is not { } plugIn
            || plugIn.GetContext(gameContext) is null
            || CombatLimitsPlugIn.HasOwnSiegeReduction(gameContext))
        {
            return 0;
        }

        var configuration = plugIn.Configuration ?? DefaultConfiguration;
        return Math.Clamp(configuration.OpposingSideDamageReductionPercent, 0, CastleSiegeServerConfiguration.MaximumDamageReductionPercent);
    }

    /// <summary>
    /// Reduces the damage of a hit between two players of different sides of the running battle.
    /// </summary>
    /// <param name="attacker">The attacker: a player, or the pet or the summoned monster of a player.</param>
    /// <param name="defender">The defender.</param>
    /// <param name="damage">The calculated damage.</param>
    /// <returns>The reduced damage; the same damage for every other hit.</returns>
    /// <remarks>
    /// When the host switched on the siege number of the general combat limits, that number applies instead: they don't add up.
    /// </remarks>
    internal static int ReduceDamageBetweenSides(IAttacker attacker, IAttackable defender, int damage)
    {
        if (damage <= 0
            || defender is not Player defendingPlayer
            || (attacker as Player ?? (attacker as IPlayerSurrogate)?.Owner ?? (attacker as Monster)?.SummonedBy) is not { } attackingPlayer
            || CastleSiegeContextResolver.GetContext(attackingPlayer)?.AreOnOpposingSides(attackingPlayer, defendingPlayer) is not true)
        {
            return damage;
        }

        var percent = GetDamageReductionBetweenSides(attackingPlayer.GameContext);
        return Math.Max(1, (int)Math.Round(damage * (1 - (percent / 100.0))));
    }

    /// <inheritdoc />
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        if (this.GetContext(attacker.GameContext) is { } context
            && context.AreOnOpposingSides(attacker, defender))
        {
            eventArgs.IsExempted = true;
        }
    }

    /// <inheritdoc />
    public void CheckTeleport(Player player, Point target, CancelEventArgs eventArgs)
    {
        if (this.GetContext(player.GameContext) is { } context
            && context.IsOnBattleMap(player)
            && player.CurrentMap?.Definition.Number == context.Configuration.CastleSiegeMapDefinition?.Number
            && context.NpcController.IsLineBlockedByClosedGate(player.Position, target))
        {
            eventArgs.Cancel = true;
        }
    }

    /// <summary>
    /// Forces all Castle Siege contexts to enter a state on their next timer tick.
    /// </summary>
    /// <param name="state">The state to enter.</param>
    public void ForceState(CastleSiegeState state)
    {
        Volatile.Write(ref this._forcedState, (int)state);
        Interlocked.Increment(ref this._forceRequestVersion);
    }

    /// <summary>
    /// Gets the Castle Siege runtime context of the season, if it has already been initialized.
    /// </summary>
    /// <param name="gameContext">The game context of any game server of the season. All of them share the same siege;
    /// <see cref="CastleSiegeContext.IsRunningOn"/> tells whether the battle takes place on it.</param>
    /// <returns>The Castle Siege context, or <see langword="null"/>.</returns>
    public CastleSiegeContext? GetContext(IGameContext gameContext)
    {
        return this._siege is { IsInitialized: true } context ? context : null;
    }

    /// <summary>
    /// Persists accumulated Castle Siege economy changes when the batch interval is due.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="utcNow">The current UTC time.</param>
    internal static async ValueTask PersistEconomyIfDueAsync(CastleSiegeContext context, DateTime utcNow)
    {
        if (!context.IsEconomyPersistencePending || context.NextEconomySaveUtc > utcNow)
        {
            return;
        }

        await context.SaveOwnerAsync().ConfigureAwait(false);
        context.NextEconomySaveUtc = utcNow + EconomySaveInterval;
    }

    /// <summary>
    /// Executes the periodic task against an abstract game context.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    internal async ValueTask ExecuteTaskAsync(IGameContext gameContext)
    {
        if (IsArenaProgram || ClassicRules.Active)
        {
            return;
        }

        var configuration = gameContext.Configuration.CastleSiegeConfiguration;
        if (configuration is not { Enabled: true })
        {
            return;
        }

        if (!HostFeatureSource.IsAllowed(HostFeatureKeys.CastleSiege) && (this._siege is not { } running || !IsBattlePhase(running)))
        {
            // This host doesn't have the siege. A battle which runs already is played to its end.
            return;
        }

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        using var scope = logger.BeginScope(gameContext);
        var tickTime = this._timeProvider.GetUtcNow().UtcDateTime;
        this._firstTickUtc ??= tickTime;
        this._gameContexts.GetValue(gameContext, _ => new StrongBox<DateTime>()).Value = tickTime;
        CastleSiegeContext? context;
        try
        {
            context = await this.GetOrCreateSiegeAsync(gameContext, configuration, logger).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The Castle Siege context could not be created.");
            return;
        }

        if (context is null)
        {
            // Another game server runs the siege.
            return;
        }

        if (!await context.ExecutionLock.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var utcNow = this._timeProvider.GetUtcNow().UtcDateTime;
            if (!context.IsInitialized)
            {
                await context.InitializeAsync(utcNow).ConfigureAwait(false);
                await CleanUpMissedCycleEndAsync(context, logger).ConfigureAwait(false);
                context.NextEconomySaveUtc = utcNow + EconomySaveInterval;
                this.ConfigureNotifications(context, utcNow);
                await this.OnEnterStateAsync(context, true).ConfigureAwait(false);
                await CastleSiegeEconomyNotifier.BroadcastTaxRatesAsync(context).ConfigureAwait(false);
                await this.BroadcastStateUpdateAsync(context).ConfigureAwait(false);
                logger.LogInformation(
                    "Castle Siege initialized in state {state}; the state ends at {stateEndUtc}.",
                    context.CurrentState,
                    context.StateEndTimeUtc);
            }

            var forceRequestVersion = Volatile.Read(ref this._forceRequestVersion);
            var contextStateRequested = context.TryTakeRequestedState(out var requestedState);
            if (contextStateRequested)
            {
                // A context-specific request takes precedence and consumes a simultaneous global request for this context.
                context.LastForceRequestVersion = forceRequestVersion;
                await this.ChangeStateAsync(context, context.Schedule.CreatePeriod(requestedState, utcNow), logger).ConfigureAwait(false);
            }

            if (!contextStateRequested && context.LastForceRequestVersion != forceRequestVersion)
            {
                context.LastForceRequestVersion = forceRequestVersion;
                var forcedState = (CastleSiegeState)Volatile.Read(ref this._forcedState);
                await this.ChangeStateAsync(context, context.Schedule.CreatePeriod(forcedState, utcNow), logger).ConfigureAwait(false);
            }

            await this.AdvanceExpiredStatesAsync(context, utcNow, logger).ConfigureAwait(false);
            await this.OnTickAsync(context, utcNow).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error while executing the Castle Siege state machine.");
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Broadcasts a state update to players on the Castle Siege map.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <remarks>The packet-backed implementation is added with the Castle Siege network view phase.</remarks>
    protected virtual ValueTask BroadcastStateUpdateAsync(CastleSiegeContext context) => ValueTask.CompletedTask;

    /// <summary>
    /// Clears the registrations and the selected guilds of the previous cycle, if the server
    /// wasn't running when that cycle ended.
    /// </summary>
    /// <remarks>
    /// The selected guilds are only persisted from <see cref="CastleSiegeState.Notify"/> until <see cref="CastleSiegeState.EndCycle"/>,
    /// so finding them in an earlier state of a cycle means the clean-up of <see cref="CastleSiegeState.EndCycle"/> never ran.
    /// A cycle which ended without selecting guilds leaves no such trace, so its registrations can't be told apart from new ones.
    /// </remarks>
    private static async ValueTask CleanUpMissedCycleEndAsync(CastleSiegeContext context, ILogger logger)
    {
        if (context.CurrentState >= CastleSiegeState.Notify
            || context.SiegeData.Guilds.Count == 0)
        {
            return;
        }

        logger.LogWarning(
            "Castle Siege started in state {state} with {count} selected guilds of the previous cycle; the server wasn't running at its end. Clearing the registrations and selected guilds.",
            context.CurrentState,
            context.SiegeData.Guilds.Count);
        await context.ClearRegistrationsAsync().ConfigureAwait(false);
        context.FinalGuildList.Clear();
        await context.SaveFinalGuildListAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Shows the tax rates, which are the same on all game servers, and tells where the battle takes place.
    /// </summary>
    private static async ValueTask SynchronizePlayerOfOtherServerAsync(Player player, GameMap map, CastleSiegeContext context)
    {
        await CastleSiegeEconomyNotifier.SynchronizePlayerAsync(context, player).ConfigureAwait(false);
        if (context.CurrentState is CastleSiegeState.Ready or CastleSiegeState.Start
            && context.Configuration.CastleSiegeMapDefinition?.Number == map.Definition.Number
            && context.GameContext is IGameServerContext server)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CastleSiegeRunsOnOtherServer), server.Id).ConfigureAwait(false);
        }
    }

    private static TimeSpan? GetNotificationInterval(CastleSiegeState state)
    {
        return state switch
        {
            CastleSiegeState.RegisterGuild or CastleSiegeState.RegisterMark or CastleSiegeState.Start => TimeSpan.FromMinutes(30),
            CastleSiegeState.Idle3 or CastleSiegeState.Notify => TimeSpan.FromMinutes(120),
            _ => null,
        };
    }

    private static bool IsBattlePhase(CastleSiegeContext context)
        => context.CurrentState is CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End;

    private static bool IsSameGameServer(IGameContext first, IGameContext second)
        => first is IGameServerContext firstServer && second is IGameServerContext secondServer && firstServer.Id == secondServer.Id;

    private static DateTime GetNextInterval(DateTime stateStartUtc, DateTime utcNow, TimeSpan interval)
    {
        if (utcNow < stateStartUtc)
        {
            return stateStartUtc + interval;
        }

        var elapsedTicks = utcNow.Ticks - stateStartUtc.Ticks;
        var completedIntervals = elapsedTicks / interval.Ticks;
        return stateStartUtc.AddTicks((completedIntervals + 1) * interval.Ticks);
    }

    /// <summary>
    /// Moves the players on the Castle Siege map to the respawn area of their side when the battle starts,
    /// so nobody holds a switch or the Crown before the battle has begun.
    /// Players without a side are sent to the safezone.
    /// </summary>
    private static async ValueTask MovePlayersToTheirSidesAsync(CastleSiegeContext context)
    {
        foreach (var player in context.GetSiegePlayers())
        {
            if (!player.IsAlive)
            {
                continue;
            }

            try
            {
                if (context.GetRespawnGate(context.GetPlayerJoinSide(player)) is { } gate)
                {
                    await player.RespawnAtAsync(gate).ConfigureAwait(false);
                }
                else
                {
                    await player.WarpToSafezoneAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "The player could not be moved to its Castle Siege side.");
            }
        }
    }

    /// <summary>
    /// Gets the siege, if the game context runs it. There is never more than one of them: when another game server is
    /// chosen, it takes over after the battle, when the previous one saved its state.
    /// </summary>
    private async ValueTask<CastleSiegeContext?> GetOrCreateSiegeAsync(IGameContext gameContext, CastleSiegeConfiguration configuration, ILogger logger)
    {
        var isChosen = this.IsChosenGameServer(gameContext);
        if (this._siege is { } running && running.IsRunningOn(gameContext) && !running.IsRetired && (isChosen || IsBattlePhase(running)))
        {
            return running;
        }

        if (!isChosen && this._siege?.IsRunningOn(gameContext) is not true)
        {
            return null;
        }

        await this._siegeChangeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._siege is { } previous)
            {
                if (isChosen && previous.IsRunningOn(gameContext) && !previous.IsRetired)
                {
                    return previous;
                }

                var isGone = IsSameGameServer(previous.GameContext, gameContext)
                             || !this.IsTicking(previous.GameContext);
                if (!previous.IsRunningOn(gameContext) && !isGone)
                {
                    return null;
                }

                await previous.RetireAsync(logger).ConfigureAwait(false);
                this._siege = null;
            }

            if (!isChosen)
            {
                return null;
            }

            this._siege = new CastleSiegeContext(gameContext, configuration, this._timeProvider)
            {
                AllGameContexts = () => this._gameContexts.Select(entry => entry.Key).ToList(),
            };
            logger.LogInformation("This game server runs the Castle Siege.");
            return this._siege;
        }
        finally
        {
            this._siegeChangeLock.Release();
        }
    }

    private bool IsTicking(IGameContext gameContext)
        => this._gameContexts.TryGetValue(gameContext, out var lastTick)
           && lastTick.Value + MaximumTickGap >= this._timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Determines whether the siege belongs to the game server: it's the configured one or, when that one isn't there,
    /// the running one with the lowest id.
    /// </summary>
    private bool IsChosenGameServer(IGameContext gameContext)
    {
        if (gameContext is not IGameServerContext server)
        {
            return true;
        }

        var configuredId = this.Configuration?.GameServerId ?? 0;
        if (server.Id == configuredId)
        {
            return true;
        }

        if (this._firstTickUtc + MaximumTickGap >= this._timeProvider.GetUtcNow().UtcDateTime)
        {
            // The configured game server may still be starting.
            return false;
        }

        var runningIds = this._gameContexts
            .Select(entry => entry.Key)
            .Where(this.IsTicking)
            .OfType<IGameServerContext>()
            .Select(running => running.Id)
            .ToList();
        return !runningIds.Contains(configuredId) && server.Id == runningIds.Min();
    }

    private async ValueTask SynchronizePlayerAsync(
        Player player,
        GameMap map,
        CastleSiegeContext context)
    {
        await CastleSiegeEconomyNotifier.SynchronizePlayerAsync(context, player).ConfigureAwait(false);
        if (context.CurrentState is not (CastleSiegeState.Ready or CastleSiegeState.Start)
            || context.Configuration.CastleSiegeMapDefinition?.Number != map.Definition.Number)
        {
            return;
        }

        await context.NpcController.SynchronizePlayerAsync(player).ConfigureAwait(false);
        if (context.CurrentState is CastleSiegeState.Ready or CastleSiegeState.Start
            && context.Configuration.CastleSiegeMapDefinition?.Number == player.CurrentMap?.Definition.Number)
        {
            await context.SynchronizePlayerJoinSideAsync(player).ConfigureAwait(false);
            CastleSiegeParticipantTracker.StartTracking(
                context,
                player,
                this._timeProvider.GetUtcNow().UtcDateTime);
            if (context.CurrentState == CastleSiegeState.Start)
            {
                await CastleSiegeSwitchMechanics.SynchronizePlayerAsync(context, player).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask AdvanceExpiredStatesAsync(CastleSiegeContext context, DateTime utcNow, ILogger logger)
    {
        var maximumTransitions = context.Schedule.Count + 1;
        for (var transition = 0; context.StateEndTimeUtc <= utcNow && transition < maximumTransitions; transition++)
        {
            var nextState = context.Schedule.GetNextState(context.CurrentState);
            var nextPeriod = context.Schedule.CreatePeriod(nextState, context.StateEndTimeUtc);
            await this.ChangeStateAsync(context, nextPeriod, logger).ConfigureAwait(false);
        }
    }

    private async ValueTask ChangeStateAsync(CastleSiegeContext context, CastleSiegeStatePeriod period, ILogger logger)
    {
        var previousState = context.CurrentState;
        if (previousState == CastleSiegeState.Start)
        {
            await CastleSiegeParticipantTracker.TrackAsync(context, period.StartUtc).ConfigureAwait(false);
            if (period.State != CastleSiegeState.Start)
            {
                await context.KillAllLifeStonesAsync().ConfigureAwait(false);
            }
        }

        await this.OnExitStateAsync().ConfigureAwait(false);

        context.SetPeriod(period);
        this.ConfigureNotifications(context, period.StartUtc);
        await this.OnEnterStateAsync(context, false).ConfigureAwait(false);
        if (period.State != CastleSiegeState.End)
        {
            await context.SaveOwnerAsync().ConfigureAwait(false);
        }

        await this.BroadcastStateUpdateAsync(context).ConfigureAwait(false);

        logger.LogInformation(
            "Castle Siege changed from state {previousState} to {state}; the state ends at {stateEndUtc}.",
            previousState,
            context.CurrentState,
            context.StateEndTimeUtc);

        var gameContext = context.GameContext;
        await gameContext.PlugInManager.NotifyPlugInsAsync<ICastleSiegeStateChangedPlugIn>(
            p => p.CastleSiegeStateChangedAsync(gameContext, context, previousState),
            logger).ConfigureAwait(false);

        if (period.State == CastleSiegeState.EndCycle)
        {
            var registrationPeriod = context.Schedule.CreateEarlyStartPeriod(CastleSiegeState.RegisterGuild, period.StartUtc);
            await this.ChangeStateAsync(context, registrationPeriod, logger).ConfigureAwait(false);
        }
    }

    private void ConfigureNotifications(CastleSiegeContext context, DateTime utcNow)
    {
        context.NextNotificationUtc = GetNotificationInterval(context.CurrentState) is { } interval
            ? GetNextInterval(context.StateStartTimeUtc, utcNow, interval)
            : DateTime.MaxValue;
        context.SentReadyCountdownMinutes.Clear();
    }

    private async ValueTask OnEnterStateAsync(CastleSiegeContext context, bool isStartup)
    {
        switch (context.CurrentState)
        {
            case CastleSiegeState.Idle1:
            case CastleSiegeState.Idle2:
            case CastleSiegeState.Idle3:
                break;
            case CastleSiegeState.RegisterGuild:
                if (!isStartup)
                {
                    await context.LoadAsync().ConfigureAwait(false);
                }

                await this.SendStateNotificationAsync(context).ConfigureAwait(false);
                break;
            case CastleSiegeState.RegisterMark:
                await this.SendStateNotificationAsync(context).ConfigureAwait(false);
                break;
            case CastleSiegeState.Notify:
                await CastleSiegeGuildSelector.SelectGuildsAsync(context).ConfigureAwait(false);
                await this.SendStateNotificationAsync(context).ConfigureAwait(false);
                break;
            case CastleSiegeState.Ready:
                if (context.FinalGuildList.IsEmpty)
                {
                    await CastleSiegeGuildSelector.SelectGuildsAsync(context).ConfigureAwait(false);
                }

                await context.NpcController.PrepareAsync().ConfigureAwait(false);
                await context.NpcController.CloseGatesAsync().ConfigureAwait(false);
                await context.SetPlayerJoinSideAsync().ConfigureAwait(false);
                break;
            case CastleSiegeState.Start:
                if (context.FinalGuildList.IsEmpty)
                {
                    await CastleSiegeGuildSelector.SelectGuildsAsync(context).ConfigureAwait(false);
                }

                if (!isStartup)
                {
                    context.ParticipantTracking.Clear();
                    context.BattleRunId = Guid.NewGuid().ToString("N")[..12];
                }

                context.CrownUser = null;
                context.PreviousCrownUser = null;
                Array.Clear(context.SwitchUsers);
                context.CrownAccumulatedTime = TimeSpan.Zero;
                context.IsCrownAvailable = false;
                context.LastBroadcastSwitchInfos.Clear();
                context.LastBroadcastCrownAvailability = null;
                await context.NpcController.PrepareAsync().ConfigureAwait(false);
                await context.NpcController.CloseGatesAsync().ConfigureAwait(false);
                await context.NpcController.SpawnMachinesAsync().ConfigureAwait(false);
                await context.SetPlayerJoinSideAsync().ConfigureAwait(false);
                if (!isStartup)
                {
                    await MovePlayersToTheirSidesAsync(context).ConfigureAwait(false);
                }

                var utcNow = this._timeProvider.GetUtcNow().UtcDateTime;
                context.LastCrownUpdateUtc = utcNow;
                await CastleSiegeParticipantTracker.TrackAsync(context, utcNow).ConfigureAwait(false);
                context.NextParticipantUpdateUtc = utcNow + ParticipantUpdateInterval;
                context.NextMiniMapUpdateUtc = utcNow + MiniMapUpdateInterval;
                break;
            case CastleSiegeState.End:
                if (!isStartup)
                {
                    // The owner of the new cycle may use the Lord's Mix again. At a startup, the context already did it.
                    await context.ResetLordsMixCountAsync(context.StateStartTimeUtc).ConfigureAwait(false);
                }

                await CastleSiegeCrownMechanics.CheckResultAsync(context).ConfigureAwait(false);
                if (!isStartup)
                {
                    await CastleSiegeParticipantTracker.AwardRewardsAsync(context).ConfigureAwait(false);
                    await this.AwardExtraPrizeAsync(context).ConfigureAwait(false);
                    context.ParticipantTracking.Clear();
                }

                await context.SaveNpcStatesAsync().ConfigureAwait(false);
                await context.NpcController.DespawnMachinesAsync().ConfigureAwait(false);
                break;
            case CastleSiegeState.EndCycle:
                await context.ClearRegistrationsAsync().ConfigureAwait(false);
                context.FinalGuildList.Clear();
                await context.SaveFinalGuildListAsync().ConfigureAwait(false);
                await context.SetPlayerJoinSideAsync().ConfigureAwait(false);
                context.ClearPlayerJoinSides();
                context.ParticipantTracking.Clear();
                await context.NpcController.DespawnAllAsync().ConfigureAwait(false);
                context.MiddleOwnerGuildId = null;
                context.CrownUser = null;
                context.PreviousCrownUser = null;
                Array.Clear(context.SwitchUsers);
                context.CrownAccumulatedTime = TimeSpan.Zero;
                context.IsCrownAvailable = false;
                context.LastCrownUpdateUtc = DateTime.MinValue;
                context.LastBroadcastSwitchInfos.Clear();
                context.LastBroadcastCrownAvailability = null;
                context.NextParticipantUpdateUtc = DateTime.MaxValue;
                context.NextMiniMapUpdateUtc = DateTime.MaxValue;
                break;
        }

        context.NextNpcSaveUtc = this._timeProvider.GetUtcNow().UtcDateTime + NpcSaveInterval;
    }

    private ValueTask OnExitStateAsync() => ValueTask.CompletedTask;

    private async ValueTask AwardExtraPrizeAsync(CastleSiegeContext context)
    {
        var extraPrize = (this.Configuration ?? DefaultConfiguration).ExtraPrize;
        if (ArenaRules.Active || extraPrize is not { Enabled: true })
        {
            return;
        }

        var (winners, allFinishers) = await CastleSiegeParticipantTracker.BuildExtraPrizeRecipientsAsync(context).ConfigureAwait(false);
        if (allFinishers.Count == 0 && winners.Count == 0)
        {
            return;
        }

        var runId = !string.IsNullOrEmpty(context.BattleRunId)
            ? context.BattleRunId
            : context.StateStartTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await EventExtraPrizeService.GrantForRecipientsAsync(
            context.GameContext,
            extraPrize,
            "castle-siege",
            runId,
            winners,
            allFinishers,
            hasSeparateWinner: true,
            "Castle Siege",
            "Công Thành Chiến").ConfigureAwait(false);
    }

    private async ValueTask OnTickAsync(CastleSiegeContext context, DateTime utcNow)
    {
        await PersistEconomyIfDueAsync(context, utcNow).ConfigureAwait(false);

        if (context.NextNotificationUtc <= utcNow)
        {
            await this.SendStateNotificationAsync(context).ConfigureAwait(false);
            if (GetNotificationInterval(context.CurrentState) is { } interval)
            {
                context.NextNotificationUtc = GetNextInterval(context.StateStartTimeUtc, utcNow, interval);
            }
        }

        if (context.CurrentState == CastleSiegeState.Ready)
        {
            await this.SendReadyCountdownIfDueAsync(context, utcNow).ConfigureAwait(false);
        }

        if (context.CurrentState == CastleSiegeState.Start
            && context.NextParticipantUpdateUtc <= utcNow)
        {
            await context.SetPlayerJoinSideAsync().ConfigureAwait(false);
            await CastleSiegeParticipantTracker
                .TrackAsync(context, utcNow)
                .ConfigureAwait(false);
            context.NextParticipantUpdateUtc = GetNextInterval(
                context.StateStartTimeUtc,
                utcNow,
                ParticipantUpdateInterval);
        }

        if (context.CurrentState == CastleSiegeState.Start)
        {
            await context.TickLifeStonesAsync(utcNow).ConfigureAwait(false);
            await CastleSiegeSwitchMechanics.SendSwitchInfoAsync(context).ConfigureAwait(false);
            await CastleSiegeCrownMechanics.CheckMiddleWinnerAsync(context, utcNow).ConfigureAwait(false);
        }

        if (!context.IsEventRunning && context.NextNpcSaveUtc <= utcNow)
        {
            await context.SaveNpcStatesAsync().ConfigureAwait(false);
            context.NextNpcSaveUtc = utcNow + NpcSaveInterval;
        }

        // Runs last: a fan-out to many players is more failure-prone than the rest of this tick, and it must
        // not be able to skip the periodic NPC state save above if one send throws.
        if (context.CurrentState == CastleSiegeState.Start
            && context.NextMiniMapUpdateUtc <= utcNow)
        {
            // Preserve the cadence even if one recipient fails, instead of retrying on every timer tick.
            context.NextMiniMapUpdateUtc = GetNextInterval(
                context.StateStartTimeUtc,
                utcNow,
                MiniMapUpdateInterval);
            await CastleSiegeMiniMap.BroadcastAsync(context).ConfigureAwait(false);
        }
    }

    private async ValueTask SendReadyCountdownIfDueAsync(CastleSiegeContext context, DateTime utcNow)
    {
        var remaining = context.GetRemainingTime(utcNow);
        if (remaining <= TimeSpan.Zero)
        {
            return;
        }

        var remainingMinutes = (int)Math.Ceiling(remaining.TotalMinutes);
        if (remainingMinutes != 30 && remainingMinutes is not (>= 1 and <= 5))
        {
            return;
        }

        if (context.SentReadyCountdownMinutes.Add(remainingMinutes))
        {
            await context.SendNotificationToAllServersAsync(nameof(PlayerMessage.CastleSiegeStartsInMinutes), remainingMinutes).ConfigureAwait(false);
        }
    }

    private ValueTask SendStateNotificationAsync(CastleSiegeContext context)
    {
        var message = context.CurrentState switch
        {
            CastleSiegeState.RegisterGuild => nameof(PlayerMessage.CastleSiegeGuildRegistrationOpen),
            CastleSiegeState.RegisterMark => nameof(PlayerMessage.CastleSiegeMarkRegistrationOpen),
            CastleSiegeState.Idle3 or CastleSiegeState.Notify => nameof(PlayerMessage.CastleSiegePreparations),
            CastleSiegeState.Start => nameof(PlayerMessage.CastleSiegeInProgress),
            _ => string.Empty,
        };

        return string.IsNullOrEmpty(message)
            ? ValueTask.CompletedTask
            : context.SendNotificationToAllServersAsync(message);
    }
}
