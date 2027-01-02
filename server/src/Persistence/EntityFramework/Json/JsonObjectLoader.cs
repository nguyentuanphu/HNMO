// <copyright file="JsonObjectLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

/// <summary>
/// A class which allows to load objects from the database by using a query provided by the <see cref="JsonQueryBuilder"/>
/// which retrieves a whole object graph by using json functions of postgres.
/// </summary>
public class JsonObjectLoader
{
    /// <summary>
    /// The statement which disables the JIT compilation of PostgreSQL for the query which follows it in the same command.
    /// </summary>
    /// <remarks>
    /// The json queries consist of hundreds of small correlated sub queries. Their cost estimate is so high,
    /// that PostgreSQL compiles them with LLVM, which took about 7 seconds for the game configuration query,
    /// while the execution itself just takes about half a second. The compiled code isn't cached,
    /// not even for prepared statements, so this happens on every execution.
    /// The statements of one command run in one (implicit) transaction, so the setting is just effective for
    /// the query. When the command runs in an explicit transaction, it's effective until the end of the transaction.
    /// </remarks>
    private const string DisableJitStatement = "SET LOCAL jit = off;";

    /// <summary>
    /// The cache of the built queries. Building a query walks the whole navigation tree of the entity type
    /// and results in a large string, so it's done only once per query builder and entity type.
    /// </summary>
    private static readonly ConcurrentDictionary<(Type QueryBuilderType, IEntityType EntityType, bool ById), string> QueryCache = new();

    private readonly JsonQueryBuilder _queryBuilder;
    private readonly JsonObjectDeserializer _deserializer;
    private readonly ReferenceHandler _referenceHandler;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonObjectLoader" /> class.
    /// </summary>
    /// <param name="queryBuilder">The query builder.</param>
    /// <param name="deserializer">The deserializer.</param>
    /// <param name="referenceHandler">The reference handler.</param>
    public JsonObjectLoader(JsonQueryBuilder queryBuilder, JsonObjectDeserializer deserializer, ReferenceHandler referenceHandler)
    {
        this._queryBuilder = queryBuilder;
        this._deserializer = deserializer;
        this._referenceHandler = referenceHandler;
    }

    /// <summary>
    /// Loads all objects of the specified type <typeparamref name="T"/>.
    /// Please note, that it's expected that the database connection is already established when calling this method.
    /// </summary>
    /// <typeparam name="T">The type of the <see cref="IIdentifiable"/> object.</typeparam>
    /// <param name="context">The context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All objects of <typeparamref name="T"/>.</returns>
    public async ValueTask<IEnumerable<T>> LoadAllObjectsAsync<T>(DbContext context, CancellationToken cancellationToken = default)
        where T : class, IIdentifiable
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = new List<T>();
        var type = context.Model.FindEntityType(typeof(T)) ?? throw new ArgumentException($"{typeof(T)} is not included in the model of the context.");
        var queryString = this.GetQuery(type, false);
        var connection = context.Database.GetDbConnection();
        var (transaction, ownsTransaction) = await EnsureTransactionAsync(context, connection, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = queryString;
            command.Transaction = transaction;
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false))
            {
                if (reader.HasRows)
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        await using var textReader = reader.GetStream(2);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (this._deserializer.Deserialize<T>(textReader, this._referenceHandler) is { } item)
                        {
                            result.Add(item);
                        }
                    }
                }
            }

            if (ownsTransaction && transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (ownsTransaction && transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>
    /// Loads the object with the specified id from the context.
    /// Please note, that it's expected that the database connection is already established when calling this method.
    /// </summary>
    /// <typeparam name="T">The type of the <see cref="IIdentifiable"/> object.</typeparam>
    /// <param name="id">The identifier of the object which should be loaded.</param>
    /// <param name="context">The context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The loaded object, if available; Otherwise, null.</returns>
    public async ValueTask<T?> LoadObjectAsync<T>(Guid id, DbContext context, CancellationToken cancellationToken = default)
        where T : class, IIdentifiable
    {
        cancellationToken.ThrowIfCancellationRequested();

        var type = EntityDataContext.CompleteModel.FindEntityType(typeof(T)) ?? throw new ArgumentException($"{typeof(T)} is not included in the model of the context.");
        var queryString = this.GetQuery(type, true);
        var connection = context.Database.GetDbConnection();
        var (transaction, ownsTransaction) = await EnsureTransactionAsync(context, connection, cancellationToken).ConfigureAwait(false);
        try
        {
            T? deserialized = default;
            await using var command = connection.CreateCommand();
            command.CommandText = queryString;
            command.Transaction = transaction;
            var idParameter = command.CreateParameter();
            idParameter.ParameterName = "id";
            idParameter.Value = id;

            command.Parameters.Add(idParameter);
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleResult, cancellationToken).ConfigureAwait(false))
            {
                if (reader.HasRows && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    await using var textReader = reader.GetStream(2);
                    deserialized = this._deserializer.Deserialize<T>(textReader, this._referenceHandler);
                }
            }

            if (ownsTransaction && transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return deserialized;
        }
        finally
        {
            if (ownsTransaction && transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Ensures the JSON query runs inside a transaction block so <c>SET LOCAL jit = off;</c> takes effect
    /// without leaking to subsequent queries on the connection and without PostgreSQL emitting a warning.
    /// </summary>
    internal static async ValueTask<(DbTransaction? Transaction, bool OwnsTransaction)> EnsureTransactionAsync(
        DbContext context,
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is { } efTransaction)
        {
            return (efTransaction.GetDbTransaction(), false);
        }

        var owned = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        return (owned, true);
    }

    private string GetQuery(IEntityType entityType, bool byId)
    {
        return QueryCache.GetOrAdd(
            (this._queryBuilder.GetType(), entityType, byId),
            static (key, queryBuilder) =>
            {
                var query = DisableJitStatement + Environment.NewLine + queryBuilder.BuildJsonQueryForEntity(key.EntityType);
                return key.ById ? query + " where result.\"Id\" = @id;" : query;
            },
            this._queryBuilder);
    }
}