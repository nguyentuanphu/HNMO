// <copyright file="ConnectionConfigurator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>Connects the contexts with the database.</summary>
public static class ConnectionConfigurator
{
    /// <summary>How long a command waits for a lock, in milliseconds.</summary>
    public const int DefaultLockTimeoutMs = 10_000;

    private const string LockTimeoutVariable = "HNMO_DB_LOCK_TIMEOUT_MS";
    private const string LockTimeoutOption = "lock_timeout";

    private static readonly AsyncLocal<IDatabaseConnectionSettingProvider?> TemporaryProvider = new();

    private static IDatabaseConnectionSettingProvider? _provider;

    private static IDatabaseConnectionSettingProvider Provider
        => TemporaryProvider.Value ?? _provider ?? throw new InvalidOperationException("The connections aren't initialized yet.");

    private static bool IsPrimary => HnmoSeasonInstance.IsPrimary(HnmoSeasonInstance.Current);

    /// <summary>Sets the provider of the connections.</summary>
    /// <param name="provider">The provider.</param>
    public static void Initialize(IDatabaseConnectionSettingProvider provider) => _provider = provider;

    /// <summary>Uses another provider in the calling code, for tests.</summary>
    /// <param name="provider">The provider.</param>
    /// <returns>Ends the use when it's disposed.</returns>
    public static IDisposable UseTemporarily(IDatabaseConnectionSettingProvider provider)
    {
        var previous = TemporaryProvider.Value;
        TemporaryProvider.Value = provider;
        return new Restorer(previous);
    }

    /// <summary>Gets the context of a role.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The type of the context.</returns>
    public static Type GetContextTypeOfRole(DatabaseRole role) => role switch
    {
        DatabaseRole.Admin => typeof(EntityDataContext),
        DatabaseRole.Account => typeof(AccountContext),
        DatabaseRole.Configuration => typeof(ConfigurationContext),
        DatabaseRole.Guild => typeof(GuildContext),
        DatabaseRole.Friend => typeof(FriendContext),
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    /// <summary>Gets the type under which the connection of a context is stored.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The type. All contexts which edit one type have the same connection.</returns>
    public static Type GetSettingType(Type contextType) => contextType.IsAssignableTo(typeof(TypedContext)) ? typeof(TypedContext) : contextType;

    /// <summary>Gets the login of a role.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The name.</returns>
    public static string? GetRoleName(DatabaseRole role) => GetRoleLogin(role).Username;

    /// <summary>Gets the password of a role.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The password.</returns>
    public static string? GetRolePassword(DatabaseRole role) => GetRoleLogin(role).Password;

    /// <summary>Gets the options for a context.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The options.</returns>
    /// <exception cref="NotImplementedException">The server is no PostgreSQL.</exception>
    public static DbContextOptions GetOptions(Type contextType)
    {
        var setting = Provider.GetConnectionSetting(GetSettingType(contextType));
        if (setting.DatabaseEngine is not DatabaseEngine.Npgsql)
        {
            throw new NotImplementedException($"The database engine {setting.DatabaseEngine} isn't supported.");
        }

        var builder = new DbContextOptionsBuilder();
        if (contextType == typeof(AdminPanelContext))
        {
            // The administration has its own history of migrations, so that it doesn't matter which realm shares its database.
            return builder.UseNpgsql(ResolveConnectionString(contextType), x => x.MigrationsHistoryTable(AdminPanelContext.HistoryTableName, AdminPanelContext.SchemaName)).Options;
        }

        builder.UseNpgsql(ResolveConnectionString(contextType));
        if (contextType == typeof(EntityDataContext))
        {
            // Only the owner of the database creates tables, and with them the logins of the other roles.
            builder.ReplaceService<IMigrationsSqlGenerator, MyNpgsqlMigrationsSqlGenerator>();
        }

        return builder.Options;
    }

    /// <summary>Gets the connection string of a context with everything which the host hasn't set.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The connection string.</returns>
    public static string ResolveConnectionString(Type contextType) => Effective(GetConnectionString(contextType), contextType);

    /// <summary>Adds to a connection string what the host hasn't set.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The connection string.</returns>
    public static string Effective(string connectionString, Type contextType) => Complete(connectionString, PoolSizeFor(contextType));

    /// <summary>Gets the size of the pool of a context for this database server.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <returns>The size.</returns>
    public static int PoolSizeFor(Type contextType)
        => DatabaseConnectionLimits.ScaledPoolSize(ShippedPoolSizeFor(contextType, DatabaseConnectionLimits.ActiveProgramCount, IsPrimary), DatabaseConnectionLimits.ServerConnections);

    /// <summary>Gets the size of the pool of a context for a server with all its connections.</summary>
    /// <param name="contextType">The type of the context.</param>
    /// <param name="programCount">The number of programs which use the server.</param>
    /// <param name="isPrimary">Whether the program has the first realm, in whose database the administration is.</param>
    /// <returns>The size.</returns>
    public static int ShippedPoolSizeFor(Type contextType, int programCount, bool isPrimary)
    {
        var profile = DatabaseConnectionLimits.GetProfile(programCount);
        var type = GetSettingType(contextType);
        if (type == typeof(AdminPanelContext))
        {
            return isPrimary ? profile.Main : profile.AdminCross;
        }

        if (type == typeof(AccountContext) || type == typeof(TradeContext))
        {
            return profile.Account;
        }

        return type == typeof(ConfigurationContext) || type == typeof(GuildContext) || type == typeof(FriendContext) ? profile.Small : profile.Main;
    }

    /// <summary>Determines whether the host has chosen the size of the pool of a context.</summary>
    /// <typeparam name="TContext">The type of the context.</typeparam>
    /// <returns><c>true</c>, if they have.</returns>
    public static bool HostSetsPoolSize<TContext>()
        where TContext : DbContext
        => DatabaseConnectionLimits.HasPoolSize(GetConnectionString(typeof(TContext)));

    /// <summary>Gets the connection string for what all realms share.</summary>
    /// <returns>The connection string.</returns>
    public static string SharedDatabaseConnectionString() => SharedDatabaseConnectionString(GetConnectionString(typeof(EntityDataContext)));

    /// <summary>Gets the connection string for what all realms share.</summary>
    /// <param name="ownerConnectionString">The connection string of the owner of the database of a realm.</param>
    /// <returns>The connection string.</returns>
    public static string SharedDatabaseConnectionString(string ownerConnectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(ownerConnectionString);
        builder.Database = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        var profile = DatabaseConnectionLimits.GetProfile(DatabaseConnectionLimits.ActiveProgramCount);
        return Complete(builder.ConnectionString, DatabaseConnectionLimits.ScaledPoolSize(profile.Shared, DatabaseConnectionLimits.ServerConnections));
    }

    /// <summary>Adds the longest time to wait for a lock, if the host hasn't chosen one.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string.</returns>
    public static string WithLockTimeout(string connectionString)
    {
        var timeout = int.TryParse(Environment.GetEnvironmentVariable(LockTimeoutVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : DefaultLockTimeoutMs;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (timeout == 0 || builder.Options?.Contains(LockTimeoutOption, StringComparison.OrdinalIgnoreCase) is true)
        {
            return connectionString;
        }

        builder.Options = string.Create(CultureInfo.InvariantCulture, $"{builder.Options} -c {LockTimeoutOption}={timeout}").TrimStart();
        return builder.ConnectionString;
    }

    /// <summary>Determines whether a command has failed, because it waited too long for a lock.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns><c>true</c>, if it has.</returns>
    public static bool IsLockTimeout(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Asks the database server for the number of its connections, if the launcher hasn't passed it.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: when the server can't be reached, the default number stays.</remarks>
    public static async Task DetectServerConnectionsAsync(ILogger logger, CancellationToken cancellationToken = default)
    {
        if (DatabaseConnectionLimits.ConfiguredServerConnections is not null)
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(GetConnectionString(typeof(EntityDataContext))) { Pooling = false, Timeout = 5 };
        try
        {
            try
            {
                DatabaseConnectionLimits.DetectedServerConnections = await ReadServerConnectionsAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                // At the first start the database doesn't exist yet.
                builder.Database = "postgres";
                DatabaseConnectionLimits.DetectedServerConnections = await ReadServerConnectionsAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (NpgsqlException ex)
        {
            logger.LogWarning(ex, "The database server didn't tell the number of its connections, {Number} are assumed.", DatabaseConnectionLimits.ServerConnections);
        }
    }

    /// <summary>Writes the sizes of the pools to the log.</summary>
    /// <param name="logger">The logger.</param>
    public static void LogPoolConfiguration(ILogger logger) => logger.LogInformation(
        "Database connections: {Server} at the server for {Programs} programs; pools: owner {Owner}, accounts {Accounts}, configuration {Configuration}, guilds {Guilds}, friends {Friends}, administration {Administration}.",
        DatabaseConnectionLimits.ServerConnections,
        DatabaseConnectionLimits.ActiveProgramCount,
        PoolSizeFor(typeof(EntityDataContext)),
        PoolSizeFor(typeof(AccountContext)),
        PoolSizeFor(typeof(ConfigurationContext)),
        PoolSizeFor(typeof(GuildContext)),
        PoolSizeFor(typeof(FriendContext)),
        PoolSizeFor(typeof(AdminPanelContext)));

    private static string GetConnectionString(Type contextType) => Provider.GetConnectionSetting(GetSettingType(contextType)).ConnectionString ?? string.Empty;

    private static NpgsqlConnectionStringBuilder GetRoleLogin(DatabaseRole role) => new(GetConnectionString(GetContextTypeOfRole(role)));

    private static string Complete(string connectionString, int poolSize)
        => WithLockTimeout(DatabaseConnectionLimits.WithPoolWait(DatabaseConnectionLimits.WithPoolSize(connectionString, poolSize)));

    private static async Task<int> ReadServerConnectionsAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SHOW max_connections", connection);
        return int.Parse((string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!, CultureInfo.InvariantCulture);
    }

    private sealed class Restorer(IDatabaseConnectionSettingProvider? previous) : IDisposable
    {
        public void Dispose() => TemporaryProvider.Value = previous;
    }
}
