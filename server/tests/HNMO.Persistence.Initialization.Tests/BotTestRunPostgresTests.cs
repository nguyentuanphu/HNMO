// <copyright file="BotTestRunPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// A test run next to a real database: every row of every table and every file of the save folder is the same before and after
/// it. Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server to run it.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class BotTestRunPostgresTests
{
    private readonly string _databaseName = "hnmo_bot_test_run_" + Guid.NewGuid().ToString("N");
    private string _connection = string.Empty;
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates the database with the data of Season 6.3 and the test accounts.</summary>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL test of the bot test run.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        this._connection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(this._connection));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new VersionSeasonSix.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        BotTestRun.EndsOnLoad = false;
    }

    /// <summary>Drops the database.</summary>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        BotTestRun.EndsOnLoad = true;
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>The bots hunt, get items and may die, and the database and the save folder don't change by one byte.</summary>
    /// <param name="isBigRun">Whether bots of every class try every part of the game, with trades, quests and events.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ARunChangesNoRowAndNoFileAsync(bool isBigRun)
    {
        ItemTraceRegistry.ResetForTests();
        using var context = this._contextProvider.CreateNewContext();
        var original = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var rows = await this.DescribeDatabaseAsync().ConfigureAwait(false);
        var files = BotTestRunTest.DescribeSaveFolder();
        Assert.That(rows, Has.Count.GreaterThan(50));

        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 50);
        var settings = isBigRun
            ? new BotTestSettings([.. BotTestSettings.GetClasses(copy).Select(c => c.Number)], 2, 220, null, TimeSpan.FromMinutes(2), BotTestParts.All)
            : new BotTestSettings(4, 60, null, TimeSpan.FromMinutes(1));
        await using var run = await BotTestRun.StartAsync(world, settings).ConfigureAwait(false);
        while (run.IsRunning)
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        TestContext.Out.WriteLine(string.Join(Environment.NewLine, [.. run.Bots.Select(bot => bot.Latest), .. run.Parts, .. run.Problems.Select(problem => problem.Text)]));
        Assert.That(run.End, Is.EqualTo(BotTestEnd.TimeOver));
        Assert.That(run.Bots.Max(bot => bot.Latest?.Monsters), Is.GreaterThan(4));
        Assert.That(run.Bots.Max(bot => bot.Latest?.NewItems), Is.GreaterThan(0));
        if (isBigRun)
        {
            Assert.That(run.Parts.Single(part => part.Part == BotTestParts.Trade).Worked, Is.GreaterThan(0));
            Assert.That(run.Parts.Single(part => part.Part == BotTestParts.Quests).Worked, Is.GreaterThan(0));
        }

        Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
        Assert.That(ItemTraceRegistry.EnqueuedCount, Is.Zero, "no item of the run in the register of the items");
        Assert.That(context.HasChanges, Is.False, "the server's own settings stay as they are");
        Assert.That(await this.DescribeDatabaseAsync().ConfigureAwait(false), Is.EqualTo(rows));
        Assert.That(BotTestRunTest.DescribeSaveFolder(), Is.EqualTo(files));
    }

    private async Task<IReadOnlyList<string>> DescribeDatabaseAsync()
    {
        await using var connection = new NpgsqlConnection(this._connection);
        await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var tables = new List<string>();
        await using (var command = new NpgsqlCommand("select format('%I.%I', schemaname, tablename) from pg_tables where schemaname not in ('pg_catalog', 'information_schema') order by 1", connection))
        await using (var reader = await command.ExecuteReaderAsync().ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var result = new List<string>();
        foreach (var table in tables)
        {
            await using var command = new NpgsqlCommand($"select count(*) || ' ' || coalesce(md5(string_agg(md5(t::text), '' order by md5(t::text))), '') from {table} t", connection);
            result.Add($"{table} {await command.ExecuteScalarAsync().ConfigureAwait(false)}");
        }

        return result;
    }

    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
