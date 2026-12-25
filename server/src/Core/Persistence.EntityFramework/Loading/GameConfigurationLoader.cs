// <copyright file="GameConfigurationLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Loading;

using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

/// <summary>Loads the configuration by one request with a query for each table. The queries and what reads them are generated.</summary>
/// <remarks>The objects aren't added to the context.</remarks>
public sealed partial class GameConfigurationLoader
{
    /// <summary>The switch which brings back the way with one large query.</summary>
    public const string DisableSwitch = "HNMO.Persistence.DisableGameConfigurationLoader";

    private GameConfigurationLoader()
    {
    }

    /// <summary>Gets a value indicating whether this loader is used.</summary>
    public static bool IsEnabled => !AppContext.TryGetSwitch(DisableSwitch, out var isDisabled) || !isDisabled;

    /// <summary>Gets the number of queries.</summary>
    public static int QueryCount => Queries.Length;

    /// <summary>Loads all configurations.</summary>
    /// <param name="context">The context whose connection is used.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The configurations.</returns>
    public static async ValueTask<IReadOnlyList<GameConfiguration>> LoadAllAsync(DbContext context, CancellationToken cancellationToken = default)
    {
        var loader = new GameConfigurationLoader();
        await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var batch = context.Database.GetDbConnection().CreateBatch();
            batch.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            batch.Timeout = context.Database.GetCommandTimeout() ?? batch.Timeout;
            foreach (var query in Queries)
            {
                var command = batch.CreateBatchCommand();
                command.CommandText = query;
                batch.BatchCommands.Add(command);
            }

            await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var number = 0;
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    loader.ReadRow(number, reader);
                }

                number++;
            }
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return loader._ofGameConfiguration.Items;
    }

    /// <summary>The objects of a type. One which is needed before it's read is created with its identifier.</summary>
    private sealed class Objects<T>
        where T : class, IIdentifiable, new()
    {
        private readonly Dictionary<Guid, T> _items = [];

        public IReadOnlyList<T> Items => [.. this._items.Values];

        public T Get(Guid id)
        {
            ref var item = ref CollectionsMarshal.GetValueRefOrAddDefault(this._items, id, out _);
            return item ??= new() { Id = id };
        }
    }
}
