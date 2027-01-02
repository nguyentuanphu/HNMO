// <copyright file="RealmHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

/// <summary>Runs all servers of one realm in this process.</summary>
/// <param name="extensions">What HNMO adds to the start.</param>
public sealed class RealmHost(HostExtensions? extensions = null)
{
    private const int Failed = 1;

    private readonly HostExtensions _extensions = extensions ?? new();

    /// <summary>Gets the function which gives the variables of the environment.</summary>
    public Func<string, string?> GetVariable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Gets the commands which somebody types; <c>null</c> if nobody can.</summary>
    public TextReader? Input { get; init; }

    /// <summary>Gets where messages go before there is a log.</summary>
    public TextWriter Error { get; init; } = Console.Error;

    /// <summary>Gets the folder with the settings of the program.</summary>
    public string SettingsFolder { get; init; } = AppContext.BaseDirectory;

    /// <summary>Gets the file with the logins of the database; <c>null</c> for the one beside the program.</summary>
    public string? ConnectionSettingsPath { get; init; }

    /// <summary>Gets a function which is called when all servers which start by themselves run.</summary>
    public Action<IServiceProvider>? Started { get; init; }

    /// <summary>Recovers any interrupted Arca Battle reward deliveries once during host startup and reconciles Unknown records against the delivery ledger before servers accept players.</summary>
    /// <param name="services">The host service provider.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The number of <see cref="HNMO.GameLogic.MiniGames.ArcaBattleRewardStatus.InProgress"/> records recovered.</returns>
    public static int RecoverArcaBattleRewardsOnStartup(IServiceProvider services, Microsoft.Extensions.Logging.ILogger logger)
    {
        var stateStore = services.GetService<HNMO.GameLogic.PlugIns.IHnmoStateStore>();
        var session = services.GetService<HNMO.GameLogic.MiniGames.ArcaBattleSession>();
        if (session is null && stateStore is not null)
        {
            session = new HNMO.GameLogic.MiniGames.ArcaBattleSession(stateStore);
        }

        if (session is null)
        {
            return 0;
        }

        Func<string, bool?>? lookup = null;
        if (services.GetService<HNMO.GameLogic.MiniGames.IArcaBattleDeliveryLedger>() is { } diLedger)
        {
            lookup = diLedger.ContainsKey;
        }
        else if (TryGetRealmConnectionString() is { Length: > 0 } connStr)
        {
            var pgLedger = new HNMO.Persistence.EntityFramework.PostgresArcaBattleDeliveryLedger(connStr);
            lookup = pgLedger.ContainsKey;
        }
        else if (stateStore is not null)
        {
            var storeLedger = new HNMO.GameLogic.MiniGames.StateStoreArcaBattleDeliveryLedger(stateStore);
            lookup = storeLedger.ContainsKey;
        }

        var (recovered, reconciled) = session.RecoverAndReconcileOnStartup(lookup);
        if (recovered > 0 || reconciled > 0)
        {
            logger.LogWarning(
                "Recovered {Recovered} interrupted Arca Battle reward record(s) and reconciled {Reconciled} Unknown record(s) before accepting players.",
                recovered,
                reconciled);
        }

        return recovered;
    }

    /// <summary>
    /// Delivers one Arca Battle winner reward inside a single PostgreSQL transaction alongside its unique
    /// <c>hnmo.arca_battle_receipt</c> row (both-or-neither), ensuring duplicates and mid-way failures never double-pay.
    /// </summary>
    /// <param name="connectionString">Realm PostgreSQL connection string.</param>
    /// <param name="battleId">Battle identifier.</param>
    /// <param name="characterName">Winning character name.</param>
    /// <param name="score">Winning guild score.</param>
    /// <param name="writeRewardAsync">Callback writing the player's items, Zen, or coins using the same connection and transaction.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if both receipt and reward committed together; <c>false</c> if duplicate or refused.</returns>
    public static Task<bool> DeliverArcaBattleRewardAsync(
        string connectionString,
        string battleId,
        string characterName,
        int score,
        Func<Npgsql.NpgsqlConnection, Npgsql.NpgsqlTransaction, CancellationToken, Task<bool>> writeRewardAsync,
        CancellationToken cancellationToken = default)
    {
        var ledger = new HNMO.Persistence.EntityFramework.PostgresArcaBattleDeliveryLedger(connectionString);
        var deliveryKey = HNMO.GameLogic.MiniGames.ArcaBattleSession.MakeDeliveryKey(battleId, characterName);
        return ledger.DeliverRewardTransactionAsync(
            deliveryKey,
            battleId,
            characterName,
            score,
            writeRewardAsync,
            DateTimeOffset.UtcNow,
            cancellationToken);
    }

    /// <summary>
    /// Ends an active Arca Battle and pays every winning member through <see cref="DeliverArcaBattleRewardAsync"/>
    /// with Zen, coins, and bag-space check running inside the SAME PostgreSQL connection and transaction as the receipt row.
    /// </summary>
    /// <param name="session">The Arca Battle session.</param>
    /// <param name="connectionString">Realm PostgreSQL connection string.</param>
    /// <param name="resolveReward">Resolves (accountLogin, zenDelta, coinDelta, hasBagRoom) for a winning character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of winners newly granted.</returns>
    public static ValueTask<int> CompleteArcaBattleAndPayWinnersAsync(
        HNMO.GameLogic.MiniGames.ArcaBattleSession session,
        string connectionString,
        Func<string, (string AccountLogin, int Zen, int Coins, bool HasBagRoom)> resolveReward,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(resolveReward);

        return session.CompleteBattleAndPayWinnersAsync(
            (battleId, charName, score, ct) =>
            {
                var (accountLogin, zen, coins, hasBagRoom) = resolveReward(charName);
                return DeliverArcaBattleRewardAsync(
                    connectionString,
                    battleId,
                    charName,
                    score,
                    (conn, tx, innerCt) => HNMO.Persistence.EntityFramework.PostgresArcaBattleDeliveryLedger.WritePlayerRewardAsync(
                        conn,
                        tx,
                        accountLogin,
                        charName,
                        zen,
                        coins,
                        hasBagRoom,
                        innerCt),
                    ct);
            },
            cancellationToken);
    }

    /// <summary>Verifies that a configured shared account store supports two-phase commit before accepting players.</summary>
    /// <param name="store">The configured shared account store.</param>
    /// <param name="realm">The realm profile.</param>
    /// <exception cref="StartupCancelledException">Thrown when <paramref name="store"/> does not implement <see cref="ICoordinatedSharedCoinStore"/>.</exception>
    public static void EnsureCoordinatedSharedStore(ISharedAccountStore store, RealmProfile realm)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(realm);
        if (store is not ICoordinatedSharedCoinStore)
        {
            throw new StartupCancelledException(
                $"Shared account store {store.GetType().Name} for realm {realm.Season} does not support two-phase commit (ICoordinatedSharedCoinStore). "
                + $"Kho tài khoản dùng chung {store.GetType().Name} của mùa {realm.Season} không hỗ trợ giao dịch hai pha.");
        }
    }

    /// <summary>Configures any DI-registered item-trace store and flushes staged item-origin records before servers accept players.</summary>
    /// <param name="services">The host service provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of flushed batches.</returns>
    public static async Task<int> ConfigureAndFlushItemOriginsAsync(
        IServiceProvider services,
        Microsoft.Extensions.Logging.ILogger logger,
        CancellationToken cancellationToken)
    {
        if (services.GetService<IItemTraceStore>() is { } traceStore && ItemTraceRegistry.Store is null)
        {
            ItemTraceRegistry.Configure(traceStore);
        }

        if (services.GetService<IPendingItemOriginOutbox>() is null)
        {
            return 0;
        }

        var flushedOrigins = await ItemTraceRegistry.FlushPendingOriginsAsync(cancellationToken).ConfigureAwait(false);
        if (flushedOrigins > 0)
        {
            logger.LogInformation("Flushed {FlushedOrigins} pending item-origin record(s) from outbox.", flushedOrigins);
        }

        return flushedOrigins;
    }

    /// <summary>Captures the startup-only host settings baseline once for the deduplicated restart banner.</summary>
    /// <param name="tracker">The host restart tracker.</param>
    /// <param name="configuration">The startup configuration.</param>
    /// <param name="realm">The realm profile.</param>
    public static void CaptureStartupRestartBaseline(HostRestartTracker tracker, IConfiguration configuration, RealmProfile realm)
    {
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(realm);

        tracker.CaptureBaseline(HostRestartTracker.BuildStartupSettingsSnapshot(k => configuration[k], realm.Season));
    }

    /// <summary>Runs non-destructive startup character-slot repair planning across accounts and logs moves or blocking overflows.</summary>
    /// <param name="accounts">Map of account ID to character slot records loaded at startup.</param>
    /// <param name="maxSlots">Maximum allowed character slots per account.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>Aggregate counts of checked accounts, planned moves, and unresolved overflow records.</returns>
    public static (int AccountsChecked, int TotalMoves, int TotalUnresolved) PlanStartupCharacterSlotRepair(
        IReadOnlyDictionary<Guid, IReadOnlyList<CharacterSlotRecord>> accounts,
        int maxSlots,
        Microsoft.Extensions.Logging.ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(logger);

        var accountsChecked = 0;
        var totalMoves = 0;
        var totalUnresolved = 0;

        foreach (var (accountId, records) in accounts)
        {
            accountsChecked++;
            var plan = CharacterSlotRepair.PlanRepair(records, maxSlots);
            totalMoves += plan.Moves.Count;
            totalUnresolved += plan.Unresolved.Count;

            if (plan.Moves.Count > 0)
            {
                logger.LogWarning(
                    "Character slot repair planned {MoveCount} move(s) for account {AccountId}.",
                    plan.Moves.Count,
                    accountId);
            }

            if (!plan.CanCreateUniqueConstraint)
            {
                logger.LogError(
                    "Character slot repair found {OverflowCount} unresolved overflow character(s) for account {AccountId}; unique slot constraint must stay blocked.",
                    plan.Unresolved.Count,
                    accountId);
            }
        }

        return (accountsChecked, totalMoves, totalUnresolved);
    }

    /// <summary>
    /// Executes planned character-slot repair moves and enforces the unique slot constraint only when
    /// zero unresolved overflow records remain across all accounts.
    /// </summary>
    /// <param name="accounts">Map of account ID to character slot records loaded at startup.</param>
    /// <param name="maxSlots">Maximum allowed character slots per account.</param>
    /// <param name="applyMoveAsync">Callback persisting a single slot relocation move.</param>
    /// <param name="ensureUniqueConstraintAsync">Callback enforcing uniqueness after all conflicts are resolved.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Aggregate counts and whether uniqueness was enforced.</returns>
    public static async Task<(int AccountsChecked, int AppliedMoves, int TotalUnresolved, bool UniqueEnforced)> ExecuteStartupCharacterSlotRepairAsync(
        IReadOnlyDictionary<Guid, IReadOnlyList<CharacterSlotRecord>> accounts,
        int maxSlots,
        Func<Guid, CharacterSlotMove, CancellationToken, Task>? applyMoveAsync,
        Func<CancellationToken, Task>? ensureUniqueConstraintAsync,
        Microsoft.Extensions.Logging.ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(logger);

        var accountsChecked = 0;
        var appliedMoves = 0;
        var totalUnresolved = 0;

        foreach (var (accountId, records) in accounts)
        {
            accountsChecked++;
            var plan = CharacterSlotRepair.PlanRepair(records, maxSlots);
            totalUnresolved += plan.Unresolved.Count;

            foreach (var move in plan.Moves)
            {
                if (applyMoveAsync is not null)
                {
                    await applyMoveAsync(accountId, move, cancellationToken).ConfigureAwait(false);
                    appliedMoves++;
                }
            }

            if (plan.Moves.Count > 0)
            {
                logger.LogWarning(
                    "Character slot repair applied {AppliedCount}/{PlannedCount} move(s) for account {AccountId}.",
                    applyMoveAsync is not null ? plan.Moves.Count : 0,
                    plan.Moves.Count,
                    accountId);
            }

            if (!plan.CanCreateUniqueConstraint)
            {
                logger.LogError(
                    "Character slot repair found {OverflowCount} unresolved overflow character(s) for account {AccountId}; unique slot constraint stays blocked.",
                    plan.Unresolved.Count,
                    accountId);
            }
        }

        var uniqueEnforced = false;
        if (totalUnresolved == 0 && ensureUniqueConstraintAsync is not null)
        {
            await ensureUniqueConstraintAsync(cancellationToken).ConfigureAwait(false);
            uniqueEnforced = true;
        }

        return (accountsChecked, appliedMoves, totalUnresolved, uniqueEnforced);
    }

    /// <summary>Runs the realm until it's told to end.</summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="cancellationToken">Ends the realm.</param>
    /// <returns>The exit code of the program.</returns>
    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var season = this.GetVariable("HNMO_SEASON");
        if (RealmCheck.GetExitCode(season, this.Error) is { } exitCode)
        {
            return exitCode;
        }

        Serilog.Core.Logger? log = null;
        LoggerProviderCollection? collectors = null;
        IHost? host = null;
        try
        {
            this._extensions.CheckProgram();
            var realm = new RealmProfile(season);
            var configuration = this.ReadConfiguration();
            args = StartupDevPreset.NormalizeArgs(args, this.GetVariable);
            RealmLog.MovePaths(configuration, realm);

            // The log is made before the host, but only the host knows where a collector gets it from.
            collectors = configuration.IsOtlpExportConfigured() ? new LoggerProviderCollection() : null;
            log = RealmLog.Create(configuration, this._extensions, collectors);
            host = this.CreateHost(realm, args, configuration, log, collectors);
            await this.RunHostAsync(host, realm, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
#pragma warning disable CA1031 // The program ends here, and its log must have the reason.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // Who runs the server can do something about a cancelled start; they don't need to see the code.
            var details = exception is StartupCancelledException ? null : exception;
            if (log is null)
            {
                await this.Error.WriteLineAsync(details?.ToString() ?? exception.Message).ConfigureAwait(false);
            }
            else
            {
                log.Fatal(details, "The realm has to end: {Reason}", exception.Message);
            }

            return Failed;
        }
        finally
        {
            // The log goes to a collector through the host. So the host must live until the last message is there.
            host?.Services.FlushLogs();
            host?.Dispose();
            collectors?.Dispose();
            if (log is not null)
            {
                await log.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Sends numbers, traces and the log to a collector. All realms have the same name there.</summary>
    private static void AddTelemetry(IHostApplicationBuilder builder)
    {
        var meters = new MetricsRegistry();
        meters.AddNetworkMeters();
        meters.AddMeters(GameLogic.Metrics.Meters);
        builder.AddOpenTelemetry("hnmo").AddOpenTelemetryMetrics(meters);
    }

    private static void AddLoadedConfiguration(IConfigurationManager target, ConfigurationManager loaded)
    {
        var source = new Microsoft.Extensions.Configuration.ChainedConfigurationSource { Configuration = loaded };
        var commandLineIndex = -1;
        for (var i = 0; i < target.Sources.Count; i++)
        {
            if (target.Sources[i] is Microsoft.Extensions.Configuration.CommandLine.CommandLineConfigurationSource)
            {
                commandLineIndex = i;
                break;
            }
        }

        if (commandLineIndex >= 0)
        {
            target.Sources.Insert(commandLineIndex, source);
        }
        else
        {
            target.Sources.Add(source);
        }
    }

    /// <summary>Uses the stored way to find the own address, if the settings of the program have none. An argument wins over both.</summary>
    private static async Task ApplyStoredResolverAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var section = services.GetRequiredService<IConfiguration>().GetSection("IpResolver")["Type"];
        if (section is { Length: > 0 } && !string.Equals(section, nameof(IpResolverType.Auto), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var context = services.GetRequiredService<IPersistenceContextProvider>().CreateNewConfigurationContext();
        if ((await context.GetAsync<SystemConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault() is { } stored)
        {
            services.GetRequiredService<ConfigurableIpResolver>().Configure(stored.IpResolver, stored.IpResolverParameter);
        }
    }

    private static ICastleSiegeLeaderLease? CreateLeaderLease(IPersistenceContextProvider provider)
    {
        if (provider is PersistenceContextProvider
            && TryGetRealmConnectionString() is { Length: > 0 } connectionString)
        {
            var fallbackScope = provider is IDatabaseIdentityProvider { DatabaseKey: { Length: > 0 } key } ? key : null;
            return new PostgresCastleSiegeLeaderLease(connectionString, fallbackScope);
        }

        return provider is IDatabaseIdentityProvider { DatabaseKey: { Length: > 0 } dbKey }
            ? new CastleSiegeLeaderLease(dbKey)
            : null;
    }

    private static string? TryGetRealmConnectionString()
    {
        try
        {
            return ConnectionConfigurator.ResolveConnectionString(typeof(EntityDataContext));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task StartServersAsync(IServiceProvider services, Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken)
    {
        if (!services.GetRequiredService<StartupOptions>().AutoStart)
        {
            return;
        }

        try
        {
            await services.GetRequiredService<ChatServerContainer>().StartServersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // The rest goes on, so that the host and the panel stay reachable.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "The chat server doesn't run.");
        }

        try
        {
            await services.GetRequiredService<GameServerContainer>().StartServersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (GameServerRestartException exception)
        {
            // The rest goes on, so that the host can change the settings and start the game servers again.
            logger.LogError(exception, "The game servers don't run.");
        }
#pragma warning disable CA1031 // Any other container error also leaves the host and the panel running.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "The game servers don't run.");
        }
    }

    private ConfigurationManager ReadConfiguration()
    {
        var environment = this.GetVariable("ASPNETCORE_ENVIRONMENT") is { Length: > 0 } name ? name : "Production";
        var result = new ConfigurationManager();
        result.SetBasePath(this.SettingsFolder)
            .AddJsonFile("appsettings.json", true, false)
            .AddJsonFile($"appsettings.{environment}.json", true, false)
            .AddEnvironmentVariables();
        return result;
    }

    private IHost CreateHost(RealmProfile realm, string[] args, ConfigurationManager configuration, Serilog.ILogger log, LoggerProviderCollection? collectors)
    {
        if (!ProtocolKeyStore.IsConfigured)
        {
            throw new StartupCancelledException("The keys of the protocol are missing, so no client could connect.");
        }

        var options = new StartupOptions(args, this.GetVariable);
        var builder = this._extensions.CreateBuilder(args)
            ?? new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, Configuration = configuration });
        if (!ReferenceEquals(builder.Configuration, configuration))
        {
            AddLoadedConfiguration(builder.Configuration, configuration);
        }

        if (collectors is not null)
        {
            AddTelemetry(builder);
        }

        builder.Services.AddSerilog(log, providers: collectors);
        if (options.IsDemo)
        {
            builder.Services.AddSingleton<IMigratableDatabaseContextProvider>(x => new InMemoryPersistenceContextProvider(x.GetRequiredService<ConfigurationChangeSwitch>()));
        }
        else
        {
            builder.Services.AddSingleton<IMigratableDatabaseContextProvider>(x =>
            {
                var provider = new PersistenceContextProvider(x.GetRequiredService<ILoggerFactory>(), x.GetRequiredService<ConfigurationChangeSwitch>()) { ConnectRowStores = () => this._extensions.ConnectRowStores(x) };
                provider.EnableHnmoRowPersistence();
                return provider;
            });
        }

        builder.Services.AddRealm(realm, args, options, builder.Configuration, this._extensions);
        return this._extensions.BuildHost(builder);
    }

    private async Task RunHostAsync(IHost host, RealmProfile realm, CancellationToken cancellationToken)
    {
        var services = host.Services;
        var logger = services.GetRequiredService<ILogger<RealmHost>>();
        logger.LogInformation("The realm {Realm} starts.", realm.Season);
        if (realm.Kind == RealmKind.SeasonSix && this._extensions.GetAdmission() is { ExclusionReasons.Count: > 0 } admission)
        {
            foreach (var (excludedRealm, reason) in admission.ExclusionReasons)
            {
                logger.LogWarning("Realm {ExcludedRealm} is off: {Reason}", excludedRealm, reason);
            }
        }

        if (!services.GetRequiredService<StartupOptions>().IsDemo)
        {
            var connections = new ConfigFileDatabaseConnectionStringProvider(this._extensions.GetDatabaseSettings, realm.Season, this.ConnectionSettingsPath);
            await connections.InitializeAsync(cancellationToken).ConfigureAwait(false);
            ConnectionConfigurator.Initialize(connections);
            CastleSiegeContext.LeaderLeaseFactory = CreateLeaderLease;
        }

        await services.GetRequiredService<DatabasePreparation>().PrepareAsync(cancellationToken).ConfigureAwait(false);
        await ApplyStoredResolverAsync(services, cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<PlugInLoader>().LoadAsync(cancellationToken).ConfigureAwait(false);
        if (services.GetService<HnmoFeatureStateCache>() is { } featureStateCache)
        {
            if (!services.GetRequiredService<StartupOptions>().IsDemo && TryGetRealmConnectionString() is { Length: > 0 } realmConnStr)
            {
                await featureStateCache.LoadFromDatabaseAsync(realmConnStr, logger, cancellationToken).ConfigureAwait(false);
            }

            featureStateCache.WirePlugIns(services.GetRequiredService<PlugInManager>());
        }

        await services.GetRequiredService<StoredConfigurationCheck>().RunAsync(cancellationToken).ConfigureAwait(false);
        if (services.GetService<HostRestartTracker>() is { } restartTracker)
        {
            CaptureStartupRestartBaseline(restartTracker, services.GetRequiredService<IConfiguration>(), realm);
        }

        if (services.GetService<Func<CancellationToken, Task<IReadOnlyDictionary<Guid, IReadOnlyList<CharacterSlotRecord>>>>>() is { } loadSlotRecords)
        {
            var records = await loadSlotRecords(cancellationToken).ConfigureAwait(false);
            var applyMove = services.GetService<Func<Guid, CharacterSlotMove, CancellationToken, Task>>();
            var ensureUnique = services.GetService<Func<CancellationToken, Task>>();
            await ExecuteStartupCharacterSlotRepairAsync(
                records,
                CharacterSlotRepair.DefaultMaximumCharactersPerAccount,
                applyMove,
                ensureUnique,
                logger,
                cancellationToken).ConfigureAwait(false);
        }

        await this._extensions.OnDatabaseReadyAsync(services, cancellationToken).ConfigureAwait(false);
        this._extensions.ConfigureHost(host);

        var changes = services.GetRequiredService<ConfigurationChangeSwitch>();
        CancellationTokenSource? recoveryCts = null;
        Task? periodicRecoveryTask = null;
        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            if (services.GetService<ISharedAccountStore>() is { } sharedAccounts)
            {
                var cfg = services.GetRequiredService<IConfiguration>();
                if (sharedAccounts is PostgresSharedAccountStore pgStore
                    && !RealmServices.ShouldUseCoordinatedSharedStore(realm, cfg, pgStore.ConnectionString, TryGetRealmConnectionString()))
                {
                    logger.LogInformation("Shared account store targets the realm database for {Realm}; keeping coins and player state in one local transaction.", realm.Season);
                }
                else
                {
                    EnsureCoordinatedSharedStore(sharedAccounts, realm);
                    SharedAccountStore.Current ??= sharedAccounts;
                }
            }

            if (SharedAccountStore.Current is { } activeStore)
            {
                EnsureCoordinatedSharedStore(activeStore, realm);
            }

            if (services.GetService<HNMO.GameLogic.Administration.GiftItemRegistry>() is { } giftRegistry
                && !services.GetRequiredService<StartupOptions>().IsDemo
                && TryGetRealmConnectionString() is { Length: > 0 } boundGiftConnStr)
            {
                var boundSerials = await LegacyDatabaseUpgrade.LoadBoundGiftSerialsAsync(boundGiftConnStr, cancellationToken).ConfigureAwait(false);
                var addedBound = giftRegistry.MarkBoundRange(boundSerials);
                if (addedBound > 0)
                {
                    logger.LogInformation("Loaded {Added} bound gift serial(s) from data.\"GiftItemTag\" ({Total} found).", addedBound, boundSerials.Count);
                }
                else
                {
                    logger.LogDebug("No new bound gift serials loaded from data.\"GiftItemTag\" ({Total} found).", boundSerials.Count);
                }
            }

            await this.RecoverSharedCoinsAsync(services, realm, logger, cancellationToken).ConfigureAwait(false);
            RecoverArcaBattleRewardsOnStartup(services, logger);
            (recoveryCts, periodicRecoveryTask) = this.StartPeriodicSharedCoinRecovery(services, realm, logger, cancellationToken);
            await ConfigureAndFlushItemOriginsAsync(services, logger, cancellationToken).ConfigureAwait(false);

            changes.Connect(services.GetRequiredService<ConfigurationChangeHandler>());
            await StartServersAsync(services, logger, cancellationToken).ConfigureAwait(false);
            this.Started?.Invoke(services);
            await this.WaitForEndAsync(services.GetRequiredService<IHostApplicationLifetime>(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (recoveryCts is not null)
            {
                await recoveryCts.CancelAsync().ConfigureAwait(false);
                if (periodicRecoveryTask is not null)
                {
                    await periodicRecoveryTask.ConfigureAwait(false);
                }

                recoveryCts.Dispose();
            }

            changes.Disconnect();
            logger.LogInformation("The realm {Realm} ends.", realm.Season);
            await host.StopAsync(CancellationToken.None).ConfigureAwait(false);
            if (SharedCoinRecoveryStatus.BuildShutdownFailureWarning() is { } shutdownWarning)
            {
                logger.LogError("{WarningEn} {WarningVi}", shutdownWarning.TextEn, shutdownWarning.TextVi);
                await this.Error.WriteLineAsync(shutdownWarning.TextEn).ConfigureAwait(false);
                await this.Error.WriteLineAsync(shutdownWarning.TextVi).ConfigureAwait(false);
            }
        }
    }

    private async Task WaitForEndAsync(IHostApplicationLifetime lifetime, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping, cancellationToken);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = end.Token.Register(() => ended.TrySetResult());
        if (this.Input is { } input)
        {
            // The window of a server blocks the thread which reads from it, also after the server ended. So nobody waits for it.
            _ = Task.Run(() => HostConsole.RunAsync(input, lifetime.StopApplication, end.Token), CancellationToken.None);
        }

        await ended.Task.ConfigureAwait(false);
    }

    private async Task RecoverSharedCoinsAsync(
        IServiceProvider services,
        RealmProfile realm,
        Microsoft.Extensions.Logging.ILogger logger,
        CancellationToken cancellationToken)
    {
        if (SharedAccountStore.Current is not ICoordinatedSharedCoinStore store)
        {
            return;
        }

        var realmId = SharedCoinRealm.Resolve(null, this.GetVariable, realm.Season);
        try
        {
            if (store is PostgresSharedAccountStore postgresStore)
            {
                var maxPrepared = await postgresStore.CheckPreparedTransactionsAsync(logger, cancellationToken).ConfigureAwait(false);
                SharedCoinRecoveryStatus.RecordPreparedTransactionsCheck(maxPrepared);
            }

            var report = await SharedCoinCoordinator.RecoverAsync(
                store,
                services.GetRequiredService<IPersistenceContextProvider>(),
                realmId,
                logger,
                cancellationToken).ConfigureAwait(false);
            if (!report.LockAcquired)
            {
                logger.LogInformation("Skipped startup shared-coin recovery for {Realm}; another recovery already holds the lock.", realmId);
            }
            else
            {
                if (report.FoundCount > 0 || report.OtherRealmFoundCount > 0)
                {
                    logger.LogInformation(
                        "Recovered shared coins for {Realm}: found {Found}, committed {Committed}, rolled back {RolledBack}, skipped active {Skipped}, indeterminate {Indeterminate}, other realms {OtherRealms}.",
                        realmId,
                        report.FoundCount,
                        report.CommittedCount,
                        report.RolledBackCount,
                        report.SkippedActiveCount,
                        report.IndeterminateCount,
                        report.OtherRealmFoundCount);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Failure of startup coin recovery is logged and must not prevent the host or panel from starting.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "Shared-coin recovery failed for {Realm} at startup.", realmId);
        }
    }

    private (CancellationTokenSource? Cts, Task? LoopTask) StartPeriodicSharedCoinRecovery(
        IServiceProvider services,
        RealmProfile realm,
        Microsoft.Extensions.Logging.ILogger logger,
        CancellationToken cancellationToken)
    {
        if (SharedAccountStore.Current is not ICoordinatedSharedCoinStore store)
        {
            return (null, null);
        }

        var configuration = services.GetRequiredService<IConfiguration>();
        var configuredSeconds = configuration.GetValue<int?>("SharedAccountStore:RecoveryIntervalSeconds");
        var interval = configuredSeconds switch
        {
            null => SharedCoinCoordinator.DefaultRecoveryInterval,
            <= 0 => TimeSpan.Zero,
            var s => TimeSpan.FromSeconds(s.Value),
        };
        if (interval <= TimeSpan.Zero)
        {
            return (null, null);
        }

        var realmId = SharedCoinRealm.Resolve(null, this.GetVariable, realm.Season);
        var provider = services.GetRequiredService<IPersistenceContextProvider>();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var task = Task.Run(() => SharedCoinCoordinator.RunPeriodicRecoveryAsync(store, provider, realmId, interval, logger, cts.Token), CancellationToken.None);
        return (cts, task);
    }
}
