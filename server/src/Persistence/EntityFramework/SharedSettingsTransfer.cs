// <copyright file="SharedSettingsTransfer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// The settings of the whole server (name, website, news, VIP levels, bank transfers) on the way into the mode with a Shared
/// Host and back. There they are in <c>hnmo.shared_plugin_setting</c>, once for all seasons; without a Shared Host every
/// season reads them from its own plug-in rows. The table is only filled while the Shared Host is used: what stays in it
/// after a move which failed would win over everything the host sets until the next one.
/// </summary>
public static class SharedSettingsTransfer
{
    /// <summary>
    /// The time of a row which was only taken from a season. The season still has it, so it doesn't go back to all seasons.
    /// </summary>
    private const string TakenOverTime = "'1970-01-01T00:00:00Z'::timestamptz";

    private const string Settings = "hnmo.shared_plugin_setting";

    /// <summary>
    /// Fills the empty table from the season whose panel and website the host used until now, when that isn't Season 6.3
    /// (whose rows are in the shared database anyway). Does nothing once the mode is in use.
    /// </summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="primarySeason">The season whose panel was the main one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of settings which were taken over.</returns>
    public static async Task<int> TakeOverFromPrimarySeasonAsync(string sharedConnectionString, string primarySeason, CancellationToken cancellationToken = default)
    {
        if (primarySeason == HnmoSeasonInstance.SeasonSix)
        {
            return 0;
        }

        var shared = SplitSeasonSixMigrator.ToUnpooledConnectionString(sharedConnectionString);
        await using var conn = new NpgsqlConnection(shared);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (await SplitSeasonSixMigrator.ReadMarkerStatusAsync(conn, cancellationToken).ConfigureAwait(false) == SplitSeasonSixMigrator.StatusCompleted
            || await CountAsync(conn, cancellationToken).ConfigureAwait(false) != 0
            || await OpenWorldAsync(shared, primarySeason, cancellationToken).ConfigureAwait(false) is not { } season)
        {
            return 0;
        }

        var taken = 0;
        await using (season.ConfigureAwait(false))
        {
            await using var read = season.CreateCommand();
            read.CommandText = """
                SELECT DISTINCT ON ("TypeId") "TypeId", "IsActive", "CustomConfiguration" FROM config."PlugInConfiguration"
                WHERE "TypeId" = ANY(@types) ORDER BY "TypeId", "Id";
                """;
            read.Parameters.AddWithValue("types", System.Linq.Enumerable.ToArray(SharedPlugInSettingsCatalog.TypeIds));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                await using var write = conn.CreateCommand();
                write.CommandText = $"INSERT INTO {Settings} (type_id, is_active, custom_configuration, updated_utc) VALUES (@type, @active, @settings, {TakenOverTime}) ON CONFLICT DO NOTHING;";
                write.Parameters.AddWithValue("type", reader.GetGuid(0));
                write.Parameters.AddWithValue("active", reader.GetBoolean(1));
                write.Parameters.Add(new NpgsqlParameter("settings", NpgsqlTypes.NpgsqlDbType.Text) { Value = reader.GetValue(2) });
                taken += await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return taken;
    }

    /// <summary>
    /// Writes what the host set on the Shared Host's panel into the plug-in rows of every season, and empties the table. If it
    /// is interrupted, the table is still there and the next start does it again. Without any world the settings wait in it.
    /// </summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of settings which were in the table.</returns>
    public static async Task<long> BringBackAsync(string sharedConnectionString, ILogger? logger = null, CancellationToken cancellationToken = default)
    {
        var shared = SplitSeasonSixMigrator.ToUnpooledConnectionString(sharedConnectionString);
        if (await SplitSeasonSixMigrator.TryOpenAsync(shared, cancellationToken).ConfigureAwait(false) is not { } conn)
        {
            return 0;
        }

        await using (conn.ConfigureAwait(false))
        {
            var lockKey = PostgresBootstrap.ComputeAdvisoryLockKey(shared, SplitSeasonSixMigrator.AdvisoryLockPurpose);
            await SplitSeasonSixMigrator.AcquireAdvisoryLockAsync(conn, lockKey, cancellationToken).ConfigureAwait(false);
            try
            {
                var settings = await CountAsync(conn, cancellationToken).ConfigureAwait(false);
                if (settings == 0)
                {
                    return 0;
                }

                var seasons = await WriteToOtherSeasonsAsync(conn, shared, cancellationToken).ConfigureAwait(false);
                await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                if (await SplitSeasonSixMigrator.HasLegacyWorldAsync(conn, cancellationToken).ConfigureAwait(false))
                {
                    await RunAsync(conn, tx, WriteHereSql, cancellationToken).ConfigureAwait(false);
                    seasons++;
                }

                if (seasons == 0)
                {
                    return 0;
                }

                await RunAsync(conn, tx, $"DELETE FROM {Settings};", cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                logger?.LogInformation("The settings of the whole server are in the {Seasons} seasons again.", seasons);
                return settings;
            }
            finally
            {
                await SplitSeasonSixMigrator.ReleaseAdvisoryLockAsync(conn, lockKey).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Gets the statements which write the settings into the plug-in rows of the database with the table.</summary>
    internal static string WriteHereSql { get; } = WriteSql(Settings);

    /// <summary>Counts the settings.</summary>
    /// <param name="shared">The connection to the shared database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number; 0 without the table.</returns>
    internal static async Task<long> CountAsync(NpgsqlConnection shared, CancellationToken cancellationToken)
    {
        if (!await SplitSeasonSixMigrator.TableExistsAsync(shared, null, "hnmo", "shared_plugin_setting", cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        await using var cmd = shared.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM {Settings};";
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Writes the settings into the databases of Season 9, the Arena and Classic. Doing it twice changes nothing.</summary>
    /// <param name="shared">The connection to the shared database.</param>
    /// <param name="sharedConnectionString">Its connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of seasons which have a world.</returns>
    internal static async Task<int> WriteToOtherSeasonsAsync(NpgsqlConnection shared, string sharedConnectionString, CancellationToken cancellationToken)
    {
        var seasons = 0;
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            if (season.Key == HnmoSeasonInstance.SeasonSix
                || await OpenWorldAsync(sharedConnectionString, season.Key, cancellationToken).ConfigureAwait(false) is not { } conn)
            {
                continue;
            }

            seasons++;
            await using (conn.ConfigureAwait(false))
            {
                await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await RunAsync(conn, tx, "CREATE TEMP TABLE shared_setting (type_id uuid, is_active boolean, custom_configuration text, updated_utc timestamptz) ON COMMIT DROP;", cancellationToken).ConfigureAwait(false);
                await using (var read = shared.CreateCommand())
                {
                    read.CommandText = $"SELECT type_id, is_active, custom_configuration, updated_utc FROM {Settings};";
                    await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        await using var write = conn.CreateCommand();
                        write.Transaction = tx;
                        write.CommandText = "INSERT INTO shared_setting VALUES (@type, @active, @settings, @time);";
                        write.Parameters.AddWithValue("type", reader.GetGuid(0));
                        write.Parameters.AddWithValue("active", reader.GetBoolean(1));
                        write.Parameters.Add(new NpgsqlParameter("settings", NpgsqlTypes.NpgsqlDbType.Text) { Value = reader.GetValue(2) });
                        write.Parameters.AddWithValue("time", reader.GetDateTime(3));
                        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                await RunAsync(conn, tx, WriteSql("shared_setting"), cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return seasons;
    }

    private static string WriteSql(string source) => $"""
        UPDATE config."PlugInConfiguration" p SET "IsActive" = s.is_active, "CustomConfiguration" = s.custom_configuration
        FROM {source} s WHERE p."TypeId" = s.type_id AND s.updated_utc > {TakenOverTime};
        INSERT INTO config."PlugInConfiguration" ("Id", "GameConfigurationId", "TypeId", "IsActive", "CustomConfiguration")
        SELECT gen_random_uuid(), g."Id", s.type_id, s.is_active, s.custom_configuration
        FROM {source} s CROSS JOIN config."GameConfiguration" g
        WHERE s.updated_utc > {TakenOverTime}
          AND NOT EXISTS (SELECT 1 FROM config."PlugInConfiguration" p WHERE p."TypeId" = s.type_id);
        """;

    private static async Task<NpgsqlConnection?> OpenWorldAsync(string sharedConnectionString, string season, CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(sharedConnectionString);
        builder.Database = HnmoSeasonInstance.DatabaseNameFor(season, builder.Database!);
        var conn = await SplitSeasonSixMigrator.TryOpenAsync(builder.ConnectionString, cancellationToken).ConfigureAwait(false);
        if (conn is null)
        {
            return null;
        }

        if (await SplitSeasonSixMigrator.HasLegacyWorldAsync(conn, cancellationToken).ConfigureAwait(false))
        {
            return conn;
        }

        await conn.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    private static async Task RunAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
