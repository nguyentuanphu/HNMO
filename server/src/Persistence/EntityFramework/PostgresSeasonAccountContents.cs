// <copyright file="PostgresSeasonAccountContents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Interfaces;
using Npgsql;

/// <summary>Reads what the shared accounts own in the databases of all seasons. Never writes.</summary>
/// <param name="connectionString">The connection string of any season's database.</param>
public sealed class PostgresSeasonAccountContents(string connectionString) : ISeasonAccountContents
{
    /// <summary>
    /// What else an account can own, with the table it is in. A season which was switched off before an update may not
    /// have the newer tables yet; then nobody owns anything there.
    /// </summary>
    private static readonly (string Table, string Condition)[] Valuables =
    [
        ("data.\"ItemStorage\"", "EXISTS (SELECT 1 FROM data.\"ItemStorage\" x WHERE x.\"Id\" = a.\"VaultId\" AND x.\"Money\" > 0)"),
        ("data.\"AccountAttributeGrant\"", "EXISTS (SELECT 1 FROM data.\"AccountAttributeGrant\" x WHERE x.\"AccountId\" = a.\"Id\" AND (x.\"ValidUntil\" IS NULL OR x.\"ValidUntil\" > now()))"),
        ("data.\"CashShopStorageItem\"", "EXISTS (SELECT 1 FROM data.\"CashShopStorageItem\" x WHERE x.\"AccountId\" = a.\"Id\")"),
        ("data.\"JewelBankBalance\"", "EXISTS (SELECT 1 FROM data.\"JewelBankBalance\" x WHERE x.\"AccountId\" = a.\"Id\" AND x.\"Count\" > 0)"),
        ("data.\"AssetOperation\"", "EXISTS (SELECT 1 FROM data.\"AssetOperation\" x WHERE x.\"AccountId\" = a.\"Id\" AND x.\"PendingCount\" > 0)"),
        ("hnmo.player_feature_state", "lower(a.\"LoginName\") IN (SELECT lower(split_part(split_part(x.scope_id, ':', 1), '|', 1)) FROM hnmo.player_feature_state x WHERE x.feature IN ('multiVault.account', 'multiVault.storage', 'storage.overflow.items'))"),
    ];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadOtherSeasonsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, SeasonAccountContent>(StringComparer.OrdinalIgnoreCase);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var sharedDatabase = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        builder.Pooling = false;
        builder.Options = "-c default_transaction_read_only=on";
        builder.Database = sharedDatabase;
        await ReadAsync(builder.ConnectionString, result, valuablesOnly: true, cancellationToken).ConfigureAwait(false);
        foreach (var season in HnmoSeasonInstance.SecondarySeasons)
        {
            builder.Database = HnmoSeasonInstance.DatabaseNameFor(season.Key, sharedDatabase);
            try
            {
                await ReadAsync(builder.ConnectionString, result, valuablesOnly: false, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                // Usually this season was never set up on this host, so nobody owns anything there. While a backup is
                // restored, or after that was interrupted, its data is under another name.
                if (await HasSnapshotCopyAsync(connectionString, builder.Database!, cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"The database of season '{season.Key}' is being restored.", ex);
                }
            }
        }

        return result;
    }

    private static async ValueTask<bool> HasSnapshotCopyAsync(string sharedConnectionString, string seasonDatabase, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(sharedConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        // The database itself counts too: the restore may have finished between the two looks.
        await using var command = new NpgsqlCommand("SELECT datname FROM pg_database", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            if (string.Equals(name, seasonDatabase, StringComparison.Ordinal)
                || PostgresBootstrap.IsOldSnapshotDatabaseForTarget(name, seasonDatabase)
                || PostgresBootstrap.IsStagingSnapshotDatabaseForTarget(name, seasonDatabase))
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask ReadAsync(string seasonConnectionString, Dictionary<string, SeasonAccountContent> result, bool valuablesOnly, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(seasonConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var conditions = new List<string>();
        foreach (var (table, condition) in Valuables)
        {
            await using var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection);
            exists.Parameters.AddWithValue("table", table);
            if (await exists.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                conditions.Add(condition);
            }
        }

        var sql = $"""
            SELECT a."LoginName",
                   (SELECT count(*) FROM data."Character" c WHERE c."AccountId" = a."Id")::int,
                   (SELECT count(*) FROM data."Item" i WHERE i."ItemStorageId" = a."VaultId")::int,
                   {(conditions.Count == 0 ? "false" : string.Join(" OR ", conditions))}
            FROM data."Account" a
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var characters = valuablesOnly ? 0 : reader.GetInt32(1);
            var vaultItems = valuablesOnly ? 0 : reader.GetInt32(2);
            var valuables = reader.GetBoolean(3);
            if (characters == 0 && vaultItems == 0 && !valuables)
            {
                continue;
            }

            var login = reader.GetString(0);
            var known = result.GetValueOrDefault(login);
            result[login] = new SeasonAccountContent(known.Characters + characters, known.VaultItems + vaultItems, known.HasOtherValuables || valuables);
        }
    }
}
