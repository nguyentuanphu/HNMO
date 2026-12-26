// <copyright file="TestRealmDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>The databases and logins of a realm which starts for the first time. Everything is deleted at the end.</summary>
internal sealed class TestRealmDatabase : IAsyncDisposable
{
    private readonly string _server;
    private readonly string _season;
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private readonly NpgsqlConnectionStringBuilder _owner;

    private TestRealmDatabase(string server, string season)
    {
        this._server = server;
        this._season = season;
        this._owner = new(server) { Database = $"hnmo_test_{this._suffix}", Pooling = false };
        this.ConnectionSettings = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"{this._suffix}.xml");
    }

    /// <summary>Gets the file with the logins.</summary>
    public string ConnectionSettings { get; }

    /// <summary>Prepares the logins; the databases are made by the realm. Ends the test if there is no server for it.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <returns>The databases.</returns>
    public static async Task<TestRealmDatabase> CreateAsync(string season)
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 } server)
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
            throw new InvalidOperationException();
        }

        var result = new TestRealmDatabase(server, season);
        await File.WriteAllTextAsync(result.ConnectionSettings, result.CreateConnectionSettings()).ConfigureAwait(false);
        return result;
    }

    /// <summary>Changes the rows as an older version or a broken disk could have left them. The rules between the tables are off meanwhile.</summary>
    /// <param name="sql">The command. Its last value is returned.</param>
    /// <returns>The value; <c>null</c> without one.</returns>
    public async Task<object?> ExecuteAsync(string sql)
    {
        // The first realm has the shared database, and the others have one of their own.
        var name = this._season == "s6" ? this._owner.Database : $"{this._owner.Database}_{this._season}";
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._owner.ConnectionString) { Database = name }.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // The command comes from the test.
        await using var command = new NpgsqlCommand($"SET session_replication_role = replica; {sql}", connection);
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        File.Delete(this.ConnectionSettings);
        foreach (var name in new[] { $"{this._owner.Database}_{this._season}", this._owner.Database })
        {
            var database = new NpgsqlConnectionStringBuilder(this._owner.ConnectionString) { Database = name };
            await PostgresBootstrap.DeleteDatabaseAsync(database.ConnectionString, CancellationToken.None).ConfigureAwait(false);
        }

        await using var connection = new NpgsqlConnection(this._server);
        await connection.OpenAsync().ConfigureAwait(false);
        foreach (var role in new[] { "account", "config", "guild", "friend" })
        {
#pragma warning disable CA2100 // The name comes from the test.
            await using var command = new NpgsqlCommand($"DROP ROLE IF EXISTS {role}_{this._suffix}", connection);
#pragma warning restore CA2100
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private string CreateConnectionSettings()
    {
        var connections = new[]
        {
            ("EntityDataContext", null), ("AdminAuth.AdminPanelContext", null), ("TypedContext", null), ("ConfigurationContext", "config"),
            ("AccountContext", "account"), ("TradeContext", "account"), ("GuildContext", "guild"), ("FriendContext", "friend"),
        }.Select(x =>
        {
            var login = x.Item2 is null ? this._owner : new NpgsqlConnectionStringBuilder(this._owner.ConnectionString) { Username = $"{x.Item2}_{this._suffix}", Password = this._suffix };
            return $"<ConnectionSetting><ContextTypeName>HNMO.Persistence.EntityFramework.{x.Item1}</ContextTypeName><ConnectionString>{System.Security.SecurityElement.Escape(login.ConnectionString)}</ConnectionString><DatabaseEngine>Npgsql</DatabaseEngine></ConnectionSetting>";
        });
        return $"<ConnectionSettings xmlns=\"urn:hnmo:connection-settings\"><Connections>{string.Concat(connections)}</Connections></ConnectionSettings>";
    }
}
