// <copyright file="PostgresItemTraceScanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using System.Threading;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// PostgreSQL <see cref="IItemTraceScanner"/> (K4): reads <c>data."Item"</c> in keyset pages joined to
/// <c>hnmo.item_origin</c>, so the whole check is one query per page, never one per item, and no account is loaded
/// into memory. Items that existed when K4 started get a <see cref="ItemOriginKinds.PreK4"/> origin once (the
/// baseline), so they are not reported.
/// </summary>
public sealed class PostgresItemTraceScanner(string connectionString) : IItemTraceScanner
{
    private const string BaselineKey = "baseline_utc";

    private const string PageSql = """
        WITH page AS (
            SELECT i."Id", i."Serial", i."Level", i."ItemStorageId", i."DefinitionId"
            FROM data."Item" i
            WHERE i."Id" > @after
            ORDER BY i."Id"
            LIMIT @n
        )
        SELECT p."Id", p."Serial", p."Level", coalesce(d."Name", ''),
               coalesce(ca."LoginName", va."LoginName", ''),
               coalesce(c."Name", CASE WHEN va."Id" IS NOT NULL THEN 'Vault' ELSE '' END),
               (p."Serial" IS NOT NULL AND o.serial IS NULL) AS missing
        FROM page p
        LEFT JOIN hnmo.item_origin o ON o.serial = p."Serial"
        LEFT JOIN config."ItemDefinition" d ON d."Id" = p."DefinitionId"
        LEFT JOIN data."Character" c ON c."InventoryId" = p."ItemStorageId"
        LEFT JOIN data."Account" ca ON ca."Id" = c."AccountId"
        LEFT JOIN data."Account" va ON va."VaultId" = p."ItemStorageId"
        ORDER BY p."Id";
        """;

    /// <inheritdoc />
    public async Task<DateTimeOffset> EnsureBaselineAsync(CancellationToken cancellationToken)
    {
        if (await this.ReadBaselineAsync(cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        DateTimeOffset result = default;
        await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
            connectionString,
            async conn =>
            {
                if (await ReadBaselineAsync(conn, cancellationToken).ConfigureAwait(false) is { } other)
                {
                    result = other;
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (var cmd = new NpgsqlCommand(
                    """
                    INSERT INTO hnmo.item_origin (serial, source_kind, source_detail, created_at_utc, item_group, item_number, item_level, item_name)
                    SELECT DISTINCT ON (i."Serial") i."Serial", @kind, 'Existed before item tracking started', @now,
                           coalesce(d."Group", 0), coalesce(d."Number", 0), i."Level", coalesce(d."Name", '')
                    FROM data."Item" i
                    LEFT JOIN config."ItemDefinition" d ON d."Id" = i."DefinitionId"
                    WHERE i."Serial" IS NOT NULL
                    ON CONFLICT (serial) DO NOTHING;
                    INSERT INTO hnmo.item_trace_meta (key, value) VALUES (@key, @value) ON CONFLICT (key) DO NOTHING;
                    """,
                    conn,
                    tx))
                {
                    cmd.CommandTimeout = 0;
                    cmd.Parameters.AddWithValue("kind", ItemOriginKinds.PreK4);
                    cmd.Parameters.AddWithValue("now", now.UtcDateTime);
                    cmd.Parameters.AddWithValue("key", BaselineKey);
                    cmd.Parameters.AddWithValue("value", now.ToString("O", CultureInfo.InvariantCulture));
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                result = now;
            },
            cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async Task<ItemTraceScanResult> ScanAsync(int pageSize, int maxReported, string trigger, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        var baseline = await this.EnsureBaselineAsync(cancellationToken).ConfigureAwait(false);
        var missing = new List<MissingOriginItemReport>();
        long missingCount = 0;
        long withoutSerial = 0;
        var pages = 0;
        var after = Guid.Empty;

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = 0;
            await using (var cmd = new NpgsqlCommand(PageSql, conn))
            {
                cmd.Parameters.Add(new NpgsqlParameter("after", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = after });
                cmd.Parameters.AddWithValue("n", Math.Max(1, pageSize));
                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    rows++;
                    var id = reader.GetGuid(0);
                    after = id;
                    Guid? serial = NullableGuid(reader, 1);
                    if (serial is null)
                    {
                        withoutSerial++;
                        continue;
                    }

                    if (!reader.GetBoolean(6))
                    {
                        continue;
                    }

                    missingCount++;
                    if (missing.Count < maxReported)
                    {
                        missing.Add(new MissingOriginItemReport(
                            id,
                            serial,
                            reader.GetString(4),
                            reader.GetString(5),
                            reader.GetString(3),
                            Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture)));
                    }
                }
            }

            pages++;
            if (rows < pageSize)
            {
                break;
            }
        }

        return new ItemTraceScanResult(started, DateTimeOffset.UtcNow, baseline, missingCount, missing, withoutSerial, pages, trigger);
    }

    private static Guid? NullableGuid(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetGuid(ordinal);

    private static async Task<DateTimeOffset?> ReadBaselineAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT value FROM hnmo.item_trace_meta WHERE key = @key;", conn);
        cmd.Parameters.AddWithValue("key", BaselineKey);
        var value = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
    }

    private async Task<DateTimeOffset?> ReadBaselineAsync(CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await ReadBaselineAsync(conn, cancellationToken).ConfigureAwait(false);
    }
}
