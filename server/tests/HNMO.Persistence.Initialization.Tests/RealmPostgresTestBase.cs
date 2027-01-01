// <copyright file="RealmPostgresTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Runs seasons as processes of their own (HNMO.RealmProbe), with the classes of the server, on one shared database.
/// Each test gets new databases, which are copies of one with the initial data of Season 6.3 and are dropped afterwards.
/// <para>
/// Only the network and the maps are missing: the players have no connection and stand nowhere. Logins skip the password,
/// but copy the shared account as the login does.
/// </para>
/// Needs a disposable PostgreSQL server which allows prepared transactions (64, as the launcher sets it) in
/// <c>HNMO_TEST_POSTGRES</c>, with a superuser. Nothing else may use prepared transactions there meanwhile.
/// </summary>
internal abstract class RealmPostgresTestBase
{
    /// <summary>The coins of an account at the start.</summary>
    protected const int StartCoins = 2000;

    /// <summary>The price of everything in the cash shop.</summary>
    protected const int Price = 10;

    /// <summary>An account which has only coins for one purchase, and gets none.</summary>
    protected const string PoorLogin = "test7";

    /// <summary>The coins of <see cref="PoorLogin"/>.</summary>
    protected const int PoorCoins = 15;

    /// <summary>Reads the items which are in a storage.</summary>
    protected const string Items = """SELECT "Id"::text FROM data."Item" WHERE "ItemStorageId" IS NOT NULL""";

    /// <summary>The accounts, which are the same in each season.</summary>
    protected static readonly string[] Logins = [.. Enumerable.Range(0, 8).Select(i => $"test{i}")];

    private readonly string _prefix = "hnmo_at_once_" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hnmo-at-once-" + Guid.NewGuid().ToString("N"));
    private string? _server;
    private CancellationTokenSource _timeout = null!;
    private int _run;

    private string Template => this._prefix + "_template";

    /// <summary>Gets the seasons which were started in the test.</summary>
    protected List<RealmProcess> RunningSeasons { get; } = [];

    /// <summary>Gets the time limit of the test.</summary>
    protected CancellationToken Timeout => this._timeout.Token;

    /// <summary>Gets the name of the shared database.</summary>
    protected string Shared => $"{this._prefix}_{this._run}";

    /// <summary>Creates the database which all others are copies of.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateTemplateAsync()
    {
        var server = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of several seasons at once.");
        }

        this._server = server;
        this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        Directory.CreateDirectory(this._folder);
        var connection = this.ConnectionString(this.Template);
        await PostgresBootstrap.CreateDatabaseAsync(connection, CancellationToken.None).ConfigureAwait(false);
        await HostDataUpgradePostgresTests.MigrateAsync(connection, null, CancellationToken.None).ConfigureAwait(false);
        await PostgresBootstrap.EnsureSharedSchemaAsync(connection).ConfigureAwait(false);
        if (!JsonConverterRegistry.Converters.OfType<HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        }

        using (ConnectionConfigurator.UseTemporarily(new HostDataUpgradePostgresTests.OneDatabaseSettingProvider(connection)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        }

        await this.ExecuteAsync(
            this.Template,
            $"""
            UPDATE data."Account" SET "WCoinC" = CASE "LoginName" WHEN '{PoorLogin}' THEN {PoorCoins} ELSE {StartCoins} END, "WCoinP" = 3, "GoblinPoints" = 4;
            UPDATE data."ItemStorage" SET "Money" = 1000000;
            UPDATE config."CashShopProduct" SET "Price" = {Price};
            UPDATE config."CashShopPackage" SET "CoinType" = {(int)HNMO.DataModel.Configuration.CashShopCoinType.WCoinC};
            """).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
    }

    /// <summary>Drops the databases and files.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropAsync()
    {
        if (this._server is not null)
        {
            this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{this.Template}\" WITH (FORCE)").ConfigureAwait(false);
            Directory.Delete(this._folder, recursive: true);
        }
    }

    /// <summary>Creates a new shared database and starts the time limit.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task CreateSharedAsync()
    {
        this._timeout = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        this._run++;
        await this.CopyTemplateAsync(this.Shared).ConfigureAwait(false);
    }

    /// <summary>Ends the seasons and drops their databases.</summary>
    /// <returns>A task.</returns>
    [TearDown]
    public async Task EndAsync()
    {
        this._timeout.Dispose();
        this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        foreach (var season in this.RunningSeasons)
        {
            season.Dispose();
        }

        foreach (var gid in await this.ReadAsync(this.Shared, "SELECT gid FROM pg_prepared_xacts WHERE database = current_database()").ConfigureAwait(false))
        {
            await this.ExecuteAsync(this.Shared, $"ROLLBACK PREPARED '{gid}'").ConfigureAwait(false);
        }

        foreach (var database in this.RunningSeasons.Select(season => season.Database).Append(this.Shared).Distinct())
        {
            await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)").ConfigureAwait(false);
        }

        this.RunningSeasons.Clear();
        this._timeout.Dispose();
    }

    /// <summary>Whether the coins were saved, or the name of the exception.</summary>
    /// <param name="answer">The answer of the season.</param>
    /// <returns>The text.</returns>
    protected static string Saved(JsonElement answer) => answer.GetProperty("saved").GetString()!;

    /// <summary>Compares the shared coins with the start, the receipts of all seasons and the grants which are marked as paid.</summary>
    /// <param name="earnedWithoutReceipt">What a season in the shared database added itself, which writes no receipts for it.</param>
    protected async Task<IReadOnlyList<string>> FindCoinProblemsAsync(IReadOnlyDictionary<string, int>? earnedWithoutReceipt = null)
    {
        var changes = await this.ReadChangesAsync().ConfigureAwait(false);
        var problems = new List<string>();
        foreach (var line in await this.ReadAsync(this.Shared, """
            SELECT a."LoginName" || ' ' || a."WCoinC" || ' ' || (SELECT coalesce(sum(g."Amount"), 0) FROM data."CashShopCoinGrant" g WHERE g."AccountId" = a."Id" AND g."AppliedAt" IS NOT NULL) || ' ' || a."WCoinP" || '/' || a."GoblinPoints"
            FROM data."Account" a WHERE a."LoginName" ~ '^test[0-7]$'
            """).ConfigureAwait(false))
        {
            var words = line.Split(' ');
            var expected = (words[0] == PoorLogin ? PoorCoins : StartCoins) + changes.GetValueOrDefault(words[0]) + (earnedWithoutReceipt?.GetValueOrDefault(words[0]) ?? 0) + int.Parse(words[2], CultureInfo.InvariantCulture);
            if (words[1] != expected.ToString(CultureInfo.InvariantCulture) || words[3] != "3/4")
            {
                problems.Add($"{words[0]}: {words[1]} coins instead of {expected}, others {words[3]}");
            }
        }

        return problems;
    }

    /// <summary>Reads the coin changes of each account from the receipts of all seasons.</summary>
    protected async Task<IReadOnlyDictionary<string, int>> ReadChangesAsync()
    {
        var changes = new Dictionary<string, int>();
        foreach (var database in this.RunningSeasons.Select(season => season.Database).Distinct())
        {
            foreach (var line in await this.ReadAsync(database, """SELECT d ->> 'loginName' || ' ' || sum((d #>> '{delta,c}')::int) FROM (SELECT "Detail"::jsonb d FROM data."AssetOperation" WHERE "Kind" = 'shared-coin-sync') o GROUP BY d ->> 'loginName'""").ConfigureAwait(false))
            {
                var words = line.Split(' ');
                changes[words[0]] = changes.GetValueOrDefault(words[0]) + int.Parse(words[1], CultureInfo.InvariantCulture);
            }
        }

        return changes;
    }

    /// <summary>Looks for prepared and open transactions and deadlocks in the databases of the test; a transaction which only ends is waited for.</summary>
    protected async Task<IReadOnlyList<string>> FindLeftoversAsync()
    {
        var sql = $"""
            SELECT 'prepared: ' || gid FROM pg_prepared_xacts WHERE database LIKE '{this._prefix}%'
            UNION ALL SELECT 'idle in transaction: ' || query FROM pg_stat_activity WHERE datname LIKE '{this._prefix}%' AND state LIKE 'idle in transaction%'
            UNION ALL SELECT 'deadlocks: ' || datname || ' ' || deadlocks FROM pg_stat_database WHERE datname LIKE '{this._prefix}%' AND deadlocks > 0
            """;
        var found = await this.ReadAsync("postgres", sql).ConfigureAwait(false);
        for (var i = 0; i < 20 && found.Count > 0; i++)
        {
            await Task.Delay(100, this.Timeout).ConfigureAwait(false);
            found = await this.ReadAsync("postgres", sql).ConfigureAwait(false);
        }

        return found;
    }

    /// <summary>Reads the shared coins of an account.</summary>
    /// <param name="login">The login name.</param>
    /// <returns>The coins.</returns>
    protected async Task<int> CoinsAsync(string login)
        => int.Parse((await this.ReadAsync(this.Shared, $"""SELECT "WCoinC"::text FROM data."Account" WHERE "LoginName" = '{login}'""").ConfigureAwait(false)).Single(), CultureInfo.InvariantCulture);

    /// <summary>Starts a season; one which was started before in this test keeps its database.</summary>
    protected async Task<RealmProcess> StartAsync(string name, params (string Name, string Value)[] settings)
    {
        var database = name == "s6-shared" ? this.Shared : $"{this.Shared}_{name}";
        bool isNew;
        lock (this.RunningSeasons)
        {
            isNew = database != this.Shared && this.RunningSeasons.All(season => season.Database != database);
        }

        if (isNew)
        {
            await this.CopyTemplateAsync(database).ConfigureAwait(false);
        }

        var environment = new Dictionary<string, string>
        {
            ["HNMO_PROBE_NO_COINS"] = PoorLogin,
            ["HNMO_PROBE_DATABASE"] = new NpgsqlConnectionStringBuilder(this._server) { Database = database, ApplicationName = name }.ConnectionString,
            ["HNMO_SHARED_DB_NAME"] = this.Shared,
            ["HNMO_SEASON"] = name switch { "s6-shared" => "s6", "realm4" => "s9", _ => name },
            ["HNMO_DEVELOPER_HUB"] = "off",
            ["HNMO_DB_PROGRAM_COUNT"] = "4",
        };
        if (name == "s6")
        {
            environment["HNMO_SPLIT_S6_DB"] = "1";
        }

        if (name == "realm4")
        {
            environment["HNMO_REALM_ID"] = name;
        }

        foreach (var (key, value) in settings)
        {
            environment[key] = value;
        }

        var season = new RealmProcess(name, database, environment, Directory.CreateDirectory(Path.Combine(this._folder, database)).FullName);
        lock (this.RunningSeasons)
        {
            this.RunningSeasons.Add(season);
        }

        await season.WaitForStartAsync(this.Timeout).ConfigureAwait(false);
        return season;
    }

    private Task CopyTemplateAsync(string database) => this.ExecuteAsync("postgres", $"CREATE DATABASE \"{database}\" TEMPLATE \"{this.Template}\"");

    protected string ConnectionString(string database) => new NpgsqlConnectionStringBuilder(this._server) { Database = database, Pooling = false }.ConnectionString;

    protected async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database));
        await connection.OpenAsync(this.Timeout).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 100 };
        await command.ExecuteNonQueryAsync(this.Timeout).ConfigureAwait(false);
    }

    protected async Task<IReadOnlyList<string>> ReadAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database));
        await connection.OpenAsync(this.Timeout).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(this.Timeout).ConfigureAwait(false);
        var lines = new List<string>();
        while (await reader.ReadAsync(this.Timeout).ConfigureAwait(false))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }
}
