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
    /// <summary>What the name of Season 6.3's own database ends with, on a host whose seasons are split.</summary>
    private const string SeasonSixSuffix = "_" + HnmoSeasonInstance.SeasonSix;

    /// <summary>A letter of the gift box which hasn't run out; the caller adds that nobody collected it.</summary>
    private const string WaitingGift =
        "replace(a.\"Id\"::text, '-', '') IN (SELECT split_part(x.scope_id, ':', 1) FROM hnmo.player_feature_state x WHERE x.feature = 'giftBox.letter'"
        + " AND coalesce((x.payload_json->>'expiresAtUtc')::timestamptz, 'infinity') > now()";

    /// <summary>
    /// What else an account can own, with the table it is in. A season which was switched off before an update may not
    /// have the newer tables yet; then nobody owns anything there.
    /// </summary>
    private static readonly (string Table, string Condition)[] Valuables =
    [
        ("data.\"Account\"", "a.\"IsVaultExtended\""),
        ("data.\"AccountCharacterClass\"", "EXISTS (SELECT 1 FROM data.\"AccountCharacterClass\" x WHERE x.\"AccountId\" = a.\"Id\")"),
        ("data.\"ItemStorage\"", "EXISTS (SELECT 1 FROM data.\"ItemStorage\" x WHERE x.\"Id\" = a.\"VaultId\" AND x.\"Money\" > 0)"),
        ("data.\"AccountAttributeGrant\"", "EXISTS (SELECT 1 FROM data.\"AccountAttributeGrant\" x WHERE x.\"AccountId\" = a.\"Id\" AND (x.\"ValidUntil\" IS NULL OR x.\"ValidUntil\" > now()))"),
        ("data.\"CashShopStorageItem\"", "EXISTS (SELECT 1 FROM data.\"CashShopStorageItem\" x WHERE x.\"AccountId\" = a.\"Id\")"),
        ("data.\"JewelBankBalance\"", "EXISTS (SELECT 1 FROM data.\"JewelBankBalance\" x WHERE x.\"AccountId\" = a.\"Id\" AND x.\"Count\" > 0)"),
        ("data.\"AssetOperation\"", "EXISTS (SELECT 1 FROM data.\"AssetOperation\" x WHERE x.\"AccountId\" = a.\"Id\" AND x.\"PendingCount\" > 0)"),
        ("hnmo.player_feature_state", "lower(a.\"LoginName\") IN (SELECT lower(split_part(split_part(x.scope_id, ':', 1), '|', 1)) FROM hnmo.player_feature_state x WHERE x.feature IN ('multiVault.account', 'multiVault.storage', 'storage.overflow.items', 'storage.overflow.corrupt'))"),

        // Coins which wait for the next sign-in, except the welcome coins which every new account gets.
        ("data.\"CashShopCoinGrant\"", "EXISTS (SELECT 1 FROM data.\"CashShopCoinGrant\" x WHERE x.\"AccountId\" = a.\"Id\" AND x.\"AppliedAt\" IS NULL AND coalesce(x.\"Reference\", '') NOT LIKE 'welcome-%')"),
    ];

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadOtherSeasonsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, SeasonAccountContent>(StringComparer.OrdinalIgnoreCase);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var sharedDatabase = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        if (sharedDatabase.EndsWith(SeasonSixSuffix, StringComparison.OrdinalIgnoreCase))
        {
            sharedDatabase = sharedDatabase[..^SeasonSixSuffix.Length];
        }

        builder.Pooling = false;
        builder.Options = "-c default_transaction_read_only=on";
        builder.Database = sharedDatabase;
        await ReadAsync(builder.ConnectionString, result, valuablesOnly: true, cancellationToken).ConfigureAwait(false);

        // After the split Season 6.3 has a database of its own as well, and the shared one no longer gets its new
        // characters. Whether the split is on doesn't matter here: a database which is there is read.
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            builder.Database = season.Key == HnmoSeasonInstance.SeasonSix
                ? sharedDatabase + SeasonSixSuffix
                : HnmoSeasonInstance.DatabaseNameFor(season.Key, sharedDatabase);
            try
            {
                await ReadAsync(builder.ConnectionString, result, valuablesOnly: false, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                // Usually this season has no database of its own on this host, so nobody owns anything there. While a
                // backup is restored, or after that was interrupted, its data is under another name.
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

    private static async ValueTask<bool> ExistsAsync(NpgsqlConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection);
        command.Parameters.AddWithValue("table", table);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async ValueTask ReadAsync(string seasonConnectionString, Dictionary<string, SeasonAccountContent> result, bool valuablesOnly, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(seasonConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var conditions = new List<string>();
        foreach (var (table, condition) in Valuables)
        {
            if (await ExistsAsync(connection, table, cancellationToken).ConfigureAwait(false))
            {
                conditions.Add(condition);
            }
        }

        if (await ExistsAsync(connection, "hnmo.player_feature_state", cancellationToken).ConfigureAwait(false))
        {
            conditions.Add(await ExistsAsync(connection, "data.\"CashShopCoinGrant\"", cancellationToken).ConfigureAwait(false)
                ? $"{WaitingGift} AND NOT EXISTS (SELECT 1 FROM data.\"CashShopCoinGrant\" g WHERE g.\"Reference\" = 'mail:' || x.scope_id AND g.\"AppliedAt\" IS NOT NULL))"
                : WaitingGift + ")");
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
