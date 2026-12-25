// <copyright file="TestDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>A new database for a test. It needs a server of its own, whose connection string is in the environment variable HNMO_TEST_POSTGRES.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    private TestDatabase(string connectionString) => this._connectionString = connectionString;

    /// <summary>Gets the options for the contexts.</summary>
    public DbContextOptions Options => new DbContextOptionsBuilder().UseNpgsql(this._connectionString).Options;

    /// <summary>Creates a database with all tables of a game.</summary>
    /// <returns>The database.</returns>
    public static async Task<TestDatabase> CreateAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 } server)
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
            throw new InvalidOperationException();
        }

        var builder = new NpgsqlConnectionStringBuilder(server) { Database = $"hnmo_test_{Guid.NewGuid():N}", Pooling = false };
        var database = new TestDatabase(builder.ConnectionString);
        await using var context = new EntityDataContext(database.Options);
        await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
        return database;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await using var context = new EntityDataContext(this.Options);
        await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
    }
}
