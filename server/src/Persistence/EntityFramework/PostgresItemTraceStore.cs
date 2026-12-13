// <copyright file="PostgresItemTraceStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Interfaces;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// PostgreSQL-backed <see cref="IItemTraceStore"/> storing origins in <c>hnmo.item_origin</c> and valuable item
/// movement events in <c>hnmo.item_trace_event</c> (K4). The tables are created at startup by
/// <see cref="PostgresBootstrap.EnsureSharedSchemaAsync"/>, not by the first game call. Every call is asynchronous;
/// the writes come only from the background writer of <see cref="ItemTraceRegistry"/>.
/// </summary>
public sealed class PostgresItemTraceStore(string connectionString) : IItemTraceStore
{
    /// <summary>The DDL of the K4 tables; part of the shared schema startup step.</summary>
    internal const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS hnmo.item_origin (
            serial UUID PRIMARY KEY,
            source_kind TEXT NOT NULL,
            source_detail TEXT NOT NULL DEFAULT '',
            map_name TEXT NULL,
            monster_name TEXT NULL,
            admin_user TEXT NULL,
            gift_id UUID NULL,
            reason TEXT NULL,
            owner_account TEXT NULL,
            owner_character TEXT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            item_group INT NOT NULL,
            item_number INT NOT NULL,
            item_level INT NOT NULL,
            item_name TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_origin_admin
            ON hnmo.item_origin (created_at_utc DESC) WHERE admin_user IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_origin_admin_user ON hnmo.item_origin (lower(admin_user)) WHERE admin_user IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_origin_owner_account ON hnmo.item_origin (lower(owner_account));
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_origin_owner_character ON hnmo.item_origin (lower(owner_character));
        CREATE TABLE IF NOT EXISTS hnmo.item_trace_event (
            id UUID PRIMARY KEY,
            serial UUID NOT NULL,
            event_kind TEXT NOT NULL,
            actor_account TEXT NULL,
            actor_character TEXT NULL,
            target_account TEXT NULL,
            target_character TEXT NULL,
            details TEXT NOT NULL DEFAULT '',
            occurred_at_utc TIMESTAMPTZ NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_trace_event_serial_time ON hnmo.item_trace_event (serial, occurred_at_utc);
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_trace_event_actor_account ON hnmo.item_trace_event (lower(actor_account));
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_trace_event_actor_character ON hnmo.item_trace_event (lower(actor_character));
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_trace_event_target_account ON hnmo.item_trace_event (lower(target_account));
        CREATE INDEX IF NOT EXISTS ix_hnmo_item_trace_event_target_character ON hnmo.item_trace_event (lower(target_character));
        CREATE TABLE IF NOT EXISTS hnmo.item_trace_meta (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;

    private const string OriginColumns = "serial, source_kind, source_detail, map_name, monster_name, admin_user, gift_id, reason, owner_account, owner_character, created_at_utc, item_group, item_number, item_level, item_name";

    private const string InsertOriginSql = $"""
        INSERT INTO hnmo.item_origin ({OriginColumns})
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)
        ON CONFLICT (serial) DO NOTHING;
        """;

    private const string InsertMoveSql = """
        INSERT INTO hnmo.item_trace_event (id, serial, event_kind, actor_account, actor_character, target_account, target_character, details, occurred_at_utc)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
        ON CONFLICT (id) DO NOTHING;
        """;

    /// <inheritdoc />
    public async Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(moves);
        if (origins.Count == 0 && moves.Count == 0)
        {
            return;
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(conn, tx);
        AppendOriginCommands(batch, origins);

        foreach (var move in moves)
        {
            var cmd = new NpgsqlBatchCommand(InsertMoveSql);
            cmd.Parameters.Add(new NpgsqlParameter { Value = move.Id, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(new NpgsqlParameter { Value = move.Serial, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(Text(move.EventKind));
            cmd.Parameters.Add(Text(move.ActorAccount));
            cmd.Parameters.Add(Text(move.ActorCharacter));
            cmd.Parameters.Add(Text(move.TargetAccount));
            cmd.Parameters.Add(Text(move.TargetCharacter));
            cmd.Parameters.Add(Text(move.Details ?? string.Empty));
            cmd.Parameters.Add(new NpgsqlParameter { Value = move.OccurredAtUtc.UtcDateTime, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            batch.BatchCommands.Add(cmd);
        }

        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes <paramref name="origins"/> inside an already-open PostgreSQL transaction so entities and their
    /// provenance commit or roll back together.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="transaction">The active transaction.</param>
    /// <param name="origins">The origins to insert idempotently.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async Task WriteOriginsInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<ItemOriginRecord> origins,
        CancellationToken cancellationToken)
    {
        if (origins.Count == 0)
        {
            return;
        }

        const int chunkSize = 500;
        for (var offset = 0; offset < origins.Count; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, origins.Count - offset);
            await using var batch = new NpgsqlBatch(connection, transaction);
            AppendOriginCommands(batch, origins.Skip(offset).Take(count));
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static void AppendOriginCommands(NpgsqlBatch batch, IEnumerable<ItemOriginRecord> origins)
    {
        foreach (var origin in origins)
        {
            var cmd = new NpgsqlBatchCommand(InsertOriginSql);
            cmd.Parameters.Add(new NpgsqlParameter { Value = origin.Serial, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(Text(origin.SourceKind));
            cmd.Parameters.Add(Text(origin.SourceDetail ?? string.Empty));
            cmd.Parameters.Add(Text(origin.MapName));
            cmd.Parameters.Add(Text(origin.MonsterName));
            cmd.Parameters.Add(Text(origin.AdminUser));
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)origin.GiftId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(Text(origin.Reason));
            cmd.Parameters.Add(Text(origin.OwnerAccount));
            cmd.Parameters.Add(Text(origin.OwnerCharacter));
            cmd.Parameters.Add(new NpgsqlParameter { Value = origin.CreatedAtUtc.UtcDateTime, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            cmd.Parameters.Add(new NpgsqlParameter { Value = origin.Group, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = origin.Number, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = origin.Level, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(Text(origin.ItemName ?? string.Empty));
            batch.BatchCommands.Add(cmd);
        }
    }

    /// <inheritdoc />
    public async Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"SELECT {OriginColumns} FROM hnmo.item_origin WHERE serial = @serial;", conn);
        cmd.Parameters.AddWithValue("serial", serial);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ItemOriginRecord(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            NullableString(reader, 3),
            NullableString(reader, 4),
            NullableString(reader, 5),
            NullableGuid(reader, 6),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(10), DateTimeKind.Utc)),
            reader.GetInt32(11),
            reader.GetInt32(12),
            reader.GetInt32(13),
            reader.GetString(14),
            NullableString(reader, 7),
            NullableString(reader, 8),
            NullableString(reader, 9));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, serial, event_kind, actor_account, actor_character, target_account, target_character, details, occurred_at_utc
            FROM hnmo.item_trace_event
            WHERE serial = @serial
            ORDER BY occurred_at_utc ASC, id ASC;
            """,
            conn);
        cmd.Parameters.AddWithValue("serial", serial);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<ItemTraceEvent>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ItemTraceEvent(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                NullableString(reader, 3),
                NullableString(reader, 4),
                NullableString(reader, 5),
                NullableString(reader, 6),
                reader.GetString(7),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(8), DateTimeKind.Utc))));
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        // Whole-name matches (case-insensitive) on the indexed account/character/admin columns: the origin owner finds
        // items that never moved, the move rows find items that passed through the account.
        await using var cmd = new NpgsqlCommand(
            """
            SELECT DISTINCT s.serial FROM (
                SELECT serial FROM hnmo.item_origin
                WHERE lower(owner_account) = lower(@q) OR lower(owner_character) = lower(@q)
                   OR (admin_user IS NOT NULL AND lower(admin_user) = lower(@q))
                UNION
                SELECT serial FROM hnmo.item_trace_event
                WHERE lower(actor_account) = lower(@q) OR lower(actor_character) = lower(@q)
                   OR lower(target_account) = lower(@q) OR lower(target_character) = lower(@q)
            ) s
            LIMIT @lim;
            """,
            conn);
        cmd.Parameters.AddWithValue("q", query);
        cmd.Parameters.AddWithValue("lim", Math.Max(1, limit));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var serials = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            serials.Add(reader.GetGuid(0));
        }

        return serials;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT serial FROM hnmo.item_origin WHERE admin_user IS NOT NULL ORDER BY created_at_utc DESC LIMIT @lim;",
            conn);
        cmd.Parameters.AddWithValue("lim", Math.Max(1, limit));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var serials = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            serials.Add(reader.GetGuid(0));
        }

        return serials;
    }

    // PostgreSQL text can't hold NUL characters; they are removed so one such name doesn't fail the record.
    private static NpgsqlParameter Text(string? value) => new() { Value = (object?)StripNul(value) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };

    private static string? StripNul(string? value) => value is not null && value.Contains('\0', StringComparison.Ordinal) ? value.Replace("\0", string.Empty, StringComparison.Ordinal) : value;

    private static Guid? NullableGuid(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetGuid(ordinal);

    private static string? NullableString(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
