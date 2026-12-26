// <copyright file="PostgresGmCommandLogStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Concurrent;
using HNMO.Interfaces;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// PostgreSQL-backed <see cref="IGmCommandLogStore"/>: every use and refused use of a GM chat command that gives
/// items, zen, points or stats, in <c>data."GmCommandLog"</c> (K3). Rows are only ever added.
/// </summary>
public sealed class PostgresGmCommandLogStore(string connectionString) : IGmCommandLogStore
{
    internal const string EnsureTableSql = """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."GmCommandLog" (
            "Id" uuid PRIMARY KEY,
            "TimeUtc" timestamp with time zone NOT NULL,
            "AccountLogin" text NOT NULL,
            "CharacterName" text NOT NULL,
            "Command" text NOT NULL,
            "Target" text NOT NULL,
            "Values" text NOT NULL,
            "Reason" text NOT NULL,
            "Outcome" text NOT NULL,
            "RefusalReason" text NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_GmCommandLog_TimeUtc" ON data."GmCommandLog" ("TimeUtc" DESC);
        """;

    private const string InsertSql = """
        INSERT INTO data."GmCommandLog"
            ("Id", "TimeUtc", "AccountLogin", "CharacterName", "Command", "Target", "Values", "Reason", "Outcome", "RefusalReason")
        VALUES (@id, @time, @account, @character, @command, @target, @values, @reason, @outcome, @refusal);
        """;

    private const string PageSql = """
        SELECT "Id", "TimeUtc", "AccountLogin", "CharacterName", "Command", "Target", "Values", "Reason", "Outcome", "RefusalReason"
        FROM data."GmCommandLog"
        ORDER BY "TimeUtc" DESC, "Id"
        OFFSET @offset LIMIT @count;
        """;

    private static readonly ConcurrentDictionary<string, object> TableEnsureLocks = new(StringComparer.Ordinal);
    private volatile bool _tableEnsured;

    /// <inheritdoc />
    public void Append(GmCommandLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        this.EnsureTable();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(InsertSql, conn);
        cmd.Parameters.AddWithValue("id", entry.Id);
        cmd.Parameters.Add(new NpgsqlParameter("time", NpgsqlDbType.TimestampTz) { Value = entry.TimeUtc.UtcDateTime });
        cmd.Parameters.AddWithValue("account", entry.AccountLogin);
        cmd.Parameters.AddWithValue("character", entry.CharacterName);
        cmd.Parameters.AddWithValue("command", entry.Command);
        cmd.Parameters.AddWithValue("target", entry.Target);
        cmd.Parameters.AddWithValue("values", entry.Values);
        cmd.Parameters.AddWithValue("reason", entry.Reason);
        cmd.Parameters.AddWithValue("outcome", entry.Outcome);
        cmd.Parameters.AddWithValue("refusal", (object?)entry.RefusalReason ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public (IReadOnlyList<GmCommandLogEntry> Items, int Total) ReadPage(int offset, int count)
    {
        this.EnsureTable();
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        int total;
        using (var countCmd = new NpgsqlCommand("""SELECT count(*) FROM data."GmCommandLog";""", conn))
        {
            total = Convert.ToInt32(countCmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        var items = new List<GmCommandLogEntry>();
        using var cmd = new NpgsqlCommand(PageSql, conn);
        cmd.Parameters.AddWithValue("offset", Math.Max(0, offset));
        cmd.Parameters.AddWithValue("count", Math.Clamp(count, 0, 500));
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new GmCommandLogEntry(
                reader.GetGuid(0),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return (items, total);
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
            using var tx = conn.BeginTransaction();
            using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(724819203);", conn, tx))
            {
                lockCmd.ExecuteNonQuery();
            }

            using (var cmd = new NpgsqlCommand(EnsureTableSql, conn, tx))
            {
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
            this._tableEnsured = true;
        }
    }
}
