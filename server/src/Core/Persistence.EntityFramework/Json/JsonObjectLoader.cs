// <copyright file="JsonObjectLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

/// <summary>Loads objects with everything which belongs to them by one query. The objects aren't added to the context.</summary>
/// <param name="queryBuilder">Builds the queries.</param>
/// <param name="deserializer">Reads the JSON.</param>
public class JsonObjectLoader(JsonQueryBuilder queryBuilder, JsonObjectDeserializer deserializer)
{
    /// <summary>The compiler of the database would need longer for these large queries than it saves.</summary>
    private const string Prefix = "SET LOCAL jit = off;\n";

    private readonly ConcurrentDictionary<(Type Type, bool ById), string> _queries = new();

    /// <summary>Initializes a new instance of the <see cref="JsonObjectLoader"/> class with the usual parts.</summary>
    public JsonObjectLoader()
        : this(new JsonQueryBuilder(), new JsonObjectDeserializer())
    {
    }

    /// <summary>Loads an object.</summary>
    /// <typeparam name="T">The stored type.</typeparam>
    /// <param name="context">The context whose connection is used.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="references">Knows the objects which were loaded before, and gets the new ones.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The object, if there is one.</returns>
    public async ValueTask<T?> LoadObjectAsync<T>(DbContext context, Guid id, ReferenceHandler references, CancellationToken cancellationToken = default)
        where T : class
        => (await this.LoadAsync<T>(context, id, references, null, cancellationToken).ConfigureAwait(false)).FirstOrDefault();

    /// <summary>Loads all objects of a type.</summary>
    /// <typeparam name="T">The stored type.</typeparam>
    /// <param name="context">The context whose connection is used.</param>
    /// <param name="references">Knows the objects which were loaded before, and gets the new ones.</param>
    /// <param name="findKnown">Finds an object which is taken as it is, without reading it again.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The objects.</returns>
    public ValueTask<List<T>> LoadAllObjectsAsync<T>(DbContext context, ReferenceHandler references, Func<Guid, T?>? findKnown = null, CancellationToken cancellationToken = default)
        where T : class
        => this.LoadAsync(context, null, references, findKnown, cancellationToken);

    /// <summary>
    /// The complete model is used also for a context with fewer tables, so that an account refers to its definitions.
    /// </summary>
    private string GetQuery(Type type, bool byId)
        => this._queries.GetOrAdd((type, byId), key => Prefix + queryBuilder.BuildJsonQueryForEntity(EntityDataContext.CompleteModel.FindEntityType(key.Type) ?? throw new ArgumentException($"{key.Type} isn't stored."), key.ById));

    private async ValueTask<List<T>> LoadAsync<T>(DbContext context, Guid? id, ReferenceHandler references, Func<Guid, T?>? findKnown, CancellationToken cancellationToken)
        where T : class
    {
        // The setting in front of the query only counts for a transaction.
        await using var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) : null;
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandTimeout = context.Database.GetCommandTimeout() ?? command.CommandTimeout;
#pragma warning disable CA2100 // The names come from the model, and the identifier is a parameter.
        command.CommandText = this.GetQuery(typeof(T), id is not null);
#pragma warning restore CA2100
        if (id is not null)
        {
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.Value) = ("id", id);
            command.Parameters.Add(parameter);
        }

        var result = new List<T>();
        await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (findKnown?.Invoke(reader.GetGuid(0)) is { } known)
                {
                    result.Add(known);
                    continue;
                }

                // The JSON is read without waiting for the database in between.
                using var buffer = new MemoryStream();
                await using (var stream = reader.GetStream(2))
                {
                    await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
                }

                buffer.Position = 0;
                result.Add(deserializer.Deserialize<T>(buffer, references)!);
            }
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}
