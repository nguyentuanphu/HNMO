// <copyright file="PersistenceContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Diagnostics;
using System.Threading;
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

    private IConfigurationChangeListener? _changeListener;

    /// <summary>
    /// Initializes a new instance of the <see cref="PersistenceContextProvider" /> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="changeListener">The change publisher.</param>
    public PersistenceContextProvider(ILoggerFactory loggerFactory, IConfigurationChangeListener? changeListener)
    {
        this._loggerFactory = loggerFactory;
        this._changeListener = changeListener;
        this.RepositoryProvider = new CacheAwareRepositoryProvider(loggerFactory, changeListener);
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
            ItemSerials.Configure(new PostgresItemSerialDatabase(connectionString));
            HNMO.Interfaces.ItemTraceRegistry.Configure(new PostgresItemTraceStore(connectionString));
            HNMO.Interfaces.GiftItemRegistry.Configure(new PostgresGiftItemStore(connectionString));
            HNMO.Interfaces.GmCommandLogRegistry.Configure(new PostgresGmCommandLogStore(connectionString));
            NameDuplicateReportStore.ConfigurePersistentReader(() => PostgresBootstrap.GetDuplicateReportAsync(connectionString).GetAwaiter().GetResult());
        }
    }

    /// <summary>
    /// Applies all pending updates to the database schema.
    /// </summary>
    public async Task ApplyAllPendingUpdatesAsync()
    {
        var connString = ResolveConnectionString();
        if (!string.IsNullOrWhiteSpace(connString))
        {
            await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
                connString,
                async conn =>
                {
                    await using var installationContext = new EntityDataContext();
                    await installationContext.Database.MigrateAsync().ConfigureAwait(false);
                    await PostgresBootstrap.EnsureSharedSchemaUnlockedAsync(conn, connString, this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
                }).ConfigureAwait(false);
            await MigrateAdminPanelUnderLockAsync(
                ConnectionConfigurator.GetConnectionString<AdminAuth.AdminPanelContext>(),
                static async () =>
                {
                    await using var adminContext = new AdminAuth.AdminPanelContext();
                    await adminContext.Database.MigrateAsync().ConfigureAwait(false);
                }).ConfigureAwait(false);
            await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(
                connString,
                this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
        }
        else
        {
            await using var installationContext = new EntityDataContext();
            await installationContext.Database.MigrateAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Resolves the connection string configured for <see cref="AdminAuth.AdminPanelContext"/>.</summary>
    /// <returns>The connection string, or <see langword="null"/> if unavailable.</returns>
    public static string? ResolveAdminPanelConnectionString()
        => ConnectionConfigurator.IsInitialized
            ? ConnectionConfigurator.GetConnectionString<AdminAuth.AdminPanelContext>()
            : null;

    /// <summary>
    /// Migrates <see cref="AdminAuth.AdminPanelContext"/> while holding a bootstrap advisory lock scoped to
    /// <paramref name="adminConnectionString"/> (the base <c>hnmo</c> database), never the realm database.
    /// Must be called outside any outer <see cref="PostgresBootstrap.WithDatabaseBootstrapLockAsync"/> scope.
    /// </summary>
    /// <param name="adminConnectionString">The connection string for <see cref="AdminAuth.AdminPanelContext"/>.</param>
    /// <param name="migrateAsync">Delegate running <c>adminContext.Database.MigrateAsync()</c>.</param>
    /// <param name="lockRunner">Optional lock runner override for tests.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the locked migration.</returns>
    public static Task MigrateAdminPanelUnderLockAsync(
        string? adminConnectionString,
        Func<Task> migrateAsync,
        Func<string, Func<NpgsqlConnection, Task>, CancellationToken, Task>? lockRunner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(migrateAsync);
        if (string.IsNullOrWhiteSpace(adminConnectionString))
        {
            return migrateAsync();
        }

        var runner = lockRunner ?? PostgresBootstrap.WithDatabaseBootstrapLockAsync;
        return runner(adminConnectionString, _ => migrateAsync(), cancellationToken);
    }

    /// <summary>
    /// Waits until all database updates are applied.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default)
    {
        while (!await this.DatabaseExistsAsync(cancellationToken).ConfigureAwait(false)
               || !await this.IsDatabaseUpToDateAsync(cancellationToken).ConfigureAwait(false))
        {
            await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
        }

        while (!await this.ConfigurationExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
        }

        await Task.Delay(5000, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines if a <see cref="GameConfiguration"/> exists on the database.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>True</c>, if a <see cref="GameConfiguration"/> exists; Otherwise, <c>false</c>.</returns>
    public async Task<bool> ConfigurationExistsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            return await installationContext.Set<GameConfiguration>().AnyAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            return (await installationContext.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Determines if the database already exists (it can be connected to) but holds no table at all,
    /// e.g. because the launcher created it empty before the first start of the server.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>True</c>, if the database exists and has no tables; Otherwise, <c>false</c>.</returns>
    public async Task<bool> IsExistingDatabaseEmptyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var installationContext = new EntityDataContext();
            if (!await installationContext.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var tables = await installationContext.Database.SqlQueryRaw<int>(
                """
                SELECT count(*)::int AS "Value" FROM information_schema.tables
                WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
                """).FirstAsync(cancellationToken).ConfigureAwait(false);
            return tables == 0;
        }
        catch
        {
            return false;
        }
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
    /// It does not when the database is provisioned externally, or when it exists and is still empty
    /// (a requested re-initialization and a database with any table always drop it).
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

        if (assumeExternallyProvisioned
            || await this.IsExistingDatabaseEmptyAsync(cancellationToken).ConfigureAwait(false)
            || await this.DatabaseExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Only drop uninitialized half-built non-EF databases.
        return true;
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
    public Task<IDisposable> ReCreateDatabaseAsync(bool dropExistingDatabase = true)
        => this.ReCreateDatabaseAndInitializeAsync(dropExistingDatabase, initializeDataAsync: null);

    /// <summary>
    /// Recreates the database (optionally dropping it) and runs <paramref name="initializeDataAsync"/> under a single
    /// bootstrap advisory lock sequence so no concurrent node can race between drop, migrate, and seed.
    /// </summary>
    /// <param name="dropExistingDatabase">Whether to drop an existing database before migrating.</param>
    /// <param name="initializeDataAsync">Optional data initialization delegate executed while holding the lock.</param>
    /// <returns>The disposable restoring change listeners after initialization finishes.</returns>
    public async Task<IDisposable> ReCreateDatabaseAndInitializeAsync(bool dropExistingDatabase, Func<Task>? initializeDataAsync)
    {
        var changePublisher = this._changeListener;
        this._changeListener = null;
        try
        {
            var connString = ResolveConnectionString();
            if (!string.IsNullOrWhiteSpace(connString))
            {
                await PostgresBootstrap.WithDatabaseRecreateBootstrapLockAsync(
                    connString,
                    dropExistingDatabase
                        ? async () =>
                        {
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
                        : null,
                    async conn =>
                    {
                        await using var installationContext = new EntityDataContext();
                        await installationContext.Database.MigrateAsync().ConfigureAwait(false);
                        await PostgresBootstrap.EnsureSharedSchemaUnlockedAsync(conn, connString, this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
                        this.ResetCache();
                        if (initializeDataAsync is not null)
                        {
                            await initializeDataAsync().ConfigureAwait(false);
                        }
                    }).ConfigureAwait(false);

                await MigrateAdminPanelUnderLockAsync(
                    ConnectionConfigurator.GetConnectionString<AdminAuth.AdminPanelContext>(),
                    static async () =>
                    {
                        await using var adminContext = new AdminAuth.AdminPanelContext();
                        await adminContext.Database.MigrateAsync().ConfigureAwait(false);
                    }).ConfigureAwait(false);
                await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(
                    connString,
                    this._loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
            }
            else
            {
                if (dropExistingDatabase)
                {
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

                await this.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
                this.ResetCache();
                if (initializeDataAsync is not null)
                {
                    await initializeDataAsync().ConfigureAwait(false);
                }
            }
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
}