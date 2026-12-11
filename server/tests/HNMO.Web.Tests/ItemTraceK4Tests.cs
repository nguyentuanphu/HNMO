// <copyright file="ItemTraceK4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// K4 tests: valuable item classification, origin &amp; movement ledger (potions get origin only),
/// missing-origin scan, and real PostgreSQL <see cref="PostgresItemTraceStore"/> persistence.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4Tests
{
    /// <summary>Resets ItemTraceRegistry before each test.</summary>
    [SetUp]
    public void SetUp() => ItemTraceRegistry.ResetForTests();

    /// <summary>Resets ItemTraceRegistry after each test.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>Verifies valuable vs potion/low-item classification rules.</summary>
    [Test]
    public void IsValuable_ClassifiesValuableVsPotionsAndLowItems()
    {
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 9, false, false, 0, false), Is.True, "+9 item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, true, false, 0, false), Is.True, "Excellent item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, true, 0, false), Is.True, "Ancient item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, false, 1, false), Is.True, "Socket item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(14, 13, 0, false, false, 0, false), Is.True, "Jewel of Bless is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(12, 0, 0, false, false, 0, false), Is.True, "Wings are valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, false, 0, true), Is.True, "Gift/admin item is valuable");

        Assert.That(ItemTraceRegistry.IsValuable(14, 0, 0, false, false, 0, false), Is.False, "Small Healing Potion is not valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 3, false, false, 0, false), Is.False, "+3 normal Kris is not valuable");
    }

    /// <summary>Verifies potions get origin only (no moves) while valuable items keep full timeline and missing-origin scan catches tampered rows.</summary>
    [Test]
    public void OriginAndMoves_PotionsGetOriginOnly_ValuableGetsTimeline_ScanDetectsMissingOrigin()
    {
        var potionSerial = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(
            potionSerial,
            "MonsterDrop",
            "Spider",
            "Lorencia",
            "Spider",
            null,
            null,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            14,
            0,
            0,
            "Apple"));
        ItemTraceRegistry.RecordMove(
            new ItemTraceEvent(Guid.NewGuid(), potionSerial, "Pickup", "acc1", "Hero", null, null, "Lorencia", DateTimeOffset.UtcNow),
            isValuable: false);
        Assert.That(ItemTraceRegistry.GetOrigin(potionSerial), Is.Not.Null);
        Assert.That(ItemTraceRegistry.GetTimeline(potionSerial), Is.Empty);

        var swordSerial = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(
            swordSerial,
            "MonsterDrop",
            "Kundun",
            "Kalima",
            "Illusion of Kundun",
            null,
            null,
            DateTimeOffset.UtcNow.AddMinutes(-4),
            0,
            19,
            9,
            "Divine Sword of Archangel"));
        ItemTraceRegistry.RecordMove(
            new ItemTraceEvent(Guid.NewGuid(), swordSerial, "Pickup", "acc1", "Hero", null, null, "Kalima", DateTimeOffset.UtcNow.AddMinutes(-3)),
            isValuable: true);
        ItemTraceRegistry.RecordMove(
            new ItemTraceEvent(Guid.NewGuid(), swordSerial, "Trade", "acc1", "Hero", "acc2", "Buyer", string.Empty, DateTimeOffset.UtcNow.AddMinutes(-2)),
            isValuable: true);

        var timeline = ItemTraceRegistry.GetTimeline(swordSerial);
        Assert.That(timeline.Select(t => t.EventKind), Is.EqualTo(new[] { "Pickup", "Trade" }));
        Assert.That(ItemTraceRegistry.SearchSerials("Buyer"), Does.Contain(swordSerial));

        var missingSerial = Guid.NewGuid();
        var missing = ItemTraceRegistry.FindItemsWithoutOrigin(
        [
            new MissingOriginItemReport(Guid.NewGuid(), swordSerial, "acc2", "Buyer", "Divine Sword", 9),
            new MissingOriginItemReport(Guid.NewGuid(), missingSerial, "acc3", "Cheater", "Injected Wing", 15),
            new MissingOriginItemReport(Guid.NewGuid(), null, "acc3", "Vault", "Null Serial Item", 13),
        ]);
        Assert.That(missing, Has.Count.EqualTo(2));
        Assert.That(missing.Select(m => m.OwnerCharacter), Is.EquivalentTo(new[] { "Cheater", "Vault" }));
    }

    /// <summary>Verifies <see cref="PostgresItemTraceStore"/> persists origins, timelines, and search queries on real PostgreSQL.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Postgres_ItemTraceStore_PersistsOriginMovesAndSearchAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL K4 item trace test.");
        }

        var dbName = $"hnmo_k4_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(baseConn);
        var dbConn = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={dbName};Command Timeout=120;";
        var maintenance = new NpgsqlConnectionStringBuilder(baseConn) { Database = "postgres" };

        await using (var conn = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            var store = new PostgresItemTraceStore(dbConn);
            var serial = Guid.NewGuid();
            var giftId = Guid.NewGuid();
            store.UpsertOrigin(new ItemOriginRecord(
                serial,
                "GiftBox",
                "VIP Launch",
                null,
                null,
                "owner",
                giftId,
                DateTimeOffset.UtcNow.AddMinutes(-2),
                12,
                36,
                13,
                "Wing of Storm"));
            store.AppendMove(new ItemTraceEvent(
                Guid.NewGuid(),
                serial,
                "Warehouse",
                "acc1",
                "Hero",
                null,
                null,
                "Inventory->Vault",
                DateTimeOffset.UtcNow.AddMinutes(-1)));

            var origin = store.TryGetOrigin(serial);
            Assert.That(origin, Is.Not.Null);
            Assert.That(origin!.SourceKind, Is.EqualTo("GiftBox"));
            Assert.That(origin.AdminUser, Is.EqualTo("owner"));
            Assert.That(origin.GiftId, Is.EqualTo(giftId));

            var moves = store.GetMoves(serial);
            Assert.That(moves, Has.Count.EqualTo(1));
            Assert.That(moves[0].EventKind, Is.EqualTo("Warehouse"));

            var found = store.SearchSerials("Hero");
            Assert.That(found, Does.Contain(serial));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(maintenance.ConnectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE)";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
