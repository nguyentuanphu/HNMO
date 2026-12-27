// <copyright file="PostgresSharedPlugInSettingsStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// PostgreSQL-backed <see cref="ISharedPlugInSettingsStore"/> storing host- and website-wide plug-in
/// settings in <c>hnmo.shared_plugin_setting</c>. The table is created by <see cref="PostgresBootstrap.SharedSchemaSql"/>.
/// </summary>
/// <param name="connectionString">The connection string of the shared <c>hnmo</c> database.</param>
/// <param name="resolveConnectionString">Optional resolver returning the current connection string after live credential changes.</param>
public sealed class PostgresSharedPlugInSettingsStore(string connectionString, Func<string>? resolveConnectionString = null) : ISharedPlugInSettingsStore
{
    private string CurrentConnectionString => resolveConnectionString?.Invoke() ?? connectionString;
    private const string SelectByIdSql = """
        SELECT type_id, is_active, custom_configuration, updated_utc
        FROM hnmo.shared_plugin_setting
        WHERE type_id = @typeId;
        """;

    private const string SelectAllSql = """
        SELECT type_id, is_active, custom_configuration, updated_utc
        FROM hnmo.shared_plugin_setting
        ORDER BY type_id;
        """;

    private const string SelectLastChangeSql = "SELECT max(updated_utc) FROM hnmo.shared_plugin_setting;";

    private const string UpsertSql = """
        INSERT INTO hnmo.shared_plugin_setting (type_id, is_active, custom_configuration, updated_utc)
        VALUES (@typeId, @isActive, @customConfiguration, @updatedUtc)
        ON CONFLICT (type_id) DO UPDATE SET
            is_active = EXCLUDED.is_active,
            custom_configuration = EXCLUDED.custom_configuration,
            updated_utc = EXCLUDED.updated_utc;
        """;

    private const string DeleteSql = """
        DELETE FROM hnmo.shared_plugin_setting
        WHERE type_id = @typeId;
        """;

    /// <inheritdoc />
    public async Task<SharedPlugInSettingRecord?> GetAsync(Guid typeId, CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(this.CurrentConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectByIdSql;
        cmd.Parameters.Add(new NpgsqlParameter("typeId", NpgsqlDbType.Uuid) { Value = typeId });

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return ReadRecord(reader);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SharedPlugInSettingRecord>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(this.CurrentConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectAllSql;

        var results = new List<SharedPlugInSettingRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<DateTime?> GetLastChangeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(this.CurrentConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectLastChangeSql;
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is DateTime time ? time : null;
    }

    /// <inheritdoc />
    public async Task UpsertAsync(SharedPlugInSettingRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var conn = new NpgsqlConnection(this.CurrentConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = UpsertSql;
        cmd.Parameters.Add(new NpgsqlParameter("typeId", NpgsqlDbType.Uuid) { Value = record.TypeId });
        cmd.Parameters.Add(new NpgsqlParameter("isActive", NpgsqlDbType.Boolean) { Value = record.IsActive });
        cmd.Parameters.Add(new NpgsqlParameter("customConfiguration", NpgsqlDbType.Text) { Value = (object?)record.CustomConfiguration ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("updatedUtc", NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(record.UpdatedUtc.ToUniversalTime(), DateTimeKind.Utc) });

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid typeId, CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(this.CurrentConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = DeleteSql;
        cmd.Parameters.Add(new NpgsqlParameter("typeId", NpgsqlDbType.Uuid) { Value = typeId });

        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static SharedPlugInSettingRecord ReadRecord(NpgsqlDataReader reader)
    {
        var typeId = reader.GetGuid(0);
        var isActive = reader.GetBoolean(1);
        var config = reader.IsDBNull(2) ? null : reader.GetString(2);
        var updatedUtc = DateTime.SpecifyKind(reader.GetDateTime(3).ToUniversalTime(), DateTimeKind.Utc);
        return new SharedPlugInSettingRecord(typeId, isActive, config, updatedUtc);
    }
}
