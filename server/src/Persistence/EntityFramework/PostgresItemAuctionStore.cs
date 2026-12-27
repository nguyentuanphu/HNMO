// <copyright file="PostgresItemAuctionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// PostgreSQL-backed per-season <see cref="IAuctionStore"/> using transactional row locks (<c>FOR UPDATE</c>).
/// </summary>
public sealed class PostgresItemAuctionStore(string connectionString) : IAuctionStore
{
    /// <summary>DDL for the per-season item auction tables.</summary>
    internal const string SchemaSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.item_auctions (
            id TEXT PRIMARY KEY,
            seller_login TEXT NOT NULL,
            seller_character TEXT NOT NULL,
            item_json JSONB NOT NULL,
            currency INT NOT NULL,
            start_price INT NOT NULL,
            current_bid INT NOT NULL,
            bid_count INT NOT NULL,
            highest_bidder_login TEXT NOT NULL DEFAULT '',
            highest_bidder_character TEXT NOT NULL DEFAULT '',
            created_at_utc TIMESTAMPTZ NOT NULL,
            ends_at_utc TIMESTAMPTZ NOT NULL,
            status INT NOT NULL,
            version BIGINT NOT NULL DEFAULT 1
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_auctions_status_end
            ON hnmo.item_auctions (status, ends_at_utc);
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_auctions_seller
            ON hnmo.item_auctions (lower(seller_login)) WHERE status = 0;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_hnmo_item_auctions_active_serial
            ON hnmo.item_auctions ((item_json->>'serial'))
            WHERE status = 0 AND COALESCE(item_json->>'serial', '') <> '' AND item_json->>'serial' <> '00000000-0000-0000-0000-000000000000';

        CREATE TABLE IF NOT EXISTS hnmo.item_auction_bids (
            id TEXT PRIMARY KEY,
            auction_id TEXT NOT NULL,
            bidder_login TEXT NOT NULL,
            bidder_character TEXT NOT NULL,
            amount INT NOT NULL,
            placed_at_utc TIMESTAMPTZ NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_auction_bids_auction
            ON hnmo.item_auction_bids (auction_id, placed_at_utc DESC);

        CREATE TABLE IF NOT EXISTS hnmo.item_auction_deliveries (
            id TEXT PRIMARY KEY,
            auction_id TEXT NOT NULL,
            recipient_login TEXT NOT NULL,
            item_json JSONB NOT NULL,
            reason TEXT NOT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            give_attempted_at_utc TIMESTAMPTZ NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_auction_deliveries_recipient
            ON hnmo.item_auction_deliveries (lower(recipient_login), created_at_utc);

        CREATE TABLE IF NOT EXISTS hnmo.item_auction_payouts (
            id TEXT PRIMARY KEY,
            auction_id TEXT NOT NULL,
            recipient_login TEXT NOT NULL,
            currency INT NOT NULL,
            amount INT NOT NULL,
            reason TEXT NOT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            claim_id TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_auction_payouts_recipient
            ON hnmo.item_auction_payouts (lower(recipient_login), created_at_utc);
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private int _schemaEnsured;

    /// <inheritdoc />
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._schemaEnsured) == 1)
        {
            return;
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await PostgresBootstrap.EnsureRuntimeTablesAsync(
            conn,
            ["hnmo.item_auctions", "hnmo.item_auction_bids", "hnmo.item_auction_deliveries", "hnmo.item_auction_payouts"],
            ["hnmo"],
            SchemaSql,
            cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref this._schemaEnsured, 1);
    }

    /// <inheritdoc />
    public Task<AuctionCreateStatus> CreateAuctionAsync(AuctionRecord auction, int maxPerAccount, CancellationToken cancellationToken = default)
        => this.CreateAuctionInTxAsync(null, null, auction, maxPerAccount, cancellationToken);

    /// <inheritdoc />
    public async Task<AuctionCreateStatus> CreateAuctionInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        AuctionRecord auction,
        int maxPerAccount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auction);
        if (auction.StartPrice <= 0 || auction.EndsAtUtc <= auction.CreatedAtUtc)
        {
            return AuctionCreateStatus.InvalidInput;
        }

        if (auction.Item.StorageId == Guid.Empty)
        {
            return AuctionCreateStatus.InvalidItem;
        }

        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var ownsConn = connection is not NpgsqlConnection;
        var conn = ownsConn ? new NpgsqlConnection(connectionString) : (NpgsqlConnection)connection!;
        if (ownsConn)
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        NpgsqlTransaction? ownedTx = null;
        var tx = transaction as NpgsqlTransaction;
        if (ownsConn)
        {
            ownedTx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            tx = ownedTx;
        }

        try
        {
            await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext($1));", conn, tx))
            {
                lockCmd.Parameters.AddWithValue(auction.SellerLogin.ToLowerInvariant());
                await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (auction.Item.Serial != Guid.Empty)
            {
                await using var serialCmd = new NpgsqlCommand(
                    "SELECT EXISTS (SELECT 1 FROM hnmo.item_auctions WHERE status = 0 AND item_json->>'serial' = $1 LIMIT 1);",
                    conn,
                    tx);
                serialCmd.Parameters.AddWithValue(auction.Item.Serial.ToString());
                if (Convert.ToBoolean(await serialCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)))
                {
                    if (ownedTx is not null)
                    {
                        await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return AuctionCreateStatus.DuplicateSerial;
                }
            }

            int activeCount;
            await using (var countCmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM hnmo.item_auctions WHERE status = 0 AND lower(seller_login) = lower($1);",
                conn,
                tx))
            {
                countCmd.Parameters.AddWithValue(auction.SellerLogin);
                activeCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            }

            if (activeCount >= Math.Max(1, maxPerAccount))
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return AuctionCreateStatus.LimitReached;
            }

            await using (var insert = new NpgsqlCommand(
                """
                INSERT INTO hnmo.item_auctions
                (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version)
                VALUES ($1, $2, $3, $4, $5, $6, 0, 0, '', '', $7, $8, 0, 1);
                """,
                conn,
                tx))
            {
                insert.Parameters.AddWithValue(auction.Id);
                insert.Parameters.AddWithValue(auction.SellerLogin);
                insert.Parameters.AddWithValue(auction.SellerCharacter);
                insert.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(auction.Item, JsonOptions), NpgsqlDbType = NpgsqlDbType.Jsonb });
                insert.Parameters.AddWithValue((int)auction.Currency);
                insert.Parameters.AddWithValue(auction.StartPrice);
                insert.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, EnsureUtc(auction.CreatedAtUtc));
                insert.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, EnsureUtc(auction.EndsAtUtc));
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (ownedTx is not null)
            {
                await ownedTx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return AuctionCreateStatus.Success;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            if (ownedTx is not null)
            {
                await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            return AuctionCreateStatus.DuplicateSerial;
        }
        finally
        {
            if (ownedTx is not null)
            {
                await ownedTx.DisposeAsync().ConfigureAwait(false);
            }

            if (ownsConn)
            {
                await conn.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> HasActiveAuctionWithSerialAsync(Guid serial, CancellationToken cancellationToken = default)
    {
        if (serial == Guid.Empty)
        {
            return false;
        }

        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM hnmo.item_auctions WHERE status = 0 AND item_json->>'serial' = $1 LIMIT 1);",
            conn);
        cmd.Parameters.AddWithValue(serial.ToString());
        return Convert.ToBoolean(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<AuctionRecord?> GetAuctionAsync(string auctionId, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                   highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
            FROM hnmo.item_auctions WHERE id = $1;
            """,
            conn);
        cmd.Parameters.AddWithValue(auctionId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadAuction(reader) : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuctionRecord>> ListActiveAuctionsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                   highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
            FROM hnmo.item_auctions WHERE status = 0 ORDER BY ends_at_utc ASC LIMIT $1;
            """,
            conn);
        cmd.Parameters.AddWithValue(Math.Max(1, limit));
        var list = new List<AuctionRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadAuction(reader));
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuctionRecord>> ListRecentAuctionsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                   highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
            FROM hnmo.item_auctions ORDER BY created_at_utc DESC LIMIT $1;
            """,
            conn);
        cmd.Parameters.AddWithValue(Math.Max(1, limit));
        var list = new List<AuctionRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadAuction(reader));
        }

        return list;
    }

    /// <inheritdoc />
    public Task<AuctionBidResult> PlaceBidAsync(
        string auctionId,
        string bidderLogin,
        string bidderCharacter,
        int amount,
        int minStepAbsolute,
        int minStepPercent,
        int extensionSeconds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
        => this.PlaceBidInTxAsync(null, null, auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

    /// <inheritdoc />
    public async Task<AuctionBidResult> PlaceBidInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string auctionId,
        string bidderLogin,
        string bidderCharacter,
        int amount,
        int minStepAbsolute,
        int minStepPercent,
        int extensionSeconds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nowUtc = EnsureUtc(utcNow);
        var ownsConn = connection is not NpgsqlConnection;
        var conn = ownsConn ? new NpgsqlConnection(connectionString) : (NpgsqlConnection)connection!;
        if (ownsConn)
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        NpgsqlTransaction? ownedTx = null;
        var tx = transaction as NpgsqlTransaction;
        if (ownsConn)
        {
            ownedTx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            tx = ownedTx;
        }

        try
        {
            AuctionRecord? auction = null;
            await using (var select = new NpgsqlCommand(
                """
                SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                       highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
                FROM hnmo.item_auctions WHERE id = $1 FOR UPDATE;
                """,
                conn,
                tx))
            {
                select.Parameters.AddWithValue(auctionId);
                await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    auction = ReadAuction(reader);
                }
            }

            if (auction is null)
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return new AuctionBidResult(AuctionBidStatus.NotFound, 0, null, string.Empty, 0);
            }

            if (auction.Status != AuctionStatus.Active || nowUtc >= auction.EndsAtUtc)
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return new AuctionBidResult(AuctionBidStatus.Ended, 0, auction, string.Empty, 0);
            }

            if (string.Equals(auction.SellerLogin, bidderLogin, StringComparison.OrdinalIgnoreCase))
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return new AuctionBidResult(AuctionBidStatus.SelfBidForbidden, 0, auction, string.Empty, 0);
            }

            if (auction.BidCount > 0 && string.Equals(auction.HighestBidderLogin, bidderLogin, StringComparison.OrdinalIgnoreCase))
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return new AuctionBidResult(AuctionBidStatus.AlreadyHighestBidder, 0, auction, string.Empty, 0);
            }

            var minRequired = AuctionMath.ComputeRequiredMinimumBid(auction, minStepAbsolute, minStepPercent);
            if (amount < minRequired)
            {
                if (ownedTx is not null)
                {
                    await ownedTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                return new AuctionBidResult(AuctionBidStatus.BidTooLow, minRequired, auction, string.Empty, 0);
            }

            var prevBidder = auction.HighestBidderLogin;
            var prevAmount = auction.CurrentBid;
            if (auction.BidCount > 0 && !string.IsNullOrWhiteSpace(prevBidder) && prevAmount > 0)
            {
                await using var refundCmd = new NpgsqlCommand(
                    """
                    INSERT INTO hnmo.item_auction_payouts (id, auction_id, recipient_login, currency, amount, reason, created_at_utc, claim_id)
                    VALUES ($1, $2, $3, $4, $5, 'OutbidRefund', $6, '');
                    """,
                    conn,
                    tx);
                refundCmd.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
                refundCmd.Parameters.AddWithValue(auction.Id);
                refundCmd.Parameters.AddWithValue(prevBidder);
                refundCmd.Parameters.AddWithValue((int)auction.Currency);
                refundCmd.Parameters.AddWithValue(prevAmount);
                refundCmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, nowUtc);
                await refundCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var newEnds = auction.EndsAtUtc;
            if (extensionSeconds > 0 && (auction.EndsAtUtc - nowUtc).TotalSeconds <= extensionSeconds)
            {
                var extended = nowUtc.AddSeconds(extensionSeconds);
                if (extended > newEnds)
                {
                    newEnds = extended;
                }
            }

            await using (var updateCmd = new NpgsqlCommand(
                """
                UPDATE hnmo.item_auctions
                SET current_bid = $2,
                    bid_count = bid_count + 1,
                    highest_bidder_login = $3,
                    highest_bidder_character = $4,
                    ends_at_utc = $5,
                    version = version + 1
                WHERE id = $1;
                """,
                conn,
                tx))
            {
                updateCmd.Parameters.AddWithValue(auction.Id);
                updateCmd.Parameters.AddWithValue(amount);
                updateCmd.Parameters.AddWithValue(bidderLogin);
                updateCmd.Parameters.AddWithValue(bidderCharacter);
                updateCmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, newEnds);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var bidCmd = new NpgsqlCommand(
                """
                INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc)
                VALUES ($1, $2, $3, $4, $5, $6);
                """,
                conn,
                tx))
            {
                bidCmd.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
                bidCmd.Parameters.AddWithValue(auction.Id);
                bidCmd.Parameters.AddWithValue(bidderLogin);
                bidCmd.Parameters.AddWithValue(bidderCharacter);
                bidCmd.Parameters.AddWithValue(amount);
                bidCmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, nowUtc);
                await bidCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (ownedTx is not null)
            {
                await ownedTx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            auction.CurrentBid = amount;
            auction.BidCount++;
            auction.HighestBidderLogin = bidderLogin;
            auction.HighestBidderCharacter = bidderCharacter;
            auction.EndsAtUtc = newEnds;
            auction.Version++;
            return new AuctionBidResult(AuctionBidStatus.Success, minRequired, auction, prevBidder, prevAmount);
        }
        finally
        {
            if (ownedTx is not null)
            {
                await ownedTx.DisposeAsync().ConfigureAwait(false);
            }

            if (ownsConn)
            {
                await conn.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<AuctionCancelStatus> CancelAuctionAsync(string auctionId, string sellerLogin, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nowUtc = EnsureUtc(utcNow);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        AuctionRecord? auction = null;
        await using (var select = new NpgsqlCommand(
            """
            SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                   highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
            FROM hnmo.item_auctions WHERE id = $1 FOR UPDATE;
            """,
            conn,
            tx))
        {
            select.Parameters.AddWithValue(auctionId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                auction = ReadAuction(reader);
            }
        }

        if (auction is null)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return AuctionCancelStatus.NotFound;
        }

        if (!string.Equals(auction.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase))
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return AuctionCancelStatus.NotSeller;
        }

        if (auction.Status != AuctionStatus.Active)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return AuctionCancelStatus.NotActive;
        }

        if (auction.BidCount > 0)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return AuctionCancelStatus.HasBids;
        }

        await using (var upd = new NpgsqlCommand("UPDATE hnmo.item_auctions SET status = 2, version = version + 1 WHERE id = $1;", conn, tx))
        {
            upd.Parameters.AddWithValue(auction.Id);
            await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await InsertDeliveryAsync(conn, tx, auction.Id, auction.SellerLogin, auction.Item, "Cancelled", nowUtc, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return AuctionCancelStatus.Success;
    }

    /// <inheritdoc />
    public async Task<int> SettleDueAuctionsAsync(DateTime utcNow, double feePercent, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nowUtc = EnsureUtc(utcNow);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var due = new List<AuctionRecord>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count,
                   highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version
            FROM hnmo.item_auctions
            WHERE status = 0 AND ends_at_utc <= $1
            FOR UPDATE SKIP LOCKED;
            """,
            conn,
            tx))
        {
            select.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, nowUtc);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                due.Add(ReadAuction(reader));
            }
        }

        foreach (var auction in due)
        {
            if (auction.BidCount == 0 || string.IsNullOrWhiteSpace(auction.HighestBidderLogin))
            {
                await using var upd = new NpgsqlCommand("UPDATE hnmo.item_auctions SET status = 3, version = version + 1 WHERE id = $1;", conn, tx);
                upd.Parameters.AddWithValue(auction.Id);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await InsertDeliveryAsync(conn, tx, auction.Id, auction.SellerLogin, auction.Item, "Expired", nowUtc, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await using var upd = new NpgsqlCommand("UPDATE hnmo.item_auctions SET status = 1, version = version + 1 WHERE id = $1;", conn, tx);
                upd.Parameters.AddWithValue(auction.Id);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await InsertDeliveryAsync(conn, tx, auction.Id, auction.HighestBidderLogin, auction.Item, "Won", nowUtc, cancellationToken).ConfigureAwait(false);

                var net = AuctionMath.ComputeNetProceeds(auction.CurrentBid, feePercent);
                await using var pay = new NpgsqlCommand(
                    """
                    INSERT INTO hnmo.item_auction_payouts (id, auction_id, recipient_login, currency, amount, reason, created_at_utc, claim_id)
                    VALUES ($1, $2, $3, $4, $5, 'SaleProceeds', $6, '');
                    """,
                    conn,
                    tx);
                pay.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
                pay.Parameters.AddWithValue(auction.Id);
                pay.Parameters.AddWithValue(auction.SellerLogin);
                pay.Parameters.AddWithValue((int)auction.Currency);
                pay.Parameters.AddWithValue(net);
                pay.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, nowUtc);
                await pay.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return due.Count;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuctionDeliveryRecord>> PeekDeliveriesAsync(string recipientLogin, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, auction_id, recipient_login, item_json, reason, created_at_utc, give_attempted_at_utc
            FROM hnmo.item_auction_deliveries
            WHERE lower(recipient_login) = lower($1)
            ORDER BY created_at_utc ASC;
            """,
            conn);
        cmd.Parameters.AddWithValue(recipientLogin);
        var list = new List<AuctionDeliveryRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AuctionDeliveryRecord
            {
                Id = reader.GetString(0),
                AuctionId = reader.GetString(1),
                RecipientLogin = reader.GetString(2),
                Item = JsonSerializer.Deserialize<AuctionItemDto>(reader.GetString(3), JsonOptions) ?? new(),
                Reason = reader.GetString(4),
                CreatedAtUtc = reader.GetDateTime(5),
                GiveAttemptedAtUtc = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetDateTime(6),
            });
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuctionDeliveryRecord>> ListPendingDeliveriesAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, auction_id, recipient_login, item_json, reason, created_at_utc, give_attempted_at_utc
            FROM hnmo.item_auction_deliveries
            ORDER BY created_at_utc DESC
            LIMIT $1;
            """,
            conn);
        cmd.Parameters.AddWithValue(Math.Max(1, limit));
        var list = new List<AuctionDeliveryRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AuctionDeliveryRecord
            {
                Id = reader.GetString(0),
                AuctionId = reader.GetString(1),
                RecipientLogin = reader.GetString(2),
                Item = JsonSerializer.Deserialize<AuctionItemDto>(reader.GetString(3), JsonOptions) ?? new(),
                Reason = reader.GetString(4),
                CreatedAtUtc = reader.GetDateTime(5),
                GiveAttemptedAtUtc = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetDateTime(6),
            });
        }

        return list;
    }

    /// <inheritdoc />
    public async Task MarkDeliveryAttemptAsync(string deliveryId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "UPDATE hnmo.item_auction_deliveries SET give_attempted_at_utc = COALESCE(give_attempted_at_utc, $2) WHERE id = $1;",
            conn);
        cmd.Parameters.AddWithValue(deliveryId);
        cmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, EnsureUtc(utcNow));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CompleteDeliveryAsync(string deliveryId, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_auction_deliveries WHERE id = $1;", conn);
        cmd.Parameters.AddWithValue(deliveryId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> CompleteDeliveryInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string deliveryId,
        string recipientLogin,
        CancellationToken cancellationToken = default)
    {
        if (connection is not NpgsqlConnection npgsqlConn || transaction is not NpgsqlTransaction npgsqlTx)
        {
            await this.CompleteDeliveryAsync(deliveryId, cancellationToken).ConfigureAwait(false);
            return true;
        }

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM hnmo.item_auction_deliveries WHERE id = $1 AND lower(recipient_login) = lower($2);",
            npgsqlConn,
            npgsqlTx);
        cmd.Parameters.AddWithValue(deliveryId);
        cmd.Parameters.AddWithValue(recipientLogin);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <inheritdoc />
    public async Task<bool> CompletePayoutInTxAsync(
        System.Data.Common.DbConnection? connection,
        System.Data.Common.DbTransaction? transaction,
        string payoutId,
        string recipientLogin,
        CancellationToken cancellationToken = default)
    {
        if (connection is not NpgsqlConnection npgsqlConn || transaction is not NpgsqlTransaction npgsqlTx)
        {
            await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var directCmd = new NpgsqlCommand(
                "DELETE FROM hnmo.item_auction_payouts WHERE id = $1 AND lower(recipient_login) = lower($2);",
                conn);
            directCmd.Parameters.AddWithValue(payoutId);
            directCmd.Parameters.AddWithValue(recipientLogin);
            return await directCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM hnmo.item_auction_payouts WHERE id = $1 AND lower(recipient_login) = lower($2);",
            npgsqlConn,
            npgsqlTx);
        cmd.Parameters.AddWithValue(payoutId);
        cmd.Parameters.AddWithValue(recipientLogin);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuctionPayoutRecord>> PeekPayoutsAsync(string recipientLogin, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, auction_id, recipient_login, currency, amount, reason, created_at_utc, claim_id
            FROM hnmo.item_auction_payouts
            WHERE lower(recipient_login) = lower($1)
            ORDER BY created_at_utc ASC;
            """,
            conn);
        cmd.Parameters.AddWithValue(recipientLogin);
        var list = new List<AuctionPayoutRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new AuctionPayoutRecord
            {
                Id = reader.GetString(0),
                AuctionId = reader.GetString(1),
                RecipientLogin = reader.GetString(2),
                Currency = (AuctionCurrency)reader.GetInt32(3),
                Amount = reader.GetInt32(4),
                Reason = reader.GetString(5),
                CreatedAtUtc = reader.GetDateTime(6),
                ClaimId = reader.GetString(7),
            });
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<bool> HasOpenExposureForAccountAsync(string loginName, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM hnmo.item_auctions WHERE status = 0 AND (lower(seller_login) = lower($1) OR lower(highest_bidder_login) = lower($1))
            ) OR EXISTS (
                SELECT 1 FROM hnmo.item_auction_deliveries WHERE lower(recipient_login) = lower($1)
            ) OR EXISTS (
                SELECT 1 FROM hnmo.item_auction_payouts WHERE lower(recipient_login) = lower($1)
            );
            """,
            conn);
        cmd.Parameters.AddWithValue(loginName);
        return Convert.ToBoolean(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task DeleteAccountRowsAsync(string loginName, CancellationToken cancellationToken = default)
    {
        await this.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            DELETE FROM hnmo.item_auctions WHERE lower(seller_login) = lower($1) OR lower(highest_bidder_login) = lower($1);
            DELETE FROM hnmo.item_auction_bids WHERE lower(bidder_login) = lower($1);
            DELETE FROM hnmo.item_auction_deliveries WHERE lower(recipient_login) = lower($1);
            DELETE FROM hnmo.item_auction_payouts WHERE lower(recipient_login) = lower($1);
            """,
            conn,
            tx);
        cmd.Parameters.AddWithValue(loginName);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertDeliveryAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string auctionId,
        string recipientLogin,
        AuctionItemDto item,
        string reason,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO hnmo.item_auction_deliveries (id, auction_id, recipient_login, item_json, reason, created_at_utc)
            VALUES ($1, $2, $3, $4, $5, $6);
            """,
            conn,
            tx);
        cmd.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
        cmd.Parameters.AddWithValue(auctionId);
        cmd.Parameters.AddWithValue(recipientLogin);
        cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(item, JsonOptions), NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.AddWithValue(reason);
        cmd.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, nowUtc);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static AuctionRecord ReadAuction(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetString(0),
        SellerLogin = reader.GetString(1),
        SellerCharacter = reader.GetString(2),
        Item = JsonSerializer.Deserialize<AuctionItemDto>(reader.GetString(3), JsonOptions) ?? new(),
        Currency = (AuctionCurrency)reader.GetInt32(4),
        StartPrice = reader.GetInt32(5),
        CurrentBid = reader.GetInt32(6),
        BidCount = reader.GetInt32(7),
        HighestBidderLogin = reader.GetString(8),
        HighestBidderCharacter = reader.GetString(9),
        CreatedAtUtc = reader.GetDateTime(10),
        EndsAtUtc = reader.GetDateTime(11),
        Status = (AuctionStatus)reader.GetInt32(12),
        Version = reader.GetInt64(13),
    };

    private static DateTime EnsureUtc(DateTime value)
        => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
