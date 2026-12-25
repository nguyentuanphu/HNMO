// <copyright file="DatabaseConnectionLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Data.Common;
using System.Globalization;

/// <summary>Shares the connections of the database server between the programs. Stands in for the HNMO original until it moves here.</summary>
public static class DatabaseConnectionLimits
{
    /// <summary>The environment variable with the number of connections of the server.</summary>
    public const string ServerConnectionsVariable = "HNMO_DB_MAX_CONNECTIONS";

    /// <summary>The environment variable with the number of programs which use the server.</summary>
    public const string ProgramCountVariable = "HNMO_DB_PROGRAM_COUNT";

    /// <summary>The number of connections for which the sizes are made.</summary>
    public const int DefaultServerConnections = 300;

    /// <summary>The connections which the server keeps for its administrator.</summary>
    public const int ReservedConnections = 3;

    /// <summary>The connections which stay free.</summary>
    public const int MinimumHeadroom = 50;

    /// <summary>How long a program waits for a free connection.</summary>
    public const int PoolWaitSeconds = 60;

    private const int DefaultProgramCount = 3;

    /// <summary>Gets or sets the number of connections which the server has told.</summary>
    public static int? DetectedServerConnections { get; set; }

    /// <summary>Gets the number of connections which the launcher has passed.</summary>
    public static int? ConfiguredServerConnections => ReadNumber(ServerConnectionsVariable) is { } number and > ReservedConnections ? number : null;

    /// <summary>Gets the number of connections of the server.</summary>
    public static int ServerConnections => ConfiguredServerConnections ?? DetectedServerConnections ?? DefaultServerConnections;

    /// <summary>Gets the number of programs.</summary>
    public static int ActiveProgramCount => ReadNumber(ProgramCountVariable) is { } number and > 0 ? number : DefaultProgramCount;

    /// <summary>Gets the sizes before they are scaled.</summary>
    /// <param name="programCount">The number of programs.</param>
    /// <returns>The sizes.</returns>
    public static DatabasePoolProfile GetProfile(int programCount) => programCount > DefaultProgramCount ? new(20, 12, 4, 7, 4) : new(30, 20, 5, 10, 5);

    /// <summary>Makes a pool smaller for a server with fewer connections.</summary>
    /// <param name="shippedPoolSize">The size.</param>
    /// <param name="serverConnections">The number of connections of the server.</param>
    /// <returns>The size for this server.</returns>
    public static int ScaledPoolSize(int shippedPoolSize, int serverConnections) => serverConnections >= DefaultServerConnections
        ? shippedPoolSize
        : Math.Max(Math.Min(2, shippedPoolSize), shippedPoolSize * Math.Max(1, serverConnections - ReservedConnections) / (DefaultServerConnections - ReservedConnections));

    /// <summary>Gets the most connections which one of four programs uses.</summary>
    /// <param name="serverConnections">The number of connections of the server.</param>
    /// <param name="isPrimary">Whether the program has the first realm.</param>
    /// <returns>The number.</returns>
    public static int ProgramConnectionsFor(int serverConnections, bool isPrimary)
    {
        var (main, account, small, shared, adminCross) = GetProfile(DefaultProgramCount + 1);
        int Scale(int size) => ScaledPoolSize(size, serverConnections);
        return Scale(main) + Scale(account) + (3 * Scale(small)) + Scale(shared) + (isPrimary ? 0 : Scale(adminCross));
    }

    /// <summary>Gets the most connections which the programs of all four realms use together.</summary>
    /// <param name="serverConnections">The number of connections of the server.</param>
    /// <returns>The number.</returns>
    public static int AllProgramsConnectionsFor(int serverConnections)
        => ProgramConnectionsFor(serverConnections, true) + (3 * ProgramConnectionsFor(serverConnections, false));

    /// <summary>Determines whether the host has chosen the size of the pool.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns><c>true</c>, if they have.</returns>
    public static bool HasPoolSize(string connectionString) => HasKey(connectionString, "maximumpoolsize", "maxpoolsize");

    /// <summary>Adds the size of the pool, if the host hasn't chosen one.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="poolSize">The size.</param>
    /// <returns>The connection string.</returns>
    public static string WithPoolSize(string connectionString, int poolSize)
        => HasPoolSize(connectionString) ? connectionString : Add(connectionString, "Maximum Pool Size", poolSize);

    /// <summary>Adds the time to wait for a connection, if the host hasn't chosen one.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string.</returns>
    public static string WithPoolWait(string connectionString)
        => HasKey(connectionString, "timeout") ? connectionString : Add(connectionString, "Timeout", PoolWaitSeconds);

    private static bool HasKey(string connectionString, params string[] keys)
        => new DbConnectionStringBuilder { ConnectionString = connectionString }.Keys.Cast<string>().Any(x => keys.Contains(x.Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant()));

    private static string Add(string connectionString, string key, int value)
        => new DbConnectionStringBuilder { ConnectionString = connectionString, [key] = value.ToString(CultureInfo.InvariantCulture) }.ConnectionString;

    private static int? ReadNumber(string variable)
        => int.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}
