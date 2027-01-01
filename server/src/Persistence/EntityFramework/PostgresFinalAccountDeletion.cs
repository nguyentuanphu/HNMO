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
/// <param name="resolveConnectionString">Optional resolver returning the current shared connection string after live credential changes.</param>
public sealed class PostgresFinalAccountDeletion(string sharedConnectionString, ILogger<PostgresFinalAccountDeletion> logger, Func<string>? resolveConnectionString = null) : IFinalAccountDeletion
{
    private const string LockLimitSql = "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '60s';";

    private const string FindAccountSql = """SELECT "Id", "State", "VaultId", "IsBot" OR "IsTemplate" FROM data."Account" WHERE lower("LoginName") = lower(@login) FOR UPDATE;""";

    // The foreign keys delete the rest of a character and an account. A letter's body has no such key.
    private const string DeleteSql = """
        CREATE TEMP TABLE deleted_character ON COMMIT DROP AS
            SELECT "Id", "Name", "InventoryId" FROM data."Character" WHERE "AccountId" = @account;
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

    // Items the account owns outside its own tables plus personal function states and whispers.
    // Proof of money and items (activityLog.entry, accounts.purgedTombstones, item_origin, item_trace_*, GmCommandLog),
    // server-wide moderation.salt, and network/device bans (moderation.ban kinds 4/5) are kept.
    private const string FeatureStatePredicateSql = """
        (
            (p.feature IN ('multiVault.account', 'itemStacks.account', 'community.account', 'giftCodes.wrongTries', 'missions.account', 'onboarding.account', 'accountSafety.account', 'accounts.lastLogin')
                AND lower(p.scope_id) = lower(@login))
            OR (p.feature = 'multiVault.storage'
                AND starts_with(lower(p.scope_id), lower(@login) || ':'))
            OR (p.feature IN ('storage.overflow.items', 'storage.overflow.corrupt', 'accountSafety.login')
                AND starts_with(lower(p.scope_id), lower(@login) || '|'))
            OR (p.feature = 'giftBox.activity'
                AND @accountN <> '' AND lower(p.scope_id) = lower(@accountN))
            OR (p.feature = 'giftBox.letter'
                AND @accountN <> '' AND starts_with(lower(p.scope_id), lower(@accountN) || ':'))
            OR (p.feature IN ('giftCodes.owed', 'missions.char', 'onboarding.char', 'onboarding.owed', 'resets.char', 's9.muun', 'talismans.character', 'topRaces.seen', 'topRaces.owed', 'worldBosses.owed')
                AND lower(p.scope_id) = ANY(@charIdTexts))
            OR (p.feature IN ('offlineWhispers.queue', 'customRanks.character', 'playerRanking.character', 'gm.permissions', 'community.owed')
                AND lower(p.scope_id) = ANY(@charNamesLower))
            OR (p.feature = 'community.entry'
                AND split_part(lower(p.scope_id), '|', 3) = ANY(@charNamesLower))
            OR (p.feature = 'onboarding.claim'
                AND (lower(p.scope_id) = 'account|' || lower(@login)
                    OR lower(p.scope_id) = 'money|' || lower(@login)
                    OR starts_with(lower(p.scope_id), 'guide|' || lower(@login) || '|')
                    OR lower(p.scope_id) = ANY(SELECT 'kit|' || x FROM unnest(@charIdTexts) x)))
            OR (p.feature = 'moderation.ban'
                AND (
                    ((p.payload_json::jsonb ->> 'kind') IN ('0', '2', 'AccountBan', 'AccountMute')
                        AND lower(p.payload_json::jsonb ->> 'targetKey') = lower(@login))
                    OR ((p.payload_json::jsonb ->> 'kind') IN ('1', '3', 'CharacterBan', 'CharacterMute')
                        AND lower(p.payload_json::jsonb ->> 'targetKey') = ANY(@charNamesLower))
                ))
        )
        """;

    private const string DeleteArchivedStateSql = $$"""
        DELETE FROM hnmo.archived_feature_state p
        WHERE {{FeatureStatePredicateSql}};
        """;

    private NpgsqlConnectionStringBuilder SharedBuilder => new(resolveConnectionString?.Invoke() ?? sharedConnectionString) { Pooling = false, Timeout = 5, CommandTimeout = 90 };

    /// <inheritdoc />
    public async ValueTask<FinalAccountDeletionResult> DeleteAsync(string loginName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        var hasDeleted = false;
        string? season = null;
        try
        {
            await using var shared = new NpgsqlConnection(this.SharedBuilder.ConnectionString);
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
                await DeletePersonalLeftoversAsync(shared, found.Id, loginName, null, null, cancellationToken).ConfigureAwait(false);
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
            var obstacle = (ex as PostgresException)?.SqlState switch
            {
                PostgresErrorCodes.LockNotAvailable => FinalAccountDeletionObstacle.OpenPayment,
                PostgresErrorCodes.InsufficientPrivilege => FinalAccountDeletionObstacle.AccessRefused,
                _ => FinalAccountDeletionObstacle.DatabaseUnavailable,
            };
            return new(obstacle, season, hasDeleted);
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
        await DeletePersonalLeftoversAsync(connection, account.Id, loginName, null, null, cancellationToken).ConfigureAwait(false);
        await DeleteAuctionRowsAsync(connection, loginName, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask DeleteLeftoversAsync(
        string loginName,
        Guid accountId,
        IReadOnlyList<Guid> characterIds,
        IReadOnlyList<string> characterNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        await using var connection = new NpgsqlConnection(this.SharedBuilder.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, LockLimitSql, cancellationToken).ConfigureAwait(false);
        await DeletePersonalLeftoversAsync(connection, accountId, loginName, characterIds, characterNames, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task DeletePersonalLeftoversAsync(
        NpgsqlConnection connection,
        Guid accountId,
        string loginName,
        IReadOnlyList<Guid>? characterIds,
        IReadOnlyList<string>? characterNames,
        CancellationToken cancellationToken)
    {
        string[] charIdTexts;
        string[] charNamesLower;
        if (characterIds is null || characterNames is null)
        {
            var ids = new List<string>();
            var names = new List<string>();
            await using var readChars = new NpgsqlCommand("SELECT \"Id\", \"Name\" FROM deleted_character;", connection);
            await using var reader = await readChars.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetGuid(0);
                ids.Add(id.ToString("D").ToLowerInvariant());
                ids.Add(id.ToString("N").ToLowerInvariant());
                names.Add(reader.GetString(1).ToLowerInvariant());
            }

            charIdTexts = [.. ids];
            charNamesLower = [.. names];
        }
        else
        {
            charIdTexts = characterIds
                .SelectMany(id => new[] { id.ToString("D").ToLowerInvariant(), id.ToString("N").ToLowerInvariant() })
                .ToArray();
            charNamesLower = characterNames.Select(n => n.ToLowerInvariant()).ToArray();
        }

        var accountN = accountId == Guid.Empty ? string.Empty : accountId.ToString("N").ToLowerInvariant();
        var allowLoginCleanup = true;
        if (await HasTableAsync(connection, "data.\"Account\"", cancellationToken).ConfigureAwait(false))
        {
            await using var checkAccount = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM data.\"Account\" WHERE lower(\"LoginName\") = lower(@login) AND (@account = '00000000-0000-0000-0000-000000000000'::uuid OR \"Id\" <> @account));",
                connection);
            checkAccount.Parameters.AddWithValue("login", loginName);
            checkAccount.Parameters.AddWithValue("account", accountId);
            allowLoginCleanup = await checkAccount.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true;
        }

        if (charNamesLower.Length > 0 && await HasTableAsync(connection, "data.\"Character\"", cancellationToken).ConfigureAwait(false))
        {
            var safeNames = new List<string>();
            await using var checkChars = new NpgsqlCommand(
                "SELECT n FROM unnest(@names) AS n WHERE NOT EXISTS (SELECT 1 FROM data.\"Character\" c WHERE lower(c.\"Name\") = n);",
                connection);
            checkChars.Parameters.AddWithValue("names", charNamesLower);
            await using var reader = await checkChars.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                safeNames.Add(reader.GetString(0));
            }

            charNamesLower = [.. safeNames];
        }

        var loginForSql = allowLoginCleanup ? loginName : string.Empty;
        if (await HasStateTableAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            if (allowLoginCleanup)
            {
                await using var storageCmd = new NpgsqlCommand(
                    """
                    DELETE FROM data."ItemStorage" s USING hnmo.player_feature_state p,
                        jsonb_each_text(coalesce(p.payload_json::jsonb -> 'StorageIds', p.payload_json::jsonb -> 'storageIds', '{}')) page
                    WHERE p.feature = 'multiVault.account' AND lower(p.scope_id) = lower(@login) AND s."Id" = page.value::uuid
                        AND NOT EXISTS (SELECT 1 FROM data."Account" a WHERE a."VaultId" = s."Id")
                        AND NOT EXISTS (SELECT 1 FROM data."Character" c WHERE c."InventoryId" = s."Id");
                    """,
                    connection);
                storageCmd.Parameters.AddWithValue("login", loginName);
                await storageCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var cmd = new NpgsqlCommand($"DELETE FROM hnmo.player_feature_state p WHERE {FeatureStatePredicateSql};", connection);
            cmd.Parameters.AddWithValue("login", loginForSql);
            cmd.Parameters.AddWithValue("accountN", accountN);
            cmd.Parameters.AddWithValue("charIdTexts", charIdTexts);
            cmd.Parameters.AddWithValue("charNamesLower", charNamesLower);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "hnmo.archived_feature_state", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand(DeleteArchivedStateSql, connection);
            cmd.Parameters.AddWithValue("login", loginForSql);
            cmd.Parameters.AddWithValue("accountN", accountN);
            cmd.Parameters.AddWithValue("charIdTexts", charIdTexts);
            cmd.Parameters.AddWithValue("charNamesLower", charNamesLower);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "hnmo.chat_log", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand(
                "DELETE FROM hnmo.chat_log WHERE (@account <> '00000000-0000-0000-0000-000000000000'::uuid AND account_id = @account) OR lower(sender) = ANY(@charNamesLower) OR lower(receiver) = ANY(@charNamesLower);",
                connection);
            cmd.Parameters.AddWithValue("account", accountId);
            cmd.Parameters.AddWithValue("charNamesLower", charNamesLower);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (allowLoginCleanup && await HasTableAsync(connection, "data.\"HnmoOnlinePlayer\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoOnlinePlayer\" WHERE lower(\"Login\") = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (allowLoginCleanup && await HasTableAsync(connection, "data.\"HnmoArenaGuildMember\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoArenaGuildMember\" WHERE lower(\"Login\") = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (allowLoginCleanup && await HasTableAsync(connection, "data.\"HnmoLicensedLogin\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoLicensedLogin\" WHERE lower(\"Login\") = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (allowLoginCleanup && await HasTableAsync(connection, "data.\"HnmoSeasonLogin\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoSeasonLogin\" WHERE lower(\"Login\") = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await HasTableAsync(connection, "data.\"HnmoCrossWhisper\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoCrossWhisper\" WHERE lower(\"From\") = ANY(@charNamesLower) OR lower(\"ToCharacter\") = ANY(@charNamesLower);", connection);
            cmd.Parameters.AddWithValue("charNamesLower", charNamesLower);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (allowLoginCleanup && await HasTableAsync(connection, "data.\"HnmoArenaAccount\"", cancellationToken).ConfigureAwait(false))
        {
            await using var cmd = new NpgsqlCommand("DELETE FROM data.\"HnmoArenaAccount\" WHERE lower(\"Login\") = lower(@login);", connection);
            cmd.Parameters.AddWithValue("login", loginName);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> HasTableAsync(NpgsqlConnection connection, string qualifiedTable, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT to_regclass('{qualifiedTable}') IS NOT NULL;", connection);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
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
            var name = HnmoSeasonInstance.DatabaseNameFor(season.Key, this.SharedBuilder.Database!, splitSeasonSix: true);
            if (!existing.Contains(name))
            {
                continue; // never started
            }

            var connectionString = new NpgsqlConnectionStringBuilder(this.SharedBuilder.ConnectionString) { Database = name }.ConnectionString;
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
