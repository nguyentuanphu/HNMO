// <copyright file="ItemTraceK4PostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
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
    /// Real PostgreSQL integration test (T1): seeds &gt;100 gift audit rows across multiple admins, currencies,
    /// delivered vs obligations, and an overflowing row, then verifies <see cref="AdminAuditRepository"/> +
    /// <see cref="WeeklyAdminGiftSummary.BuildReportAsync"/> preserve totals atomically without currency mixing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeeklyAdminGiftSummaryReadsRealPostgresAuditWithCurrencyIsolationAndOverflowSafetyAsync()
    {
        var users = new Mock<IAdminUserRepository>();
        users.Setup(u => u.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var repo = new AdminAuditRepository(users.Object);
        var now = DateTime.UtcNow;

        for (var i = 0; i < 110; i++)
        {
            await repo.AddAsync(new AdminAuditEntry
            {
                Id = Guid.NewGuid(),
                StartedAt = now.AddMinutes(-i - 1),
                CompletedAt = now.AddMinutes(-i - 1),
                PrincipalId = "alice-id",
                PrincipalName = "alice",
                Frontend = "panel",
                Operation = GiftAuditContract.PlayersGiveItem,
                ArgumentsJson = "{\"itemCount\":1}",
                ResultJson = "{}",
                Outcome = "Succeeded",
            }).ConfigureAwait(false);
        }

        await repo.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now.AddMinutes(-2),
            CompletedAt = now.AddMinutes(-2),
            PrincipalId = "bob-id",
            PrincipalName = "bob",
            Frontend = "panel",
            Operation = GiftAuditContract.CashShopGrant,
            ArgumentsJson = "{\"coinCount\":250,\"coinType\":\"WCoinC\"}",
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);
        await repo.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now.AddMinutes(-3),
            CompletedAt = now.AddMinutes(-3),
            PrincipalId = "bob-id",
            PrincipalName = "bob",
            Frontend = "panel",
            Operation = GiftAuditContract.CashShopGrant,
            ArgumentsJson = "{\"coinCount\":80,\"coinType\":\"GoblinPoints\"}",
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);
        await repo.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now.AddMinutes(-4),
            CompletedAt = now.AddMinutes(-4),
            PrincipalId = "bob-id",
            PrincipalName = "bob",
            Frontend = "panel",
            Operation = GiftAuditContract.GiftCodeClaim,
            ArgumentsJson = $"{{\"zen\":{long.MaxValue}}}",
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);
        await repo.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now.AddMinutes(-5),
            CompletedAt = now.AddMinutes(-5),
            PrincipalId = "bob-id",
            PrincipalName = "bob",
            Frontend = "panel",
            Operation = GiftAuditContract.GiftCodeClaim,
            ArgumentsJson = "{\"itemCount\":10,\"coinCount\":5,\"coinType\":\"WCoinC\",\"zen\":1}",
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);

        var report = await WeeklyAdminGiftSummary.BuildReportAsync(repo, now).ConfigureAwait(false);

        Assert.That(report.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Incomplete));
        var alice = report.Delivered.Single(l => l.AdminName == "alice");
        Assert.That((alice.Items, alice.ObservedActions, alice.AcceptedActions), Is.EqualTo((110L, 110, 110)));
        var bob = report.Delivered.Single(l => l.AdminName == "bob");
        Assert.That((bob.Items, bob.CoinsByType["WCoinC"], bob.CoinsByType["GoblinPoints"], bob.Zen), Is.EqualTo((0L, 250L, 80L, long.MaxValue)));
        Assert.That((bob.ObservedActions, bob.AcceptedActions, bob.RejectedActions, bob.UnknownAmounts), Is.EqualTo((4, 3, 1, 1)));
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
        await this.ResetTraceAsync().ConfigureAwait(false);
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

    /// <summary>
    /// Keyset pagination (<c>WHERE i."Id" &gt; @after ORDER BY i."Id"</c>) traverses a table that mixes legacy
    /// byte-order-buggy <see cref="GuidV7"/> IDs (sorting both before and after RFC 9562 IDs) with new RFC 9562
    /// <see cref="GuidV7"/> IDs without leaving any item out.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheScanCoversMixedOldAndNewGuidV7IdsWithoutSkippingAsync()
    {
        await this.ResetTraceAsync().ConfigureAwait(false);
        var rfcBase = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

        // Pre-baseline rows mixing old scrambled GuidV7 (low and high leading bytes) and new RFC 9562 GuidV7.
        await this.InsertItemAsync(Guid.NewGuid(), id: CreateLegacyBuggyGuidV7(0x00)).ConfigureAwait(false);
        await this.InsertItemAsync(Guid.NewGuid(), id: GuidV7.NewGuid(rfcBase)).ConfigureAwait(false);
        await this.InsertItemAsync(Guid.NewGuid(), id: CreateLegacyBuggyGuidV7(0xFF)).ConfigureAwait(false);

        var scanner = new PostgresItemTraceScanner(this._dbConn);
        await scanner.EnsureBaselineAsync(CancellationToken.None).ConfigureAwait(false);

        // Post-baseline missing-origin items with legacy IDs sorting before, interleaved with, and after RFC 9562 IDs.
        var oldBefore = CreateLegacyBuggyGuidV7(0x00);
        var oldInterleaved = CreateLegacyBuggyGuidV7(0x01);
        var newRfc1 = GuidV7.NewGuid(rfcBase.AddSeconds(1));
        var newRfc2 = GuidV7.NewGuid(rfcBase.AddSeconds(2));
        var oldAfter = CreateLegacyBuggyGuidV7(0xFF);
        Assert.That(oldBefore.ToByteArray(bigEndian: true)[0], Is.Zero);
        Assert.That(newRfc1.ToByteArray(bigEndian: true)[0], Is.EqualTo(0x01));
        Assert.That(oldAfter.ToByteArray(bigEndian: true)[0], Is.EqualTo(0xFF));

        var missingItems = new (Guid Id, Guid Serial)[]
        {
            (oldBefore, Guid.NewGuid()),
            (oldInterleaved, Guid.NewGuid()),
            (newRfc1, Guid.NewGuid()),
            (newRfc2, Guid.NewGuid()),
            (oldAfter, Guid.NewGuid()),
        };
        foreach (var (id, serial) in missingItems)
        {
            await this.InsertItemAsync(serial, id: id).ConfigureAwait(false);
        }

        // Tracked post-baseline items and an item without a serial interleaved across old and new IDs.
        var trackedOld = Guid.NewGuid();
        var trackedNew = Guid.NewGuid();
        await this.InsertItemAsync(trackedOld, id: CreateLegacyBuggyGuidV7(0x00)).ConfigureAwait(false);
        await this.InsertItemAsync(trackedNew, id: GuidV7.NewGuid(rfcBase.AddSeconds(3))).ConfigureAwait(false);
        await this.InsertItemAsync(null, id: CreateLegacyBuggyGuidV7(0x80)).ConfigureAwait(false);

        ItemTraceRegistry.Configure(new PostgresItemTraceStore(this._dbConn));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(trackedOld, ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(trackedNew, ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);

        var result = await scanner.ScanAsync(pageSize: 2, maxReported: 100, "Manual", CancellationToken.None).ConfigureAwait(false);

        Assert.That(result.Error, Is.Null);
        Assert.That(result.MissingCount, Is.EqualTo(missingItems.Length));
        Assert.That(result.Missing.Select(m => m.ItemId), Is.EquivalentTo(missingItems.Select(x => x.Id)));
        Assert.That(result.Missing.Select(m => m.Serial), Is.EquivalentTo(missingItems.Select(x => (Guid?)x.Serial)));
        Assert.That(result.ItemsWithoutSerial, Is.EqualTo(1));
        Assert.That(result.PagesRead, Is.GreaterThanOrEqualTo(6), "11 items in pages of 2");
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

    private static Guid CreateLegacyBuggyGuidV7(byte leadingByte)
    {
        // Reproduces the legacy little-endian slice (buffer[2..]) where byte 0 of the UUID comes from bits 16..23
        // of the timestamp and could sort before (0x00), alongside (0x01), or after (0xFF) RFC 9562 2026 IDs.
        var timestamp = 0x019B_0000_0000L | ((long)leadingByte << 16);
        Span<byte> buffer = stackalloc byte[18];
        var uuidAsBytes = buffer[2..];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(buffer, timestamp);
        System.Security.Cryptography.RandomNumberGenerator.Fill(uuidAsBytes[6..]);
        uuidAsBytes[6] &= 0x0F;
        uuidAsBytes[6] |= 0x70;
        return new Guid(uuidAsBytes, true);
    }

    private async Task<Guid> InsertItemAsync(Guid? serial, Guid? storageId = null, Guid? id = null)
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        var columns = new List<(string Name, string Type)>();
        await using (var schema = new NpgsqlCommand(
            """
            SELECT column_name, data_type FROM information_schema.columns
            WHERE table_schema = 'data' AND table_name = 'Item' AND is_nullable = 'NO' AND column_default IS NULL AND column_name <> 'ItemStorageId';
            """,
            conn))
        {
            await using var reader = await schema.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var itemId = id ?? Guid.NewGuid();
        var names = new List<string> { "\"Serial\"", "\"ItemStorageId\"" };
        var values = new List<string> { "@serial", "@storage" };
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
        insert.Parameters.AddWithValue("id", itemId);
        insert.Parameters.Add(new NpgsqlParameter("serial", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)serial ?? DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter("storage", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)storageId ?? DBNull.Value });
        await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
        return itemId;
    }

    /// <summary>
    /// The baseline gives items without a serial one first (an item in a bag; a merchant store template and an item in
    /// no storage keep none), then a PreK4 origin. A K3 gift from before K4 gets its admin, gift id and reason, and so
    /// loads as admin-made.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheBaselineGivesSerialsAndKeepsK3GiftsAsync()
    {
        await this.ResetTraceAsync().ConfigureAwait(false);
        var bag = await this.InsertStorageAsync().ConfigureAwait(false);
        var noSerialInBag = await this.InsertItemAsync(null, bag).ConfigureAwait(false);
        var noStorage = await this.InsertItemAsync(null).ConfigureAwait(false);
        var gift = Guid.NewGuid();
        var giftId = Guid.NewGuid();
        await this.InsertItemAsync(gift, bag).ConfigureAwait(false);
        new PostgresGiftItemStore(this._dbConn).Upsert(new GiftItemTag(gift, IsGift: true, IsBound: true, giftId, "GiftBox", "host-admin", "Launch winner", DateTimeOffset.UtcNow.AddDays(-3)));

        await new PostgresItemTraceScanner(this._dbConn).EnsureBaselineAsync(CancellationToken.None).ConfigureAwait(false);

        var assigned = await this.ScalarAsync<object>($"SELECT \"Serial\" FROM data.\"Item\" WHERE \"Id\" = '{noSerialInBag}'").ConfigureAwait(false);
        Assert.That(assigned, Is.InstanceOf<Guid>(), "the item in the bag got a serial");
        Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM hnmo.item_origin WHERE serial = '{assigned}' AND source_kind = 'PreK4'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync<object>($"SELECT \"Serial\" FROM data.\"Item\" WHERE \"Id\" = '{noStorage}'").ConfigureAwait(false), Is.EqualTo(DBNull.Value), "an item in no storage keeps none");
        var origin = await new PostgresItemTraceStore(this._dbConn).TryGetOriginAsync(gift, CancellationToken.None).ConfigureAwait(false);
        Assert.That(origin!.SourceKind, Is.EqualTo(ItemOriginKinds.PreK4));
        Assert.That(origin.AdminUser, Is.EqualTo("host-admin"));
        Assert.That(origin.GiftId, Is.EqualTo(giftId));
        Assert.That(origin.Reason, Is.EqualTo("Launch winner"));
        Assert.That(await new PostgresItemTraceStore(this._dbConn).GetAdminMadeSerialsAsync(100, CancellationToken.None).ConfigureAwait(false), Does.Contain(gift));
    }

    /// <summary>The baseline has its own lock: it finishes while another process holds the shared bootstrap lock.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheBaselineDoesNotWaitForTheBootstrapLockAsync()
    {
        await this.ResetTraceAsync().ConfigureAwait(false);
        await using var holder = new NpgsqlConnection(this._dbConn);
        await holder.OpenAsync().ConfigureAwait(false);
        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_lock(@key);", holder))
        {
            lockCmd.Parameters.AddWithValue("key", PostgresBootstrap.ComputeAdvisoryLockKey(this._dbConn));
            await lockCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var baseline = new PostgresItemTraceScanner(this._dbConn).EnsureBaselineAsync(CancellationToken.None);
        var finished = await Task.WhenAny(baseline, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false) == baseline;

        await using (var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock_all();", holder))
        {
            await unlockCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await baseline.ConfigureAwait(false);
        Assert.That(finished, Is.True);
    }

    /// <summary>A record with a NUL character is stored without it, together with a good record of the same batch.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ANulCharacterDoesNotFailTheBatchAsync()
    {
        ItemTraceRegistry.Configure(new PostgresItemTraceStore(this._dbConn));
        var good = Guid.NewGuid();
        var nul = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(good, ItemOriginKinds.Quest, "good", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(nul, ItemOriginKinds.Quest, "bad\0name", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x\0y", null, "acc\0", "Hero\0"));
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false), Is.True);

        Assert.That(await ItemTraceRegistry.GetOriginAsync(good).ConfigureAwait(false), Is.Not.Null);
        var stored = await ItemTraceRegistry.GetOriginAsync(nul).ConfigureAwait(false);
        Assert.That(stored?.SourceDetail, Is.EqualTo("badname"));
        Assert.That(ItemTraceRegistry.DroppedCount, Is.Zero);
    }

    /// <summary>
    /// The audit's <c>ReadSucceededSinceAsync</c> on PostgreSQL returns every succeeded row of the operations since the
    /// time, also past one page, and the weekly summary counts claims and balance increases from it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheAuditReadsTheWeekOnPostgresAsync()
    {
        var users = new Mock<HNMO.Persistence.AdminAuth.IAdminUserRepository>();
        users.Setup(u => u.EnsureStorageAsync(It.IsAny<CancellationToken>())).Returns(ValueTask.FromResult(true));
        var audit = new HNMO.Persistence.EntityFramework.AdminAuth.AdminAuditRepository(users.Object);
        var now = DateTime.UtcNow;
        var admin = $"k4-{Guid.NewGuid():N}"[..12];
        for (var i = 0; i < 120; i++)
        {
            await audit.AddAsync(Entry(admin, "gift_box_send", now.AddMinutes(-i), "{\"itemCount\":1}", "{}")).ConfigureAwait(false);
        }

        await audit.AddAsync(Entry(admin, "gift_box_send", now.AddDays(-8), "{\"itemCount\":50}", "{}")).ConfigureAwait(false);
        await audit.AddAsync(Entry(admin, "gift_code_save", now.AddHours(-1), "{\"id\":\"" + admin + "\",\"itemCount\":40}", "{}")).ConfigureAwait(false);
        await audit.AddAsync(Entry(admin, "gift_code_save", now.AddHours(-2), "{\"id\":\"" + admin + "\",\"itemCount\":40}", "{}")).ConfigureAwait(false);
        await audit.AddAsync(HNMO.Web.AdminPanel.Operations.GiftCodeClaimAuditWriter.ToEntry(new GiftCodeClaim("r1:goods", "LAUNCH", admin, null, "acc", "Hero", 2, 0, now.AddHours(-3)))).ConfigureAwait(false);
        await audit.AddAsync(Entry(admin, "cashshop_set_balance", now.AddHours(-4), "{\"coinCount\":9000}", "{\"status\":\"Created\",\"amount\":300}")).ConfigureAwait(false);
        await audit.AddAsync(Entry(admin, "cashshop_set_balance", now.AddHours(-5), "{\"coinCount\":10}", "{\"status\":\"Created\",\"amount\":-500}")).ConfigureAwait(false);

        var read = await audit.ReadSucceededSinceAsync(now.AddDays(-7), ["gift_box_send"]).ConfigureAwait(false);
        Assert.That(read.Count(e => e.PrincipalName == admin), Is.EqualTo(120));

        var report = await HNMO.Web.AdminPanel.Operations.WeeklyAdminGiftSummary.BuildReportAsync(audit, now.AddMinutes(1)).ConfigureAwait(false);
        var delivered = report.Delivered.Single(r => r.AdminName == admin);
        var promised = report.Obligations.Single(r => r.AdminName == admin);
        Assert.That(delivered.Items, Is.EqualTo(2), "the code's claims are delivered");
        Assert.That(delivered.CoinsByType.Values.Sum(), Is.EqualTo(300), "only the increase of a balance change");
        Assert.That(promised.Items, Is.EqualTo(160), "120 Gift Box items sent and the code's latest save (40), not both saves");
    }

    /// <summary>
    /// K4 F1-F3: legacy import commits imported accounts, characters, items, and their <c>hnmo.item_origin</c>
    /// rows in one PostgreSQL transaction (even when the background trace queue is unconfigured/offline), and retrying
    /// the import is idempotent.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyImportPersistsEntitiesAndOriginsAtomicallyInPostgresAsync()
    {
        await this.ResetTraceAsync().ConfigureAwait(false);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-k4-pg-src-{Guid.NewGuid():N}");
        var backupDir = Path.Combine(Path.GetTempPath(), $"hnmo-k4-pg-bak-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(backupDir);
        try
        {
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            using var setupContext = provider.CreateNewContext();
            await EnsureMinimalImportConfigAsync(setupContext).ConfigureAwait(false);

            var login = $"k4_{Guid.NewGuid():N}"[..10];
            var charName = $"Hr_{Guid.NewGuid():N}"[..10];
            var dbReader = CreateImportReader(login, charName, itemCount: 2);
            var options = new HNMO.GameLogic.ServerImporter.LegacyImportOptions
            {
                FolderPath = tempDir,
                MssqlConnectionString = "Server=localhost;Database=LegacySample;",
                ImportDatabaseEntities = true,
            };

            // ItemTraceRegistry has no configured store here (reproducing F2/F3 where the async queue cannot persist).
            using (var importContext = provider.CreateNewContext())
            {
                var loadedConfig = (await importContext.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();
                await HNMO.GameLogic.ServerImporter.LegacyServerImportEngine.ApplyImportAsync(options, importContext, loadedConfig, backupDir, dbReader).ConfigureAwait(false);
            }

            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{login}';").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM data.\"Character\" WHERE \"Name\" = '{charName}';").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM hnmo.item_origin WHERE owner_account = '{login}' AND owner_character = '{charName}';").ConfigureAwait(false), Is.EqualTo(2));

            // Idempotent retry: re-running the same import duplicates neither entities nor origins.
            using (var configContext = provider.CreateNewContext())
            using (var retryContext = provider.CreateNewContext())
            {
                var loadedConfig = (await configContext.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();
                await HNMO.GameLogic.ServerImporter.LegacyServerImportEngine.ApplyImportAsync(options, retryContext, loadedConfig, backupDir, dbReader).ConfigureAwait(false);
            }

            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{login}';").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM hnmo.item_origin WHERE owner_account = '{login}' AND owner_character = '{charName}';").ConfigureAwait(false), Is.EqualTo(2));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }

            if (Directory.Exists(backupDir))
            {
                Directory.Delete(backupDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// K4 F1-F3 negative control: cancellation before commit rolls back both imported entities and origins in PostgreSQL.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyImportCancelledBeforeCommitRollsBackEntitiesAndOriginsInPostgresAsync()
    {
        await this.ResetTraceAsync().ConfigureAwait(false);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-k4-pg-cancel-src-{Guid.NewGuid():N}");
        var backupDir = Path.Combine(Path.GetTempPath(), $"hnmo-k4-pg-cancel-bak-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(backupDir);
        try
        {
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            using var setupContext = provider.CreateNewContext();
            await EnsureMinimalImportConfigAsync(setupContext).ConfigureAwait(false);

            var login = $"kc_{Guid.NewGuid():N}"[..10];
            var charName = $"Cn_{Guid.NewGuid():N}"[..10];
            var dbReader = CreateImportReader(login, charName, itemCount: 2);
            var options = new HNMO.GameLogic.ServerImporter.LegacyImportOptions
            {
                FolderPath = tempDir,
                MssqlConnectionString = "Server=localhost;Database=LegacySample;",
                ImportDatabaseEntities = true,
            };

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            using (var importContext = provider.CreateNewContext())
            {
                var loadedConfig = (await importContext.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();
                Assert.CatchAsync<OperationCanceledException>(async () =>
                    await HNMO.GameLogic.ServerImporter.LegacyServerImportEngine.ApplyImportAsync(options, importContext, loadedConfig, backupDir, dbReader, cts.Token).ConfigureAwait(false));
            }

            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{login}';").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync<long>($"SELECT count(*) FROM hnmo.item_origin WHERE owner_account = '{login}';").ConfigureAwait(false), Is.Zero);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }

            if (Directory.Exists(backupDir))
            {
                Directory.Delete(backupDir, recursive: true);
            }
        }
    }

    private static async Task EnsureMinimalImportConfigAsync(IContext context)
    {
        if ((await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Any())
        {
            return;
        }

        var config = context.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
        foreach (var stat in new[]
        {
            HNMO.GameLogic.Attributes.Stats.Level,
            HNMO.GameLogic.Attributes.Stats.BaseStrength,
            HNMO.GameLogic.Attributes.Stats.BaseAgility,
            HNMO.GameLogic.Attributes.Stats.BaseVitality,
            HNMO.GameLogic.Attributes.Stats.BaseEnergy,
            HNMO.GameLogic.Attributes.Stats.BaseLeadership,
        })
        {
            var def = context.CreateNew<HNMO.AttributeSystem.AttributeDefinition>();
            def.Id = stat.Id;
            def.Designation = stat.Designation;
            config.Attributes.Add(def);
        }

        var map0 = context.CreateNew<HNMO.DataModel.Configuration.GameMapDefinition>();
        map0.Number = 0;
        map0.Name = new HNMO.Interfaces.LocalizedString("Lorencia");
        map0.IsActive = true;
        config.Maps.Add(map0);

        var dk = context.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
        dk.Number = 16;
        dk.Name = new HNMO.Interfaces.LocalizedString("Dark Knight");
        dk.HomeMap = map0;
        dk.IsActive = true;
        dk.CanGetCreated = true;
        config.CharacterClasses.Add(dk);

        var sword = context.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        sword.Group = 0;
        sword.Number = 1;
        sword.Name = new HNMO.Interfaces.LocalizedString("Short Sword");
        sword.Width = 1;
        sword.Height = 3;
        sword.Durability = 22;
        sword.DropLevel = 1;
        config.Items.Add(sword);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private static StubLegacyDbReader CreateImportReader(string login, string charName, int itemCount)
    {
        var blob = new byte[itemCount * 16];
        for (var i = 0; i < itemCount; i++)
        {
            blob[i * 16] = 1;
            blob[(i * 16) + 2] = 22;
        }

        return new StubLegacyDbReader(new HNMO.GameLogic.ServerImporter.LegacyDatabaseSnapshot
        {
            Accounts = [new HNMO.GameLogic.ServerImporter.LegacyAccountRow { LoginName = login, Email = $"{login}@example.com" }],
            Characters =
            [
                new HNMO.GameLogic.ServerImporter.LegacyCharacterRow
                {
                    AccountId = login,
                    Name = charName,
                    ClassNumber = 16,
                    Level = 10,
                    MapNumber = 0,
                    InventoryBlob = blob,
                },
            ],
        });
    }

    private sealed class StubLegacyDbReader(HNMO.GameLogic.ServerImporter.LegacyDatabaseSnapshot snapshot) : HNMO.GameLogic.ServerImporter.ILegacyDatabaseReader
    {
        public Task<HNMO.GameLogic.ServerImporter.LegacyDatabaseSnapshot> ReadAsync(string connectionString, CancellationToken cancellationToken = default)
            => Task.FromResult(snapshot);
    }

    private static HNMO.Persistence.AdminAuth.AdminAuditEntry Entry(string admin, string operation, DateTime started, string arguments, string result) => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = started,
        CompletedAt = started,
        PrincipalId = admin,
        PrincipalName = admin,
        Frontend = "panel",
        Operation = operation,
        ArgumentsJson = arguments,
        ResultJson = result,
        Outcome = "Succeeded",
    };

    private async Task ResetTraceAsync()
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.item_trace_meta; DELETE FROM hnmo.item_trace_event; DELETE FROM hnmo.item_origin; DELETE FROM data.\"Item\";", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<Guid> InsertStorageAsync()
    {
        await using var conn = new NpgsqlConnection(this._dbConn);
        await conn.OpenAsync().ConfigureAwait(false);
        var columns = new List<(string Name, string Type)>();
        await using (var schema = new NpgsqlCommand(
            """
            SELECT column_name, data_type FROM information_schema.columns
            WHERE table_schema = 'data' AND table_name = 'ItemStorage' AND is_nullable = 'NO' AND column_default IS NULL;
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
        var names = columns.Select(c => $"\"{c.Name}\"").ToList();
        var values = columns.Select(c => c.Name == "Id" ? "@id" : c.Type switch
        {
            "uuid" => "gen_random_uuid()",
            "boolean" => "false",
            "text" or "character varying" => "''",
            _ => "0",
        }).ToList();
        await using var insert = new NpgsqlCommand($"INSERT INTO data.\"ItemStorage\" ({string.Join(", ", names)}) VALUES ({string.Join(", ", values)});", conn);
        insert.Parameters.AddWithValue("id", id);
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
