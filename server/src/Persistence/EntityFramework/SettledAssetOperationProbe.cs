// <copyright file="SettledAssetOperationProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Data.Common;
using System.Threading;
using Npgsql;

/// <summary>
/// Finds out for certain whether an asset operation was committed. PostgreSQL makes an insert wait for an open
/// transaction that already inserted the same key, so a trial insert (always rolled back) ends only when the outcome of
/// that transaction is known. When the wait takes too long it throws, and the outcome stays open.
/// </summary>
internal static class SettledAssetOperationProbe
{
    /// <summary>The longest wait for an open transaction; longer than any normal commit.</summary>
    internal const int LockTimeoutMilliseconds = 3000;

    private const string ProbeSql = """
        INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "PendingCount", "Source", "CreatedAt")
        SELECT @id, a."Id", 'probe', '', 0, 'probe', now() FROM data."Account" a ORDER BY a."Id" LIMIT 1
        ON CONFLICT ("Id") DO NOTHING;
        """;

    /// <summary>Waits until no open transaction is writing the operation. The caller rolls the transaction back.</summary>
    /// <param name="connection">The connection to the season's database.</param>
    /// <param name="transaction">The transaction of the trial insert.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async Task WaitForOpenWriterAsync(DbConnection connection, DbTransaction transaction, Guid operationId, CancellationToken cancellationToken)
    {
        await using (var timeout = connection.CreateCommand())
        {
            timeout.Transaction = transaction;
            timeout.CommandText = $"SET LOCAL lock_timeout = '{LockTimeoutMilliseconds}ms'";
            await timeout.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var probe = connection.CreateCommand();
        probe.Transaction = transaction;
        probe.CommandText = ProbeSql;
        var id = probe.CreateParameter();
        id.ParameterName = "id";
        id.Value = operationId;
        probe.Parameters.Add(id);
        await probe.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads from a season's database whether an operation was committed.</summary>
    /// <param name="connectionString">The connection string of the season's database.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when its receipt is there; <c>false</c> when it was certainly not committed.</returns>
    internal static async Task<bool> HasReceiptAsync(string connectionString, Guid operationId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            await WaitForOpenWriterAsync(connection, transaction, operationId, cancellationToken).ConfigureAwait(false);
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var read = new NpgsqlCommand("""SELECT EXISTS (SELECT 1 FROM data."AssetOperation" WHERE "Id" = @id)""", connection);
        read.Parameters.AddWithValue("id", operationId);
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }
}
