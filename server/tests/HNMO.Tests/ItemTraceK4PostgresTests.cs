// <copyright file="ItemTraceK4PostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// K4 item trace on a real PostgreSQL database (set <c>HNMO_TEST_POSTGRES</c>): the startup step creates the tables,
/// the background writer stores origins and moves, search finds items that never moved, the daily scan pages through
/// the items and skips those from before K4, and a database that can't be reached never blocks a caller.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4PostgresTests
{
    private string _baseConn = string.Empty;
    private string _dbName = string.Empty;
    private string _dbConn = string.Empty;
    private IDisposable? _connection;

    /// <summary>Creates a database and runs the startup step (EF migrations and the shared schema) on it.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the K4 item trace PostgreSQL tests.");
        }

        this._dbName = $"hnmo_k4_{Guid.NewGuid():N}"[..24];
        await this.ExecMaintenanceAsync($"CREATE DATABASE \"{this._dbName}\"").ConfigureAwait(false);
        this._dbConn = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = this._dbName }.ConnectionString;
        this._connection = ConnectionConfigurator.UseTemporarily(new OneDatabase(this._dbConn));
        await new PersistenceContextProvider(new NullLoggerFactory(), null).ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
    }

    /// <summary>Drops the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        ItemTraceRegistry.ResetForTests();
        ItemTraceScan.Configure(null);
        this._connection?.Dispose();
        NpgsqlConnection.ClearAllPools();
        if (this._dbName.Length > 0 && this._baseConn.Length > 0)
        {
            await this.ExecMaintenanceAsync($"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>Starts every test with an empty registry and fast retries.</summary>
    [SetUp]
    public void SetUp()
    {
        ItemTraceRegistry.ResetForTests();
        ItemTraceRegistry.RetryDelays = [TimeSpan.FromMilliseconds(1)];
    }

    /// <summary>The K4 tables exist after the startup step, before any game call wrote to them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheStartupStepCreatesTheTablesAsync()
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'hnmo' AND table_name IN ('item_origin', 'item_trace_event', 'item_trace_meta');", conn);
        Assert.That(Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false)), Is.EqualTo(3));
    }

    /// <summary>
    /// The background writer stores origins (the first per serial wins) and moves; search finds an item by its first
    /// owner although it never moved, and by an account it passed through.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OriginsMovesAndSearchAreStoredAsync()
    {
        ItemTraceRegistry.Configure(new PostgresItemTraceStore(this._dbConn));
        var gift = Guid.NewGuid();
        var giftId = Guid.NewGuid();
        var unmoved = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(gift, ItemOriginKinds.GiftBox, "GiftBox", null, null, "host", giftId, now.AddMinutes(-3), 12, 36, 13, "Wing of Storm", "Launch event winner", "acc1", "Hero"));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(gift, ItemOriginKinds.MonsterDrop, "late duplicate", null, null, null, null, now, 0, 0, 0, "x"));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(unmoved, ItemOriginKinds.Shop, "Potion Girl", null, null, null, null, now, 14, 3, 0, "Large Healing Potion", null, "acc9", "Quiet"));
        ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), gift, ItemMoveKinds.Warehouse, "acc1", "Hero", null, null, "Inventory->Vault", now.AddMinutes(-2)), isValuable: true);
        ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), gift, ItemMoveKinds.Trade, "acc1", "Hero", "acc2", "Buyer", string.Empty, now.AddMinutes(-1)), isValuable: true);
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false), Is.True);
        Assert.That(ItemTraceRegistry.DroppedCount, Is.Zero);

        var origin = await ItemTraceRegistry.GetOriginAsync(gift).ConfigureAwait(false);
        Assert.That(origin!.SourceKind, Is.EqualTo(ItemOriginKinds.GiftBox), "the first origin wins");
        Assert.That(origin.AdminUser, Is.EqualTo("host"));
        Assert.That(origin.GiftId, Is.EqualTo(giftId));
        Assert.That(origin.Reason, Is.EqualTo("Launch event winner"));
        Assert.That(origin.OwnerCharacter, Is.EqualTo("Hero"));
        var moves = await ItemTraceRegistry.GetTimelineAsync(gift).ConfigureAwait(false);
        Assert.That(moves.Select(m => m.EventKind), Is.EqualTo(new[] { ItemMoveKinds.Warehouse, ItemMoveKinds.Trade }));
        Assert.That(await ItemTraceRegistry.SearchSerialsAsync("quiet").ConfigureAwait(false), Is.EqualTo(new[] { unmoved }), "an item that never moved is found by its first owner");
        Assert.That(await ItemTraceRegistry.SearchSerialsAsync("buyer").ConfigureAwait(false), Is.EqualTo(new[] { gift }));
        Assert.That(await ItemTraceRegistry.SearchSerialsAsync("nobody").ConfigureAwait(false), Is.Empty);
        Assert.That(await new PostgresItemTraceStore(this._dbConn).GetAdminMadeSerialsAsync(10, CancellationToken.None).ConfigureAwait(false), Does.Contain(gift).And.Not.Contain(unmoved));
    }

    /// <summary>
    /// The scan: items that existed when tracking started are not reported, a new item without an origin is, an item
    /// with an origin isn't, items without a serial are only counted, and the items are read page by page.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheScanReportsOnlyNewItemsWithoutAnOriginAsync()
    {
        var old1 = await this.InsertItemAsync(Guid.NewGuid()).ConfigureAwait(false);
        await this.InsertItemAsync(Guid.NewGuid()).ConfigureAwait(false);
        await this.InsertItemAsync(null).ConfigureAwait(false);
        var scanner = new PostgresItemTraceScanner(this._dbConn);
        var baseline = await scanner.EnsureBaselineAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(await scanner.EnsureBaselineAsync(CancellationToken.None).ConfigureAwait(false), Is.EqualTo(baseline).Within(TimeSpan.FromMilliseconds(1)), "the baseline is written once");

        var injected = Guid.NewGuid();
        var injectedId = await this.InsertItemAsync(injected).ConfigureAwait(false);
        var tracked = Guid.NewGuid();
        await this.InsertItemAsync(tracked).ConfigureAwait(false);
        ItemTraceRegistry.Configure(new PostgresItemTraceStore(this._dbConn));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(tracked, ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);

        var result = await scanner.ScanAsync(2, 100, "Manual", CancellationToken.None).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
        Assert.That(result.Missing.Select(m => m.Serial), Is.EqualTo(new Guid?[] { injected }));
        Assert.That(result.Missing.Single().ItemId, Is.EqualTo(injectedId));
        Assert.That(result.MissingCount, Is.EqualTo(1));
        Assert.That(result.ItemsWithoutSerial, Is.EqualTo(1));
        Assert.That(result.PagesRead, Is.GreaterThanOrEqualTo(3), "5 items in pages of 2");
        Assert.That(result.BaselineUtc, Is.EqualTo(baseline).Within(TimeSpan.FromMilliseconds(1)));
        Assert.That(old1, Is.Not.EqualTo(injectedId));
    }

    /// <summary>A database that can't be reached never blocks or throws into the caller; the records are dropped and counted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnreachableDatabaseIsCountedNotThrownAsync()
    {
        var down = new NpgsqlConnectionStringBuilder(this._dbConn) { Port = 1, Timeout = 1 }.ConnectionString;
        ItemTraceRegistry.Configure(new PostgresItemTraceStore(down));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        stopwatch.Stop();

        Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(500));
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false), Is.True);
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1));
        Assert.That(ItemTraceRegistry.FailedAttemptCount, Is.EqualTo(2));
    }

    private async Task<Guid> InsertItemAsync(Guid? serial)
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        var columns = new List<(string Name, string Type)>();
        await using (var schema = new NpgsqlCommand(
            """
            SELECT column_name, data_type FROM information_schema.columns
            WHERE table_schema = 'data' AND table_name = 'Item' AND is_nullable = 'NO' AND column_default IS NULL;
            """,
            conn))
        {
            await using var reader = await schema.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var id = Guid.NewGuid();
        var names = new List<string> { "\"Serial\"" };
        var values = new List<string> { "@serial" };
        foreach (var (name, type) in columns.Where(c => c.Name != "Serial"))
        {
            names.Add($"\"{name}\"");
            values.Add(name == "Id" ? "@id" : type switch
            {
                "uuid" => "gen_random_uuid()",
                "boolean" => "false",
                "text" or "character varying" => "''",
                "bytea" => "''::bytea",
                _ => "0",
            });
        }

        await using var insert = new NpgsqlCommand($"INSERT INTO data.\"Item\" ({string.Join(", ", names)}) VALUES ({string.Join(", ", values)});", conn);
        insert.Parameters.AddWithValue("id", id);
        insert.Parameters.Add(new NpgsqlParameter("serial", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)serial ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
        return id;
    }

    private async Task ExecMaintenanceAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._baseConn) { Database = "postgres" }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed class OneDatabase(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
