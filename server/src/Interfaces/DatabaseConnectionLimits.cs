// <copyright file="DatabaseConnectionLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Data.Common;
using System.Globalization;
using System.Linq;

/// <summary>
/// How many database connections the HNMO folder's PostgreSQL allows and how many each server program may open.
/// One PostgreSQL serves up to three programs (Season 6.3, Season 9 and the Arena). Each program keeps one Npgsql pool
/// per connection string, and Npgsql's default pool is 100 connections, so about 100 database operations at once could
/// make PostgreSQL (100 connections by default) refuse the next one with <c>53300 too many clients</c>. The launcher
/// starts PostgreSQL with <see cref="ServerMaxConnections"/>, and every connection string gets a pool size of its own,
/// so all programs together stay well below it: a program then waits for a free connection of its pool instead.
/// </summary>
public static class DatabaseConnectionLimits
{
    /// <summary>The <c>max_connections</c> the launcher starts the folder's PostgreSQL with.</summary>
    public const int ServerMaxConnections = 300;

    /// <summary>The connections PostgreSQL keeps for superusers (its default <c>superuser_reserved_connections</c>).</summary>
    public const int ReservedConnections = 3;

    /// <summary>The most server programs which use one PostgreSQL of an HNMO folder: Season 6.3, Season 9 and the Arena.</summary>
    public const int ProgramsPerServer = 3;

    /// <summary>
    /// The pool of the database owner's role: the game data, the admin panel, the stores which use SQL directly
    /// (item trace, gifts, GM log, player feature state, item serials) and the first start's database setup.
    /// </summary>
    public const int MainPoolSize = 30;

    /// <summary>The pool of the account role: loading and saving accounts and characters, and trades.</summary>
    public const int AccountPoolSize = 20;

    /// <summary>The pools of the configuration, friend and guild roles (few, short reads and writes).</summary>
    public const int SmallPoolSize = 5;

    /// <summary>The pool of the shared database (login tickets, Arena points, shared accounts and coins).</summary>
    public const int SharedDatabasePoolSize = 10;

    /// <summary>
    /// Gets the most connections one program opens with the shipped connection settings: the main pool, the account
    /// pool, the configuration, friend and guild pools and the shared database's pool.
    /// </summary>
    public static int PerProgramConnections => MainPoolSize + AccountPoolSize + (3 * SmallPoolSize) + SharedDatabasePoolSize;

    /// <summary>
    /// Gets the arguments of <c>pg_ctl start -o</c> which set the connection limit. On the command line, they win over
    /// <c>postgresql.conf</c>, so they apply to a new save folder and to an existing one at its next start.
    /// </summary>
    public static string ServerStartSettings => $"-c max_connections={ServerMaxConnections.ToString(CultureInfo.InvariantCulture)}";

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

    private static bool IsPoolSizeKey(string key)
    {
        var compact = key.Replace(" ", string.Empty, StringComparison.Ordinal);
        return compact.Equals("MaximumPoolSize", StringComparison.OrdinalIgnoreCase)
               || compact.Equals("MaxPoolSize", StringComparison.OrdinalIgnoreCase);
    }
}
