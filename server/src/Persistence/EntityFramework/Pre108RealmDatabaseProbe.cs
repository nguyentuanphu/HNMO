// <copyright file="Pre108RealmDatabaseProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// Read-only PostgreSQL probe detecting genuine pre-1.0.8 multi-season installations for
/// <see cref="GrandfatherSealStore"/> using EF schema state instead of a fixed release date.
/// Counts a playable realm (<c>s6</c>, <c>s9</c>, <c>classic</c>) only when the latest applied
/// migration in <c>public."__EFMigrationsHistory"</c> is strictly before 1.0.8 AND at least one
/// row exists in <c>data."Character"</c>, and includes <c>arena</c> only when at least one playable
/// season already qualifies and <c>arena</c> also has pre-1.0.8 evidence.
/// Never creates, modifies, or deletes any database, table, or row.
/// </summary>
public static class Pre108RealmDatabaseProbe
{
    /// <summary>
    /// Earliest migration ID introduced in 1.0.8 (<c>AdminPanelContext</c>, compared lexicographically
    /// by EF timestamp prefix). The first 1.0.8 <c>EntityDataContext</c> migration is
    /// <c>20261218000000_AddCaseInsensitiveNameUniqueIndexes</c>.
    /// </summary>
    public const string First108MigrationId = "20261217120000_AddAdminUserExternalLogins";

    /// <summary>
    /// First main <c>EntityDataContext</c> migration ID introduced in 1.0.8.
    /// </summary>
    public const string First108DataMigrationId = "20261218000000_AddCaseInsensitiveNameUniqueIndexes";

    private const string ProbeSql = """
        SELECT
            (SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1) AS latest_migration,
            EXISTS (SELECT 1 FROM data."Character") AS has_characters;
        """;

    private static readonly string[] PlayableSeasons =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Classic,
    ];

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="latestMigrationId"/> is a non-empty migration ID
    /// strictly preceding the earliest 1.0.8 migration.
    /// </summary>
    /// <param name="latestMigrationId">Latest applied migration ID from <c>__EFMigrationsHistory</c>.</param>
    /// <returns><see langword="true"/> if the schema is pre-1.0.8; otherwise <see langword="false"/>.</returns>
    public static bool IsPre108MigrationId(string? latestMigrationId)
        => !string.IsNullOrWhiteSpace(latestMigrationId)
            && string.CompareOrdinal(latestMigrationId.Trim(), First108MigrationId) < 0;

    /// <summary>
    /// Registers a read-only PostgreSQL probe backed by <paramref name="ownerConnectionString"/> with
    /// <see cref="GrandfatherSealStore"/>.
    /// </summary>
    /// <param name="ownerConnectionString">The configured owner PostgreSQL connection string.</param>
    public static void Register(string ownerConnectionString)
    {
        if (string.IsNullOrWhiteSpace(ownerConnectionString))
        {
            return;
        }

        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => Detect(ownerConnectionString));
    }

    /// <summary>
    /// Checks each playable realm database (<c>s6</c>, <c>s9</c>, <c>classic</c>) using read-only connections
    /// with short timeouts, and probes <c>arena</c> only when at least one playable realm qualifies.
    /// Returns empty for any missing or unreachable database.
    /// </summary>
    /// <param name="ownerConnectionString">The configured owner PostgreSQL connection string.</param>
    /// <returns>Canonical season keys with verified pre-1.0.8 schema state and character rows.</returns>
    public static IReadOnlyList<string> Detect(string ownerConnectionString)
    {
        NpgsqlConnectionStringBuilder baseBuilder;
        try
        {
            baseBuilder = new NpgsqlConnectionStringBuilder(ownerConnectionString);
        }
        catch (ArgumentException)
        {
            return [];
        }

        var sharedDb = HnmoSeasonInstance.SharedDatabaseName(baseBuilder.Database ?? string.Empty);
        return DetectWithProbe(sharedDb, realmDb => HasPre108Evidence(baseBuilder, realmDb));
    }

    /// <summary>
    /// Evaluates pre-1.0.8 realm databases using a caller-supplied probe delegate. Probes <c>arena</c>
    /// only after at least one playable realm (<c>s6</c>, <c>s9</c>, <c>classic</c>) has evidence.
    /// </summary>
    /// <param name="sharedDatabaseName">Shared (Season 6.3) database name.</param>
    /// <param name="hasPre108Evidence">Delegate returning <see langword="true"/> when a database has pre-1.0.8 evidence.</param>
    /// <returns>Canonical season keys with verified pre-1.0.8 evidence.</returns>
    internal static IReadOnlyList<string> DetectWithProbe(string sharedDatabaseName, Func<string, bool> hasPre108Evidence)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(sharedDatabaseName) || hasPre108Evidence is null)
        {
            return found;
        }

        foreach (var season in PlayableSeasons)
        {
            var realmDb = HnmoSeasonInstance.DatabaseNameFor(season, sharedDatabaseName);
            if (hasPre108Evidence(realmDb))
            {
                found.Add(season);
            }
        }

        if (found.Count >= 1)
        {
            var arenaDb = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Arena, sharedDatabaseName);
            if (hasPre108Evidence(arenaDb))
            {
                found.Add(HnmoSeasonInstance.Arena);
            }
        }

        return found;
    }

    private static bool HasPre108Evidence(NpgsqlConnectionStringBuilder template, string databaseName)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(template.ConnectionString)
            {
                Database = databaseName,
                Pooling = false,
                Timeout = 5,
                CommandTimeout = 5,
                Options = "-c default_transaction_read_only=on",
            };
            using var connection = new NpgsqlConnection(builder.ConnectionString);
            connection.Open();
            using var command = new NpgsqlCommand(ProbeSql, connection);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return false;
            }

            var latestMigration = reader.IsDBNull(0) ? null : reader.GetString(0);
            var hasCharacters = !reader.IsDBNull(1) && reader.GetBoolean(1);
            return hasCharacters && IsPre108MigrationId(latestMigration);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            // Missing database, missing table, or unreachable server grants nothing.
            return false;
        }
    }
}
