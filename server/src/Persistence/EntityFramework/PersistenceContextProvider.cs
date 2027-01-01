// <copyright file="PersistenceContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Diagnostics;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nito.Disposables;
using Npgsql;

/// <summary>
/// Reports the provisioning and seeding state of a realm's database.
/// </summary>
public enum WorldDatabaseSeedStatus
{
    /// <summary>
    /// The database cannot be reached or has not been created yet.
    /// </summary>
    DatabaseMissing,

    /// <summary>
    /// The database exists (with or without schema tables) but has no seeded <see cref="GameConfiguration"/>.
    /// </summary>
    Empty,

    /// <summary>
    /// The database exists with applied migrations and contains a <see cref="GameConfiguration"/>.
    /// </summary>
    Seeded,
}

/// <summary>
/// The persistence context provider for the persistence implemented with entity framework core.
/// </summary>
public class PersistenceContextProvider : IMigratableDatabaseContextProvider
{
    private readonly ILoggerFactory _loggerFactory;

    private readonly Func<CancellationToken, Task<DatabaseMigrationState>> _probeMigrationStateAsync;

    private readonly Func<CancellationToken, Task<DatabaseTableState>> _probeTableStateAsync;

    private readonly Func<CancellationToken, Task<bool>> _probeConfigurationExistsAsync;

    private IConfigurationChangeListener? _changeListener;

    /// <summary>
    /// Initializes a new instance of the <see cref="PersistenceContextProvider" /> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="changeListener">The change publisher.</param>
    public PersistenceContextProvider(ILoggerFactory loggerFactory, IConfigurationChangeListener? changeListener)
        : this(
            loggerFactory,
            changeListener,
            DefaultProbeMigrationStateAsync,
            DefaultProbeTableStateAsync,
            DefaultProbeConfigurationExistsAsync)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PersistenceContextProvider" /> class with injectable state probes for tests.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="changeListener">The change publisher.</param>
    /// <param name="probeMigrationStateAsync">Probe returning the database migration state.</param>
    /// <param name="probeTableStateAsync">Probe returning the database table state.</param>
    /// <param name="probeConfigurationExistsAsync">Probe returning whether a game configuration row exists.</param>
    internal PersistenceContextProvider(
        ILoggerFactory loggerFactory,
        IConfigurationChangeListener? changeListener,
        Func<CancellationToken, Task<DatabaseMigrationState>> probeMigrationStateAsync,
        Func<CancellationToken, Task<DatabaseTableState>> probeTableStateAsync,
        Func<CancellationToken, Task<bool>> probeConfigurationExistsAsync)
    {
        this._loggerFactory = loggerFactory;
        this._changeListener = changeListener;
        this._probeMigrationStateAsync = probeMigrationStateAsync;
        this._probeTableStateAsync = probeTableStateAsync;
        this._probeConfigurationExistsAsync = probeConfigurationExistsAsync;
        this.RepositoryProvider = new CacheAwareRepositoryProvider(loggerFactory, changeListener);
    }

    /// <summary>
    /// Proven state of a database's EF Core migration history table.
    /// </summary>
    internal enum DatabaseMigrationState
    {
        /// <summary>The database itself does not exist (<c>3D000 invalid_catalog_name</c>).</summary>
        Absent,

        /// <summary>The database exists, with no applied EF Core migrations (or no history table, <c>42P01</c>).</summary>
        NoMigrations,

        /// <summary>The database exists and has at least one applied EF Core migration.</summary>
        Migrated,
    }

    /// <summary>
    /// Proven state of user tables in a database.
    /// </summary>
    internal enum DatabaseTableState
    {
        /// <summary>The database itself does not exist (<c>3D000 invalid_catalog_name</c>).</summary>
        Absent,

        /// <summary>The database exists and contains no tables outside PostgreSQL system schemas.</summary>
        Empty,

        /// <summary>The database exists and contains at least one table outside PostgreSQL system schemas.</summary>
        HasTables,
    }

    /// <inheritdoc />
    IRepositoryProvider IPersistenceContextProvider.RepositoryProvider => this.RepositoryProvider;

    /// <summary>
    /// Gets the repository provider.
    /// </summary>
    /// <value>
    /// The repository provider.
    /// </value>
    internal CacheAwareRepositoryProvider RepositoryProvider { get; private set; }

    /// <summary>Gets the PostgreSQL connection string for maintenance operations (if configured).</summary>
    /// <returns>Connection string or null.</returns>
    public static string? ResolveConnectionString() => ConnectionConfigurator.GetConnectionString<EntityDataContext>();

    /// <inheritdoc />
    public async Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            return !(await installationContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Enables PostgreSQL-backed per-account and per-character row persistence for HNMO feature stores.
    /// </summary>
    public void EnableHnmoRowPersistence()
    {
        var connectionString = ConnectionConfigurator.GetConnectionString<EntityDataContext>();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            HnmoPlayerStateRowStoreRegistry.ConfigurePostgresFactory(_ => new PostgresHnmoPlayerStateRowBackend(connectionString));
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(() => CreateOtherSeasonRowBackends(connectionString));
            HnmoPlayerStateRowStoreRegistry.ConfigureMissingDatabaseDetector(IsDatabaseAbsentException);
            ItemSerials.Configure(new PostgresItemSerialDatabase(connectionString));
            HNMO.Interfaces.ItemTraceRegistry.Configure(new PostgresItemTraceStore(connectionString), loadImmediately: false);
            HNMO.Interfaces.GiftItemRegistry.Configure(new PostgresGiftItemStore(connectionString));
            HNMO.Interfaces.GmCommandLogRegistry.Configure(new PostgresGmCommandLogStore(connectionString));
            HNMO.Interfaces.AuctionStoreRegistry.Configure(new PostgresItemAuctionStore(connectionString));
            NameDuplicateReportStore.ConfigurePersistentReader(() => PostgresBootstrap.GetDuplicateReportAsync(connectionString).GetAwaiter().GetResult());
            StorageOverflowNoticeStore.ConfigurePersistentBackend(new PostgresHnmoPlayerStateRowBackend(connectionString));
        }
    }

    /// <summary>
    /// Applies all pending updates to the database schema.
    /// </summary>
    public Task ApplyAllPendingUpdatesAsync() => this.ApplyAllPendingUpdatesAsync(recoverInterruptedSwap: true);

    private async Task ApplyAllPendingUpdatesAsync(bool recoverInterruptedSwap)
    {
        var connString = ResolveConnectionString();
        if (!string.IsNullOrWhiteSpace(connString))
        {
            var bootstrapLogger = this._loggerFactory.CreateLogger(typeof(PostgresBootstrap));
            if (SeasonDatabaseLogins.HasActiveProcessLoginOverride())
            {
                await using (var dataContext = new EntityDataContext())
                {
                    if ((await dataContext.Database.GetPendingMigrationsAsync().ConfigureAwait(false)).Any())
                    {
                        throw new InvalidOperationException(
                            "The database schema must be updated by the owner login before starting with a scoped season database login. Start via the launcher or run '--prepare-db' first.");
                    }
                }

                await using (var adminContext = new AdminAuth.AdminPanelContext())
                {
                    if ((await adminContext.Database.GetPendingMigrationsAsync().ConfigureAwait(false)).Any())
                    {
                        throw new InvalidOperationException(
                            "The admin database schema must be updated by the owner login before starting with a scoped season database login. Start via the launcher or run '--prepare-db' first.");
                    }

                    await AdminAuth.AdminRbacMigration.EnsureReadyAndMigratedAsync(adminContext).ConfigureAwait(false);
                }

                await PostgresBootstrap.EnsureSharedSchemaAsync(connString, bootstrapLogger).ConfigureAwait(false);
                await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(connString, bootstrapLogger).ConfigureAwait(false);
                await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(connString, logger: bootstrapLogger).ConfigureAwait(false);
                return;
            }

            await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
                connString,
                async conn =>
                {
                    await using var installationContext = new EntityDataContext();
                    await installationContext.Database.MigrateAsync().ConfigureAwait(false);
                    await using var adminContext = new AdminAuth.AdminPanelContext();
                    await adminContext.Database.MigrateAsync().ConfigureAwait(false);
                    await AdminAuth.AdminRbacMigration.EnsureReadyAndMigratedAsync(adminContext).ConfigureAwait(false);
                    await PostgresBootstrap.EnsureSharedSchemaUnlockedAsync(conn, connString, bootstrapLogger).ConfigureAwait(false);
                },
                bootstrapLogger,
                recoverInterruptedSwap: recoverInterruptedSwap).ConfigureAwait(false);
            await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(
                connString,
                this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
            await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
                connString,
                logger: this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
        }
        else
        {
            await using var installationContext = new EntityDataContext();
            await installationContext.Database.MigrateAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits until all database updates are applied.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            try
            {
                if (await this.DatabaseExistsAsync(cancellationToken).ConfigureAwait(false)
                    && await this.IsDatabaseUpToDateAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (DatabaseCheckFailedException)
            {
                // The database is not reachable yet; keep waiting until cancelled.
            }

            await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            try
            {
                if (await this.ConfigurationExistsAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (DatabaseCheckFailedException)
            {
                // The database is not reachable yet; keep waiting until cancelled.
            }

            await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
        }

        await Task.Delay(5000, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines if a <see cref="GameConfiguration"/> exists on the database.
    /// Returns <c>false</c> only when the database (<c>3D000</c>) or table (<c>42P01</c>) is absent,
    /// or when the table exists with zero rows. Any other failure throws <see cref="DatabaseCheckFailedException"/>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>True</c>, if a <see cref="GameConfiguration"/> exists; Otherwise, <c>false</c>.</returns>
    public async Task<bool> ConfigurationExistsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await this._probeConfigurationExistsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseCheckFailedException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsDatabaseAbsentException(ex) || IsUndefinedTableException(ex))
        {
            return false;
        }
        catch (Exception ex)
        {
            throw WrapCheckFailure("configuration", ex);
        }
    }

    /// <inheritdoc />
    public async Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default)
    {
        return await this.GetDatabaseMigrationStateAsync(cancellationToken).ConfigureAwait(false) == DatabaseMigrationState.Migrated;
    }

    /// <summary>
    /// Determines if the database already exists (it can be connected to) but holds no table at all,
    /// e.g. because the launcher created it empty before the first start of the server.
    /// Returns <c>false</c> only when the database is absent (<c>3D000</c>) or contains at least one table.
    /// Any other failure throws <see cref="DatabaseCheckFailedException"/>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>True</c>, if the database exists and has no tables; Otherwise, <c>false</c>.</returns>
    public async Task<bool> IsExistingDatabaseEmptyAsync(CancellationToken cancellationToken = default)
    {
        return await this.GetDatabaseTableStateAsync(cancellationToken).ConfigureAwait(false) == DatabaseTableState.Empty;
    }

    /// <summary>
    /// Classifies a realm's database state from its existence, emptiness, and configuration probes.
    /// </summary>
    /// <param name="databaseExistsAsync">Probe indicating whether EF migrations are present.</param>
    /// <param name="isExistingDatabaseEmptyAsync">Probe indicating whether the database exists with no tables.</param>
    /// <param name="configurationExistsAsync">Probe indicating whether a <see cref="GameConfiguration"/> exists.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The classified <see cref="WorldDatabaseSeedStatus"/>.</returns>
    public static async Task<WorldDatabaseSeedStatus> CheckWorldSeededAsync(
        Func<CancellationToken, Task<bool>> databaseExistsAsync,
        Func<CancellationToken, Task<bool>> isExistingDatabaseEmptyAsync,
        Func<CancellationToken, Task<bool>> configurationExistsAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(databaseExistsAsync);
        ArgumentNullException.ThrowIfNull(isExistingDatabaseEmptyAsync);
        ArgumentNullException.ThrowIfNull(configurationExistsAsync);

        if (!await databaseExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            return await isExistingDatabaseEmptyAsync(cancellationToken).ConfigureAwait(false)
                ? WorldDatabaseSeedStatus.Empty
                : WorldDatabaseSeedStatus.DatabaseMissing;
        }

        return await configurationExistsAsync(cancellationToken).ConfigureAwait(false)
            ? WorldDatabaseSeedStatus.Seeded
            : WorldDatabaseSeedStatus.Empty;
    }

    /// <summary>
    /// Checks whether the configured database is missing, empty/unseeded, or seeded with a <see cref="GameConfiguration"/>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current <see cref="WorldDatabaseSeedStatus"/>.</returns>
    public Task<WorldDatabaseSeedStatus> CheckWorldSeededAsync(CancellationToken cancellationToken = default)
        => CheckWorldSeededAsync(
            this.DatabaseExistsAsync,
            this.IsExistingDatabaseEmptyAsync,
            this.ConfigurationExistsAsync,
            cancellationToken);

    /// <summary>
    /// Decides if the first-time initialization has to drop the database before it builds it again.
    /// It returns <c>true</c> only when <paramref name="reinit"/> is requested, or when a successful
    /// connection and query proves the database exists, contains tables, and has no applied EF migrations
    /// (a half-built non-EF database). Check failures throw <see cref="DatabaseCheckFailedException"/>
    /// instead of causing a drop.
    /// </summary>
    /// <param name="reinit">A re-initialization was requested.</param>
    /// <param name="assumeExternallyProvisioned">The database is provisioned externally.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>True</c>, if the database must be dropped first; Otherwise, <c>false</c>.</returns>
    public async Task<bool> ShouldDropDatabaseForInitializationAsync(bool reinit, bool assumeExternallyProvisioned, CancellationToken cancellationToken = default)
    {
        if (reinit)
        {
            return true;
        }

        if (assumeExternallyProvisioned)
        {
            return false;
        }

        var tableState = await this.GetDatabaseTableStateAsync(cancellationToken).ConfigureAwait(false);
        if (tableState is DatabaseTableState.Absent or DatabaseTableState.Empty)
        {
            return false;
        }

        var migrationState = await this.GetDatabaseMigrationStateAsync(cancellationToken).ConfigureAwait(false);
        if (migrationState is DatabaseMigrationState.Absent or DatabaseMigrationState.Migrated)
        {
            return false;
        }

        // Only drop when a successful connection + query proved the database exists, has tables,
        // and has no applied EF migrations (a half-built non-EF database).
        return true;
    }

    /// <summary>
    /// Probes the database migration history table without swallowing connection or query errors.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The proven migration state.</returns>
    internal async Task<DatabaseMigrationState> GetDatabaseMigrationStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await this._probeMigrationStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseCheckFailedException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsDatabaseAbsentException(ex))
        {
            return DatabaseMigrationState.Absent;
        }
        catch (Exception ex) when (IsUndefinedTableException(ex))
        {
            return DatabaseMigrationState.NoMigrations;
        }
        catch (Exception ex)
        {
            throw WrapCheckFailure("migration state", ex);
        }
    }

    /// <summary>
    /// Probes the database table count without calling <see cref="Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade.CanConnectAsync"/>,
    /// so connection errors are never disguised as missing databases.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The proven table state.</returns>
    internal async Task<DatabaseTableState> GetDatabaseTableStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await this._probeTableStateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseCheckFailedException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsDatabaseAbsentException(ex))
        {
            return DatabaseTableState.Absent;
        }
        catch (Exception ex)
        {
            throw WrapCheckFailure("table state", ex);
        }
    }

    /// <summary>
    /// Finds the first <see cref="PostgresException"/> in an exception's inner chain or aggregate children.
    /// </summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns>The first <see cref="PostgresException"/> found, or <c>null</c>.</returns>
    private static PostgresException? FindPostgresException(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current is PostgresException postgresException)
            {
                return postgresException;
            }

            if (current is AggregateException aggregate)
            {
                for (var i = aggregate.InnerExceptions.Count - 1; i >= 0; i--)
                {
                    pending.Push(aggregate.InnerExceptions[i]);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }

        return null;
    }

    private static bool IsDatabaseAbsentException(Exception exception)
        => FindPostgresException(exception)?.SqlState == PostgresErrorCodes.InvalidCatalogName;

    private static bool IsUndefinedTableException(Exception exception)
        => FindPostgresException(exception)?.SqlState == PostgresErrorCodes.UndefinedTable;

    private static DatabaseCheckFailedException WrapCheckFailure(string checkName, Exception exception)
    {
        var sqlState = FindPostgresException(exception)?.SqlState;
        var suffix = string.IsNullOrEmpty(sqlState) ? string.Empty : $" (SQLSTATE {sqlState})";
        return new DatabaseCheckFailedException($"Could not check database {checkName}{suffix}.", exception, sqlState);
    }

    private static async Task<DatabaseMigrationState> DefaultProbeMigrationStateAsync(CancellationToken cancellationToken)
    {
        await using var installationContext = new EntityDataContext();
        var hasMigrations = await installationContext.Database.SqlQueryRaw<bool>(
            """
            SELECT EXISTS (SELECT 1 FROM public."__EFMigrationsHistory") AS "Value"
            """).FirstAsync(cancellationToken).ConfigureAwait(false);
        return hasMigrations ? DatabaseMigrationState.Migrated : DatabaseMigrationState.NoMigrations;
    }

    private static async Task<DatabaseTableState> DefaultProbeTableStateAsync(CancellationToken cancellationToken)
    {
        await using var installationContext = new EntityDataContext();
        var tables = await installationContext.Database.SqlQueryRaw<int>(
            """
            SELECT count(*)::int AS "Value" FROM information_schema.tables
            WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
            """).FirstAsync(cancellationToken).ConfigureAwait(false);
        return tables == 0 ? DatabaseTableState.Empty : DatabaseTableState.HasTables;
    }

    private static async Task<bool> DefaultProbeConfigurationExistsAsync(CancellationToken cancellationToken)
    {
        await using var installationContext = new EntityDataContext();
        return await installationContext.Set<GameConfiguration>().AnyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            return await installationContext.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            return await installationContext.Database.SqlQueryRaw<bool>(
                """
                   SELECT "AutoUpdateSchema" as "Value" FROM config."SystemConfiguration"
                   """).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Recreates the database by deleting and creating it again.
    /// </summary>
    /// <param name="dropExistingDatabase">
    /// If <see langword="true"/> (the default), the database is dropped and created again from scratch.
    /// If <see langword="false"/>, the existing database is kept and only its schema is built via
    /// migrations — required when the database is provisioned externally and the connecting role is
    /// not permitted to create or drop databases.
    /// </param>
    /// <returns>The disposable that should be disposed of when the data creation process is finished.</returns>
    public async Task<IDisposable> ReCreateDatabaseAsync(bool dropExistingDatabase = true)
    {
        var changePublisher = this._changeListener;
        this._changeListener = null;
        try
        {
            if (dropExistingDatabase)
            {
                if (SeasonDatabaseLogins.HasActiveProcessLoginOverride())
                {
                    throw new InvalidOperationException(
                        "Cannot drop and recreate a database while running under a scoped season database login. Start via the launcher or run '--prepare-db' first.");
                }

                PostgresBootstrap.ResetCacheForTests();
                try
                {
                    await using var installationContext = new EntityDataContext();
                    await installationContext.Database.EnsureDeletedAsync().ConfigureAwait(false);
                }
                catch (NpgsqlException)
                {
                    // That's expected for a fresh database
                }
            }

            // After a deliberate drop, a leftover copy of an earlier snapshot restore must not come back as the new database.
            await this.ApplyAllPendingUpdatesAsync(recoverInterruptedSwap: !dropExistingDatabase).ConfigureAwait(false);
            if (dropExistingDatabase)
            {
                await using var newDatabase = new EntityDataContext();
                await PostgresMissedWelcomeCoins.SkipOnNewDatabaseAsync(newDatabase.Database.GetConnectionString()!).ConfigureAwait(false);
            }

            // We create a new repository provider so that the previously loaded data is not effective anymore.
            this.ResetCache();
        }
        catch
        {
            this._changeListener = changePublisher;
            throw;
        }

        return new Disposable(() =>
        {
            this._changeListener = changePublisher;
        });
    }

    /// <summary>
    /// Resets the cache of this instance.
    /// </summary>
    public void ResetCache()
    {
        this.RepositoryProvider = new CacheAwareRepositoryProvider(this._loggerFactory, this._changeListener);
    }

    /// <inheritdoc />
    public IContext CreateNewContext()
    {
        var repositoryProvider = new NonCachingRepositoryProvider(this._loggerFactory, null, this._changeListener, this.RepositoryProvider.ContextStack);
        return new EntityFrameworkContext(new EntityDataContext(), this._loggerFactory, repositoryProvider, true, this._changeListener);
    }

    /// <inheritdoc />
    public IContext CreateNewContext(DataModel.Configuration.GameConfiguration gameConfiguration)
    {
        return new CachingEntityFrameworkContext(
            new EntityDataContext { CurrentGameConfiguration = gameConfiguration as GameConfiguration },
            this.RepositoryProvider,
            this._changeListener,
            this._loggerFactory.CreateLogger<CachingEntityFrameworkContext>());
    }

    /// <inheritdoc />
    public IPlayerContext CreateNewPlayerContext(DataModel.Configuration.GameConfiguration gameConfiguration)
    {
        return new PlayerContext(new AccountContext { CurrentGameConfiguration = gameConfiguration as GameConfiguration }, this.RepositoryProvider, this._loggerFactory.CreateLogger<PlayerContext>());
    }

    /// <inheritdoc />
    public IConfigurationContext CreateNewConfigurationContext()
    {
        return new GameConfigurationContext(this.RepositoryProvider, this._loggerFactory.CreateLogger<GameConfigurationContext>());
    }

    /// <inheritdoc />
    public IContext CreateNewTradeContext()
    {
        return new TradeAssetContext(new TradeContext(), this.RepositoryProvider, null, this._loggerFactory.CreateLogger<CachingEntityFrameworkContext>());
    }

    /// <inheritdoc />
    public IFriendServerContext CreateNewFriendServerContext()
    {
        return new FriendServerContext(new FriendContext(), this.RepositoryProvider, this._loggerFactory.CreateLogger<FriendServerContext>());
    }

    /// <inheritdoc/>
    public IGuildServerContext CreateNewGuildContext()
    {
        return new GuildServerContext(new GuildContext(), this.RepositoryProvider, this._loggerFactory.CreateLogger<GuildServerContext>());
    }

    /// <inheritdoc/>
    public IContext CreateNewTypedContext(Type editType, bool useCache, DataModel.Configuration.GameConfiguration? gameConfiguration = null)
    {
        if (!editType.IsConfigurationType() && gameConfiguration is null)
        {
            Debug.WriteLine($"Non-configuration type {editType} without game configuration");
        }

        if (useCache && gameConfiguration is null)
        {
            throw new ArgumentNullException(nameof(gameConfiguration), "When cache should be used, the game configuration must be provided.");
        }

        var dbContext = TypedContext.Create(editType);
        dbContext.CurrentGameConfiguration = gameConfiguration as GameConfiguration;
        if (useCache)
        {
            return new CachingEntityFrameworkContext(dbContext, this.RepositoryProvider, this._changeListener, this._loggerFactory.CreateLogger<CachingEntityFrameworkContext>());
        }

        var repositoryProvider = new NonCachingRepositoryProvider(this._loggerFactory, null, this._changeListener, this.RepositoryProvider.ContextStack);
        return new EntityFrameworkContext(dbContext, this._loggerFactory, repositoryProvider, true, this._changeListener);
    }

    private static IReadOnlyList<IHnmoPlayerStateRowBackend> CreateOtherSeasonRowBackends(string connectionString)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch
        {
            return [];
        }

        var currentDb = builder.Database;
        var result = new List<IHnmoPlayerStateRowBackend>();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            if (string.Equals(season.DatabaseName, currentDb, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var otherBuilder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = season.DatabaseName,
                Timeout = 2,
            };
            result.Add(new PostgresHnmoPlayerStateRowBackend(otherBuilder.ConnectionString));
        }

        return result;
    }
}