// <copyright file="PostgresFinalAccountDeletion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Deletes accounts for good in the databases of all seasons and in the shared one. Each database has a transaction of its
/// own. The shared account stays locked until its seasons are done, so no coin change can start in between, and one which is
/// still open stops the deletion before anything is gone.
/// </summary>
/// <param name="sharedConnectionString">The connection string of the shared database.</param>
/// <param name="logger">The logger.</param>
public sealed class PostgresFinalAccountDeletion(string sharedConnectionString, ILogger<PostgresFinalAccountDeletion> logger) : IFinalAccountDeletion
{
    private const string LockLimitSql = "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '60s';";

    private const string FindAccountSql = """SELECT "Id", "State", "VaultId", "IsBot" OR "IsTemplate" FROM data."Account" WHERE lower("LoginName") = lower(@login) FOR UPDATE;""";

    // The foreign keys delete the rest of a character and an account. A letter's body has no such key.
    private const string DeleteSql = """
        CREATE TEMP TABLE deleted_character ON COMMIT DROP AS
            SELECT "Id", "InventoryId" FROM data."Character" WHERE "AccountId" = @account;
        CREATE TEMP TABLE deleted_letter ON COMMIT DROP AS
            SELECT b."Id", b."SenderAppearanceId" FROM data."LetterBody" b
            JOIN data."LetterHeader" h ON h."Id" = b."HeaderId" JOIN deleted_character c ON c."Id" = h."ReceiverId";
        CREATE TEMP TABLE left_guild ON COMMIT DROP AS
            SELECT DISTINCT m."GuildId" AS "Id" FROM guild."GuildMember" m JOIN deleted_character c ON c."Id" = m."Id";
        DELETE FROM data."LetterBody" WHERE "Id" IN (SELECT "Id" FROM deleted_letter);
        DELETE FROM data."AppearanceData" WHERE "Id" IN (SELECT "SenderAppearanceId" FROM deleted_letter);
        DELETE FROM friend."Friend" WHERE "CharacterId" IN (SELECT "Id" FROM deleted_character) OR "FriendId" IN (SELECT "Id" FROM deleted_character);
        DELETE FROM guild."GuildMember" WHERE "Id" IN (SELECT "Id" FROM deleted_character);
        DELETE FROM data."Account" WHERE "Id" = @account;
        DELETE FROM data."Character" WHERE "Id" IN (SELECT "Id" FROM deleted_character);
        DELETE FROM data."ItemStorage" WHERE "Id" IN (SELECT "InventoryId" FROM deleted_character) OR "Id" = @vault;

        -- A guild without its master: the next in rank leads it, then the most experienced. An empty one goes.
        UPDATE guild."GuildMember" SET "Status" = @master WHERE "Id" IN (
            SELECT DISTINCT ON (m."GuildId") m."Id" FROM guild."GuildMember" m
            JOIN left_guild g ON g."Id" = m."GuildId" LEFT JOIN data."Character" c ON c."Id" = m."Id"
            WHERE NOT EXISTS (SELECT 1 FROM guild."GuildMember" o WHERE o."GuildId" = m."GuildId" AND o."Status" = @master)
            ORDER BY m."GuildId", (m."Status" = @assistant) DESC, (m."Status" = @battle) DESC, c."MasterExperience" DESC NULLS LAST, c."Experience" DESC NULLS LAST, m."Id");
        DELETE FROM left_guild WHERE "Id" IN (SELECT "GuildId" FROM guild."GuildMember");
        UPDATE guild."Guild" SET "AllianceGuildId" = NULL WHERE "AllianceGuildId" IN (SELECT "Id" FROM left_guild);
        UPDATE guild."Guild" SET "HostilityId" = NULL WHERE "HostilityId" IN (SELECT "Id" FROM left_guild);
        DELETE FROM guild."Guild" WHERE "Id" IN (SELECT "Id" FROM left_guild);
        """;

    // PlayerStorePendingSaleStore: a sale whose coins are paid, but whose item isn't handed over yet, or the other way round.
    private const string PendingSaleSql = """
        SELECT EXISTS (SELECT 1 FROM hnmo.player_feature_state p, unnest(@characters) c
        WHERE p.feature = 'playerStore.pendingSale' AND replace(p.payload_json::text, '-', '') ILIKE '%' || replace(c::text, '-', '') || '%');
        """;

    // Items the account owns outside its own tables: the vault pages which aren't in use (MultiVaultPlugIn), stacks with
    // more pieces than fit, and what didn't fit into a storage (StorageOverflowRecovery).
    private const string DeleteStateSql = """
        DELETE FROM data."ItemStorage" s USING hnmo.player_feature_state p,
            jsonb_each_text(coalesce(p.payload_json::jsonb -> 'StorageIds', p.payload_json::jsonb -> 'storageIds', '{}')) page
        WHERE p.feature = 'multiVault.account' AND lower(p.scope_id) = lower(@login) AND s."Id" = page.value::uuid
            AND NOT EXISTS (SELECT 1 FROM data."Account" a WHERE a."VaultId" = s."Id")
            AND NOT EXISTS (SELECT 1 FROM data."Character" c WHERE c."InventoryId" = s."Id");
        DELETE FROM hnmo.player_feature_state p
        WHERE (p.feature IN ('multiVault.account', 'itemStacks.account') AND lower(p.scope_id) = lower(@login))
            OR (p.feature = 'multiVault.storage' AND starts_with(lower(p.scope_id), lower(@login) || ':'))
            OR (p.feature IN ('storage.overflow.items', 'storage.overflow.corrupt') AND starts_with(lower(p.scope_id), lower(@login) || '|'));
        """;

    private readonly NpgsqlConnectionStringBuilder _shared = new(sharedConnectionString) { Pooling = false, Timeout = 5, CommandTimeout = 90 };

    /// <inheritdoc />
    public async ValueTask<FinalAccountDeletionResult> DeleteAsync(string loginName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        var hasDeleted = false;
        string? season = null;
        try
        {
            await using var shared = new NpgsqlConnection(this._shared.ConnectionString);
            await shared.OpenAsync(cancellationToken).ConfigureAwait(false);
            var databases = await this.FindSeasonDatabasesAsync(shared, cancellationToken).ConfigureAwait(false);
            await using var transaction = await shared.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(shared, LockLimitSql, cancellationToken).ConfigureAwait(false);

            // A prepared coin change holds this row, so an open one ends the wait here.
            var account = await FindAsync(shared, loginName, cancellationToken).ConfigureAwait(false);
            if (account is { State: not AccountState.Banned })
            {
                return new(FinalAccountDeletionObstacle.NotBanned, null, false);
            }

            foreach (var (key, connectionString) in databases)
            {
                season = key;
                await CheckAccountAsync(connectionString, loginName, cancellationToken).ConfigureAwait(false);
                if (await HasOpenSaleAsync(connectionString, shared, loginName, cancellationToken).ConfigureAwait(false)
                    || await HasOpenAuctionAsync(connectionString, loginName, cancellationToken).ConfigureAwait(false))
                {
                    return new(FinalAccountDeletionObstacle.OpenPayment, season, false);
                }
            }

            foreach (var (key, connectionString) in databases)
            {
                season = key;
                hasDeleted |= await DeletePartAsync(connectionString, loginName, cancellationToken).ConfigureAwait(false);
            }

            season = null;
            if (account is { } found)
            {
                await DeleteAsync(shared, found, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            hasDeleted = true;

            // A try to log in meanwhile may have copied the account to its season again; from now on it can't.
            foreach (var (key, connectionString) in databases)
            {
                season = key;
                await DeletePartAsync(connectionString, loginName, cancellationToken).ConfigureAwait(false);
            }

            return new(null, null, true);
        }
        catch (NotOnePlayerException)
        {
            return new(FinalAccountDeletionObstacle.NotOnePlayer, season, hasDeleted);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            logger.LogWarning(ex, "The final deletion of an account stopped at {Season}; it can go on later.", season ?? "the shared database");
            var isLocked = ex is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable };
            return new(isLocked ? FinalAccountDeletionObstacle.OpenPayment : FinalAccountDeletionObstacle.DatabaseUnavailable, season, hasDeleted);
        }
    }

    // Before anything is deleted anywhere, each season must have at most one account of this name, and a player's.
    private static async Task CheckAccountAsync(string connectionString, string loginName, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, LockLimitSql, cancellationToken).ConfigureAwait(false);
        _ = await FindAsync(connection, loginName, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> HasOpenSaleAsync(string connectionString, NpgsqlConnection shared, string loginName, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var characters = new List<Guid>();
        await using (var command = new NpgsqlCommand("""SELECT c."Id" FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE lower(a."LoginName") = lower(@login);""", connection))
        {
            command.Parameters.AddWithValue("login", loginName);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                characters.Add(reader.GetGuid(0));
            }
        }

        return characters.Count > 0
            && (await IsInSaleAsync(connection, characters, cancellationToken).ConfigureAwait(false)
                || await IsInSaleAsync(shared, characters, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<bool> IsInSaleAsync(NpgsqlConnection connection, List<Guid> characters, CancellationToken cancellationToken)
    {
        if (!await HasStateTableAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await using var command = new NpgsqlCommand(PendingSaleSql, connection);
        command.Parameters.AddWithValue("characters", characters.ToArray());
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> HasOpenAuctionAsync(string connectionString, string loginName, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (await HasTableAsync(connection, "hnmo.item_auctions", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM hnmo.item_auctions WHERE status = 0 AND (lower(seller_login) = lower(@login) OR lower(highest_bidder_login) = lower(@login)));",
                connection);
            cmd.Parameters.AddWithValue("login", loginName);
            if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                return true;
            }
        }

        if (await HasTableAsync(connection, "hnmo.item_auction_deliveries", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM hnmo.item_auction_deliveries WHERE lower(recipient_login) = lower(@login));",
                connection);
            cmd.Parameters.AddWithValue("login", loginName);
            if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                return true;
            }
        }

        if (await HasTableAsync(connection, "hnmo.item_auction_payouts", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM hnmo.item_auction_payouts WHERE lower(recipient_login) = lower(@login));",
                connection);
            cmd.Parameters.AddWithValue("login", loginName);
            if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> HasTableAsync(NpgsqlConnection connection, string qualifiedTable, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT to_regclass('{qualifiedTable}') IS NOT NULL;", connection);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> HasStateTableAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass('hnmo.player_feature_state') IS NOT NULL;", connection);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> DeletePartAsync(string connectionString, string loginName, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, LockLimitSql, cancellationToken).ConfigureAwait(false);
        if (await FindAsync(connection, loginName, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return false;
        }

        await DeleteAsync(connection, account, cancellationToken).ConfigureAwait(false);
        if (await HasStateTableAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            await using var command = new NpgsqlCommand(DeleteStateSql, connection);
            command.Parameters.AddWithValue("login", loginName);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await DeleteAuctionRowsAsync(connection, loginName, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static async Task DeleteAuctionRowsAsync(NpgsqlConnection connection, string loginName, CancellationToken cancellationToken)
    {
        if (await HasTableAsync(connection, "hnmo.item_auctions", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_auctions WHERE lower(seller_login) = lower(@login) OR lower(highest_bidder_login) = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "hnmo.item_auction_bids", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_auction_bids WHERE lower(bidder_login) = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "hnmo.item_auction_deliveries", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_auction_deliveries WHERE lower(recipient_login) = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "hnmo.item_auction_payouts", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_auction_payouts WHERE lower(recipient_login) = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task DeleteAsync(NpgsqlConnection connection, (Guid Id, AccountState State, Guid? Vault) account, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(DeleteSql, connection);
        command.Parameters.AddWithValue("account", account.Id);
        command.Parameters.Add(new NpgsqlParameter("vault", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)account.Vault ?? DBNull.Value });
        command.Parameters.AddWithValue("master", (short)GuildPosition.GuildMaster);
        command.Parameters.AddWithValue("assistant", (short)GuildPosition.AssistantMaster);
        command.Parameters.AddWithValue("battle", (short)GuildPosition.BattleMaster);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(Guid Id, AccountState State, Guid? Vault)?> FindAsync(NpgsqlConnection connection, string loginName, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(FindAccountSql, connection);
        command.Parameters.AddWithValue("login", loginName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        (Guid Id, AccountState State, Guid? Vault) account = (reader.GetGuid(0), (AccountState)reader.GetInt32(1), await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetGuid(2));
        if (reader.GetBoolean(3) || await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new NotOnePlayerException();
        }

        return account;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<(string Season, string ConnectionString)>> FindSeasonDatabasesAsync(NpgsqlConnection shared, CancellationToken cancellationToken)
    {
        var existing = new HashSet<string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("SELECT datname::text FROM pg_database WHERE NOT datistemplate;", shared))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existing.Add(reader.GetString(0));
            }
        }

        var result = new List<(string Season, string ConnectionString)>();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            var name = HnmoSeasonInstance.DatabaseNameFor(season.Key, this._shared.Database!, splitSeasonSix: true);
            if (!existing.Contains(name))
            {
                continue; // never started
            }

            var connectionString = new NpgsqlConnectionStringBuilder(this._shared.ConnectionString) { Database = name }.ConnectionString;
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var hasAccounts = new NpgsqlCommand("SELECT to_regclass('data.\"Account\"') IS NOT NULL;", connection);
            if (await hasAccounts.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
            {
                result.Add((season.Key, connectionString));
            }
        }

        return result;
    }

    /// <summary>The name doesn't stand for exactly one player.</summary>
    private sealed class NotOnePlayerException : Exception;
}
