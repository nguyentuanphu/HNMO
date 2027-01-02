// <copyright file="BotFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Feature plugin that spawns and maintains server-side bots.
/// Appears in the "Feature Plugins" section of the admin panel next to the MU Helper and reset features.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotFeaturePlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotFeaturePlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("6F3A2B91-7C4E-4D88-9A1F-2E5C0B7A4D63")]
public class BotFeaturePlugIn : IFeaturePlugIn, IPeriodicTaskPlugIn, ISupportCustomConfiguration<BotConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>
    /// Delay before the first spawn attempt, giving the server time to finish starting up
    /// (maps, configuration and plugins fully initialized).
    /// </summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The shortest time between two changes of the number of bots by <see cref="BotCrowdPolicy"/>.
    /// </summary>
    private static readonly TimeSpan CrowdChangeInterval = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan PartyReformInterval = TimeSpan.FromMinutes(60);

    /// <summary>
    /// How often a game server which waits for another one to carry out a requested reset
    /// (<see cref="BotConfiguration.ResetBots"/>) checks whether it is done.
    /// </summary>
    private static readonly TimeSpan ResetPollInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How often a game server which still waits for a reset repeats its warning about it.
    /// </summary>
    private static readonly TimeSpan ResetWaitWarningInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The chance per maintenance pass that a bot leaves although as many bots are online as should be. Another one
    /// takes its place on a later pass, so bots come and go at different times and not just when the curve moves.
    /// </summary>
    private const double PresenceSwapChance = 0.1;

    /// <summary>
    /// The typical activity of a player base by local hour (0..1): quietest in the early morning,
    /// busiest in the evening. Scales between <see cref="BotConfiguration.MinOnlineSharePercent"/>
    /// and 100% of the bot population.
    /// </summary>
    private static readonly double[] ActivityByHour =
    [
        0.30, 0.15, 0.05, 0.00, 0.00, 0.05, 0.10, 0.20, 0.30, 0.35, 0.40, 0.45,
        0.50, 0.50, 0.55, 0.60, 0.70, 0.80, 0.90, 1.00, 1.00, 0.95, 0.80, 0.50,
    ];

    /// <summary>
    /// The state of the feature, per game server: the plugin instance is shared by all game servers of
    /// the process, while <see cref="ExecuteTaskAsync"/> is called by each of them separately. One shared
    /// state would mean the server whose timer fires first animates the whole population (which is how
    /// the bots used to end up on a single server), and the other servers doing nothing at all.
    /// </summary>
    private readonly ConcurrentDictionary<IGameContext, ServerState> _states = new();

    /// <summary>
    /// The phase of a game server's single startup pass. The periodic task timer fires every second
    /// WITHOUT awaiting the previous invocation, so during the minutes-long generation/spawn further
    /// ticks arrive concurrently - they must neither re-enter the startup nor run the maintenance
    /// (e.g. the presence rotation) against a half-spawned population.
    /// </summary>
    private enum StartupPhase
    {
        /// <summary>The startup has not run yet.</summary>
        NotStarted = 0,

        /// <summary>The startup (generation and spawn) is in progress.</summary>
        InProgress = 1,

        /// <summary>The startup is done; the server is in maintenance mode.</summary>
        Done = 2,
    }

    /// <inheritdoc />
    public BotConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets or sets the clock of the crowd pattern (replaced by tests).
    /// </summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>
    /// Gets the bot configuration of the given game context, so the bot handlers can read their
    /// admin-panel editable settings without being handed the plugin around (same shape as
    /// <see cref="BotResetHandler.GetResetConfiguration"/>).
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The configuration, or <c>null</c> when the bot feature is not configured.</returns>
    public static BotConfiguration? GetConfiguration(IGameContext gameContext)
        => gameContext is TestRuns.BotTestWorld testWorld
            ? testWorld.BotSettings
            : gameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()?.Configuration;

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (IsServerShuttingDown(gameContext))
        {
            return;
        }

        var state = this._states.GetOrAdd(gameContext, _ => new ServerState());
        if (state.ShutdownRequested)
        {
            return;
        }

        var configuration = this.Configuration ??= CreateDefaultConfiguration();

        if (configuration.PurgeBots)
        {
            await this.PurgeAsync(gameContext, state, configuration).ConfigureAwait(false);
            return;
        }

        if (!configuration.Enabled)
        {
            // Switching the feature off takes effect right away instead of at the next restart: the
            // bots log out, and nothing is deleted. Re-checked on the following ticks, the feature may
            // get enabled again later - then the population is spawned from scratch.
            await this.StopBotsAsync(gameContext, state, "the bot feature was switched off").ConfigureAwait(false);
            return;
        }

        if (state.StartupState == (int)StartupPhase.Done)
        {
            await this.RunMaintenanceAsync(gameContext, state).ConfigureAwait(false);
            await BotStore.CleanupStaleBotSoldItemsIfDueAsync(gameContext).ConfigureAwait(false);
            return;
        }

        if (DateTime.UtcNow < state.NextRunUtc
            || Interlocked.CompareExchange(ref state.StartupState, (int)StartupPhase.InProgress, (int)StartupPhase.NotStarted) != (int)StartupPhase.NotStarted)
        {
            return;
        }

        var startupTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref state.StartupCompletedTcs, startupTcs);
        var isDeferred = false;
        try
        {
            if (state.ShutdownRequested || IsServerShuttingDown(gameContext))
            {
                isDeferred = true;
            }
            else
            {
                isDeferred = !await this.SpawnPopulationAsync(gameContext, state, configuration).ConfigureAwait(false);
            }
        }
        finally
        {
            // Like before: the startup runs once, even when parts of it failed (the errors are
            // logged); the maintenance pass takes over from here. Only a startup which waits for the
            // reset of another server runs again, at the NextRunUtc it set.
            Interlocked.Exchange(ref state.StartupState, isDeferred ? (int)StartupPhase.NotStarted : (int)StartupPhase.Done);
            Volatile.Write(ref state.StartupCompletedTcs, null);
            startupTcs.TrySetResult();
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        foreach (var state in this._states.Values)
        {
            state.NextRunUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Stops all active bots cleanly before the hosting <see cref="GameContext"/> shuts down and resets
    /// the startup phase so the next start from the Admin Panel runs <see cref="BotConfiguration.ResetBots"/>
    /// and spawns the population cleanly.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The task.</returns>
    public async ValueTask StopForServerShutdownAsync(GameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (!this._states.TryGetValue(gameContext, out var state))
        {
            return;
        }

        state.ShutdownRequested = true;
        try
        {
            if (Volatile.Read(ref state.StartupCompletedTcs) is { } activeStartup)
            {
                await activeStartup.Task.ConfigureAwait(false);
            }

            await this.StopBotsAsync(gameContext, state, "the server is shutting down").ConfigureAwait(false);
            state.NextRunUtc = DateTime.UtcNow + StartupDelay;
            state.NextMaintenanceUtc = DateTime.UtcNow + StartupDelay + StartupDelay;
            state.ResetWaitStartUtc = null;
        }
        finally
        {
            state.ShutdownRequested = false;
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig()
    {
        return CreateDefaultConfiguration();
    }

    private static BotConfiguration CreateDefaultConfiguration()
    {
        return new BotConfiguration();
    }

    /// <summary>
    /// Determines whether the hosting server is shutting down (or already gone), in which case no bot
    /// must be spawned, restarted or stopped here: the shutdown disconnects and saves every bot itself,
    /// and anything spawned now would miss its disconnect snapshot, while stopping would race the
    /// shutdown's disconnect loop on the same player instances (save vs. dispose).
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> when the server is shutting down or gone.</returns>
    private static bool IsServerShuttingDown(GameContext gameContext)
        => gameContext.IsDisposed || gameContext.IsDisposing || gameContext.ArePeriodicTasksStopped;

    /// <summary>
    /// Determines whether a requested reset (<see cref="BotConfiguration.ResetBots"/>) is still pending.
    /// The server which carries it out clears the flag in the database once the accounts are deleted. The
    /// database is asked, because a server in another process can't change the configuration in memory here.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c> when the reset is still pending, or the flag could not be read.</returns>
    private static async ValueTask<bool> IsResetPendingAsync(GameContext gameContext, ILogger logger)
    {
        try
        {
            // Not from a cache: it has to see what the other server wrote meanwhile.
            using var context = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            var typeId = typeof(BotFeaturePlugIn).GUID;
            var entity = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).FirstOrDefault(c => c.TypeId == typeId);
            if (entity is null)
            {
                // Nobody can clear the flag there either, so waiting would never end.
                logger.LogWarning("Could not find the bot plugin configuration row to check the requested reset.");
                return false;
            }

            return entity.GetConfiguration<BotConfiguration>(gameContext.PlugInManager.CustomConfigReferenceHandler)?.ResetBots ?? false;
        }
        catch (Exception ex)
        {
            // Retried on the next check; spawning now could bring accounts online which are being deleted.
            logger.LogError(ex, "Failed to check whether the requested bot reset is done.");
            return true;
        }
    }

    /// <summary>
    /// Logs that this server waits for a reset: once when the wait starts, and as a warning when it takes
    /// long, e.g. because the server which carries it out is not running, or its reset failed.
    /// </summary>
    /// <param name="state">The state of this server.</param>
    /// <param name="logger">The logger.</param>
    private static void LogResetWait(ServerState state, ILogger logger)
    {
        var now = DateTime.UtcNow;
        if (state.ResetWaitStartUtc is not { } waitStart)
        {
            state.ResetWaitStartUtc = now;
            state.NextResetWaitWarningUtc = now + ResetWaitWarningInterval;
            logger.LogInformation("Reset requested: another game server of the deployment carries it out; this server spawns its bots once it is done.");
            return;
        }

        if (now < state.NextResetWaitWarningUtc)
        {
            return;
        }

        state.NextResetWaitWarningUtc = now + ResetWaitWarningInterval;
        logger.LogWarning(
            "Waiting for {Minutes:0} minute(s) for the first game server to carry out the requested bot reset. This server spawns no bots until then - check whether the first game server is running and whether its reset failed.",
            (now - waitStart).TotalMinutes);
    }

    /// <summary>
    /// Stops every bot this server animates and puts it back to the state before the startup pass, so
    /// the population is spawned from scratch if the feature is switched on again. Nothing is deleted.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="state">The state of this server.</param>
    /// <param name="reason">The reason to log, if there was anything to stop.</param>
    private async ValueTask StopBotsAsync(GameContext gameContext, ServerState state, string reason)
    {
        if (state.Manager.BotCount == 0 && state.StartupState == (int)StartupPhase.NotStarted)
        {
            // The usual case of a server without bots - this runs on every tick, so it stays cheap.
            return;
        }

        // Take over the startup state machine, so the bots are not stopped while a startup pass is
        // still spawning them (it would spawn into the emptied manager afterwards).
        if (Interlocked.CompareExchange(ref state.StartupState, (int)StartupPhase.InProgress, (int)StartupPhase.Done) != (int)StartupPhase.Done
            && Interlocked.CompareExchange(ref state.StartupState, (int)StartupPhase.InProgress, (int)StartupPhase.NotStarted) != (int)StartupPhase.NotStarted)
        {
            // A startup pass is running; retried on one of the next ticks.
            return;
        }

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        using var scope = logger.BeginScope(gameContext);
        try
        {
            var stopped = state.Manager.BotCount;
            await state.Manager.StopAllAsync().ConfigureAwait(false);
            state.PendingRespawns.Clear();
            if (stopped > 0)
            {
                logger.LogInformation("Stopped {Stopped} bot(s): {Reason}.", stopped, reason);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to stop the bots.");
        }
        finally
        {
            Interlocked.Exchange(ref state.StartupState, (int)StartupPhase.NotStarted);
        }
    }

    /// <summary>
    /// Carries out a requested purge: every bot account is deleted and the feature switches itself off,
    /// so the population is NOT generated again - the difference to <see cref="BotConfiguration.ResetBots"/>.
    /// Works with the feature enabled or disabled, and whatever number of accounts is configured.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="state">The state of this server.</param>
    /// <param name="configuration">The bot configuration.</param>
    private async ValueTask PurgeAsync(GameContext gameContext, ServerState state, BotConfiguration configuration)
    {
        if (DateTime.UtcNow < state.NextRunUtc)
        {
            // The same head start the startup pass gets - and where a failed purge backs off to.
            return;
        }

        // The bots have to be gone before their accounts are: one which is still online would go on
        // saving a character whose row is about to be deleted.
        await this.StopBotsAsync(gameContext, state, "the bot population is being purged").ConfigureAwait(false);
        if (state.Manager.BotCount > 0
            || Interlocked.CompareExchange(ref state.StartupState, (int)StartupPhase.InProgress, (int)StartupPhase.NotStarted) != (int)StartupPhase.NotStarted)
        {
            // A startup pass still holds the state machine; retried on one of the next ticks.
            return;
        }

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        using var scope = logger.BeginScope(gameContext);
        try
        {
            var partition = await BotServerPartition.CreateAsync(gameContext, configuration, logger).ConfigureAwait(false);
            if (!partition.IsGenerator)
            {
                // Another server deletes the accounts and clears the flags. This one only had to stop
                // its own bots; the switched-off feature keeps it from starting them again.
                return;
            }

            var generator = new BotGenerator(gameContext, logger);
            await ExecuteOneShotPurgeAsync(
                configuration,
                () => this.PersistConfigurationAsync(gameContext, configuration, logger),
                () => generator.DeleteAllBotsDetailedAsync(),
                logger).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The flag stays set only if persisting it off failed; back off to not repeat every second.
            state.NextRunUtc = DateTime.UtcNow + MaintenanceInterval;
            logger.LogError(ex, "Failed to purge the bot population.");
        }
        finally
        {
            Interlocked.Exchange(ref state.StartupState, (int)StartupPhase.NotStarted);
        }
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> LastResetFailedBySeason = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> ResetInProgressSeasons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> GenerationInProgressSeasons = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxGenerationWaitAttempts = 12;

    /// <summary>Gets whether a bot account generation pass is currently running for the given season.</summary>
    internal static bool IsGenerationInProgress(string? seasonKey = null)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? HNMO.Interfaces.HnmoSeasonInstance.Current : seasonKey;
        return GenerationInProgressSeasons.ContainsKey(key);
    }

    /// <summary>Gets whether a non-generator game server should wait before spawning bots because accounts are being generated.</summary>
    internal static bool ShouldWaitForGeneration(bool isGenerator, string? seasonKey = null)
        => !isGenerator && IsGenerationInProgress(seasonKey);

    /// <summary>Marks or clears the per-season bot generation in-progress flag (used by startup coordination and tests).</summary>
    internal static void SetGenerationInProgress(bool inProgress, string? seasonKey = null)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? HNMO.Interfaces.HnmoSeasonInstance.Current : seasonKey;
        if (inProgress)
        {
            GenerationInProgressSeasons[key] = 1;
        }
        else
        {
            GenerationInProgressSeasons.TryRemove(key, out _);
        }
    }

    /// <summary>Gets whether a buffer shortage warning should be logged for this server's online bot slice.</summary>
    internal static bool ShouldLogBufferShortage(int online, int buffers)
    {
        if (online < BotPartyPolicy.MinPartySize)
        {
            return false;
        }

        var needed = BotPartyPolicy.EstimatePartyCount(online);
        return needed > 0 && buffers < needed;
    }

    /// <summary>Login names of bot accounts that could not be deleted during the most recent one-shot reset for the current season.</summary>
    public static IReadOnlyList<string> LastResetFailedAccounts
        => GetLastResetFailedAccounts(HNMO.Interfaces.HnmoSeasonInstance.Current);

    /// <summary>Gets the login names of bot accounts that could not be deleted during the most recent one-shot reset for <paramref name="seasonKey"/>.</summary>
    public static IReadOnlyList<string> GetLastResetFailedAccounts(string? seasonKey)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? "default" : seasonKey;
        return LastResetFailedBySeason.TryGetValue(key, out var list) ? list : [];
    }

    /// <summary>Returns <see langword="true"/> while another game server in <paramref name="seasonKey"/> is actively executing a one-shot bot reset/purge.</summary>
    internal static bool IsResetInProgress(string? seasonKey)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? "default" : seasonKey;
        return ResetInProgressSeasons.ContainsKey(key);
    }

    /// <summary>
    /// Runs the one-shot <see cref="BotConfiguration.PurgeBots"/> step safely: marks the season reset-in-progress,
    /// persists <c>Enabled = false, PurgeBots = false, ResetBots = false</c> <b>before</b> deleting anything
    /// (aborting with zero deletions if persistence fails), and keeps the flags off even if some accounts refuse to delete.
    /// </summary>
    internal static async ValueTask ExecuteOneShotPurgeAsync(
        BotConfiguration configuration,
        Func<ValueTask<bool>> persistPurgeOffAsync,
        Func<ValueTask<BotGenerator.DeleteAllBotsResult>> deleteAllAsync,
        ILogger logger,
        string? seasonKey = null)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? HNMO.Interfaces.HnmoSeasonInstance.Current : seasonKey;
        ResetInProgressSeasons[key] = 1;
        try
        {
            var prevEnabled = configuration.Enabled;
            var prevPurge = configuration.PurgeBots;
            var prevReset = configuration.ResetBots;

            // Switching the feature off is what makes this a purge instead of a reset.
            configuration.Enabled = false;
            configuration.PurgeBots = false;
            configuration.ResetBots = false;
            if (!await persistPurgeOffAsync().ConfigureAwait(false))
            {
                configuration.Enabled = prevEnabled;
                configuration.PurgeBots = prevPurge;
                configuration.ResetBots = prevReset;
                logger.LogError("Bot purge aborted: could not persist PurgeBots = false / Enabled = false in the database, so nothing was deleted.");
                return;
            }

            var result = await deleteAllAsync().ConfigureAwait(false);
            LastResetFailedBySeason[key] = result.FailedLoginNames;
            if (result.FailedLoginNames.Count > 0)
            {
                logger.LogWarning(
                    "Purge requested: deleted {Deleted} bot account(s) and switched the bot feature off; {FailedCount} account(s) could not be deleted and remain as bots: {FailedAccounts}.",
                    result.Deleted,
                    result.FailedLoginNames.Count,
                    string.Join(", ", result.FailedLoginNames));
            }
            else
            {
                logger.LogInformation("Purge requested: deleted {Deleted} bot account(s) and switched the bot feature off.", result.Deleted);
            }
        }
        finally
        {
            ResetInProgressSeasons.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Generates the bot population, if this server is the one to do it, and spawns this server's share of it.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="state">The state of this server.</param>
    /// <param name="configuration">The bot configuration.</param>
    /// <returns><c>false</c> when the startup is deferred, because another game server still has to carry
    /// out a requested reset; otherwise, <c>true</c>.</returns>
    /// <summary>
    /// Runs the one-shot <see cref="BotConfiguration.ResetBots"/> step safely: marks the season reset-in-progress so
    /// a second game server waits until deletion finishes, persists <c>ResetBots = false</c> <b>before</b> deleting anything
    /// (if persisting fails, nothing is deleted), and keeps the flag cleared even when some accounts refuse to delete.
    /// </summary>
    internal static async ValueTask ExecuteOneShotResetAsync(
        BotConfiguration configuration,
        Func<ValueTask<bool>> persistResetOffAsync,
        Func<ValueTask<BotGenerator.DeleteAllBotsResult>> deleteAllAsync,
        ILogger logger,
        string? seasonKey = null)
    {
        var key = string.IsNullOrWhiteSpace(seasonKey) ? HNMO.Interfaces.HnmoSeasonInstance.Current : seasonKey;
        ResetInProgressSeasons[key] = 1;
        try
        {
            configuration.ResetBots = false;
            if (!await persistResetOffAsync().ConfigureAwait(false))
            {
                configuration.ResetBots = true;
                logger.LogError("Bot reset aborted: could not persist ResetBots = false in the database, so nothing was deleted.");
                return;
            }

            var result = await deleteAllAsync().ConfigureAwait(false);
            LastResetFailedBySeason[key] = result.FailedLoginNames;
            if (result.FailedLoginNames.Count > 0)
            {
                logger.LogWarning(
                    "Reset requested: deleted {Deleted} bot account(s); {FailedCount} account(s) could not be deleted and remain as bots: {FailedAccounts}. ResetBots is already cleared so the next restart will not repeat the reset.",
                    result.Deleted,
                    result.FailedLoginNames.Count,
                    string.Join(", ", result.FailedLoginNames));
            }
            else
            {
                logger.LogInformation("Reset requested: deleted {Deleted} bot account(s); {Requested} account(s) are generated again.", result.Deleted, Math.Max(configuration.NumberOfAccounts, 0));
            }
        }
        finally
        {
            ResetInProgressSeasons.TryRemove(key, out _);
        }
    }

    private async ValueTask<bool> SpawnPopulationAsync(GameContext gameContext, ServerState state, BotConfiguration configuration)
    {
        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        using var scope = logger.BeginScope(gameContext);

        var generator = new BotGenerator(gameContext, logger);
        var partition = state.Partition = await BotServerPartition.CreateAsync(gameContext, configuration, logger).ConfigureAwait(false);

        if (!partition.IsGenerator && (IsResetInProgress(HNMO.Interfaces.HnmoSeasonInstance.Current) || configuration.ResetBots))
        {
            if (IsResetInProgress(HNMO.Interfaces.HnmoSeasonInstance.Current) || await IsResetPendingAsync(gameContext, logger).ConfigureAwait(false))
            {
                // The other server is about to delete or still deleting the accounts of this server's share.
                // Spawning them now left bots online whose account is gone.
                LogResetWait(state, logger);
                state.NextRunUtc = DateTime.UtcNow + ResetPollInterval;
                return false;
            }

            configuration.ResetBots = false;
            logger.LogInformation("The reset by another game server is done; this server spawns its bots.");
        }

        state.ResetWaitStartUtc = null;

        if (configuration.ResetBots && partition.IsGenerator)
        {
            try
            {
                await ExecuteOneShotResetAsync(
                    configuration,
                    () => this.PersistConfigurationAsync(gameContext, configuration, logger),
                    () => generator.DeleteAllBotsDetailedAsync(),
                    logger).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to reset the bot population.");
            }
        }

        var charactersPerAccount = configuration.GetEffectiveCharactersPerAccount(gameContext.Configuration.MaximumCharactersPerAccount);

        var seasonKey = HNMO.Interfaces.HnmoSeasonInstance.Current;
        if (ShouldWaitForGeneration(partition.IsGenerator, seasonKey))
        {
            logger.LogInformation("Waiting for another game server to finish generating bot accounts before spawning.");
            state.NextRunUtc = DateTime.UtcNow + ResetPollInterval;
            return false;
        }

        if (partition.IsGenerator)
        {
            SetGenerationInProgress(true, seasonKey);
            try
            {
                // Generate the persistent bot population if it is not there yet (idempotent). Only this
                // server does it - see BotServerPartition.IsGenerator; the others find the accounts once
                // they exist and retry the spawns of their own share meanwhile.
                var profile = BotStartupProfile.For(configuration.StartAsFreshCharacters, configuration);
                var created = await generator.EnsureBotsAsync(BotLimit.GetAccounts(configuration.NumberOfAccounts, charactersPerAccount), charactersPerAccount, profile).ConfigureAwait(false);
                if (created > 0)
                {
                    logger.LogInformation("Generated {Created} new bot account(s).", created);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to generate the bot population.");
            }
            finally
            {
                SetGenerationInProgress(false, seasonKey);
            }
        }

        var started = 0;
        var total = 0;
        var wanted = configuration.CrowdPatternEnabled
            ? await this.GetCrowdTargetAsync(gameContext, configuration, partition.AccountCount * charactersPerAccount).ConfigureAwait(false)
            : int.MaxValue;
        for (var i = partition.FirstAccount; i < partition.FirstAccount + partition.AccountCount; i++)
        {
            if (state.ShutdownRequested || IsServerShuttingDown(gameContext))
            {
                return false;
            }

            var loginName = BotGenerator.GetLoginName(i);
            for (byte slot = 0; slot < charactersPerAccount; slot++)
            {
                if (state.ShutdownRequested || IsServerShuttingDown(gameContext))
                {
                    return false;
                }

                total++;
                if (started + state.PendingRespawns.Count >= wanted)
                {
                    // Comes online later, in the peak hours.
                    continue;
                }

                try
                {
                    if (await state.Manager.SpawnBotAsync(gameContext, loginName, slot).ConfigureAwait(false))
                    {
                        started++;
                    }
                    else
                    {
                        // The account may just not be generated yet (another server is generating the
                        // population right now) - the maintenance pass retries it.
                        state.PendingRespawns.Enqueue((loginName, slot));
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to spawn bot for account '{LoginName}' (slot {Slot}).", loginName, slot);
                }
            }
        }

        // The proof-of-concept accounts remain an optional extra hook to animate existing (non-bot)
        // accounts. They are not part of the partitioned population, so only one server animates them.
        // A host with a limit can't use them, else they would go around it.
        if (partition.IsGenerator && !BotLimit.IsLimited)
        {
            foreach (var loginName in configuration.ParseProofOfConceptAccounts())
            {
                try
                {
                    if (await state.Manager.SpawnBotAsync(gameContext, loginName, allowNonBotAccount: true).ConfigureAwait(false))
                    {
                        started++;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to spawn proof-of-concept bot for account '{LoginName}'.", loginName);
                }
            }
        }

        if (!partition.IsGenerator && started == 0 && total > 0 && state.GenerationWaitAttempts < MaxGenerationWaitAttempts)
        {
            state.GenerationWaitAttempts++;
            while (state.PendingRespawns.TryDequeue(out _))
            {
            }

            logger.LogInformation(
                "Bot accounts for this game server are not ready yet (attempt {Attempt}/{Max}); retrying in {Seconds}s.",
                state.GenerationWaitAttempts,
                MaxGenerationWaitAttempts,
                (int)ResetPollInterval.TotalSeconds);
            state.NextRunUtc = DateTime.UtcNow + ResetPollInterval;
            return false;
        }

        logger.LogInformation("Bot feature started {Started} of {Total} bots.", started, total);
        state.HasLateStartupBots = !state.PendingRespawns.IsEmpty;
        state.LateStartupBotsArrived = false;

        try
        {
            await state.Manager.FormPartiesAsync(gameContext).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to form bot parties.");
        }

        this.LogBufferShortage(state, logger);
        return true;
    }

    /// <summary>
    /// Warns when the population holds fewer buffers than parties need.
    /// Happens with populations generated before buffer planning:
    /// parties refuse to form without a buffer, so most bots hunt solo
    /// until the population is regenerated with Reset bots.
    /// </summary>
    private void LogBufferShortage(ServerState state, ILogger logger)
    {
        var online = state.Manager.BotCount;
        var buffers = state.Manager.Bots.Count(BotBuild.IsSupportElf);
        if (ShouldLogBufferShortage(online, buffers))
        {
            var needed = BotPartyPolicy.EstimatePartyCount(online);
            logger.LogWarning(
                "Only {Buffers} of {Online} bots are buffers, but parties need about {Needed}. Set Reset bots to regenerate the population.",
                buffers,
                online,
                needed);
        }
    }

    /// <summary>
    /// Runs the periodic post-spawn maintenance: the presence rotation (one bot in or out per pass, so
    /// the population ebbs and flows smoothly over the day) and an hourly party re-formation which
    /// groups bots that lost or never had a party (e.g. after rotating back in).
    /// </summary>
    private async ValueTask RunMaintenanceAsync(GameContext gameContext, ServerState state)
    {
        if (DateTime.UtcNow < state.NextMaintenanceUtc)
        {
            return;
        }

        // The engine fires the periodic tasks every second WITHOUT awaiting the previous run, so a pass
        // which takes longer than its interval (spawning a bot loads a whole account from the database)
        // would otherwise overlap with itself: two passes restarting the same bot, rotating the presence
        // twice, forming parties in parallel. One pass at a time - like the startup below.
        if (Interlocked.CompareExchange(ref state.MaintenanceRunning, 1, 0) != 0)
        {
            return;
        }

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        try
        {
            // Not at the same second of every minute, because each pass lets a bot come or go.
            state.NextMaintenanceUtc = DateTime.UtcNow + (MaintenanceInterval * (0.5 + Rand.NextDouble()));

            var configuration = this.Configuration;
            if (configuration?.Enabled != true)
            {
                return;
            }

            if (BotLimit.Maximum is { } maxBots && state.Manager.BotCount > maxBots)
            {
                var excess = state.Manager.Bots.Skip(Math.Max(0, maxBots)).ToList();
                foreach (var bot in excess)
                {
                    await bot.DisconnectAsync().ConfigureAwait(false);
                }

                if (excess.Count > 0)
                {
                    logger.LogInformation("Disconnected {Count} bot(s) to match the active bot limit ({MaxBots}).", excess.Count, maxBots);
                }
            }

            if (BotHourReport.Of(gameContext).TakeIfDue(state.Manager.BotCount) is { } hour)
            {
                using var scope = logger.BeginScope(gameContext);
                logger.LogInformation("Bots in the last hour: {Hour}.", hour);
            }

            var hasRespawned = await this.RespawnPendingAsync(gameContext, state).ConfigureAwait(false);
            await this.RestartFaultedBotsAsync(gameContext, state, logger).ConfigureAwait(false);
            await this.EvolveDueMastersAsync(gameContext, state, logger).ConfigureAwait(false);

            if (configuration.CrowdPatternEnabled)
            {
                await this.FollowCrowdPatternAsync(gameContext, state, configuration, logger).ConfigureAwait(false);
            }
            else if (configuration.PresenceRotation)
            {
                await this.RotatePresenceAsync(gameContext, state, configuration, logger).ConfigureAwait(false);
            }

            // On a new population, only the generating server has bots at its startup. The bots of the other servers come
            // here later, so their first parties are due when all of them arrived, or when no more come.
            state.LateStartupBotsArrived |= hasRespawned;
            var isLateStartupDone = state.HasLateStartupBots && state.LateStartupBotsArrived && (state.PendingRespawns.IsEmpty || !hasRespawned);
            if (isLateStartupDone || DateTime.UtcNow >= state.NextPartyReformUtc)
            {
                state.HasLateStartupBots &= !isLateStartupDone;
                state.NextPartyReformUtc = DateTime.UtcNow + PartyReformInterval;
                await state.Manager.FormPartiesAsync(gameContext).ConfigureAwait(false);
            }

            if (configuration.BotGuilds && DateTime.UtcNow >= state.NextGuildUtc && gameContext is IGameServerContext { GuildServer: not null } gameServerContext)
            {
                state.NextGuildUtc = DateTime.UtcNow + BotGuildHandler.NextPause;
                var population = configuration.NumberOfAccounts * configuration.GetEffectiveCharactersPerAccount(gameContext.Configuration.MaximumCharactersPerAccount);
                await BotGuildHandler.LetOneBotAsync(gameServerContext, state.Manager.Bots.ToList<Player>(), population).ConfigureAwait(false);
            }

            await TryEmitSmartAmbientChatAsync(state, configuration).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Bot maintenance failed.");
        }
        finally
        {
            Interlocked.Exchange(ref state.MaintenanceRunning, 0);
        }
    }

    /// <summary>
    /// Restarts bots whose AI keeps throwing (see <see cref="BotPlayer.AwaitsFaultRestart"/>). The
    /// engine's attribute system is not thread-safe, and a lost race can corrupt a character's attribute
    /// graph for good: the bot stops playing and every following tick throws the same exception, up to a
    /// flood of them per second. A fresh login rebuilds the graph and heals it - the same thing a player
    /// would do, and the only cure available from outside the engine. Runs from the maintenance pass,
    /// which is the only place allowed to restart a bot.
    /// </summary>
    private async ValueTask RestartFaultedBotsAsync(GameContext gameContext, ServerState state, ILogger logger)
    {
        foreach (var bot in state.Manager.Bots)
        {
            if (!bot.AwaitsFaultRestart)
            {
                continue;
            }

            var loginName = bot.Account?.LoginName;
            var characterSlot = bot.SelectedCharacter?.CharacterSlot;
            bot.AwaitsFaultRestart = false;
            try
            {
                if (!await state.Manager.RestartBotAsync(gameContext, bot).ConfigureAwait(false)
                    && loginName is not null
                    && characterSlot is { } slot)
                {
                    state.PendingRespawns.Enqueue((loginName, slot));
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to restart the faulted bot '{Name}'.", bot.Name);
            }
        }
    }

    /// <summary>
    /// Evolves bots which reached the game's maximum level into their master class (see
    /// <see cref="BotMasterHandler"/> for the rules, including the iron rule of reset servers).
    /// Runs from the maintenance pass - outside the bot's own AI tick - because the evolved bot is
    /// restarted right away (see <see cref="BotManager.RestartBotAsync"/>), which must not happen
    /// from within one of its own timer callbacks.
    /// </summary>
    private async ValueTask EvolveDueMastersAsync(GameContext gameContext, ServerState state, ILogger logger)
    {
        foreach (var bot in state.Manager.Bots)
        {
            // Not while it hunts with a human (the restart would desert the group), sits in an NPC
            // dialog or lies dead - like a due reset, the evolution simply happens on a later pass.
            if (BotPartyHandler.HasHumanCompanion(bot)
                || bot.PlayerState.CurrentState != PlayerState.EnteredWorld
                || !bot.IsAlive)
            {
                continue;
            }

            if (bot.AwaitsMasterRestart)
            {
                await this.RestartEvolvedBotAsync(gameContext, state, bot, logger).ConfigureAwait(false);
                continue;
            }

            if (BotMasterHandler.IsMasterEvolutionDue(bot))
            {
                // The class change and its save go through the bot's own tick, like every other
                // bot-initiated mutation (see OfflinePlayer.PendingBotActions): running them from the
                // maintenance pass would write the character through the same persistence context the
                // combat tick is using at that very moment. The restart follows on the next pass -
                // it must NOT happen from within one of the bot's own timer callbacks.
                bot.PendingBotActions.Enqueue(async () =>
                {
                    if (await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false))
                    {
                        bot.AwaitsMasterRestart = true;
                    }
                });
            }
        }
    }

    /// <summary>
    /// Gives the freshly evolved bot the "relog" it needs: the master class's base attributes (master
    /// experience rate, master points per level) and the master level stat are only mounted when a
    /// character enters the world (see <see cref="BotManager.RestartBotAsync"/>).
    /// </summary>
    private async ValueTask RestartEvolvedBotAsync(GameContext gameContext, ServerState state, BotPlayer bot, ILogger logger)
    {
        // Captured before the restart - the disposed bot loses its account and character.
        var loginName = bot.Account?.LoginName;
        var characterSlot = bot.SelectedCharacter?.CharacterSlot;
        bot.AwaitsMasterRestart = false;
        try
        {
            if (!await state.Manager.RestartBotAsync(gameContext, bot).ConfigureAwait(false)
                && loginName is not null
                && characterSlot is { } slot)
            {
                // The evolution is persisted; only the presence is at risk. RespawnPendingAsync
                // drops the entry when the bot is (still or again) online, so a kept-alive old
                // instance or a rotation comeback doesn't get doubled.
                logger.LogWarning("Evolved bot '{Name}' could not be respawned right away; retrying on the next pass.", bot.Name);
                state.PendingRespawns.Enqueue((loginName, slot));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to restart bot '{Name}' after its master evolution.", bot.Name);
        }
    }

    /// <summary>
    /// Retries bringing back bots whose respawn after the master evolution failed.
    /// </summary>
    /// <returns><c>True</c>, if at least one of them came online.</returns>
    private async ValueTask<bool> RespawnPendingAsync(GameContext gameContext, ServerState state)
    {
        var failedDisconnected = new List<(string Login, byte Slot)>();
        await state.Manager.RespawnDisconnectedAsync(gameContext, failedDisconnected).ConfigureAwait(false);
        foreach (var entry in failedDisconnected)
        {
            state.PendingRespawns.Enqueue(entry);
        }

        var hasRespawned = false;
        var count = state.PendingRespawns.Count;
        for (var i = 0; i < count && state.PendingRespawns.TryDequeue(out var entry); i++)
        {
            if (state.Manager.IsActive(entry.Login, entry.Slot))
            {
                continue;
            }

            if (await state.Manager.SpawnBotAsync(gameContext, entry.Login, entry.Slot).ConfigureAwait(false))
            {
                hasRespawned = true;
            }
            else
            {
                state.PendingRespawns.Enqueue(entry);
            }
        }

        return hasRespawned;
    }

    /// <summary>
    /// Resolves the host-timezone hour for presence rotation from <paramref name="utcNow"/>.
    /// </summary>
    internal static int ResolvePresenceHour(IGameContext gameContext, DateTime utcNow) => ResolvePresenceTime(gameContext, utcNow).Hour;

    /// <summary>
    /// Gets the activity (0..1) of the player base at the given time. It moves evenly from one hour to the next, so the
    /// bots of an hour don't all leave in its first minutes.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="utcNow">The current time in UTC.</param>
    /// <returns>The activity.</returns>
    internal static double GetPresenceActivity(IGameContext gameContext, DateTime utcNow) => GetPresenceActivity(ResolvePresenceTime(gameContext, utcNow));

    private static double GetPresenceActivity(DateTime time)
    {
        var current = ActivityByHour[time.Hour];
        var next = ActivityByHour[(time.Hour + 1) % ActivityByHour.Length];
        return current + ((next - current) * (time.TimeOfDay.TotalHours - time.Hour));
    }

    private static DateTime ResolvePresenceTime(IGameContext gameContext, DateTime utcNow)
    {
        var utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, gameContext.ServerTimeZone);
    }

    /// <summary>
    /// Makes the next maintenance pass due at once (used by tests).
    /// </summary>
    internal void ForceMaintenance()
    {
        foreach (var state in this._states.Values)
        {
            state.NextMaintenanceUtc = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Gets how many bots should be online now: the number of the daily curve, less one for every real player, but never
    /// less than at the quietest hour.
    /// </summary>
    /// <param name="totalPopulation">All bots of this server.</param>
    /// <param name="minShare">The share which always stays online, from 0 to 1.</param>
    /// <param name="activity">The activity of the time of day, from 0 to 1.</param>
    /// <param name="players">The real players for whom bots make room.</param>
    /// <returns>The number of bots.</returns>
    internal static int GetTargetOnline(int totalPopulation, double minShare, double activity, int players)
    {
        var fewest = (int)Math.Round(totalPopulation * minShare);
        var ofTheDay = (int)Math.Round(totalPopulation * (minShare + ((1.0 - minShare) * activity)));
        return Math.Max(fewest, ofTheDay - players);
    }

    /// <summary>
    /// Counts the real players in this game server's world; bots and characters which play on offline don't count.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The number of real players.</returns>
    internal static async ValueTask<int> CountRealPlayersAsync(IGameContext gameContext)
        => (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Count(player => player is not HNMO.GameLogic.Offline.OfflinePlayer && player.SelectedCharacter is not null && !BotFairnessRules.IsBot(player));

    /// <summary>
    /// Rotates the presence of the bots THIS server animates (see <see cref="BotServerPartition"/>):
    /// each server keeps the daily curve within its own share of the population.
    /// </summary>
    private async ValueTask RotatePresenceAsync(GameContext gameContext, ServerState state, BotConfiguration configuration, ILogger logger)
    {
        if (state.Partition is not { AccountCount: > 0 } partition)
        {
            return;
        }

        var charactersPerAccount = configuration.GetEffectiveCharactersPerAccount(gameContext.Configuration.MaximumCharactersPerAccount);
        var totalPopulation = partition.AccountCount * charactersPerAccount;
        if (totalPopulation <= 0)
        {
            return;
        }

        var minShare = Math.Clamp(configuration.MinOnlineSharePercent, 0, 100) / 100.0;

        var activity = GetPresenceActivity(gameContext, DateTime.UtcNow);
        var players = configuration.MakeRoomForPlayers ? await CountRealPlayersAsync(gameContext).ConfigureAwait(false) : 0;
        var targetOnline = GetTargetOnline(totalPopulation, minShare, activity, players);
        var online = state.Manager.Bots.Count;

        if (online < targetOnline)
        {
            if (await BringOneOnlineAsync(gameContext, state, partition, configuration, charactersPerAccount).ConfigureAwait(false))
            {
                logger.LogDebug("Bot presence rotation: +1 (online {Online}/{Target} of {Total}).", online + 1, targetOnline, totalPopulation);
            }
        }
        else if (online > targetOnline || (online > 0 && Rand.NextDouble() < PresenceSwapChance))
        {
            var stopped = await state.Manager.StopRandomBotAsync(keys => SelectForPresence(keys, gameContext, configuration, isComing: false)).ConfigureAwait(false);
            if (stopped is not null)
            {
                logger.LogDebug("Bot presence rotation: -1 '{Name}' (online {Online}/{Target} of {Total}).", stopped, online - 1, targetOnline, totalPopulation);
            }
        }
    }

    /// <summary>
    /// Brings one bot online: a random character of this server's share which is currently offline.
    /// </summary>
    /// <returns><c>True</c>, if a bot came online.</returns>
    private static async ValueTask<bool> BringOneOnlineAsync(GameContext gameContext, ServerState state, BotServerPartition partition, BotConfiguration configuration, int charactersPerAccount)
    {
        var offline = new List<(string Login, byte Slot)>();
        for (var i = partition.FirstAccount; i < partition.FirstAccount + partition.AccountCount; i++)
        {
            var loginName = BotGenerator.GetLoginName(i);
            for (byte slot = 0; slot < charactersPerAccount; slot++)
            {
                if (!state.Manager.IsActive(loginName, slot))
                {
                    offline.Add((loginName, slot));
                }
            }
        }

        return SelectForPresence(offline, gameContext, configuration, isComing: true) is { Login: not null } candidate
            && await state.Manager.SpawnBotAsync(gameContext, candidate.Login, candidate.Slot).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets how many bots of this server should be online now by the crowd pattern (see <see cref="BotCrowdPolicy"/>).
    /// </summary>
    private async ValueTask<int> GetCrowdTargetAsync(GameContext gameContext, BotConfiguration configuration, int population)
    {
        var charactersPerAccount = configuration.GetEffectiveCharactersPerAccount(gameContext.Configuration.MaximumCharactersPerAccount);

        // A lower number of accounts counts at once; the share of this server is only split at its start.
        population = Math.Min(population, BotLimit.GetAccounts(Math.Max(configuration.NumberOfAccounts, 0), charactersPerAccount) * charactersPerAccount);
        var hour = ResolvePresenceHour(gameContext, this.Time.GetUtcNow().UtcDateTime);
        var maximumPlayers = (gameContext as IGameServerContext)?.ServerConfiguration.MaximumPlayers;
        return BotCrowdPolicy.GetTarget(configuration, population, maximumPlayers, hour, await CountRealPlayersAsync(gameContext).ConfigureAwait(false));
    }

    /// <summary>
    /// Moves the number of bots of this server one small step towards the crowd pattern, at most once a minute.
    /// </summary>
    private async ValueTask FollowCrowdPatternAsync(GameContext gameContext, ServerState state, BotConfiguration configuration, ILogger logger)
    {
        var now = this.Time.GetUtcNow().UtcDateTime;
        if (now < state.NextCrowdChangeUtc || state.Partition is not { AccountCount: > 0 } partition)
        {
            return;
        }

        var charactersPerAccount = configuration.GetEffectiveCharactersPerAccount(gameContext.Configuration.MaximumCharactersPerAccount);
        var population = partition.AccountCount * charactersPerAccount;
        var target = await this.GetCrowdTargetAsync(gameContext, configuration, population).ConfigureAwait(false);
        var online = state.Manager.BotCount;
        var isSwap = online == target && online > 0 && Rand.NextDouble() < PresenceSwapChance;
        var step = isSwap ? 1 : Math.Min(Math.Abs(target - online), BotCrowdPolicy.GetStep(population));
        var changed = 0;
        while (changed < step)
        {
            var hasChanged = online < target
                ? await BringOneOnlineAsync(gameContext, state, partition, configuration, charactersPerAccount).ConfigureAwait(false)
                : await state.Manager.StopRandomBotAsync(keys => SelectForPresence(keys, gameContext, configuration, isComing: false), BotCrowdPolicy.LeavesLast).ConfigureAwait(false) is not null;
            if (!hasChanged)
            {
                break;
            }

            changed++;
        }

        if (changed > 0)
        {
            state.NextCrowdChangeUtc = now + CrowdChangeInterval;
            logger.LogDebug("Bot crowd pattern: {Before} -> {Online} bots online, target {Target} of {Total}.", online, state.Manager.BotCount, target, population);
        }
    }

    /// <summary>
    /// Selects the character which comes or goes. With an own nature (see <see cref="BotNature"/>) the ones for which it is
    /// the usual time to play come first and stay the longest; how many bots are online stays the same.
    /// </summary>
    /// <param name="characters">The characters.</param>
    /// <param name="gameContext">The game context.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="isComing">Whether the character comes online; otherwise it leaves.</param>
    /// <param name="utcNow">The current time (used by tests).</param>
    /// <returns>The character.</returns>
    internal static (string Login, byte Slot) SelectForPresence(IReadOnlyList<(string Login, byte Slot)> characters, IGameContext gameContext, BotConfiguration configuration, bool isComing, DateTime? utcNow = null)
    {
        if (!configuration.OwnNature)
        {
            return characters.SelectRandom();
        }

        var time = ResolvePresenceTime(gameContext, utcNow ?? DateTime.UtcNow);
        return characters.SelectWeightedRandom(characters.Select(character =>
        {
            var activity = GetPresenceActivity(time.AddHours(-BotNature.Of(character.Login, character.Slot).HourShift));
            var share = isComing ? activity : 1 - activity;
            return 1 + (int)(100 * share * share);
        }));
    }

    /// <summary>
    /// Persists the current configuration back to its <see cref="PlugInConfiguration"/> row, so a
    /// programmatic change (e.g. clearing the reset flag) survives a restart.
    /// Returns <see langword="true"/> only when the row was found and saved.
    /// </summary>
    private async ValueTask<bool> PersistConfigurationAsync(GameContext gameContext, BotConfiguration configuration, ILogger logger)
    {
        try
        {
            // Load the configuration through a fresh context so the PlugInConfiguration entity is tracked
            // and the change is actually persisted - the in-memory cached config graph is not tracked.
            using var context = gameContext.PersistenceContextProvider.CreateNewContext();
            var typeId = typeof(BotFeaturePlugIn).GUID;
            var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            var entity = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeId);
            if (entity is null)
            {
                logger.LogWarning("Could not find the bot plugin configuration row to persist.");
                return false;
            }

            entity.SetConfiguration(configuration, gameContext.PlugInManager.CustomConfigReferenceHandler);
            return await context.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to persist the bot plugin configuration.");
            return false;
        }
    }

    /// <summary>
    /// Attempts to emit an offline smart ambient chat line from an active bot using <see cref="OfflineSmartBotChatEngine"/>.
    /// </summary>
    private static ValueTask<OfflineSmartBotChatEngine.ChatResult> TryEmitSmartAmbientChatAsync(
        ServerState state,
        BotConfiguration configuration)
    {
        var onlineBots = state.Manager.Bots
            .Where(b => IsInSafeZoneOrMarket(b))
            .ToList();
        var bot = onlineBots.Count > 0 ? onlineBots[Rand.NextInt(0, onlineBots.Count)] : null;
        return TryEmitSmartAmbientChatForEngineAsync(state.SmartChatEngine, configuration, bot);
    }

    private static bool IsInSafeZoneOrMarket(Player bot)
        => bot.CurrentMap is { } map && (bot.IsAtSafezone() || map.Definition.Number == 79);

    private static OfflineSmartBotChatEngine.Language ResolveServerLanguage(Player bot)
    {
        var culture = bot.Culture;
        if (string.IsNullOrEmpty(culture.TwoLetterISOLanguageName)
            || string.Equals(culture.TwoLetterISOLanguageName, "iv", StringComparison.OrdinalIgnoreCase))
        {
            culture = System.Globalization.CultureInfo.CurrentUICulture;
        }

        return string.Equals(culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? OfflineSmartBotChatEngine.Language.Vi
            : OfflineSmartBotChatEngine.Language.En;
    }

    /// <summary>
    /// Evaluates <see cref="OfflineSmartBotChatEngine"/> against <paramref name="configuration"/> and broadcasts
    /// any emitted ambient line to nearby observers.
    /// </summary>
    internal static async ValueTask<OfflineSmartBotChatEngine.ChatResult> TryEmitSmartAmbientChatForEngineAsync(
        OfflineSmartBotChatEngine engine,
        BotConfiguration configuration,
        Player? bot,
        OfflineSmartBotChatEngine.Trigger trigger = OfflineSmartBotChatEngine.Trigger.MarketChatter,
        OfflineSmartBotChatEngine.ChatContext? chatContext = null)
    {
        engine.IsEnabled = configuration.SmartAmbientChat;

        if (bot is null || !IsInSafeZoneOrMarket(bot))
        {
            return OfflineSmartBotChatEngine.ChatResult.Suppressed(
                OfflineSmartBotChatEngine.Persona.Friendly,
                trigger,
                OfflineSmartBotChatEngine.Language.En,
                OfflineSmartBotChatEngine.SuppressionReason.InvalidBotId);
        }

        var botName = bot.SelectedCharacter?.Name ?? bot.ToString() ?? "bot";
        var talkativeness = BotNature.Of(bot)?.Talkativeness ?? 1.0;
        var persona = talkativeness switch
        {
            >= 1.2 => OfflineSmartBotChatEngine.Persona.Friendly,
            >= 0.9 => OfflineSmartBotChatEngine.Persona.Merchant,
            >= 0.6 => OfflineSmartBotChatEngine.Persona.Veteran,
            _ => OfflineSmartBotChatEngine.Persona.Grumpy,
        };

        var mapName = bot.CurrentMap?.Definition?.Name.GetTranslation(bot.Culture);
        if (string.IsNullOrWhiteSpace(mapName))
        {
            mapName = bot.CurrentMap?.Definition?.Name.ToString();
        }

        var effectiveContext = chatContext ?? new OfflineSmartBotChatEngine.ChatContext(MapName: mapName);
        var result = engine.TryGenerateChat(
            botName,
            persona,
            trigger,
            ResolveServerLanguage(bot),
            effectiveContext);

        if (result.Emitted && bot.CurrentMap is not null)
        {
            await bot.ForEachWorldObserverAsync<Views.IChatViewPlugIn>(
                p => p.ChatMessageAsync(result.Message, botName, Views.ChatMessageType.Normal),
                false).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// The bot feature's state of ONE game server: its own share of the population, its own bots, and
    /// its own startup and maintenance schedule (see <see cref="_states"/>).
    /// </summary>
    private sealed class ServerState
    {
        /// <summary>
        /// The <see cref="StartupPhase"/> of this server, as a raw <see cref="int"/>: it is transitioned
        /// with <see cref="Interlocked"/>, which has no overload for arbitrary enum types, so the field
        /// stays an <see cref="int"/> and the phase constants are cast at the call sites.
        /// </summary>
        private int _startupState;

        /// <summary>
        /// Gets or sets the time at which the next bot founds or joins a guild.
        /// </summary>
        public DateTime NextGuildUtc { get; set; } = DateTime.UtcNow + BotGuildHandler.NextPause;

        /// <summary>
        /// 1 while a maintenance pass runs, so the next timer tick doesn't start a second one in
        /// parallel. Interlocked-updated, hence a field.
        /// </summary>
        private int _maintenanceRunning;

        /// <summary>
        /// Gets the offline smart bot chat engine for this server.
        /// </summary>
        public OfflineSmartBotChatEngine SmartChatEngine { get; } = new();

        /// <summary>
        /// Gets the bots this server animates.
        /// </summary>
        public BotManager Manager { get; } = new();

        /// <summary>
        /// Gets the bots whose spawn failed - the account may not be generated yet (another game server
        /// is generating the population), or a respawn after the master evolution did not go through.
        /// Retried on the following maintenance passes.
        /// </summary>
        public ConcurrentQueue<(string Login, byte Slot)> PendingRespawns { get; } = new();

        /// <summary>
        /// Gets or sets a value indicating whether bots of this server were still missing at its startup pass, so its
        /// parties aren't formed yet.
        /// </summary>
        public bool HasLateStartupBots { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether some of the bots which were missing at the startup pass came online.
        /// </summary>
        public bool LateStartupBotsArrived { get; set; }

        /// <summary>
        /// Gets or sets the share of the bot population which this server animates.
        /// </summary>
        public BotServerPartition? Partition { get; set; }

        /// <summary>
        /// Gets or sets the time of this server's (single) startup pass.
        /// </summary>
        public DateTime NextRunUtc { get; set; } = DateTime.UtcNow + StartupDelay;

        /// <summary>
        /// Gets or sets the time since which this server waits for another one to carry out a requested
        /// reset; <c>null</c> when it doesn't wait.
        /// </summary>
        public DateTime? ResetWaitStartUtc { get; set; }

        /// <summary>
        /// Gets or sets how many times this non-generator server has retried spawning while waiting
        /// for initial bot accounts to be created.
        /// </summary>
        public int GenerationWaitAttempts { get; set; }

        /// <summary>
        /// Gets or sets the time of the next warning about a long wait for a reset.
        /// </summary>
        public DateTime NextResetWaitWarningUtc { get; set; }

        /// <summary>
        /// Gets or sets the time of this server's next maintenance pass.
        /// </summary>
        public DateTime NextMaintenanceUtc { get; set; } = DateTime.UtcNow + StartupDelay + StartupDelay;

        /// <summary>
        /// Gets or sets the time at which the crowd pattern may change the number of bots again.
        /// </summary>
        public DateTime NextCrowdChangeUtc { get; set; }

        /// <summary>
        /// Gets or sets the time of this server's next bot party re-formation.
        /// </summary>
        public DateTime NextPartyReformUtc { get; set; } = DateTime.UtcNow + PartyReformInterval;

        /// <summary>
        /// Gets a reference to the startup state, for the interlocked transitions of the startup pass.
        /// </summary>
        public ref int StartupState => ref this._startupState;

        /// <summary>
        /// Gets a reference to the maintenance flag, for the interlocked guard of the maintenance pass.
        /// </summary>
        public ref int MaintenanceRunning => ref this._maintenanceRunning;

        /// <summary>
        /// Gets or sets a value indicating whether server shutdown has been requested and any active
        /// startup pass must stop spawning bots.
        /// </summary>
        public volatile bool ShutdownRequested;

        /// <summary>
        /// Gets or sets the completion source for an in-flight <see cref="SpawnPopulationAsync"/> pass.
        /// </summary>
        public TaskCompletionSource? StartupCompletedTcs;
    }
}
