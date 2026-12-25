// <copyright file="TestDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>A new database for a test. It needs a server of its own, whose connection string is in the environment variable HNMO_TEST_POSTGRES.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    private TestDatabase(string connectionString) => this._connectionString = connectionString;

    /// <summary>Gets the options for the contexts.</summary>
    public DbContextOptions Options => new DbContextOptionsBuilder().UseNpgsql(this._connectionString).Options;

    /// <summary>Gets the connection string.</summary>
    public string ConnectionString => this._connectionString;

    /// <summary>Gets a database which doesn't exist yet.</summary>
    /// <returns>The database.</returns>
    public static TestDatabase Create()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 } server)
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
            throw new InvalidOperationException();
        }

        return new(new NpgsqlConnectionStringBuilder(server) { Database = $"hnmo_test_{Guid.NewGuid():N}", Pooling = false }.ConnectionString);
    }

    /// <summary>Creates a database with all tables of a game.</summary>
    /// <returns>The database.</returns>
    public static async Task<TestDatabase> CreateAsync()
    {
        var database = Create();
        await using var context = new EntityDataContext(database.Options);
        await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
        return database;
    }

    /// <summary>Creates the tables for the origins of items and the states of features, as they are in the catalog.</summary>
    /// <returns>The task.</returns>
    public async Task CreateHnmoTablesAsync()
    {
        await using var context = new EntityDataContext(this.Options);
        await context.Database.ExecuteSqlRawAsync(
            """
            CREATE SCHEMA hnmo;
            CREATE TABLE hnmo.player_feature_state (feature text NOT NULL, scope_id text NOT NULL, payload_json jsonb NOT NULL, updated_at_utc timestamptz NOT NULL, expires_at_utc timestamptz,
                version bigint NOT NULL DEFAULT 0, PRIMARY KEY (feature, scope_id));
            CREATE TABLE hnmo.item_origin (serial uuid PRIMARY KEY, source_kind text NOT NULL, source_detail text NOT NULL DEFAULT '', map_name text, monster_name text, admin_user text, gift_id uuid, reason text,
                owner_account text, owner_character text, created_at_utc timestamptz NOT NULL, item_group integer NOT NULL, item_number integer NOT NULL, item_level integer NOT NULL, item_name text NOT NULL DEFAULT '');
            """).ConfigureAwait(false);
    }

    /// <summary>Gets a value of the database as text.</summary>
    /// <param name="query">The query.</param>
    /// <returns>The value.</returns>
    public async Task<string?> GetTextAsync(string query)
    {
        await using var connection = new NpgsqlConnection(this._connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // The query comes from the test.
        await using var command = new NpgsqlCommand($"SELECT ({query})::text", connection);
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }

    /// <summary>Gets the values of all objects of a context.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The values by the type and the identifier.</returns>
    public static Dictionary<(string Type, string Key), object?[]> GetValues(DbContext context)
        => context.ChangeTracker.Entries().ToDictionary(x => (x.Metadata.ClrType.Name, SampleValues.GetKey(x)), x => x.Metadata.GetProperties().Where(y => !y.IsShadowProperty()).Select(y => x.Property(y.Name).CurrentValue).ToArray());

    /// <summary>Stores objects.</summary>
    /// <param name="items">The objects.</param>
    /// <returns>Their values.</returns>
    public async Task<Dictionary<(string Type, string Key), object?[]>> StoreAsync(List<object> items)
    {
        await using var context = new EntityDataContext(this.Options);

        // Some objects refer to each other. The database needs both before it can take these references.
        var references = items.SelectMany(x => context.Model.FindEntityType(x.GetType())!.GetNavigations().Select(y => (Item: x, Navigation: y)))
            .Where(x => x.Navigation is { IsCollection: false, IsOnDependent: true, ForeignKey.IsRequired: false, Inverse: null } && !SampleValues.IsPart(x.Navigation))
            .Select(x => (x.Item, Property: x.Navigation.PropertyInfo!, Value: x.Navigation.PropertyInfo!.GetValue(x.Item))).Where(x => x.Value is not null).ToList();
        references.ForEach(x => x.Property.SetValue(x.Item, null));
        context.AddRange(items);
        await context.SaveChangesAsync().ConfigureAwait(false);
        references.ForEach(x => x.Property.SetValue(x.Item, x.Value));
        await context.SaveChangesAsync().ConfigureAwait(false);
        return GetValues(context);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await using var context = new EntityDataContext(this.Options);
        await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
    }
}
