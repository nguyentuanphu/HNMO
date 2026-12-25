// <copyright file="ConfigurationPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Mcp;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Checks MCP read-after-write using independent EF contexts rather than shared in-memory entities.</summary>
/// <remarks>
/// Run alone, because the connection configuration can be set once per process: with HNMO_TEST_POSTGRES (a server; the test
/// makes a database of its own there and drops it), or with HNMO_TEST_MCP_POSTGRES (an empty disposable database).
/// </remarks>
[TestFixture]
[NonParallelizable]
public sealed class ConfigurationPostgreSqlTests
{
    /// <summary>Applies are visible through generic and task reads while pending panel edits survive.</summary>
    [Test]
    public async Task AppliedConfigurationIsImmediatelyReadableAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_MCP_POSTGRES") is { Length: > 0 } emptyDatabase)
        {
            await CheckAsync(emptyDatabase).ConfigureAwait(false);
            return;
        }

        var server = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server) || server == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to the connection string of a disposable PostgreSQL server.");
        }

        var database = $"hnmo_mcp_{Guid.NewGuid():N}";
        await ExecuteAsync(server!, $"CREATE DATABASE \"{database}\"").ConfigureAwait(false);
        try
        {
            await CheckAsync(new NpgsqlConnectionStringBuilder(server) { Database = database }.ConnectionString).ConfigureAwait(false);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(server!, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    private static async Task ExecuteAsync(string server, string sql)
    {
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task CheckAsync(string connection)
    {
        ConnectionConfigurator.Initialize(new DatabaseSettings(connection));
        await using (var schema = new EntityDataContext())
        {
            await schema.GetService<IRelationalDatabaseCreator>().CreateTablesAsync().ConfigureAwait(false);
        }

        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        Guid id;
        using (var setup = provider.CreateNewContext())
        {
            var config = setup.CreateNew<GameConfiguration>();
            config.ExperienceRate = 3;
            id = config.GetId();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using IDataSource<GameConfiguration> source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var original = await source.GetOwnerAsync().ConfigureAwait(false);
        var audit = new InMemoryAdminAuditRepository();
        var executor = AdminOperationTestServices.CreateExecutor(audit: audit);
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var settings = new AdminWriteSettings { ReadOnly = false };
        var plugins = new PluginWriteOperations(provider, source, new PlugInManager([], NullLoggerFactory.Instance, null, null), executor, confirmations, settings);
        var writes = new ConfigurationWriteOperations(provider, source, executor, confirmations, settings, audit, plugins);
        var reads = new ConfigurationReadOperations(source, Mock.Of<IAdminReadModel>(), provider);
        var tasks = new ConfigurationTaskOperations(source, writes, executor, provider);
        var preview = await writes.UpdateAsync("GameConfiguration", id, "{\"ExperienceRate\":6}", false, null, default).ConfigureAwait(false);
        Assert.That(original.ExperienceRate, Is.EqualTo(3));
        await writes.UpdateAsync("GameConfiguration", id, "{\"ExperienceRate\":6}", true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        Assert.That((await reads.GetAsync("GameConfiguration", id, 0, default).ConfigureAwait(false))["item"]!["ExperienceRate"]!.GetValue<float>(), Is.EqualTo(6));
        Assert.That((await tasks.RatesGetAsync(default).ConfigureAwait(false))["experienceRate"]!.GetValue<float>(), Is.EqualTo(6));
        var panel = await source.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(panel, Is.Not.SameAs(original));
        panel.MaximumLevel = 300;
        preview = await writes.UpdateAsync("GameConfiguration", id, "{\"ExperienceRate\":9}", false, null, default).ConfigureAwait(false);
        await writes.UpdateAsync("GameConfiguration", id, "{\"ExperienceRate\":9}", true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        Assert.That(await source.GetOwnerAsync().ConfigureAwait(false), Is.SameAs(panel));
        Assert.That(panel.MaximumLevel, Is.EqualTo(300));
        Assert.That((await source.GetContextAsync().ConfigureAwait(false)).HasChanges, Is.True);
        var query = await reads.QueryAsync("GameConfiguration", null, "eq", null, "ExperienceRate,MaximumLevel", 0, 10, default).ConfigureAwait(false);
        Assert.That(query["items"]![0]!["ExperienceRate"]!.GetValue<float>(), Is.EqualTo(9));
        Assert.That(query["items"]![0]!["MaximumLevel"]!.GetValue<int>(), Is.Not.EqualTo(300));
        Assert.That((await tasks.RatesGetAsync(default).ConfigureAwait(false))["experienceRate"]!.GetValue<float>(), Is.EqualTo(9));
        var create = await writes.CreateAsync("GameConfiguration", id, "Items", "{\"Width\":1,\"Height\":1}", false, null, default).ConfigureAwait(false);
        var created = await writes.CreateAsync("GameConfiguration", id, "Items", "{\"Width\":1,\"Height\":1}", true, create["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        var itemId = Guid.Parse(created["change"]!["id"]!.GetValue<string>());
        Assert.That((await reads.GetAsync("ItemDefinition", itemId, 0, default).ConfigureAwait(false))["item"]!["Width"]!.GetValue<int>(), Is.EqualTo(1));
        await (await source.GetContextAsync().ConfigureAwait(false)).SaveChangesAsync().ConfigureAwait(false);
        Assert.That((await source.GetOwnerAsync().ConfigureAwait(false)).ExperienceRate, Is.EqualTo(9));
        Assert.That((await source.GetOwnerAsync().ConfigureAwait(false)).MaximumLevel, Is.EqualTo(300));
        using var first = provider.CreateNewContext();
        using var second = provider.CreateNewContext();
        await ((IConfigurationEditContext)first).BeginConfigurationEditAsync(default).ConfigureAwait(false);
        await ((IConfigurationEditContext)second).BeginConfigurationEditAsync(default).ConfigureAwait(false);
        var a = (await first.GetByIdAsync<GameConfiguration>(id).ConfigureAwait(false))!;
        var b = (await second.GetByIdAsync<GameConfiguration>(id).ConfigureAwait(false))!;
        a.ExperienceRate = 12;
        b.ExperienceRate = 14;
        await first.SaveChangesAsync().ConfigureAwait(false);
        Assert.ThrowsAsync<PersistenceConflictException>(async () => await second.SaveChangesAsync().ConfigureAwait(false));
    }

    private sealed class DatabaseSettings(string connection) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        Task IDatabaseConnectionSettingProvider.InitializeAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        ConnectionSetting IDatabaseConnectionSettingProvider.GetConnectionSetting<T>() => new() { DatabaseEngine = DatabaseEngine.Npgsql, ConnectionString = connection };

        ConnectionSetting IDatabaseConnectionSettingProvider.GetConnectionSetting(Type contextType)
        {
            if (!typeof(DbContext).IsAssignableFrom(contextType))
            {
                throw new ArgumentException("Expected an EF context type.", nameof(contextType));
            }

            return new ConnectionSetting { DatabaseEngine = DatabaseEngine.Npgsql, ConnectionString = connection };
        }
    }
}
