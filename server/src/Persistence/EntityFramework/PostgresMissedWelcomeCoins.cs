// <copyright file="PostgresMissedWelcomeCoins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Npgsql;

/// <summary>
/// Gives the welcome coins once to the player accounts which signed up since 11 December 2026 and got none (i393):
/// from then on the server refused the website's grants. It runs once per shared database, whichever season's program
/// starts first; an account which has its welcome coins never gets them again.
/// </summary>
public static class PostgresMissedWelcomeCoins
{
    /// <summary>11 December 2026, 00:00 in Sydney: the accounts made from then on.</summary>
    public static readonly DateTime SinceUtc = new(2026, 12, 10, 13, 0, 0, DateTimeKind.Utc);

    /// <summary>The name of this job among the jobs which run only once.</summary>
    internal const string JobName = "missed-welcome-coins-2026-12";

    /// <summary>The table of the jobs which run only once; a snapshot of the database is restored with it.</summary>
    internal const string SchemaSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.one_time_job (
            name text PRIMARY KEY,
            done_utc timestamp with time zone NOT NULL,
            changed_rows integer NOT NULL DEFAULT 0);
        """;

    // Bots, templates and accounts with rights in the game aren't new players. "welcome-" is looked up per account too, so
    // a renamed account doesn't get them again.
    private const string GiveSql = """
        INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "AppliedAt", "CoinType", "CreatedAt", "GrantedBy", "Reason", "Reference")
        SELECT gen_random_uuid(), account."Id", @amount, NULL, @coinType, @now, @grantedBy, @reason, 'welcome-' || lower(account."LoginName")
        FROM data."Account" account
        WHERE account."RegistrationDate" >= @since
          AND NOT account."IsBot"
          AND NOT account."IsTemplate"
          AND account."State" = ANY(@states)
          AND NOT lower(account."LoginName") = ANY(@testAccounts)
          AND NOT EXISTS (
              SELECT 1 FROM data."CashShopCoinGrant" given
              WHERE given."AccountId" = account."Id" AND given."Reference" LIKE 'welcome-%')
        ON CONFLICT ("Reference") DO NOTHING;
        """;

    /// <summary>
    /// Marks the job as done on a database which was made anew: nobody there missed anything. A backup file restored into
    /// it keeps the balances, but not who got coins, so the job would give them a second time.
    /// </summary>
    /// <param name="connectionString">The connection string of the new database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async Task SkipOnNewDatabaseAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand($"{SchemaSql} INSERT INTO hnmo.one_time_job (name, done_utc) VALUES ('{JobName}', now()) ON CONFLICT (name) DO NOTHING;", connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the job when it hasn't run on this database yet.</summary>
    /// <param name="connectionString">The connection string of the shared account database.</param>
    /// <param name="amount">The amount of the host's settings; 0 gives nothing, and the job counts as done.</param>
    /// <param name="coinType">The coin type of the host's settings.</param>
    /// <param name="grantedBy">Who gives the coins, for the coin history.</param>
    /// <param name="reason">The reason, for the coin history.</param>
    /// <param name="testAccounts">The login names of the test accounts, which get nothing.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many accounts got coins; <c>null</c> when the job had already run.</returns>
    public static async Task<int?> GiveOnceAsync(
        string connectionString,
        int amount,
        CashShopCoinType coinType,
        string grantedBy,
        string reason,
        IEnumerable<string> testAccounts,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await PostgresBootstrap.EnsureRuntimeTablesAsync(connection, ["hnmo.one_time_job"], ["hnmo"], SchemaSql, cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // The seasons' programs start side by side: one at a time, and the others then find the job done.
        await using (var jobLock = new NpgsqlCommand($"SELECT pg_advisory_xact_lock(hashtext('{JobName}'));", connection, transaction))
        {
            await jobLock.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var mark = new NpgsqlCommand("INSERT INTO hnmo.one_time_job (name, done_utc) VALUES (@name, @now) ON CONFLICT (name) DO NOTHING", connection, transaction))
        {
            mark.Parameters.AddWithValue("name", JobName);
            mark.Parameters.AddWithValue("now", DateTime.UtcNow);
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                return null;
            }
        }

        var given = 0;
        if (amount > 0)
        {
            await using var give = new NpgsqlCommand(GiveSql, connection, transaction);
            give.Parameters.AddWithValue("amount", amount);
            give.Parameters.AddWithValue("coinType", (int)coinType);
            give.Parameters.AddWithValue("now", DateTime.UtcNow);
            give.Parameters.AddWithValue("grantedBy", grantedBy);
            give.Parameters.AddWithValue("reason", reason);
            give.Parameters.AddWithValue("since", SinceUtc);
            give.Parameters.AddWithValue("states", new[] { (int)AccountState.Normal, (int)AccountState.Banned, (int)AccountState.TemporarilyBanned });
            give.Parameters.AddWithValue("testAccounts", testAccounts.Select(name => name.ToLowerInvariant()).ToArray());
            given = await give.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var count = new NpgsqlCommand("UPDATE hnmo.one_time_job SET changed_rows = @given WHERE name = @name", connection, transaction))
        {
            count.Parameters.AddWithValue("given", given);
            count.Parameters.AddWithValue("name", JobName);
            await count.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return given;
    }
}
