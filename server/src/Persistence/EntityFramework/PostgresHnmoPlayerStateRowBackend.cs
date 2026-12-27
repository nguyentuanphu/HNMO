// <copyright file="PostgresHnmoPlayerStateRowBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// PostgreSQL row store for per-account/per-character/per-guild plug-in state (<c>hnmo.player_feature_state</c>)
/// and finished/expired archival (<c>hnmo.archived_feature_state</c>).
/// </summary>
public sealed class PostgresHnmoPlayerStateRowBackend : IHnmoPlayerStateRowQueryBackend, IHnmoVersionedRowBackend, IArchivedActivityCleanupBackend
{
    private readonly string _connectionString;
    private readonly Func<string>? _resolveConnectionString;

    internal string ConnectionString => this._resolveConnectionString?.Invoke() ?? this._connectionString;

    /// <inheritdoc />
    public Task<ArchivedActivityCleanupPreview> PreviewArchivedActivityAsync(
        string seasonName,
        int olderThanDays,
        CancellationToken cancellationToken = default)
        => ArchivedActivityCleanup.PreviewAsync(this.ConnectionString, seasonName, olderThanDays, cancellationToken);

    /// <inheritdoc />
    public Task<ArchivedActivityCleanupResult> CleanupArchivedActivityAsync(
        string seasonName,
        string backupDirectory,
        int olderThanDays,
        int batchSize = ArchivedActivityCleanup.DefaultBatchSize,
        CancellationToken cancellationToken = default)
        => ArchivedActivityCleanup.CleanupAsync(
            this.ConnectionString,
            seasonName,
            backupDirectory,
            olderThanDays,
            batchSize,
            beforeBackupVerifyAsync: null,
            onBatchDeletedAsync: null,
            cancellationToken);
    private readonly object _schemaLock = new();
    private bool _schemaEnsured;

    /// <summary>
    /// Initializes a new instance of the <see cref="PostgresHnmoPlayerStateRowBackend"/> class.
    /// </summary>
    /// <param name="connectionString">Npgsql connection string.</param>
    /// <param name="resolveConnectionString">Optional resolver returning the current connection string after live credential changes.</param>
    public PostgresHnmoPlayerStateRowBackend(string connectionString, Func<string>? resolveConnectionString = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        this._connectionString = connectionString;
        this._resolveConnectionString = resolveConnectionString;
    }

    /// <inheritdoc />
    public void EnsureSchema()
    {
        if (this._schemaEnsured)
        {
            return;
        }

        lock (this._schemaLock)
        {
            if (this._schemaEnsured)
            {
                return;
            }

            PostgresBootstrap.EnsureSharedSchema(this.ConnectionString);
            this._schemaEnsured = true;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
    {
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = @f
            """;
        cmd.Parameters.AddWithValue("f", feature);
        var rows = new List<HnmoFeatureRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new HnmoFeatureRow(
                feature,
                reader.GetString(0),
                reader.GetString(1),
                reader.GetDateTime(2).ToUniversalTime(),
                reader.IsDBNull(3) ? null : reader.GetDateTime(3).ToUniversalTime()));
        }

        return rows;
    }

    /// <inheritdoc />
    public HnmoFeatureRow? FindRow(string feature, string scopeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feature);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeId);
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = @f AND scope_id = @s
            """;
        cmd.Parameters.AddWithValue("f", feature);
        cmd.Parameters.AddWithValue("s", scopeId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRow(reader, feature) : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadScopePage(string feature, string scopePrefix, int offset, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feature);
        ArgumentNullException.ThrowIfNull(scopePrefix);
        if (offset < 0 || limit is < 1 or > 101)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "A nonnegative offset and bounded row page are required.");
        }

        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = @f AND scope_id LIKE @p ESCAPE E'\\'
            ORDER BY updated_at_utc DESC, scope_id
            LIMIT @n OFFSET @skip
            """;
        var pattern = scopePrefix.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        cmd.Parameters.AddWithValue("f", feature);
        cmd.Parameters.AddWithValue("p", pattern);
        cmd.Parameters.AddWithValue("n", limit);
        cmd.Parameters.AddWithValue("skip", offset);
        var rows = new List<HnmoFeatureRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader, feature));
        }

        return rows;
    }

    /// <inheritdoc />
    public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
    {
        if (upserts.Count == 0 && deletes.Count == 0)
        {
            return;
        }

        EnsureWritableHere(upserts.Select(static r => r.Feature).Concat(deletes.Select(static d => d.Feature)));
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        using var batch = new NpgsqlBatch(conn, tx);

        foreach (var row in upserts)
        {
            var c = new NpgsqlBatchCommand("""
                INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc)
                VALUES ($1, $2, $3::jsonb, $4, $5)
                ON CONFLICT (feature, scope_id) DO UPDATE
                SET payload_json = EXCLUDED.payload_json,
                    updated_at_utc = EXCLUDED.updated_at_utc,
                    expires_at_utc = EXCLUDED.expires_at_utc,
                    version = hnmo.player_feature_state.version + 1
                """);
            c.Parameters.Add(new NpgsqlParameter { Value = row.Feature });
            c.Parameters.Add(new NpgsqlParameter { Value = row.ScopeId });
            c.Parameters.Add(new NpgsqlParameter { Value = row.PayloadJson });
            c.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            c.Parameters.Add(new NpgsqlParameter { Value = row.ExpiresAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            batch.BatchCommands.Add(c);
        }

        foreach (var (f, s) in deletes)
        {
            var c = new NpgsqlBatchCommand("DELETE FROM hnmo.player_feature_state WHERE feature = $1 AND scope_id = $2");
            c.Parameters.Add(new NpgsqlParameter { Value = f });
            c.Parameters.Add(new NpgsqlParameter { Value = s });
            batch.BatchCommands.Add(c);
        }

        batch.ExecuteNonQuery();
        tx.Commit();
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature)
    {
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc, version
            FROM hnmo.player_feature_state
            WHERE feature = @f
            """;
        cmd.Parameters.AddWithValue("f", feature);
        var rows = new List<HnmoVersionedRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new HnmoVersionedRow(ReadRow(reader, feature), reader.GetInt64(4)));
        }

        return rows;
    }

    /// <inheritdoc />
    public HnmoVersionedRow? FindVersioned(string feature, string scopeId)
    {
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc, version
            FROM hnmo.player_feature_state
            WHERE feature = @f AND scope_id = @s
            """;
        cmd.Parameters.AddWithValue("f", feature);
        cmd.Parameters.AddWithValue("s", scopeId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new HnmoVersionedRow(ReadRow(reader, feature), reader.GetInt64(4)) : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix)
    {
        ArgumentNullException.ThrowIfNull(scopePrefix);
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = @f AND scope_id LIKE @p ESCAPE E'\\'
            """;
        cmd.Parameters.AddWithValue("f", feature);
        cmd.Parameters.AddWithValue("p", EscapeLike(scopePrefix) + "%");
        var rows = new List<HnmoFeatureRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader, feature));
        }

        return rows;
    }

    /// <inheritdoc />
    public bool TryCommit(HnmoVersionedWrite? write, IReadOnlyList<HnmoFeatureRow> appends, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        => this.TryCommit(write, appends, deletes, []);

    /// <inheritdoc />
    public bool TryInsertAllIfAbsent(IReadOnlyList<HnmoFeatureRow> rows)
    {
        if (rows.Count == 0)
        {
            return true;
        }

        EnsureWritableHere(rows.Select(static r => r.Feature));
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        foreach (var row in rows)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc, version)
                VALUES (@f, @s, @p::jsonb, @u, @e, 1)
                ON CONFLICT (feature, scope_id) DO NOTHING
                """;
            AddRowParameters(cmd, row);
            if (cmd.ExecuteNonQuery() != 1)
            {
                tx.Rollback();
                return false;
            }
        }

        tx.Commit();
        return true;
    }

    /// <inheritdoc />
    public bool TryCommit(
        HnmoVersionedWrite? write,
        IReadOnlyList<HnmoFeatureRow> appends,
        IReadOnlyList<(string Feature, string ScopeId)> deletes,
        IReadOnlyList<HnmoFeatureRow> upserts)
    {
        EnsureWritableHere(appends.Concat(upserts).Select(static r => r.Feature)
            .Concat(deletes.Select(static d => d.Feature))
            .Concat(write is null ? [] : [write.Row.Feature]));
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        if (write is not null)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;

            // READ COMMITTED: a concurrent writer of the same row is waited for, then the condition is checked again on
            // its committed row, so exactly one of two writers built on the same version succeeds.
            cmd.CommandText = write.ExpectedVersion is null
                ? """
                  INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc, version)
                  VALUES (@f, @s, @p::jsonb, @u, @e, 1)
                  ON CONFLICT (feature, scope_id) DO NOTHING
                  """
                : """
                  UPDATE hnmo.player_feature_state
                  SET payload_json = @p::jsonb, updated_at_utc = @u, expires_at_utc = @e, version = version + 1
                  WHERE feature = @f AND scope_id = @s AND version = @v
                  """;
            AddRowParameters(cmd, write.Row);
            if (write.ExpectedVersion is { } expected)
            {
                cmd.Parameters.AddWithValue("v", expected);
            }

            if (cmd.ExecuteNonQuery() != 1)
            {
                tx.Rollback();
                return false;
            }
        }

        if (appends.Count > 0 || deletes.Count > 0 || upserts.Count > 0)
        {
            using var batch = new NpgsqlBatch(conn, tx);
            foreach (var row in appends)
            {
                var c = new NpgsqlBatchCommand("""
                    INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc, version)
                    VALUES ($1, $2, $3::jsonb, $4, $5, 1)
                    ON CONFLICT (feature, scope_id) DO NOTHING
                    """);
                c.Parameters.Add(new NpgsqlParameter { Value = row.Feature });
                c.Parameters.Add(new NpgsqlParameter { Value = row.ScopeId });
                c.Parameters.Add(new NpgsqlParameter { Value = row.PayloadJson });
                c.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
                c.Parameters.Add(new NpgsqlParameter { Value = row.ExpiresAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
                batch.BatchCommands.Add(c);
            }

            foreach (var row in upserts)
            {
                var c = new NpgsqlBatchCommand("""
                    INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc, version)
                    VALUES ($1, $2, $3::jsonb, $4, $5, 1)
                    ON CONFLICT (feature, scope_id) DO UPDATE SET
                        payload_json = EXCLUDED.payload_json,
                        updated_at_utc = EXCLUDED.updated_at_utc,
                        expires_at_utc = EXCLUDED.expires_at_utc,
                        version = hnmo.player_feature_state.version + 1
                    """);
                c.Parameters.Add(new NpgsqlParameter { Value = row.Feature });
                c.Parameters.Add(new NpgsqlParameter { Value = row.ScopeId });
                c.Parameters.Add(new NpgsqlParameter { Value = row.PayloadJson });
                c.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
                c.Parameters.Add(new NpgsqlParameter { Value = row.ExpiresAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
                batch.BatchCommands.Add(c);
            }

            foreach (var (f, s) in deletes)
            {
                var c = new NpgsqlBatchCommand("DELETE FROM hnmo.player_feature_state WHERE feature = $1 AND scope_id = $2");
                c.Parameters.Add(new NpgsqlParameter { Value = f });
                c.Parameters.Add(new NpgsqlParameter { Value = s });
                batch.BatchCommands.Add(c);
            }

            batch.ExecuteNonQuery();
        }

        tx.Commit();
        return true;
    }

    /// <inheritdoc />
    public int ArchiveExpired(DateTime cutoffUtc, string? feature = null)
    {
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        var now = DateTime.UtcNow;
        cmd.CommandText = feature is null
            ? """
              WITH moved AS (
                  DELETE FROM hnmo.player_feature_state
                  WHERE expires_at_utc IS NOT NULL AND expires_at_utc <= @cutoff
                  RETURNING feature, scope_id, payload_json, updated_at_utc
              )
              INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc)
              SELECT feature, scope_id, payload_json, updated_at_utc, @now FROM moved;
              """
            : """
              WITH moved AS (
                  DELETE FROM hnmo.player_feature_state
                  WHERE feature = @feature AND expires_at_utc IS NOT NULL AND expires_at_utc <= @cutoff
                  RETURNING feature, scope_id, payload_json, updated_at_utc
              )
              INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc)
              SELECT feature, scope_id, payload_json, updated_at_utc, @now FROM moved;
              """;
        cmd.Parameters.AddWithValue("cutoff", DateTime.SpecifyKind(cutoffUtc, DateTimeKind.Utc));
        cmd.Parameters.AddWithValue("now", DateTime.SpecifyKind(now, DateTimeKind.Utc));
        if (feature is not null)
        {
            cmd.Parameters.AddWithValue("feature", feature);
        }

        var count = cmd.ExecuteNonQuery();
        tx.Commit();
        return count;
    }

    /// <inheritdoc />
    public int CountRows(string? feature = null) => this.CountFromTable("hnmo.player_feature_state", feature);

    /// <inheritdoc />
    public int CountArchivedRows(string? feature = null) => this.CountFromTable("hnmo.archived_feature_state", feature);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit)
        => this.LoadActivityItemPage(serial, fromUtc, limit, false, null);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null)
        => this.LoadActivityItemPage(serial, fromUtc, limit, excludeBots, excludedKeys, allowedKinds: null, requireAccount: false);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityItemPage(
        Guid serial,
        DateTime fromUtc,
        int limit,
        bool excludeBots,
        IReadOnlyCollection<string>? excludedKeys,
        IReadOnlyCollection<int>? allowedKinds,
        bool requireAccount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        return this.QueryActivityPage(
            fromUtc,
            limit,
            "AND string_to_array(payload_json ->> 'itemSerials', ',') @> ARRAY[@serial]::text[]",
            excludeBots,
            excludedKeys,
            allowedKinds,
            requireAccount,
            cmd => cmd.Parameters.AddWithValue("serial", serial.ToString("N")));
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityRecentPage(DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null, IReadOnlyCollection<int>? allowedKinds = null)
        => this.LoadActivityRecentPage(fromUtc, limit, excludeBots, excludedKeys, allowedKinds, requireAccount: false);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityRecentPage(
        DateTime fromUtc,
        int limit,
        bool excludeBots,
        IReadOnlyCollection<string>? excludedKeys,
        IReadOnlyCollection<int>? allowedKinds,
        bool requireAccount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        return this.QueryActivityPage(fromUtc, limit, extraPredicateSql: string.Empty, excludeBots, excludedKeys, allowedKinds, requireAccount);
    }

    /// <inheritdoc />
    public HnmoFeatureRow? LoadLatestEconomyJewels()
    {
        const string feature = "economy.dailySnapshot";
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 3;
        cmd.CommandText = """
            SELECT scope_id, jsonb_build_object(
                'dateSydney', payload_json -> 'dateSydney',
                'capturedAtUtc', payload_json -> 'capturedAtUtc',
                'jewelActivity', payload_json -> 'jewelActivity')::text,
                updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = @feature
            ORDER BY scope_id DESC
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("feature", feature);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRow(reader, feature) : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityCombatPage(int kind, int mode, DateTime fromUtc, int limit)
        => this.LoadActivityCombatPage(kind, mode, fromUtc, limit, false, null);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityCombatPage(int kind, int mode, DateTime fromUtc, int limit, bool excludeBots, IReadOnlyCollection<string>? excludedKeys = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 101);
        return this.QueryActivityPage(
            fromUtc,
            limit,
            "AND payload_json ->> 'kind' = @kind AND payload_json ->> 'pvpMode' = @mode",
            excludeBots,
            excludedKeys,
            allowedKinds: null,
            requireAccount: false,
            cmd =>
            {
                cmd.Parameters.AddWithValue("kind", kind.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("mode", mode.ToString(System.Globalization.CultureInfo.InvariantCulture));
            });
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadActivityFilteredPage(HnmoActivityRowFilter filter, HnmoFeatureRow? after, int limit)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        const string feature = "activityLog.entry";
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this._connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        var conditions = new List<string> { "feature = 'activityLog.entry'" };

        void AddTime(string condition, string name, DateTime value)
        {
            conditions.Add(condition);
            cmd.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(value, DateTimeKind.Utc) });
        }

        void AddText(string name, string pattern, params string[] properties)
        {
            conditions.Add("(" + string.Join(" OR ", properties.Select(property => TextLike(property, name))) + ")");
            cmd.Parameters.AddWithValue(name, pattern);
        }

        if (filter.Kind is { } kind)
        {
            conditions.Add("COALESCE(payload_json ->> 'kind', '0') = @kind");
            cmd.Parameters.AddWithValue("kind", kind.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (filter.PvpMode is { } mode)
        {
            conditions.Add("payload_json ->> 'pvpMode' = @mode");
            cmd.Parameters.AddWithValue("mode", mode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (filter.FromUtc is { } from)
        {
            AddTime("updated_at_utc >= @from", "from", from);
        }

        if (filter.ToUtc is { } to)
        {
            AddTime("updated_at_utc <= @to", "to", to);
        }

        if (!string.IsNullOrEmpty(filter.Account) && !string.IsNullOrEmpty(filter.PairAccount))
        {
            conditions.Add($"(({TextLike("account", "account")} AND {TextLike("partnerAccount", "pair")}) OR ({TextLike("account", "pair")} AND {TextLike("partnerAccount", "account")}))");
            cmd.Parameters.AddWithValue("account", LoosePattern(filter.Account));
            cmd.Parameters.AddWithValue("pair", LoosePattern(filter.PairAccount));
        }
        else if (!string.IsNullOrEmpty(filter.Account))
        {
            AddText("account", $"%{LoosePattern(filter.Account)}%", "account", "partnerAccount");
        }

        if (!string.IsNullOrEmpty(filter.Character))
        {
            AddText("character", $"%{LoosePattern(filter.Character)}%", "character", "partnerCharacter");
        }

        if (!string.IsNullOrEmpty(filter.Item))
        {
            AddText("item", $"%{LoosePattern(filter.Item)}%", "itemSummary", "itemIds", "itemSerials", "details");
        }

        if (filter.ItemSerial is { } serial)
        {
            conditions.Add("string_to_array(payload_json ->> 'itemSerials', ',') @> ARRAY[@serial]::text[]");
            cmd.Parameters.AddWithValue("serial", serial.ToString("N"));
        }

        if (after is not null)
        {
            AddTime("(updated_at_utc, scope_id COLLATE \"C\") < (@afterTime, @afterId)", "afterTime", after.UpdatedAtUtc);
            cmd.Parameters.AddWithValue("afterId", after.ScopeId);
        }

        cmd.CommandText = $"""
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE {string.Join(" AND ", conditions)}
            ORDER BY updated_at_utc DESC, scope_id COLLATE "C" DESC
            LIMIT @limit
            """;
        cmd.Parameters.AddWithValue("limit", limit);
        using var reader = cmd.ExecuteReader();
        var rows = new List<HnmoFeatureRow>();
        while (reader.Read())
        {
            rows.Add(ReadRow(reader, feature));
        }

        return rows;
    }

    /// <summary>A condition on a text of the payload, whose ASCII letters are compared in lower case.</summary>
    private static string TextLike(string property, string parameter)
        => $"LOWER((payload_json ->> '{property}') COLLATE \"C\") LIKE @{parameter} ESCAPE '\\'";

    /// <summary>
    /// A LIKE pattern which matches at least all texts which are equal to the given one, regardless of case. The database may
    /// know other upper and lower case letters than .NET, so any text is accepted in place of a letter outside of ASCII.
    /// </summary>
    private static string LoosePattern(string text)
        => string.Concat(EscapeLike(text).Select(c => c is > '\0' and < '\x80' ? char.ToLowerInvariant(c) : '%'));

    private IReadOnlyList<HnmoFeatureRow> QueryActivityPage(
        DateTime fromUtc,
        int limit,
        string extraPredicateSql,
        bool excludeBots,
        IReadOnlyCollection<string>? excludedKeys,
        IReadOnlyCollection<int>? allowedKinds,
        bool requireAccount = false,
        Action<NpgsqlCommand>? bindExtra = null)
    {
        const string feature = "activityLog.entry";
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 3;

        var botClause = excludeBots
            ? "AND COALESCE((payload_json ->> 'isBot')::boolean, false) = false"
            : string.Empty;
        var loweredExcluded = excludedKeys?.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.ToLowerInvariant()).Distinct().ToArray();
        var excludedClause = loweredExcluded is { Length: > 0 }
            ? """
                AND LOWER(COALESCE(payload_json ->> 'account', '')) <> ALL(@excluded)
                AND LOWER(COALESCE(payload_json ->> 'partnerAccount', '')) <> ALL(@excluded)
                AND LOWER(COALESCE(payload_json ->> 'character', '')) <> ALL(@excluded)
                AND LOWER(COALESCE(payload_json ->> 'partnerCharacter', '')) <> ALL(@excluded)
                """
            : string.Empty;
        var kindTexts = allowedKinds?.Select(k => k.ToString(System.Globalization.CultureInfo.InvariantCulture)).Distinct().ToArray();
        var kindsClause = kindTexts is { Length: > 0 }
            ? "AND payload_json ->> 'kind' = ANY(@kinds)"
            : string.Empty;
        var accountClause = requireAccount
            ? "AND NULLIF(BTRIM(COALESCE(payload_json ->> 'account', '')), '') IS NOT NULL"
            : string.Empty;

        cmd.CommandText = $"""
            SELECT scope_id, payload_json::text, updated_at_utc, expires_at_utc
            FROM hnmo.player_feature_state
            WHERE feature = 'activityLog.entry'
                AND updated_at_utc >= @from
                {extraPredicateSql}
                {botClause}
                {excludedClause}
                {kindsClause}
                {accountClause}
            ORDER BY updated_at_utc DESC, scope_id DESC
            LIMIT @limit
            """;
        cmd.Parameters.AddWithValue("from", DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc));
        cmd.Parameters.AddWithValue("limit", limit);
        if (loweredExcluded is { Length: > 0 })
        {
            cmd.Parameters.Add("excluded", NpgsqlDbType.Array | NpgsqlDbType.Text).Value = loweredExcluded;
        }

        if (kindTexts is { Length: > 0 })
        {
            cmd.Parameters.Add("kinds", NpgsqlDbType.Array | NpgsqlDbType.Text).Value = kindTexts;
        }

        bindExtra?.Invoke(cmd);
        using var reader = cmd.ExecuteReader();
        var rows = new List<HnmoFeatureRow>(limit);
        while (reader.Read())
        {
            rows.Add(ReadRow(reader, feature));
        }

        return rows;
    }

    private static void EnsureWritableHere(IEnumerable<string> features)
    {
        foreach (var feature in features)
        {
            HNMO.Interfaces.HnmoStateOwnership.EnsureFeatureWritableHere(feature);
        }
    }

    private static string EscapeLike(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static void AddRowParameters(NpgsqlCommand cmd, HnmoFeatureRow row)
    {
        cmd.Parameters.AddWithValue("f", row.Feature);
        cmd.Parameters.AddWithValue("s", row.ScopeId);
        cmd.Parameters.AddWithValue("p", row.PayloadJson);
        cmd.Parameters.Add(new NpgsqlParameter("u", NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc) });
        cmd.Parameters.Add(new NpgsqlParameter("e", NpgsqlDbType.TimestampTz) { Value = row.ExpiresAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : DBNull.Value });
    }

    private static HnmoFeatureRow ReadRow(NpgsqlDataReader reader, string feature) => new(
        feature,
        reader.GetString(0),
        reader.GetString(1),
        reader.GetDateTime(2).ToUniversalTime(),
        reader.IsDBNull(3) ? null : reader.GetDateTime(3).ToUniversalTime());

    private int CountFromTable(string table, string? feature)
    {
        this.EnsureSchema();
        using var conn = new NpgsqlConnection(this.ConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = feature is null
            ? $"SELECT COUNT(*) FROM {table}"
            : $"SELECT COUNT(*) FROM {table} WHERE feature = @f";
        if (feature is not null)
        {
            cmd.Parameters.AddWithValue("f", feature);
        }

        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
