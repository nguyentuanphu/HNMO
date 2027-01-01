// <copyright file="PostgresGiftItemStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Concurrent;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// PostgreSQL-backed <see cref="IGiftItemStore"/> storing <see cref="GiftItemTag"/> rows in <c>data."GiftItemTag"</c> (K3).
/// </summary>
public sealed class PostgresGiftItemStore(string connectionString) : IGiftItemStore
{
    internal const string EnsureTableSql = """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."GiftItemTag" (
            "Serial" uuid PRIMARY KEY,
            "IsGift" boolean NOT NULL DEFAULT true,
            "IsBound" boolean NOT NULL DEFAULT true,
            "GiftId" uuid NOT NULL,
            "Source" text NOT NULL DEFAULT '',
            "GrantedBy" text NOT NULL DEFAULT '',
            "Reason" text NOT NULL DEFAULT '',
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "UnboundBy" text NULL,
            "UnboundReason" text NULL,
            "UnboundAtUtc" timestamp with time zone NULL
        );
        """;

    private const string UpsertSql = """
        INSERT INTO data."GiftItemTag"
            ("Serial", "IsGift", "IsBound", "GiftId", "Source", "GrantedBy", "Reason", "CreatedAtUtc", "UnboundBy", "UnboundReason", "UnboundAtUtc")
        VALUES
            (@serial, @isGift, @isBound, @giftId, @source, @grantedBy, @reason, @createdAtUtc, @unboundBy, @unboundReason, @unboundAtUtc)
        ON CONFLICT ("Serial") DO UPDATE SET
            "IsGift" = EXCLUDED."IsGift",
            "IsBound" = EXCLUDED."IsBound",
            "GiftId" = EXCLUDED."GiftId",
            "Source" = EXCLUDED."Source",
            "GrantedBy" = EXCLUDED."GrantedBy",
            "Reason" = EXCLUDED."Reason",
            "CreatedAtUtc" = EXCLUDED."CreatedAtUtc",
            "UnboundBy" = EXCLUDED."UnboundBy",
            "UnboundReason" = EXCLUDED."UnboundReason",
            "UnboundAtUtc" = EXCLUDED."UnboundAtUtc";
        """;

    private const string SelectSql = """
        SELECT "Serial", "IsGift", "IsBound", "GiftId", "Source", "GrantedBy", "Reason", "CreatedAtUtc", "UnboundBy", "UnboundReason", "UnboundAtUtc"
        FROM data."GiftItemTag"
        WHERE "Serial" = @serial;
        """;

    private const int MaxCachedSerials = 100_000;

    private static readonly ConcurrentDictionary<string, object> TableEnsureLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, (GiftItemTag? Tag, long ReadAt)> _cache = new();
    private volatile bool _tableEnsured;

    /// <summary>
    /// Gets or sets how long a read row is trusted. Another process (a second season server, the admin panel's host
    /// Unbind) may change a row; after this time it is read again.
    /// </summary>
    public TimeSpan CacheTime { get; set; } = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public void Upsert(GiftItemTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        this.EnsureTable();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(UpsertSql, conn);
        cmd.Parameters.AddWithValue("serial", tag.Serial);
        cmd.Parameters.AddWithValue("isGift", tag.IsGift);
        cmd.Parameters.AddWithValue("isBound", tag.IsBound);
        cmd.Parameters.AddWithValue("giftId", tag.GiftId);
        cmd.Parameters.AddWithValue("source", tag.Source);
        cmd.Parameters.AddWithValue("grantedBy", tag.GrantedBy);
        cmd.Parameters.AddWithValue("reason", tag.Reason);
        cmd.Parameters.AddWithValue("createdAtUtc", tag.CreatedAtUtc.UtcDateTime);
        cmd.Parameters.AddWithValue("unboundBy", (object?)tag.UnboundBy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("unboundReason", (object?)tag.UnboundReason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("unboundAtUtc", tag.UnboundAtUtc.HasValue ? tag.UnboundAtUtc.Value.UtcDateTime : DBNull.Value);
        cmd.ExecuteNonQuery();
        this.Remember(tag.Serial, tag);
    }

    /// <inheritdoc />
    public IReadOnlyList<Guid> GetSerialsBySourcePrefix(string sourcePrefix)
    {
        this.EnsureTable();
        var result = new List<Guid>();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand("""SELECT "Serial" FROM data."GiftItemTag" WHERE "Source" LIKE @prefix;""", conn);
        cmd.Parameters.AddWithValue("prefix", sourcePrefix + "%");
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(reader.GetGuid(0));
        }

        return result;
    }

    /// <inheritdoc />
    public GiftItemTag? TryGet(Guid serial)
    {
        if (this._cache.TryGetValue(serial, out var cached)
            && System.Diagnostics.Stopwatch.GetElapsedTime(cached.ReadAt) < this.CacheTime)
        {
            return cached.Tag;
        }

        this.EnsureTable();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(SelectSql, conn);
        cmd.Parameters.AddWithValue("serial", serial);
        using var reader = cmd.ExecuteReader();
        GiftItemTag? result = null;
        if (reader.Read())
        {
            result = new GiftItemTag(
                reader.GetGuid(0),
                reader.GetBoolean(1),
                reader.GetBoolean(2),
                reader.GetGuid(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(7), DateTimeKind.Utc)),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(10), DateTimeKind.Utc)));
        }

        if (result is not null)
        {
            this.Remember(serial, result);
        }

        return result;
    }

    private void Remember(Guid serial, GiftItemTag? tag)
    {
        // Most looked-up items are not gifts; keep the cache bounded instead of remembering every serial forever.
        if (this._cache.Count >= MaxCachedSerials)
        {
            this._cache.Clear();
        }

        this._cache[serial] = (tag, System.Diagnostics.Stopwatch.GetTimestamp());
    }

    private void EnsureTable()
    {
        if (this._tableEnsured)
        {
            return;
        }

        lock (TableEnsureLocks.GetOrAdd(connectionString, static _ => new object()))
        {
            if (this._tableEnsured)
            {
                return;
            }

            using var conn = new NpgsqlConnection(connectionString);
            conn.Open();
            PostgresBootstrap.EnsureRuntimeTables(conn, ["data.\"GiftItemTag\""], ["data"], EnsureTableSql);
            this._tableEnsured = true;
        }
    }
}
