// <copyright file="PersistenceContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>Creates the contexts for a database of PostgreSQL, and creates and updates this database.</summary>
/// <param name="loggerFactory">Creates the loggers of the contexts.</param>
/// <param name="changePublisher">Gets the changes of the configuration after they are stored.</param>
/// <remarks>The connections come from the <see cref="ConnectionConfigurator"/>, which is asked for each new context.</remarks>
public class PersistenceContextProvider(ILoggerFactory loggerFactory, IConfigurationChangePublisher? changePublisher = null) : IMigratableDatabaseContextProvider, IInterruptedRestoreRecovery, IDatabaseIdentityProvider
{
    private const string SchemasWithTables = """
        SELECT DISTINCT n.nspname::text AS "Value"
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind IN ('r', 'p') AND c.relname <> {0} AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\_%'
        """;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly CacheAwareRepositoryProvider _repositoryProvider = new(CreateOwnerContext, () => new ConfigurationContext(ConnectionConfigurator.GetOptions(typeof(ConfigurationContext))));
    private readonly NonCachingRepositoryProvider _directProvider = new(CreateOwnerContext);
    private readonly ILogger _logger = loggerFactory.CreateLogger<PersistenceContextProvider>();
    private readonly Lock _gateLock = new();
    private readonly Lock _noticesLock = new();
    private readonly List<InterruptedRestoreNotice> _notices = [];
    private readonly HashSet<(InterruptedRestoreNoticeKind Kind, string DatabaseName, string? CopyName)> _loggedNotices = [];
    private TaskCompletionSource? _gate;
    private int _closedCount;

    /// <inheritdoc />
    public IRepositoryProvider RepositoryProvider => this._repositoryProvider;

    /// <inheritdoc />
    public string? DatabaseKey
    {
        get
        {
            try
            {
                var builder = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.ResolveConnectionString(typeof(TypedContext)));
                if (string.IsNullOrWhiteSpace(builder.Database))
                {
                    return null;
                }

                return $"{builder.Host?.Trim().ToLowerInvariant()}:{builder.Port}/{builder.Database.Trim().ToLowerInvariant()}";
            }
#pragma warning disable CA1031 // Missing or malformed settings simply disable cross-process keying.
            catch (Exception)
#pragma warning restore CA1031
            {
                return null;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<InterruptedRestoreNotice> Notices
    {
        get
        {
            lock (this._noticesLock)
            {
                return [.. this._notices];
            }
        }
    }

    /// <summary>Gets what connects HNMO's own stores with this database: the state of players and accounts, serials and traces of items, gifts, the log of the commands, auctions, and notices.</summary>
    public Action? ConnectRowStores { get; init; }

    private ConfigurationChangeListener ChangeListener => new(this._repositoryProvider, changePublisher ?? IConfigurationChangePublisher.None);

    /// <summary>Connects HNMO's own stores with the database. The start calls it once, before it looks at the database. It creates no tables.</summary>
    public void EnableHnmoRowPersistence() => this.ConnectRowStores?.Invoke();

    /// <inheritdoc />
    public IContext CreateNewContext() => new EntityFrameworkContext(CreateOwnerContext(), this._repositoryProvider, loggerFactory.CreateLogger<EntityFrameworkContext>(), this.ChangeListener);

    /// <inheritdoc />
    /// <remarks>This context loads everything itself, so that the given configuration isn't used.</remarks>
    public IContext CreateNewContext(GameConfiguration gameConfiguration) => this.CreateNewContext();

    /// <inheritdoc />
    public IConfigurationContext CreateNewConfigurationContext()
        => new GameConfigurationContext(new(ConnectionConfigurator.GetOptions(typeof(ConfigurationContext))), this._repositoryProvider, loggerFactory.CreateLogger<GameConfigurationContext>());

    /// <inheritdoc />
    /// <remarks>HNMO has its own context for the trade, which takes the place of this one.</remarks>
    public IContext CreateNewTradeContext()
        => new CachingEntityFrameworkContext(new TradeContext(ConnectionConfigurator.GetOptions(typeof(TradeContext))), this._repositoryProvider, loggerFactory.CreateLogger<CachingEntityFrameworkContext>());

    /// <inheritdoc />
    public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        => new PlayerContext(new(ConnectionConfigurator.GetOptions(typeof(AccountContext))), this._repositoryProvider, loggerFactory.CreateLogger<PlayerContext>());

    /// <inheritdoc />
    public IFriendServerContext CreateNewFriendServerContext()
        => new FriendServerContext(new(ConnectionConfigurator.GetOptions(typeof(FriendContext))), this._directProvider, loggerFactory.CreateLogger<FriendServerContext>());

    /// <inheritdoc />
    public IGuildServerContext CreateNewGuildContext()
        => new GuildServerContext(new(ConnectionConfigurator.GetOptions(typeof(GuildContext))), this._directProvider, loggerFactory.CreateLogger<GuildServerContext>());

    /// <inheritdoc />
    /// <remarks>New objects of the type belong to the given configuration.</remarks>
    public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
    {
        var context = TypedContext.Create(editType, ConnectionConfigurator.GetOptions(typeof(TypedContext)));
        context.CurrentGameConfigurationId = gameConfiguration?.GetId();
        return useCache
            ? new CachingEntityFrameworkContext(context, this._repositoryProvider, loggerFactory.CreateLogger<CachingEntityFrameworkContext>(), this.ChangeListener)
            : new EntityFrameworkContext(context, this._repositoryProvider, loggerFactory.CreateLogger<EntityFrameworkContext>(), this.ChangeListener);
    }

    /// <inheritdoc />
    /// <remarks>A server which answers that it doesn't know the database can be reached.</remarks>
    public async Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await this.DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DatabaseCheckFailedException ex)
        {
            this._logger.LogDebug(ex, "The database can't be reached.");
            return false;
        }
    }

    /// <inheritdoc />
    /// <remarks>Both the database of this realm and the one which all realms share are looked up.</remarks>
    public async Task RecoverInterruptedRestoreAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            foreach (var connectionString in GetDatabases())
            {
                await using (await PostgresBootstrap.LockAsync(connectionString, cancellationToken).ConfigureAwait(false))
                {
                    await RestoreCopies.RecoverAsync(connectionString, this._logger, cancellationToken, this.TryRecordNotice, this.PruneCleanupNotices).ConfigureAwait(false);
                }
            }
        }
        catch (NpgsqlException ex)
        {
            throw new DatabaseCheckFailedException("The database couldn't be checked.", ex) { SqlState = ex.SqlState };
        }
    }

    /// <inheritdoc />
    /// <remarks>A database which refuses connections is there: a restore was interrupted.</remarks>
    /// <exception cref="DatabaseCheckFailedException">The server gave no answer, or an error.</exception>
    public Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default) => CheckAsync(
        async context =>
        {
            await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            return true;
        },
        state => state switch
        {
            PostgresErrorCodes.InvalidCatalogName => false,
            PostgresErrorCodes.ObjectNotInPrerequisiteState => true,
            _ => null,
        });

    /// <inheritdoc />
    /// <exception cref="DatabaseCheckFailedException">The server gave no answer, or an error.</exception>
    public Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default) => CheckAsync(
        async context =>
        {
            await using var administration = new AdminPanelContext(ConnectionConfigurator.GetOptions(typeof(AdminPanelContext)));
            return !(await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any()
                && !(await administration.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
        },
        state => state is PostgresErrorCodes.InvalidCatalogName ? false : null);

    /// <inheritdoc />
    /// <remarks>Only the setting itself can switch it off. Unconfirmed: a database without it, which has no first data yet, is updated.</remarks>
    /// <exception cref="DatabaseCheckFailedException">The server gave no answer, or an error.</exception>
    public Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default) => CheckAsync(
        async context => (await context.Database.SqlQueryRaw<bool>("SELECT \"AutoUpdateSchema\" AS \"Value\" FROM config.\"SystemConfiguration\"").ToListAsync(cancellationToken).ConfigureAwait(false)) is not [false, ..],
        state => state is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.UndefinedTable ? true : null);

    /// <inheritdoc />
    /// <remarks>The database which all realms share comes first, so that a realm can run without the main one.</remarks>
    /// <exception cref="UnknownDatabaseException">There is a database which something else has made. Nothing was changed.</exception>
    public Task ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken = default) => this.UpdateDatabasesAsync(false, cancellationToken);

    /// <summary>Lets everyone who calls <see cref="WaitForUpdatedDatabaseAsync"/> wait until the result is disposed.</summary>
    /// <returns>The object which ends the waiting.</returns>
    public IDisposable WaitForUpdatedDatabase()
    {
        lock (this._gateLock)
        {
            this._closedCount++;
            this._gate ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return new GateHandle(this);
    }

    /// <inheritdoc />
    /// <remarks>An error of the database doesn't end the waiting.</remarks>
    public async Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            while (this.GetGate() is { } gate)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                if (await this.IsDatabaseUpToDateAsync(cancellationToken).ConfigureAwait(false) && this.GetGate() is null)
                {
                    return;
                }
            }
            catch (DatabaseCheckFailedException ex)
            {
                this._logger.LogDebug(ex, "The database can't be checked yet.");
            }

            await Task.Delay(CheckInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Only the database of this realm is deleted. Who waits for the database waits until the result is disposed.
    /// Without the flag, nothing is deleted, and the database only gets its updates. With it, an old database of an interrupted restore stays where it is.
    /// </remarks>
    public async Task<IDisposable> ReCreateDatabaseAsync(bool recreate = true)
    {
        var handle = this.WaitForUpdatedDatabase();
        try
        {
            if (recreate)
            {
                NpgsqlConnection.ClearAllPools();
                await PostgresBootstrap.DeleteDatabaseAsync(ConnectionConfigurator.ResolveConnectionString(typeof(EntityDataContext)), CancellationToken.None).ConfigureAwait(false);
            }

            await this.UpdateDatabasesAsync(recreate, CancellationToken.None).ConfigureAwait(false);
            if (recreate)
            {
                await PostgresBootstrap.MarkMissedWelcomeCoinsAsync(ConnectionConfigurator.SharedDatabaseConnectionString(), CancellationToken.None).ConfigureAwait(false);
            }

            this.ResetCache();
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void ResetCache() => this._repositoryProvider.ResetCache();

    /// <summary>Forgets the objects which were loaded, and loads the configuration anew.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task ResetCacheAsync(CancellationToken cancellationToken = default)
    {
        this.ResetCache();
        await this._repositoryProvider.EnsureCachesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the database which all realms share, and the one of this realm, if it's another one.</summary>
    private static IReadOnlyList<string> GetDatabases()
    {
        var own = ConnectionConfigurator.ResolveConnectionString(typeof(EntityDataContext));
        var shared = ConnectionConfigurator.SharedDatabaseConnectionString();
        return new NpgsqlConnectionStringBuilder(shared).Database == new NpgsqlConnectionStringBuilder(own).Database ? [own] : [shared, own];
    }

    private static EntityDataContext CreateOwnerContext() => new(ConnectionConfigurator.GetOptions(typeof(EntityDataContext)));

    /// <summary>Asks the database. The error doesn't tell the login, but the code of the database.</summary>
    private static async Task<bool> CheckAsync(Func<EntityDataContext, Task<bool>> check, Func<string, bool?> getAnswer)
    {
        await using var context = CreateOwnerContext();
        try
        {
            return await check(context).ConfigureAwait(false);
        }
        catch (Exception ex) when (FindError(ex) is { } error)
        {
            return error.SqlState is { } state && getAnswer(state) is { } answer
                ? answer
                : throw new DatabaseCheckFailedException("The database couldn't be checked.", ex) { SqlState = error.SqlState };
        }
    }

    /// <summary>Checks that a database is missing, empty, or made by the migrations of this program.</summary>
    /// <remarks>The tables are looked up first: a migration stores its tables and its history at once.</remarks>
    private static async Task EnsureOwnDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var game = CreateOwnerContext();
        await using var administration = new AdminPanelContext(ConnectionConfigurator.GetOptions(typeof(AdminPanelContext)));
        game.Database.SetConnectionString(connectionString);
        administration.Database.SetConnectionString(connectionString);
        List<string> schemas;
        try
        {
            schemas = await game.Database.SqlQueryRaw<string>(SchemasWithTables, AdminPanelContext.HistoryTableName).ToListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            return;
        }

        if ((schemas.Exists(x => x != AdminPanelContext.SchemaName) && !await IsKnownOrLegacy109GameAsync(game).ConfigureAwait(false))
            || (schemas.Contains(AdminPanelContext.SchemaName) && !await IsKnownAsync(administration).ConfigureAwait(false)))
        {
            throw new UnknownDatabaseException(new NpgsqlConnectionStringBuilder(connectionString).Database ?? string.Empty);
        }

        async Task<bool> IsKnownAsync(DbContext context)
            => (await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).Intersect(context.Database.GetMigrations()).Any();

        async Task<bool> IsKnownOrLegacy109GameAsync(DbContext context)
        {
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            var kind = LegacyDatabaseUpgrade.Classify(applied);
            return kind is MigrationHistoryKind.Baseline or MigrationHistoryKind.Legacy109;
        }
    }

    private static NpgsqlException? FindError(Exception? exception)
    {
        while (exception is not (null or NpgsqlException))
        {
            exception = exception.InnerException;
        }

        return exception as NpgsqlException;
    }

    private async Task UpdateDatabasesAsync(bool isNew, CancellationToken cancellationToken)
    {
        // Both are checked before anything changes.
        var databases = GetDatabases();
        foreach (var connectionString in databases)
        {
            await EnsureOwnDatabaseAsync(connectionString, cancellationToken).ConfigureAwait(false);
        }

        foreach (var (index, connectionString) in databases.Index())
        {
            await this.UpdateDatabaseAsync(connectionString, index == 0, isNew && index == databases.Count - 1, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task UpdateDatabaseAsync(string connectionString, bool hasAdministration, bool isNew, CancellationToken cancellationToken)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        this._logger.LogInformation("The database {Name} is updated.", name);
        await using (await PostgresBootstrap.LockAsync(connectionString, cancellationToken).ConfigureAwait(false))
        {
            if (!isNew)
            {
                await RestoreCopies.RecoverAsync(connectionString, this._logger, cancellationToken, this.TryRecordNotice, this.PruneCleanupNotices).ConfigureAwait(false);
            }

            await PostgresBootstrap.CreateDatabaseAsync(connectionString, cancellationToken).ConfigureAwait(false);
            if (!isNew)
            {
                await LegacyDatabaseUpgrade.TryUpgradeFromLegacy109Async(connectionString, this._logger, cancellationToken).ConfigureAwait(false);
            }

            await CleanUpCopiesAsync().ConfigureAwait(false);
            await using (var context = CreateOwnerContext())
            {
                context.Database.SetConnectionString(connectionString);
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            if (hasAdministration)
            {
                await using var administration = new AdminPanelContext(ConnectionConfigurator.GetOptions(typeof(AdminPanelContext)));
                await administration.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            await PostgresBootstrap.EnsureBootstrappedAsync(connectionString, ConnectionConfigurator.GetRoleName(DatabaseRole.Account), cancellationToken).ConfigureAwait(false);
        }

        this._logger.LogInformation("The database {Name} is up to date.", name);

        // Copies are only deleted when it's sure that this database has data.
        async Task CleanUpCopiesAsync()
        {
            await using var context = CreateOwnerContext();
            context.Database.SetConnectionString(connectionString);
            if ((await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any())
            {
                await RestoreCopies.CleanUpAsync(
                    connectionString,
                    this._logger,
                    cancellationToken,
                    this.TryRecordNotice,
                    this.ClearCleanupNotice,
                    this.PruneCleanupNotices).ConfigureAwait(false);
            }
        }
    }

    private bool TryRecordNotice(InterruptedRestoreNotice notice)
    {
        lock (this._noticesLock)
        {
            this._notices.RemoveAll(x =>
                x.Kind == notice.Kind
                && string.Equals(x.DatabaseName, notice.DatabaseName, StringComparison.Ordinal)
                && string.Equals(x.CopyName, notice.CopyName, StringComparison.Ordinal));
            this._notices.Add(notice);
            return this._loggedNotices.Add((notice.Kind, notice.DatabaseName, notice.CopyName));
        }
    }

    private void ClearCleanupNotice(string databaseName, string copyName)
    {
        lock (this._noticesLock)
        {
            this._notices.RemoveAll(x =>
                x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy
                && string.Equals(x.DatabaseName, databaseName, StringComparison.Ordinal)
                && string.Equals(x.CopyName, copyName, StringComparison.Ordinal));
        }
    }

    private void PruneCleanupNotices(string databaseName, IReadOnlySet<string> presentNames)
    {
        lock (this._noticesLock)
        {
            this._notices.RemoveAll(x =>
                x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy
                && string.Equals(x.DatabaseName, databaseName, StringComparison.Ordinal)
                && x.CopyName is not null
                && !presentNames.Contains(x.CopyName));
        }
    }

#pragma warning disable VSTHRD200 // It gives the task which others wait for.
    private Task? GetGate()
    {
        lock (this._gateLock)
        {
            return this._gate?.Task;
        }
    }
#pragma warning restore VSTHRD200

    private void OpenGate()
    {
        TaskCompletionSource? gate = null;
        lock (this._gateLock)
        {
            if (--this._closedCount == 0)
            {
                (gate, this._gate) = (this._gate, null);
            }
        }

        gate?.SetResult();
    }

    private sealed class GateHandle(PersistenceContextProvider owner) : IDisposable
    {
        private int _isDisposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._isDisposed, 1) == 0)
            {
                owner.OpenGate();
            }
        }
    }
}
