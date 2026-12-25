// <copyright file="RealmWorldProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

/// <summary>
/// Reads whether the own database of a season holds a finished world. It never changes anything. The launcher compiles
/// this file too, so it needs nothing but Npgsql.
/// </summary>
public static class RealmWorldProbe
{
    /// <summary>
    /// The comment of a database whose world is being built. The server sets it before the first row of the world and removes it
    /// after the last one. A comment isn't a table, so an empty database stays empty, and it's gone with the database.
    /// </summary>
    public const string BuildingMark = "hnmo:building-world";

    private const string TablesSql = """
        SELECT EXISTS (SELECT 1 FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema')),
               to_regclass('public."__EFMigrationsHistory"') IS NOT NULL,
               to_regclass('config."GameConfiguration"') IS NOT NULL,
               to_regclass('config."PlugInConfiguration"') IS NOT NULL,
               to_regclass('data."Account"') IS NOT NULL,
               to_regclass('data."Character"') IS NOT NULL,
               to_regclass('guild."Guild"') IS NOT NULL;
        """;

    /// <summary>Reads the state of a database.</summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state. When anything can't be read, an exception is thrown instead, so that an error never looks like an empty database.</returns>
    public static async Task<RealmWorldState> InspectAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        var target = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        if (string.IsNullOrWhiteSpace(target.Database))
        {
            throw new ArgumentException("The connection string has no database.", nameof(connectionString));
        }

        bool isMarked;
        var maintenance = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand("SELECT COALESCE(shobj_description(oid, 'pg_database'), '') FROM pg_database WHERE datname = @name;", connection);
            command.Parameters.AddWithValue("name", target.Database);
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string comment)
            {
                return RealmWorldState.Missing;
            }

            isMarked = comment == BuildingMark;
        }

        await using var database = new NpgsqlConnection(target.ConnectionString);
        await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var tables = new bool[7];
        await using (var command = new NpgsqlCommand(TablesSql, database))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < tables.Length; i++)
            {
                tables[i] = reader.GetBoolean(i);
            }
        }

        async Task<bool> HasRowAsync(bool tableExists, string table)
        {
            if (!tableExists)
            {
                return false;
            }

            await using var command = new NpgsqlCommand($"SELECT EXISTS (SELECT 1 FROM {table});", database);
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }

        return Classify(new RealmWorldContent(
            IsMarked: isMarked,
            HasTables: tables[0],
            HasMigrationHistory: tables[1],
            HasConfiguration: await HasRowAsync(tables[2], "config.\"GameConfiguration\"").ConfigureAwait(false),
            HasPlugIns: await HasRowAsync(tables[3], "config.\"PlugInConfiguration\"").ConfigureAwait(false),
            HasPlayers: await HasRowAsync(tables[4], "data.\"Account\"").ConfigureAwait(false)
                || await HasRowAsync(tables[5], "data.\"Character\"").ConfigureAwait(false)
                || await HasRowAsync(tables[6], "guild.\"Guild\"").ConfigureAwait(false)));
    }

    /// <summary>Gets the state from the content of an existing database.</summary>
    /// <param name="content">The content.</param>
    /// <returns>The state.</returns>
    public static RealmWorldState Classify(RealmWorldContent content)
    {
        if (!content.HasTables)
        {
            return content.IsMarked ? RealmWorldState.Interrupted : RealmWorldState.Empty;
        }

        // Without the mark, a world counts as finished: nothing proves that it isn't, and it must not be lost.
        if (content.HasConfiguration && (content.HasPlugIns || !content.IsMarked))
        {
            return RealmWorldState.Finished;
        }

        if (content.HasPlayers)
        {
            return RealmWorldState.Unclear;
        }

        if (content.IsMarked)
        {
            return RealmWorldState.Interrupted;
        }

        return content.HasMigrationHistory ? RealmWorldState.NotBuilt : RealmWorldState.Unclear;
    }

    /// <summary>Returns whether the launcher may ask the server to build a world in a database which already existed.</summary>
    /// <param name="state">The state of the database.</param>
    /// <returns><see langword="true"/>, when there is neither a world nor a player in it.</returns>
    public static bool MayBuildWorld(RealmWorldState state)
        => state is RealmWorldState.Empty or RealmWorldState.NotBuilt or RealmWorldState.Interrupted;
}
