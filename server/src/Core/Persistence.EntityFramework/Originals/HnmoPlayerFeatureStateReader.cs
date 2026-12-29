// <copyright file="HnmoPlayerFeatureStateReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Originals;

using System.Data;
using System.Data.Common;
using System.Threading;
using Npgsql;

/// <summary>Parameterized read-only helper for reading 1.0.9 <c>hnmo.player_feature_state</c> rows without requiring EF migrations.</summary>
public static class HnmoPlayerFeatureStateReader
{
    /// <summary>PostgreSQL SQLSTATE for <c>undefined_table</c>.</summary>
    public const string MissingTableSqlState = "42P01";

    /// <summary>Parameterized SQL selecting a single feature-state row by feature key and case-insensitive scope ID.</summary>
    public const string SelectByFeatureAndScopeSql =
        "SELECT feature, scope_id, payload_json::text, updated_at_utc, expires_at_utc, version FROM hnmo.player_feature_state WHERE feature = @feature AND LOWER(scope_id) = LOWER(@scopeId)";

    /// <summary>Parameterized SQL selecting all feature-state rows for a given feature key.</summary>
    public const string SelectByFeatureSql =
        "SELECT feature, scope_id, payload_json::text, updated_at_utc, expires_at_utc, version FROM hnmo.player_feature_state WHERE feature = @feature ORDER BY updated_at_utc DESC, scope_id";

    /// <summary>Returns whether <paramref name="exception"/> indicates <c>hnmo.player_feature_state</c> does not exist (<c>42P01</c>).</summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns><c>true</c> if the table is missing.</returns>
    public static bool IsMissingTableError(Exception exception)
        => exception is PostgresException { SqlState: MissingTableSqlState };

    /// <summary>Reads a single row from <c>hnmo.player_feature_state</c>, returning <c>null</c> if absent or if the table does not exist.</summary>
    /// <param name="connection">The database connection.</param>
    /// <param name="feature">The feature key (for example <c>multiVault.account</c>).</param>
    /// <param name="scopeId">The scope identifier (for example an account login name).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching row, or <c>null</c>.</returns>
    public static async ValueTask<PlayerFeatureStateRow?> ReadAsync(
        DbConnection connection,
        string feature,
        string scopeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(feature) || string.IsNullOrWhiteSpace(scopeId))
        {
            return null;
        }

        var opened = false;
        try
        {
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                opened = true;
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectByFeatureAndScopeSql;
            AddParameter(cmd, "@feature", feature);
            AddParameter(cmd, "@scopeId", scopeId);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return ReadRow(reader);
        }
        catch (Exception ex) when (IsMissingTableError(ex))
        {
            return null;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Reads all rows for <paramref name="feature"/> from <c>hnmo.player_feature_state</c>, returning empty if absent or if the table does not exist.</summary>
    /// <param name="connection">The database connection.</param>
    /// <param name="feature">The feature key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching rows.</returns>
    public static async ValueTask<IReadOnlyList<PlayerFeatureStateRow>> ReadAllAsync(
        DbConnection connection,
        string feature,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(feature))
        {
            return [];
        }

        var opened = false;
        var results = new List<PlayerFeatureStateRow>();
        try
        {
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                opened = true;
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandText = SelectByFeatureSql;
            AddParameter(cmd, "@feature", feature);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                results.Add(ReadRow(reader));
            }

            return results;
        }
        catch (Exception ex) when (IsMissingTableError(ex))
        {
            return [];
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var param = command.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        command.Parameters.Add(param);
    }

    private static PlayerFeatureStateRow ReadRow(DbDataReader reader)
    {
        var feature = reader.GetString(0);
        var scopeId = reader.GetString(1);
        var payloadJson = reader.IsDBNull(2) ? "{}" : reader.GetString(2);
        var updatedAt = reader.IsDBNull(3)
            ? DateTimeOffset.MinValue
            : reader.GetFieldValue<DateTimeOffset>(3);
        var expiresAt = reader.IsDBNull(4)
            ? (DateTimeOffset?)null
            : reader.GetFieldValue<DateTimeOffset>(4);
        var version = reader.IsDBNull(5) ? 0L : reader.GetInt64(5);
        return new PlayerFeatureStateRow(feature, scopeId, payloadJson, updatedAt, expiresAt, version);
    }
}
