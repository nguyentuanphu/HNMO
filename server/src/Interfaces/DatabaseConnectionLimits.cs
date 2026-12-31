// <copyright file="DatabaseConnectionLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;

/// <summary>
/// How many database connections the HNMO folder's PostgreSQL allows and how many each server program may open.
/// One PostgreSQL serves up to four programs (Season 6.3, Season 9, the Arena, and Classic 0.97d). Each program keeps one Npgsql pool
/// per connection string, and Npgsql's default pool is 100 connections, so about 100 database operations at once could
/// make PostgreSQL (100 connections by default) refuse the next one with <c>53300 too many clients</c>. The launcher
/// starts PostgreSQL with <see cref="ServerMaxConnections"/>, and every connection string gets a pool size of its own,
/// so all programs together stay well below it: a program then waits for a free connection of its pool instead.
/// </summary>
public static class DatabaseConnectionLimits
{
    /// <summary>The <c>max_connections</c> the launcher starts the folder's PostgreSQL with.</summary>
    public const int ServerMaxConnections = 300;

    /// <summary>PostgreSQL's own <c>max_connections</c>, when nothing sets it.</summary>
    public const int DefaultServerMaxConnections = 100;

    /// <summary>
    /// The <c>max_prepared_transactions</c> the launcher starts the folder's PostgreSQL with, so Season 9, Arena, and
    /// Classic 0.97d can coordinate shared-coin updates with the Season 6.3 database via two-phase commit (<c>PREPARE TRANSACTION</c>).
    /// </summary>
    public const int ServerMaxPreparedTransactions = 64;

    /// <summary>
    /// The environment variable through which the launcher tells the server programs the <c>max_connections</c> their
    /// PostgreSQL runs with; the pools are made smaller to fit when it is below <see cref="ServerMaxConnections"/>.
    /// </summary>
    public const string MaxConnectionsVariableName = "HNMO_DB_MAX_CONNECTIONS";

    /// <summary>
    /// The environment variable through which the launcher passes the number of enabled server programs (1..4);
    /// hosts running 1-3 programs keep standard pools (30/20/5/10/5), compacting to 20/12/4/7/4 only when 4 run.
    /// </summary>
    public const string ProgramCountVariableName = "HNMO_DB_PROGRAM_COUNT";

    /// <summary>Standard pool size for the main database owner's role when 3 or fewer programs run.</summary>
    public const int StandardMainPoolSize = 30;

    /// <summary>Standard pool size for the account/trade roles when 3 or fewer programs run.</summary>
    public const int StandardAccountPoolSize = 20;

    /// <summary>Standard pool size for config/friend/guild roles when 3 or fewer programs run.</summary>
    public const int StandardSmallPoolSize = 5;

    /// <summary>Standard pool size for the shared database when 3 or fewer programs run.</summary>
    public const int StandardSharedDatabasePoolSize = 10;

    /// <summary>Standard cross-database admin panel pool size when 3 or fewer programs run.</summary>
    public const int StandardAdminCrossDatabasePoolSize = 5;

    /// <summary>
    /// The Shared Host's pool of the database owner's role. Without a game world the Shared Host needs few connections,
    /// so its pools are always these small ones, whatever the number of seasons: it never restarts for a season switch.
    /// </summary>
    public const int SharedHostMainPoolSize = 10;

    /// <summary>The Shared Host's pool of the account role.</summary>
    public const int SharedHostAccountPoolSize = 5;

    /// <summary>The Shared Host's pools of the configuration, friend and guild roles.</summary>
    public const int SharedHostSmallPoolSize = 2;

    /// <summary>The Shared Host's pool for login tickets, shared accounts and coins.</summary>
    public const int SharedHostSharedDatabasePoolSize = 6;

    /// <summary>The default program count assumed when <see cref="ProgramCountVariableName"/> is not set.</summary>
    public const int DefaultProgramCount = 3;

    /// <summary>The connections PostgreSQL keeps for superusers (its default <c>superuser_reserved_connections</c>).</summary>
    public const int ReservedConnections = 3;

    /// <summary>The most server programs which use one PostgreSQL of an HNMO folder: Season 6.3, Season 9, the Arena, and Classic 0.97d.</summary>
    public const int ProgramsPerServer = 4;

    /// <summary>
    /// The pool of the database owner's role: the game data, the admin panel, the stores which use SQL directly
    /// (item trace, gifts, GM log, player feature state, item serials) and the first start's database setup.
    /// </summary>
    public const int MainPoolSize = 20;

    /// <summary>The pool of the account role: loading and saving accounts and characters, and trades.</summary>
    public const int AccountPoolSize = 12;

    /// <summary>The pools of the configuration, friend and guild roles (few, short reads and writes).</summary>
    public const int SmallPoolSize = 4;

    /// <summary>The pool of the shared database (login tickets, Arena points, shared accounts and coins).</summary>
    public const int SharedDatabasePoolSize = 7;

    /// <summary>
    /// The pool of the admin panel's users in the Season 6.3 database, used by secondary programs (Season 9, Arena,
    /// Classic 0.97d): their own game data is in another database, so this is a pool of its own (one set of administrators
    /// for all seasons).
    /// </summary>
    public const int AdminCrossDatabasePoolSize = 4;

    /// <summary>
    /// How long, in seconds, an operation waits for a free connection of its pool (Npgsql's <c>Timeout</c>, which is
    /// also the wait for a new connection): when all players are saved at once (a shutdown), many more saves than the
    /// account pool's connections wait in turn, longer than Npgsql's 15 seconds.
    /// </summary>
    public const int PoolWaitSeconds = 60;

    /// <summary>The smallest size a pool is scaled down to (the shipped size, if that is smaller).</summary>
    public const int MinimumScaledPoolSize = 2;

    /// <summary>The connections which stay free at <see cref="ServerMaxConnections"/> when all programs use their whole pools.</summary>
    public const int MinimumHeadroom = 50;

    /// <summary>Fixed PostgreSQL 16 headroom reserved for admin/superuser, shared auth, Hub/HVR, and migrations.</summary>
    public const int Pg16FixedHeadroom = 40;

    /// <summary>Minimum per-realm connection budget when a realm runs all 7 Npgsql pools (at least 1 connection per pool).</summary>
    public const int MinConnectionsPerRealm = 7;

    /// <summary>Maximum per-realm connection budget (matches <see cref="SecondaryProgramConnections"/>).</summary>
    public const int MaxConnectionsPerRealm = MainPoolSize + AccountPoolSize + (3 * SmallPoolSize) + SharedDatabasePoolSize + AdminCrossDatabasePoolSize;

    /// <summary>
    /// Gets the <c>max_connections</c> values the launcher tries, from the highest. A computer whose system limits
    /// (shared memory, semaphores) don't allow one gets the next; after the last, PostgreSQL's own default.
    /// </summary>
    public static IReadOnlyList<int> StartConnectionLimits { get; } = [ServerMaxConnections, 200, 150];

    /// <summary>
    /// Gets the most connections the Season 6.3 program opens with the shipped pool sizes: the main pool, the account
    /// pool, the configuration, friend and guild pools and the shared database's pool.
    /// </summary>
    public static int PrimaryProgramConnections => MainPoolSize + AccountPoolSize + (3 * SmallPoolSize) + SharedDatabasePoolSize;

    /// <summary>
    /// Gets the most connections a Season 9 or Arena program opens with the shipped pool sizes: the same pools as the
    /// Season 6.3 program in its own database, plus the admin panel's pool in the Season 6.3 database.
    /// </summary>
    public static int SecondaryProgramConnections => PrimaryProgramConnections + AdminCrossDatabasePoolSize;

    /// <summary>Gets the most connections of all programs together with the shipped pool sizes.</summary>
    public static int AllProgramsConnections => PrimaryProgramConnections + ((ProgramsPerServer - 1) * SecondaryProgramConnections);

    /// <summary>
    /// Gets the arguments of <c>pg_ctl start -o</c> which set the connection limit. On the command line, they win over
    /// <c>postgresql.conf</c>, so they apply to a new save folder and to an existing one at its next start.
    /// </summary>
    public static string ServerStartSettings => StartSettingsFor(ServerMaxConnections);

    /// <summary>
    /// Gets the arguments of <c>pg_ctl start -o</c> which enable prepared transactions
    /// (<c>max_prepared_transactions</c>).
    /// </summary>
    public static string PreparedTransactionsStartSettings => PreparedTransactionsSettingsFor(ServerMaxPreparedTransactions);

    /// <summary>
    /// Gets or sets the <c>max_connections</c> the server program read from its PostgreSQL itself at its start
    /// (<c>SHOW max_connections</c>), when the launcher passed none; <c>null</c> if not read.
    /// </summary>
    public static int? DetectedServerConnections { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the PostgreSQL of this program can't prepare transactions
    /// (<c>max_prepared_transactions = 0</c>). HNMO's own PostgreSQL always can; a host's own one may not.
    /// </summary>
    public static bool PreparedTransactionsAreOff { get; set; }

    /// <summary>
    /// Gets what the host reads when <see cref="PreparedTransactionsAreOff"/>, in English and Vietnamese.
    /// </summary>
    public static (string En, string Vi) PreparedTransactionsAreOffNotice => (
        $"Your PostgreSQL has the setting max_prepared_transactions = 0. Coins can't be changed in the seasons with their own database (for example a purchase in the cash shop), and Season 6.3 can't get its own database at the first start of 1.0.9. Set max_prepared_transactions = {ServerMaxPreparedTransactions} in postgresql.conf and restart PostgreSQL.",
        $"PostgreSQL của anh/chị đang để max_prepared_transactions = 0. Những mùa có cơ sở dữ liệu riêng không đổi được coin (ví dụ mua ở cửa hàng coin), và Season 6.3 không tách được sang cơ sở dữ liệu riêng ở lần chạy đầu của bản 1.0.9. Hãy đặt max_prepared_transactions = {ServerMaxPreparedTransactions} trong postgresql.conf rồi khởi động lại PostgreSQL.");

    /// <summary>
    /// Gets whether the launcher passed the <c>max_connections</c> (<see cref="MaxConnectionsVariableName"/>).
    /// </summary>
    public static bool LauncherPassedServerConnections => TryParseServerConnections(Environment.GetEnvironmentVariable(MaxConnectionsVariableName), out _);

    /// <summary>
    /// Gets the <c>max_connections</c> this program's PostgreSQL runs with: as the launcher passed it
    /// (<see cref="MaxConnectionsVariableName"/>), else as the program read it at its start
    /// (<see cref="DetectedServerConnections"/>), else <see cref="ServerMaxConnections"/>.
    /// </summary>
    public static int ServerConnections
        => TryParseServerConnections(Environment.GetEnvironmentVariable(MaxConnectionsVariableName), out var passed)
            ? passed
            : DetectedServerConnections ?? ServerMaxConnections;

    /// <summary>The arguments of <c>pg_ctl start -o</c> which set the specified connection limit.</summary>
    /// <param name="maxConnections">The <c>max_connections</c>.</param>
    /// <returns>The arguments.</returns>
    public static string StartSettingsFor(int maxConnections) => $"-c max_connections={maxConnections.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The arguments of <c>pg_ctl start -o</c> which set <c>max_prepared_transactions</c>.</summary>
    /// <param name="maxPreparedTransactions">The <c>max_prepared_transactions</c> limit.</param>
    /// <returns>The arguments.</returns>
    public static string PreparedTransactionsSettingsFor(int maxPreparedTransactions)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedTransactions);
        return $"-c max_prepared_transactions={maxPreparedTransactions.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Reads a <c>max_connections</c> value as the launcher passes it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value; <see cref="ServerMaxConnections"/>, if it isn't a usable number.</returns>
    public static int ParseServerConnections(string? value)
        => TryParseServerConnections(value, out var parsed) ? parsed : ServerMaxConnections;

    /// <summary>Reads a <c>max_connections</c> value, as the launcher passes it or PostgreSQL shows it.</summary>
    /// <param name="value">The value.</param>
    /// <param name="maxConnections">The value read.</param>
    /// <returns><c>true</c>, if it is a usable number.</returns>
    public static bool TryParseServerConnections(string? value, out int maxConnections)
        => int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out maxConnections) && maxConnections > ReservedConnections;

    /// <summary>Gets the active enabled program count from <see cref="ProgramCountVariableName"/> (defaults to 3).</summary>
    public static int ActiveProgramCount =>
        int.TryParse(Environment.GetEnvironmentVariable(ProgramCountVariableName)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
        && count > 0
            ? count
            : DefaultProgramCount;

    /// <summary>Gets whether the host should use compact 4-program pools (<see cref="ActiveProgramCount"/> &gt;= <see cref="ProgramsPerServer"/>).</summary>
    public static bool IsCompactPoolProfile => IsCompactForProgramCount(ActiveProgramCount);

    /// <summary>Returns whether <paramref name="programCount"/> running server programs use the compact 4-program pool profile.</summary>
    /// <param name="programCount">The running server program count.</param>
    /// <returns><c>true</c> when 4 or more programs run concurrently; otherwise <c>false</c>.</returns>
    public static bool IsCompactForProgramCount(int programCount) => programCount >= ProgramsPerServer;

    /// <summary>Main pool size for <paramref name="programCount"/> active server programs.</summary>
    public static int MainPoolSizeFor(int programCount) => programCount >= ProgramsPerServer ? MainPoolSize : StandardMainPoolSize;

    /// <summary>Account pool size for <paramref name="programCount"/> active server programs.</summary>
    public static int AccountPoolSizeFor(int programCount) => programCount >= ProgramsPerServer ? AccountPoolSize : StandardAccountPoolSize;

    /// <summary>Small pool size for <paramref name="programCount"/> active server programs.</summary>
    public static int SmallPoolSizeFor(int programCount) => programCount >= ProgramsPerServer ? SmallPoolSize : StandardSmallPoolSize;

    /// <summary>Shared database pool size for <paramref name="programCount"/> active server programs.</summary>
    public static int SharedDatabasePoolSizeFor(int programCount) => programCount >= ProgramsPerServer ? SharedDatabasePoolSize : StandardSharedDatabasePoolSize;

    /// <summary>Cross-database admin pool size for <paramref name="programCount"/> active server programs.</summary>
    public static int AdminCrossDatabasePoolSizeFor(int programCount) => programCount >= ProgramsPerServer ? AdminCrossDatabasePoolSize : StandardAdminCrossDatabasePoolSize;

    /// <summary>
    /// The pool size for a PostgreSQL with the specified <c>max_connections</c>: the shipped size at
    /// <see cref="ServerMaxConnections"/> or above; below, smaller in the same proportion as the connections a non-superuser
    /// may open, so all programs together keep about the same share of headroom; never below 2 (or the shipped size,
    /// if smaller), so the small pools still let a second operation run while one waits on a lock.
    /// </summary>
    /// <param name="shippedPoolSize">The pool size at <see cref="ServerMaxConnections"/>.</param>
    /// <param name="serverConnections">The server's <c>max_connections</c>.</param>
    /// <returns>The pool size.</returns>
    public static int ScaledPoolSize(int shippedPoolSize, int serverConnections)
    {
        if (serverConnections >= ServerMaxConnections)
        {
            return shippedPoolSize;
        }

        var available = Math.Max(1, serverConnections - ReservedConnections);
        return Math.Max(Math.Min(MinimumScaledPoolSize, shippedPoolSize), shippedPoolSize * available / (ServerMaxConnections - ReservedConnections));
    }

    /// <summary>The pool size for this program's PostgreSQL (<see cref="ServerConnections"/>).</summary>
    /// <param name="shippedPoolSize">The pool size at <see cref="ServerMaxConnections"/>.</param>
    /// <returns>The pool size.</returns>
    public static int PoolSize(int shippedPoolSize) => ScaledPoolSize(shippedPoolSize, ServerConnections);

    /// <summary>The most connections of all programs together for a PostgreSQL with the specified <c>max_connections</c>.</summary>
    /// <param name="serverConnections">The server's <c>max_connections</c>.</param>
    /// <returns>The connections.</returns>
    public static int AllProgramsConnectionsFor(int serverConnections)
    {
        int Pool(int size) => ScaledPoolSize(size, serverConnections);
        var primary = Pool(MainPoolSize) + Pool(AccountPoolSize) + (3 * Pool(SmallPoolSize)) + Pool(SharedDatabasePoolSize);
        return primary + ((ProgramsPerServer - 1) * (primary + Pool(AdminCrossDatabasePoolSize)));
    }

    /// <summary>The most connections one program opens, for the number of programs it was started for.</summary>
    /// <param name="primary">Whether it is the Season 6.3 program; the others have one more pool (<see cref="AdminCrossDatabasePoolSize"/>).</param>
    /// <param name="programCount">The number of programs it was started for.</param>
    /// <param name="serverConnections">The server's <c>max_connections</c>.</param>
    /// <returns>The connections.</returns>
    public static int ProgramConnectionsFor(bool primary, int programCount, int serverConnections)
    {
        int Pool(int size) => ScaledPoolSize(size, serverConnections);
        return Pool(MainPoolSizeFor(programCount))
            + Pool(AccountPoolSizeFor(programCount))
            + (3 * Pool(SmallPoolSizeFor(programCount)))
            + Pool(SharedDatabasePoolSizeFor(programCount))
            + (primary ? 0 : Pool(AdminCrossDatabasePoolSizeFor(programCount)));
    }

    /// <summary>Gets whether this process is the Shared Host.</summary>
    public static bool IsSharedHostProgram
        => HnmoHostModeParser.TryParse(Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName), out var mode) && mode == HnmoHostMode.Shared;

    /// <summary>The most connections the Shared Host opens.</summary>
    /// <param name="serverConnections">The server's <c>max_connections</c>.</param>
    /// <returns>The connections.</returns>
    public static int SharedHostConnectionsFor(int serverConnections)
        => ScaledPoolSize(SharedHostMainPoolSize, serverConnections)
            + ScaledPoolSize(SharedHostAccountPoolSize, serverConnections)
            + (3 * ScaledPoolSize(SharedHostSmallPoolSize, serverConnections))
            + ScaledPoolSize(SharedHostSharedDatabasePoolSize, serverConnections);

    /// <summary>
    /// The most connections all programs together may open: the server's, without the reserved ones and without
    /// <see cref="MinimumHeadroom"/> (in proportion below <see cref="ServerMaxConnections"/>) for backups, setup and tools.
    /// </summary>
    /// <param name="serverConnections">The server's <c>max_connections</c>.</param>
    /// <returns>The connections.</returns>
    public static int ProgramsBudgetFor(int serverConnections)
    {
        var available = Math.Max(1, serverConnections - ReservedConnections);
        return available - Math.Min(MinimumHeadroom, MinimumHeadroom * available / (ServerMaxConnections - ReservedConnections));
    }

    /// <summary>
    /// Whether the connection string sets the pool size itself (<c>Maximum Pool Size</c>, <c>Max Pool Size</c> or
    /// <c>MaxPoolSize</c>, in any case and spacing).
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool SetsPoolSize(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        return builder.Keys.Cast<string>().Any(IsPoolSizeKey);
    }

    /// <summary>
    /// The connection string with the specified pool size, unless it sets one itself: a value set by the host wins.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="poolSize">The pool size.</param>
    /// <returns>The connection string with a pool size.</returns>
    public static string WithPoolSize(string connectionString, int poolSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(poolSize, 1);
        if (string.IsNullOrWhiteSpace(connectionString) || SetsPoolSize(connectionString))
        {
            return connectionString;
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        builder["Maximum Pool Size"] = poolSize.ToString(CultureInfo.InvariantCulture);
        return builder.ConnectionString;
    }

    /// <summary>Reads the pool size of a connection string.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The pool size; <c>null</c>, if it sets none.</returns>
    public static int? ReadPoolSize(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        foreach (string key in builder.Keys)
        {
            if (IsPoolSizeKey(key) && int.TryParse(Convert.ToString(builder[key], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
            {
                return size;
            }
        }

        return null;
    }

    /// <summary>
    /// The connection string with <see cref="PoolWaitSeconds"/> as its <c>Timeout</c>, unless it sets one itself: a
    /// value set by the host wins.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string with a timeout.</returns>
    public static string WithPoolWait(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        if (builder.Keys.Cast<string>().Any(key => key.Trim().Equals("Timeout", StringComparison.OrdinalIgnoreCase)))
        {
            return connectionString;
        }

        builder["Timeout"] = PoolWaitSeconds.ToString(CultureInfo.InvariantCulture);
        return builder.ConnectionString;
    }

    /// <summary>
    /// Evaluates PostgreSQL 16 connection pool budgeting across <paramref name="configuredRealms"/> with fixed
    /// <paramref name="headroom"/> reserved for admin/superuser, shared auth, Hub/HVR, and migrations.
    /// Emits a fail-fast EN/VI diagnostic when <c>configuredRealms * effectivePerRealmPool + sharedHost + headroom &gt; pgMaxConnections</c>.
    /// </summary>
    public static Pg16PoolBudgetResult EvaluatePg16PoolBudget(
        int configuredRealms,
        int pgMaxConnections,
        bool includeSharedHost = true,
        int headroom = Pg16FixedHeadroom)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(configuredRealms);
        ArgumentOutOfRangeException.ThrowIfLessThan(pgMaxConnections, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(headroom);

        var sharedHostConns = includeSharedHost ? SharedHostConnectionsFor(pgMaxConnections) : 0;
        var remainingBudget = Math.Max(0, pgMaxConnections - headroom - sharedHostConns);
        var perRealmBudget = configuredRealms == 0
            ? 0
            : Math.Clamp(remainingBudget / configuredRealms, MinConnectionsPerRealm, MaxConnectionsPerRealm);
        var totalAllocated = sharedHostConns + (configuredRealms * perRealmBudget);
        var exceedsCapacity = totalAllocated + headroom > pgMaxConnections;
        var maxSafeRealms = remainingBudget / MinConnectionsPerRealm;
        var recommendedMax = headroom + sharedHostConns + (configuredRealms * MinConnectionsPerRealm);

        string? warningEn = null;
        string? warningVi = null;
        if (exceedsCapacity)
        {
            warningEn = string.Create(
                CultureInfo.InvariantCulture,
                $"PostgreSQL max_connections={pgMaxConnections} is too low for {configuredRealms} concurrent realms (allocated {totalAllocated} + {headroom} headroom = {totalAllocated + headroom}). Raise max_connections to at least {recommendedMax} or cap concurrent realms at {maxSafeRealms}.");
            warningVi = string.Create(
                CultureInfo.InvariantCulture,
                $"PostgreSQL max_connections={pgMaxConnections} không đủ cho {configuredRealms} season chạy đồng thời (cần {totalAllocated} + {headroom} dự phòng = {totalAllocated + headroom}). Hãy tăng max_connections lên ít nhất {recommendedMax} hoặc giới hạn tối đa {maxSafeRealms} season chạy cùng lúc.");
        }

        return new Pg16PoolBudgetResult(
            ConfiguredRealms: configuredRealms,
            IncludeSharedHost: includeSharedHost,
            PgMaxConnections: pgMaxConnections,
            Headroom: headroom,
            RemainingBudget: remainingBudget,
            PerRealmBudget: perRealmBudget,
            TotalAllocatedConnections: totalAllocated,
            ExceedsCapacity: exceedsCapacity,
            RecommendedPgMaxConnections: recommendedMax,
            MaxSafeConcurrentRealms: maxSafeRealms,
            WarningEn: warningEn,
            WarningVi: warningVi);
    }

    /// <summary>
    /// Returns an EN/VI startup/AdminPanel warning when the configured playable seasons exceed PostgreSQL <c>max_connections</c>.
    /// </summary>
    public static (string En, string Vi)? GetPg16PoolBudgetWarning(HostSettings settings, int? pgMaxConnections = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var realms = HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count;
        var result = EvaluatePg16PoolBudget(realms, pgMaxConnections ?? ServerConnections, includeSharedHost: true);
        return result.ExceedsCapacity && result.WarningEn is not null && result.WarningVi is not null
            ? (result.WarningEn, result.WarningVi)
            : null;
    }

    private static bool IsPoolSizeKey(string key)
    {
        var compact = key.Replace(" ", string.Empty, StringComparison.Ordinal);
        return compact.Equals("MaximumPoolSize", StringComparison.OrdinalIgnoreCase)
               || compact.Equals("MaxPoolSize", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Result of evaluating PostgreSQL 16 connection pool budgeting for multi-realm / Shared Host deployments.</summary>
public sealed record Pg16PoolBudgetResult(
    int ConfiguredRealms,
    bool IncludeSharedHost,
    int PgMaxConnections,
    int Headroom,
    int RemainingBudget,
    int PerRealmBudget,
    int TotalAllocatedConnections,
    bool ExceedsCapacity,
    int RecommendedPgMaxConnections,
    int MaxSafeConcurrentRealms,
    string? WarningEn,
    string? WarningVi);
