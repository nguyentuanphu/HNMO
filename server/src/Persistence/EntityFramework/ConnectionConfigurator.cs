// <copyright file="ConnectionConfigurator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx.Synchronous;
using Npgsql;

/// <summary>
/// The database roles.
/// </summary>
public enum DatabaseRole
{
    /// <summary>
    /// The admin role which can create databases and other roles.
    /// </summary>
    Admin,

    /// <summary>
    /// The account role which can load and save account data.
    /// </summary>
    Account,

    /// <summary>
    /// The role which can load configuration data.
    /// </summary>
    Configuration,

    /// <summary>
    /// The role which can load guild data.
    /// </summary>
    Guild,

    /// <summary>
    /// The role which can load friend data.
    /// </summary>
    Friend,
}

/// <summary>
/// The database connection configurator which loads the configuration from a file.
/// TODO: Make class non-static.
/// </summary>
public static class ConnectionConfigurator
{
    private static IDatabaseConnectionSettingProvider? _provider;

    /// <summary>
    /// Gets a value indicating whether this instance is initialized.
    /// </summary>
    public static bool IsInitialized => _provider is not null;

    private static IDatabaseConnectionSettingProvider Provider => _provider ?? throw new InvalidOperationException("Call Initialize before.");

    /// <summary>
    /// Initializes this instance.
    /// </summary>
    /// <param name="provider">The <see cref="IDatabaseConnectionSettingProvider"/> which provides the required connection settings.</param>
    public static void Initialize(IDatabaseConnectionSettingProvider provider)
    {
        if (_provider is not null)
        {
            throw new InvalidOperationException("provider is initialized already");
        }

        _provider = provider;
    }

    /// <summary>
    /// Gets the name of the role from the configured connection string.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <returns>The name of the role from the configured connection string.</returns>
    public static string GetRoleName(DatabaseRole role)
    {
        Provider.Initialization?.WaitWithoutException();
        var settings = Provider.GetConnectionSetting(GetContextTypeOfRole(role));
        return new NpgsqlConnectionStringBuilder(settings.ConnectionString!).Username ?? string.Empty;
    }

    /// <summary>
    /// Gets the password password of the role from the configured connection string.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <returns>The password password of the role from the configured connection string.</returns>
    public static string GetRolePassword(DatabaseRole role)
    {
        Provider.Initialization?.WaitWithoutException();
        var settings = Provider.GetConnectionSetting(GetContextTypeOfRole(role));
        return new NpgsqlConnectionStringBuilder(settings.ConnectionString!).Password ?? string.Empty;
    }

    /// <summary>
    /// Uses the given provider instead of the current one, until the returned object is disposed.
    /// Only meant for tests which work with a database of their own.
    /// </summary>
    /// <param name="provider">The provider to use meanwhile.</param>
    /// <returns>The object which brings back the previous provider when it's disposed.</returns>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static IDisposable UseTemporarily(IDatabaseConnectionSettingProvider provider)
    {
        var previous = _provider;
        _provider = provider;
        return new Nito.Disposables.Disposable(() => _provider = previous);
    }

    /// <summary>
    /// Gets the configured connection string of the specified context type.
    /// </summary>
    /// <typeparam name="TContext">The type of the context.</typeparam>
    /// <returns>The configured connection string of the specified context type.</returns>
    internal static string GetConnectionString<TContext>()
        where TContext : DbContext
    {
        Provider.Initialization?.WaitWithoutException();
        return Effective(typeof(TContext), Provider.GetConnectionSetting(typeof(TContext)).ConnectionString!);
    }

    /// <summary>
    /// Gets whether the configured connection string of the specified context type sets its pool size itself.
    /// </summary>
    /// <typeparam name="TContext">The type of the context.</typeparam>
    /// <returns><c>true</c>, if the host set the pool size.</returns>
    public static bool HostSetsPoolSize<TContext>()
        where TContext : DbContext
    {
        Provider.Initialization?.WaitWithoutException();
        return DatabaseConnectionLimits.SetsPoolSize(Provider.GetConnectionSetting(typeof(TContext)).ConnectionString);
    }

    /// <summary>
    /// Gets the pool size which a connection string of the specified context type gets, unless it sets one itself.
    /// The pools of all contexts of all programs stay well below the connections the HNMO folder's PostgreSQL allows,
    /// and smaller in proportion when the launcher started it with fewer, see <see cref="DatabaseConnectionLimits"/>.
    /// </summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The pool size.</returns>
    public static int PoolSizeFor(Type contextType) => DatabaseConnectionLimits.PoolSize(ShippedPoolSizeFor(contextType, HnmoSeasonInstance.IsSecondary));

    /// <summary>
    /// Gets the pool size of the specified context type at <see cref="DatabaseConnectionLimits.ServerMaxConnections"/>.
    /// </summary>
    /// <param name="contextType">The type of the context.</param>
    /// <param name="secondaryProgram">Whether this is a Season 9 or Arena program, whose admin panel uses the Season 6.3
    /// database: a pool of its own (<see cref="ConfigFileDatabaseConnectionStringProvider"/>).</param>
    /// <returns>The pool size.</returns>
    public static int ShippedPoolSizeFor(Type contextType, bool secondaryProgram)
        => ShippedPoolSizeFor(contextType, secondaryProgram, DatabaseConnectionLimits.ActiveProgramCount);

    /// <summary>
    /// Gets the pool size of the specified context type for <paramref name="programCount"/> enabled server programs.
    /// </summary>
    /// <param name="contextType">The type of the context.</param>
    /// <param name="secondaryProgram">Whether this is a secondary program (Season 9, Arena, or Classic 0.97d).</param>
    /// <param name="programCount">Enabled server program count (1..4).</param>
    /// <returns>The pool size.</returns>
    public static int ShippedPoolSizeFor(Type contextType, bool secondaryProgram, int programCount)
    {
        if (contextType.IsAssignableTo(typeof(AccountContext)) || contextType.IsAssignableTo(typeof(TradeContext)))
        {
            return DatabaseConnectionLimits.AccountPoolSizeFor(programCount);
        }

        if (contextType.IsAssignableTo(typeof(ConfigurationContext))
            || contextType.IsAssignableTo(typeof(FriendContext))
            || contextType.IsAssignableTo(typeof(GuildContext)))
        {
            return DatabaseConnectionLimits.SmallPoolSizeFor(programCount);
        }

        if (secondaryProgram && contextType.Name == "AdminPanelContext")
        {
            return DatabaseConnectionLimits.AdminCrossDatabasePoolSizeFor(programCount);
        }

        return DatabaseConnectionLimits.MainPoolSizeFor(programCount);
    }

    /// <summary>
    /// The connection string a context of the specified type connects with: the configured one, with the pool size of
    /// its kind, the wait for a pool connection (<see cref="DatabaseConnectionLimits.PoolWaitSeconds"/>) and the lock
    /// timeout, each unless the configured one sets it.
    /// </summary>
    /// <param name="contextType">The type of the context.</param>
    /// <param name="connectionString">The configured connection string.</param>
    /// <returns>The connection string.</returns>
    public static string Effective(Type contextType, string connectionString)
        => WithLockTimeout(DatabaseConnectionLimits.WithPoolWait(DatabaseConnectionLimits.WithPoolSize(connectionString, PoolSizeFor(contextType))));

    /// <summary>
    /// The connection string of the shared database (login tickets, Arena points, shared accounts and coins), built
    /// from the owner's connection string: the shared database, a pool of its own (unless the host set a pool size)
    /// and the wait for a pool connection (unless the host set a <c>Timeout</c>).
    /// </summary>
    /// <param name="ownerConnectionString">The owner's connection string, as the program connects with it.</param>
    /// <param name="hostSetsPoolSize">Whether the host set the pool size in the configured connection string.</param>
    /// <returns>The connection string of the shared database.</returns>
    public static string SharedDatabaseConnectionString(string ownerConnectionString, bool hostSetsPoolSize)
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionLimits.WithPoolWait(ownerConnectionString));
        builder.Database = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        if (!hostSetsPoolSize)
        {
            builder.MaxPoolSize = DatabaseConnectionLimits.PoolSize(
                DatabaseConnectionLimits.SharedDatabasePoolSizeFor(DatabaseConnectionLimits.ActiveProgramCount));
        }

        return WithLockTimeout(builder.ToString());
    }

    /// <summary>
    /// Reads the <c>max_connections</c> of the configured PostgreSQL once at the start, when the launcher didn't pass
    /// it (a host's own PostgreSQL, or a database whose limit the launcher couldn't read), so that the pools fit it
    /// (<see cref="DatabaseConnectionLimits.DetectedServerConnections"/>). Call it before any context connects: the pool
    /// sizes are part of the connection strings. When it can't be read, the pools for
    /// <see cref="DatabaseConnectionLimits.ServerMaxConnections"/> are used, with a warning.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <c>max_connections</c> read; <c>null</c>, if the launcher passed it or it couldn't be read.</returns>
    public static async Task<int?> DetectServerConnectionsAsync(ILogger logger, CancellationToken cancellationToken = default)
    {
        if (DatabaseConnectionLimits.LauncherPassedServerConnections)
        {
            return null;
        }

        Provider.Initialization?.WaitWithoutException();
        return await DetectServerConnectionsAsync(Provider.GetConnectionSetting(typeof(EntityDataContext)).ConnectionString, logger, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the <c>max_connections</c> of the PostgreSQL of the connection string (in its database, or in
    /// <c>postgres</c> while that doesn't exist yet), without a pool, and keeps it in
    /// <see cref="DatabaseConnectionLimits.DetectedServerConnections"/>.
    /// </summary>
    /// <param name="connectionString">The owner's configured connection string.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <c>max_connections</c> read; <c>null</c>, if it couldn't be read.</returns>
    public static async Task<int?> DetectServerConnectionsAsync(string? connectionString, ILogger logger, CancellationToken cancellationToken = default)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, Timeout = 5 };
            int? shown = null;
            foreach (var database in new[] { builder.Database, "postgres" }.Where(d => !string.IsNullOrEmpty(d)).Distinct())
            {
                builder.Database = database;
                try
                {
                    await using var connection = new NpgsqlConnection(builder.ConnectionString);
                    await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await using var command = connection.CreateCommand();
                    command.CommandText = "SHOW max_connections";
                    var value = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                    shown = DatabaseConnectionLimits.TryParseServerConnections(value, out var parsed) ? parsed : null;
                    break;
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
                {
                    // The program's database doesn't exist yet (its first start): ask the maintenance database.
                }
            }

            if (shown is { } maxConnections)
            {
                DatabaseConnectionLimits.DetectedServerConnections = maxConnections;
                logger.LogInformation("PostgreSQL runs with max_connections={MaxConnections}; the connection pools fit it.", maxConnections);
                return maxConnections;
            }

            logger.LogWarning("PostgreSQL's max_connections couldn't be read; the connection pools are sized for {MaxConnections}.", DatabaseConnectionLimits.ServerMaxConnections);
            return null;
        }
        catch (Exception ex) when (ex is NpgsqlException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            logger.LogWarning(ex, "PostgreSQL's max_connections couldn't be read ({Reason}); the connection pools are sized for {MaxConnections}.", ex.Message, DatabaseConnectionLimits.ServerMaxConnections);
            return null;
        }
    }

    /// <summary>
    /// Logs the chosen PostgreSQL connection pool profile and per-role pool sizes for the current server startup.
    /// </summary>
    /// <param name="logger">The destination logger.</param>
    /// <param name="secondaryProgramOverride">Optional override specifying whether this process acts as a secondary realm.</param>
    public static void LogPoolConfiguration(ILogger logger, bool? secondaryProgramOverride = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var programCount = DatabaseConnectionLimits.ActiveProgramCount;
        var serverConnections = DatabaseConnectionLimits.ServerConnections;
        var isSecondary = secondaryProgramOverride ?? HnmoSeasonInstance.IsSecondary;
        var isCompact = DatabaseConnectionLimits.IsCompactForProgramCount(programCount);
        var mainPool = DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.MainPoolSizeFor(programCount));
        var accountPool = DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.AccountPoolSizeFor(programCount));
        var smallPool = DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.SmallPoolSizeFor(programCount));
        var sharedPool = DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.SharedDatabasePoolSizeFor(programCount));
        var adminCrossPool = DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.AdminCrossDatabasePoolSizeFor(programCount));

        logger.LogInformation(
            "PostgreSQL connection pools ({Season}, {Role}): profile={Profile} runningPrograms={ProgramCount} serverMaxConnections={MaxConnections} sizes=[Main={MainPool}, Account={AccountPool}, Small={SmallPool}, Shared={SharedPool}, AdminCross={AdminCrossPool}].",
            HnmoSeasonInstance.Current,
            isSecondary ? "secondary" : "primary",
            isCompact ? "compact" : "standard",
            programCount,
            serverConnections,
            mainPool,
            accountPool,
            smallPool,
            sharedPool,
            adminCrossPool);
    }

    /// <summary>The default wait for a row lock of every connection, in ms (0: none).</summary>
    public const int DefaultLockTimeoutMs = 10_000;

    /// <summary>
    /// A connection string whose sessions give up waiting for a lock after a while (lock_timeout), unless it sets one of
    /// its own. Without it a write waited without end behind a row lock nobody releases: a shared-coin transaction
    /// PREPAREd by a season server that died and wasn't started again holds its account row until it is resolved, and
    /// every other write of that account's coins (game, website, admin panel) hung instead of failing with 55P03.
    /// HNMO_DB_LOCK_TIMEOUT_MS sets the wait (0 turns it off).
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string with the lock timeout.</returns>
    public static string WithLockTimeout(string connectionString)
    {
        var milliseconds = int.TryParse(Environment.GetEnvironmentVariable("HNMO_DB_LOCK_TIMEOUT_MS"), out var configured) && configured >= 0
            ? configured
            : DefaultLockTimeoutMs;
        if (milliseconds == 0 || string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.Options?.Contains("lock_timeout", StringComparison.OrdinalIgnoreCase) == true)
        {
            return connectionString;
        }

        builder.Options = string.IsNullOrWhiteSpace(builder.Options)
            ? $"-c lock_timeout={milliseconds}"
            : $"{builder.Options} -c lock_timeout={milliseconds}";
        return builder.ConnectionString;
    }

    /// <summary>Whether an error is PostgreSQL giving up waiting for a lock (55P03, lock_not_available).</summary>
    /// <param name="exception">The error (or one wrapping it).</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsLockTimeout(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Configures the specified options builder.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="optionsBuilder">The options builder.</param>
    /// <exception cref="NotImplementedException">At the moment only Npgsql engine (PostgreSQL) is implemented.</exception>
    internal static void Configure(this DbContext context, DbContextOptionsBuilder optionsBuilder)
    {
        // see https://github.com/dotnet/efcore/issues/34431
        optionsBuilder.ConfigureWarnings(a => a.Ignore(RelationalEventId.PendingModelChangesWarning));

        if (context is EntityDataContext { ConnectionStringOverride: { Length: > 0 } connectionOverride })
        {
            optionsBuilder.UseNpgsql(connectionOverride);
            optionsBuilder.ReplaceService<IMigrationsSqlGenerator, MyNpgsqlMigrationsSqlGenerator>();
            optionsBuilder.ReplaceService<IModelCacheKeyFactory, MyModelCacheKeyFactory>();
            return;
        }

        if (context is AdminAuth.AdminPanelContext { ConnectionStringOverride: { Length: > 0 } adminConnectionOverride })
        {
            optionsBuilder.UseNpgsql(
                adminConnectionOverride,
                options => options.MigrationsHistoryTable(
                    Microsoft.EntityFrameworkCore.Migrations.HistoryRepository.DefaultTableName,
                    SchemaNames.AdminPanel));
            optionsBuilder.ReplaceService<IMigrationsSqlGenerator, MyNpgsqlMigrationsSqlGenerator>();
            optionsBuilder.ReplaceService<IModelCacheKeyFactory, MyModelCacheKeyFactory>();
            return;
        }

        // The subclasses of the TypedContext, which just exist to have a compiled model, use its connection settings.
        var type = context is TypedContext ? typeof(TypedContext) : context.GetType();
        if (type.IsGenericType)
        {
            type = type.GetGenericTypeDefinition();
        }

        Provider.Initialization?.WaitWithoutException();
        if (Provider.GetConnectionSetting(type) is { } setting)
        {
            switch (setting.DatabaseEngine)
            {
                case DatabaseEngine.Npgsql:
                    optionsBuilder.UseNpgsql(Effective(type, setting.ConnectionString!));
                    optionsBuilder.ReplaceService<IMigrationsSqlGenerator, MyNpgsqlMigrationsSqlGenerator>();
                    optionsBuilder.ReplaceService<IModelCacheKeyFactory, MyModelCacheKeyFactory>();
                    return;
                default:
                    throw new NotImplementedException("At the moment only Npgsql engine (PostgreSQL) is implemented.");
            }
        }

        throw new ArgumentException($"No configuration found for context type {context.GetType()}", nameof(context));
    }

    private static Type GetContextTypeOfRole(DatabaseRole role)
    {
        return role switch
        {
            DatabaseRole.Account => typeof(AccountContext),
            DatabaseRole.Admin => typeof(EntityDataContext),
            DatabaseRole.Configuration => typeof(ConfigurationContext),
            DatabaseRole.Guild => typeof(GuildContext),
            DatabaseRole.Friend => typeof(FriendContext),
            _ => throw new ArgumentException($"Role {role} unknown."),
        };
    }
}