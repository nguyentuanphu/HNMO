// <copyright file="PostgresItemTraceStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// PostgreSQL-backed <see cref="IItemTraceStore"/> storing origins in <c>data."ItemOrigin"</c>
/// and valuable item movement events in <c>data."ItemTraceEvent"</c> (K4).
/// </summary>
public sealed class PostgresItemTraceStore(string connectionString) : IItemTraceStore
{
    private const string EnsureTablesSql = """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."ItemOrigin" (
            "Serial" uuid PRIMARY KEY,
            "SourceKind" text NOT NULL,
            "SourceDetail" text NOT NULL DEFAULT '',
            "MapName" text NULL,
            "MonsterName" text NULL,
            "AdminUser" text NULL,
            "GiftId" uuid NULL,
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "Group" integer NOT NULL,
            "Number" integer NOT NULL,
            "Level" integer NOT NULL,
            "ItemName" text NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS data."ItemTraceEvent" (
            "Id" uuid PRIMARY KEY,
            "Serial" uuid NOT NULL,
            "EventKind" text NOT NULL,
            "ActorAccount" text NULL,
            "ActorCharacter" text NULL,
            "TargetAccount" text NULL,
            "TargetCharacter" text NULL,
            "Details" text NOT NULL DEFAULT '',
            "OccurredAtUtc" timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_item_trace_event_serial_time ON data."ItemTraceEvent" ("Serial", "OccurredAtUtc");
        """;

    private volatile bool _tablesEnsured;

    /// <inheritdoc />
    public void UpsertOrigin(ItemOriginRecord origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        this.EnsureTables();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            """
            INSERT INTO data."ItemOrigin"
                ("Serial", "SourceKind", "SourceDetail", "MapName", "MonsterName", "AdminUser", "GiftId", "CreatedAtUtc", "Group", "Number", "Level", "ItemName")
            VALUES
                (@serial, @sourceKind, @sourceDetail, @mapName, @monsterName, @adminUser, @giftId, @createdAtUtc, @grp, @num, @lvl, @itemName)
            ON CONFLICT ("Serial") DO NOTHING;
            """,
            conn);
        cmd.Parameters.AddWithValue("serial", origin.Serial);
        cmd.Parameters.AddWithValue("sourceKind", origin.SourceKind);
        cmd.Parameters.AddWithValue("sourceDetail", origin.SourceDetail);
        cmd.Parameters.AddWithValue("mapName", (object?)origin.MapName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("monsterName", (object?)origin.MonsterName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("adminUser", (object?)origin.AdminUser ?? DBNull.Value);
        cmd.Parameters.AddWithValue("giftId", (object?)origin.GiftId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("createdAtUtc", origin.CreatedAtUtc.UtcDateTime);
        cmd.Parameters.AddWithValue("grp", origin.Group);
        cmd.Parameters.AddWithValue("num", origin.Number);
        cmd.Parameters.AddWithValue("lvl", origin.Level);
        cmd.Parameters.AddWithValue("itemName", origin.ItemName);
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public ItemOriginRecord? TryGetOrigin(Guid serial)
    {
        this.EnsureTables();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            """
            SELECT "Serial", "SourceKind", "SourceDetail", "MapName", "MonsterName", "AdminUser", "GiftId", "CreatedAtUtc", "Group", "Number", "Level", "ItemName"
            FROM data."ItemOrigin"
            WHERE "Serial" = @serial;
            """,
            conn);
        cmd.Parameters.AddWithValue("serial", serial);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new ItemOriginRecord(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(7), DateTimeKind.Utc)),
            reader.GetInt32(8),
            reader.GetInt32(9),
            reader.GetInt32(10),
            reader.GetString(11));
    }

    /// <inheritdoc />
    public void AppendMove(ItemTraceEvent traceEvent)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);
        this.EnsureTables();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            """
            INSERT INTO data."ItemTraceEvent"
                ("Id", "Serial", "EventKind", "ActorAccount", "ActorCharacter", "TargetAccount", "TargetCharacter", "Details", "OccurredAtUtc")
            VALUES
                (@id, @serial, @kind, @actorAcc, @actorChar, @targetAcc, @targetChar, @details, @occurredAt)
            ON CONFLICT ("Id") DO NOTHING;
            """,
            conn);
        cmd.Parameters.AddWithValue("id", traceEvent.Id);
        cmd.Parameters.AddWithValue("serial", traceEvent.Serial);
        cmd.Parameters.AddWithValue("kind", traceEvent.EventKind);
        cmd.Parameters.AddWithValue("actorAcc", (object?)traceEvent.ActorAccount ?? DBNull.Value);
        cmd.Parameters.AddWithValue("actorChar", (object?)traceEvent.ActorCharacter ?? DBNull.Value);
        cmd.Parameters.AddWithValue("targetAcc", (object?)traceEvent.TargetAccount ?? DBNull.Value);
        cmd.Parameters.AddWithValue("targetChar", (object?)traceEvent.TargetCharacter ?? DBNull.Value);
        cmd.Parameters.AddWithValue("details", traceEvent.Details);
        cmd.Parameters.AddWithValue("occurredAt", traceEvent.OccurredAtUtc.UtcDateTime);
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IReadOnlyList<ItemTraceEvent> GetMoves(Guid serial)
    {
        this.EnsureTables();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            """
            SELECT "Id", "Serial", "EventKind", "ActorAccount", "ActorCharacter", "TargetAccount", "TargetCharacter", "Details", "OccurredAtUtc"
            FROM data."ItemTraceEvent"
            WHERE "Serial" = @serial
            ORDER BY "OccurredAtUtc" ASC, "Id" ASC;
            """,
            conn);
        cmd.Parameters.AddWithValue("serial", serial);
        using var reader = cmd.ExecuteReader();
        var list = new List<ItemTraceEvent>();
        while (reader.Read())
        {
            list.Add(new ItemTraceEvent(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetString(7),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(8), DateTimeKind.Utc))));
        }

        return list;
    }

    /// <inheritdoc />
    public IReadOnlyList<Guid> SearchSerials(string query, int limit = 50)
    {
        this.EnsureTables();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        var pattern = $"%{query}%";
        using var cmd = new NpgsqlCommand(
            """
            SELECT DISTINCT s."Serial" FROM (
                SELECT "Serial" FROM data."ItemOrigin"
                WHERE "AdminUser" ILIKE @q OR "SourceDetail" ILIKE @q
                UNION
                SELECT "Serial" FROM data."ItemTraceEvent"
                WHERE "ActorAccount" ILIKE @q OR "ActorCharacter" ILIKE @q OR "TargetAccount" ILIKE @q OR "TargetCharacter" ILIKE @q
            ) s
            LIMIT @lim;
            """,
            conn);
        cmd.Parameters.AddWithValue("q", pattern);
        cmd.Parameters.AddWithValue("lim", Math.Max(1, limit));
        using var reader = cmd.ExecuteReader();
        var serials = new List<Guid>();
        while (reader.Read())
        {
            serials.Add(reader.GetGuid(0));
        }

        return serials;
    }

    private void EnsureTables()
    {
        if (this._tablesEnsured)
        {
            return;
        }

        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(EnsureTablesSql, conn);
        cmd.ExecuteNonQuery();
        this._tablesEnsured = true;
    }
}
