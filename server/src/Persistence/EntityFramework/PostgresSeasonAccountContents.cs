// <copyright file="PostgresSeasonAccountContents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Interfaces;
using Npgsql;

/// <summary>Reads what the shared accounts own in the databases of Season 9, Arena and Classic 0.97d. Never writes.</summary>
/// <param name="connectionString">The connection string of any season's database.</param>
public sealed class PostgresSeasonAccountContents(string connectionString) : ISeasonAccountContents
{
    private const string ContentsSql = """
        SELECT a."LoginName",
               (SELECT count(*) FROM data."Character" c WHERE c."AccountId" = a."Id")::int,
               (SELECT count(*) FROM data."Item" i WHERE i."ItemStorageId" = a."VaultId")::int
        FROM data."Account" a
        """;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadOtherSeasonsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, SeasonAccountContent>(StringComparer.OrdinalIgnoreCase);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var sharedDatabase = HnmoSeasonInstance.SharedDatabaseName(builder.Database ?? string.Empty);
        foreach (var season in HnmoSeasonInstance.SecondarySeasons)
        {
            builder.Database = HnmoSeasonInstance.DatabaseNameFor(season.Key, sharedDatabase);
            builder.Pooling = false;
            builder.Options = "-c default_transaction_read_only=on";
            try
            {
                await ReadAsync(builder.ConnectionString, result, cancellationToken).ConfigureAwait(false);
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

    private static async ValueTask ReadAsync(string seasonConnectionString, Dictionary<string, SeasonAccountContent> result, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(seasonConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(ContentsSql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var characters = reader.GetInt32(1);
            var vaultItems = reader.GetInt32(2);
            if (characters == 0 && vaultItems == 0)
            {
                continue;
            }

            var login = reader.GetString(0);
            var known = result.GetValueOrDefault(login);
            result[login] = new SeasonAccountContent(known.Characters + characters, known.VaultItems + vaultItems);
        }
    }
}
