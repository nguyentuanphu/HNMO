// <copyright file="ActivityLogTrackerPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Real PostgreSQL integration tests exercising <see cref="PostgresHnmoPlayerStateRowBackend"/> SQL
/// <c>WHERE</c> + <c>LIMIT</c> filtering for item history, recent tracker, and PvP feeds
/// (requires <c>HNMO_TEST_POSTGRES</c> pointing to a disposable PostgreSQL instance).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ActivityLogTrackerPostgresTests
{
    private string _baseConn = string.Empty;
    private string _dbName = string.Empty;
    private string _dbConn = string.Empty;
    private string _storeKey = string.Empty;
    private PostgresHnmoPlayerStateRowBackend _backend = null!;

    /// <summary>Creates a disposable database and ensures the <c>hnmo.player_feature_state</c> schema exists.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn) || this._baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run the real-PG tracker SQL filter tests.");
        }

        this._dbName = $"hnmo_actpg_{Guid.NewGuid():N}"[..24];
        await this.ExecMaintenanceAsync($"CREATE DATABASE \"{this._dbName}\"").ConfigureAwait(false);
        this._dbConn = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = this._dbName }.ConnectionString;
        this._backend = new PostgresHnmoPlayerStateRowBackend(this._dbConn);
        this._backend.EnsureSchema();
    }

    /// <summary>Drops the disposable database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        NpgsqlConnection.ClearAllPools();
        if (this._dbName.Length > 0 && this._baseConn.Length > 0 && this._baseConn != "1")
        {
            await this.ExecMaintenanceAsync($"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>Binds a fresh activity log store key to the emptied real PostgreSQL backend before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        this._storeKey = Path.Combine(Path.GetTempPath(), $"actlog-pg-{Guid.NewGuid():N}.jsonl");
        var resolved = HnmoStateStore.ResolveStateFilePath(this._storeKey)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(resolved, this._backend);

        using var conn = new NpgsqlConnection(this._dbConn);
        conn.Open();
        using var cmd = new NpgsqlCommand("DELETE FROM hnmo.player_feature_state", conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Resets static caches after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
    }

    /// <summary>
    /// Nit #1 + Nit #2: Verifies real PostgreSQL SQL <c>WHERE</c> excludes bots (both <c>isBot</c> flag and legacy
    /// <c>excludedKeys</c>), non-public kinds, and blank-account rows BEFORE applying <c>LIMIT</c> on
    /// <see cref="PostgresHnmoPlayerStateRowBackend"/> (<c>LoadActivityItemPage</c>) / <see cref="ActivityLogStore.QueryItemHistory"/>,
    /// returning a full page of <c>K &lt;= N</c> real player rows while preserving admin audit visibility.
    /// </summary>
    [Test]
    public void ItemHistory_FiltersBotsNonPublicAndBlankAccountsBeforeSqlLimit()
    {
        var store = ActivityLogStore.Open(this._storeKey);
        var sharedSerial = Guid.NewGuid();
        var sharedToken = sharedSerial.ToString("N");
        var baseUtc = new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);

        // N = 8 older real player public events sharing the serial.
        for (var i = 0; i < 8; i++)
        {
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddSeconds(i * 10),
                Kind = i % 2 == 0 ? ActivityKind.Loot : ActivityKind.Pickup,
                Account = "pg_human",
                Character = $"PgHero{i}",
                ItemSummary = "Dragon Blade",
                ItemSerials = sharedToken,
                IsBot = false,
            });
        }

        // M = 12 newer bot events sharing the serial (mix of flagged IsBot = true and legacy unmarked bot keys).
        for (var i = 0; i < 12; i++)
        {
            var isLegacy = i >= 8;
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(5).AddSeconds(i * 10),
                Kind = ActivityKind.Loot,
                Account = isLegacy ? "pg_bot_legacy" : "pg_bot_flag",
                Character = isLegacy ? "PgBotLegacy" : "PgBotFlag",
                ItemSummary = "Dragon Blade",
                ItemSerials = sharedToken,
                IsBot = !isLegacy,
            });
        }

        // 6 newer non-public Administration events + 6 newer blank-account Drop events sharing the same serial.
        for (var i = 0; i < 6; i++)
        {
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(10).AddSeconds(i * 10),
                Kind = ActivityKind.Administration,
                Account = "pg_gm",
                Character = "PgGM",
                ItemSummary = "Dragon Blade",
                ItemSerials = sharedToken,
                IsBot = false,
            });
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(15).AddSeconds(i * 10),
                Kind = ActivityKind.Drop,
                Account = string.Empty,
                Character = string.Empty,
                ItemSummary = "Dragon Blade",
                ItemSerials = sharedToken,
                IsBot = false,
            });
        }

        HashSet<string> botKeys = new(StringComparer.OrdinalIgnoreCase) { "pg_bot_legacy", "PgBotLegacy" };
        HashSet<ActivityKind> publicKinds =
        [
            ActivityKind.Trade,
            ActivityKind.Drop,
            ActivityKind.Pickup,
            ActivityKind.ChaosMix,
            ActivityKind.NpcBuy,
            ActivityKind.NpcSell,
            ActivityKind.PersonalStore,
            ActivityKind.ItemMarket,
            ActivityKind.Loot,
            ActivityKind.Upgrade,
            ActivityKind.Consume,
            ActivityKind.Grant,
        ];

        // Clear wrapper cache so QueryItemHistory reads from PostgreSQL through IHnmoPlayerStateRowQueryBackend.
        ActivityLogStore.ResetForTests();
        var reopened = ActivityLogStore.Open(this._storeKey);

        const int pageSize = 5; // K = 5 <= N = 8
        var from = baseUtc.AddHours(-1);
        var publicPage = reopened.QueryItemHistory(
            sharedSerial,
            from,
            pageSize,
            excludeBots: true,
            excludedAccounts: botKeys,
            allowedKinds: publicKinds,
            requireAccount: true);

        Assert.That(publicPage.Select(e => e.Character).ToArray(), Is.EqualTo(new[]
        {
            "PgHero7",
            "PgHero6",
            "PgHero5",
            "PgHero4",
            "PgHero3",
        }), "PostgreSQL item history SQL WHERE must exclude bots, non-public kinds, and blank accounts BEFORE LIMIT.");

        // Admin audit path without exclusions still sees bot and admin records.
        var adminPage = reopened.QueryItemHistory(sharedSerial, from, 50, excludeBots: false);
        Assert.That(adminPage.Any(e => e.Account == "pg_bot_flag" && e.IsBot), Is.True);
        Assert.That(adminPage.Any(e => e.Kind == ActivityKind.Administration), Is.True);
    }

    /// <summary>
    /// Nit #2: Verifies real PostgreSQL SQL <c>WHERE</c> + <c>LIMIT</c> filtering on
    /// <see cref="PostgresHnmoPlayerStateRowBackend"/> (<c>LoadActivityRecentPage</c> and
    /// <c>LoadActivityCombatPage</c>).
    /// </summary>
    [Test]
    public void RecentActivity_AndPvpCombat_FilterBeforeSqlLimit()
    {
        var store = ActivityLogStore.Open(this._storeKey);
        var baseUtc = new DateTime(2026, 12, 17, 2, 0, 0, DateTimeKind.Utc);
        var otherSerial = Guid.NewGuid().ToString("N");

        // N = 6 real recent rows + N = 6 real PvP rows.
        for (var i = 0; i < 6; i++)
        {
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddSeconds(i * 10),
                Kind = ActivityKind.Trade,
                Account = "pg_recent_human",
                Character = $"PgRecent{i}",
                PartnerAccount = "pg_partner",
                PartnerCharacter = "PgPartner",
                ItemSummary = "Wings +9",
                ItemSerials = otherSerial,
                IsBot = false,
            });
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddSeconds((i * 10) + 5),
                Kind = ActivityKind.PvpKill,
                PvpMode = ActivityPvpMode.Field,
                Account = "pg_pvp_human",
                Character = $"PgPvp{i}",
                PartnerAccount = "pg_victim",
                PartnerCharacter = "PgVictim",
                IsBot = false,
            });
        }

        // Flood M = 10 newer bot rows + blank-account Drop rows.
        for (var i = 0; i < 10; i++)
        {
            var isLegacy = i >= 6;
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(5).AddSeconds(i * 10),
                Kind = ActivityKind.Loot,
                Account = isLegacy ? "pg_recent_bot_legacy" : "pg_recent_bot",
                Character = isLegacy ? "PgRecentBotLegacy" : "PgRecentBot",
                IsBot = !isLegacy,
            });
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(10).AddSeconds(i * 10),
                Kind = ActivityKind.Drop,
                Account = string.Empty,
                Character = string.Empty,
                IsBot = false,
            });
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = baseUtc.AddMinutes(15).AddSeconds(i * 10),
                Kind = ActivityKind.PvpKill,
                PvpMode = ActivityPvpMode.Field,
                Account = isLegacy ? "pg_recent_bot_legacy" : "pg_recent_bot",
                Character = isLegacy ? "PgRecentBotLegacy" : "PgRecentBot",
                PartnerAccount = "pg_victim",
                PartnerCharacter = "PgVictim",
                IsBot = !isLegacy,
            });
        }

        HashSet<string> botKeys = new(StringComparer.OrdinalIgnoreCase) { "pg_recent_bot_legacy", "PgRecentBotLegacy" };
        HashSet<ActivityKind> publicKinds = [ActivityKind.Trade, ActivityKind.Drop, ActivityKind.Loot];

        ActivityLogStore.ResetForTests();
        var reopened = ActivityLogStore.Open(this._storeKey);
        var from = baseUtc.AddHours(-1);

        var recent = reopened.QueryRecent(from, 4, excludeBots: true, excludedAccounts: botKeys, allowedKinds: publicKinds, requireAccount: true);
        Assert.That(recent.Select(e => e.Character).ToArray(), Is.EqualTo(new[]
        {
            "PgRecent5",
            "PgRecent4",
            "PgRecent3",
            "PgRecent2",
        }));

        var pvp = reopened.QueryPvpKills(ActivityPvpMode.Field, from, 4, excludeBots: true, excludedAccounts: botKeys);
        Assert.That(pvp.Select(e => e.Character).ToArray(), Is.EqualTo(new[]
        {
            "PgPvp5",
            "PgPvp4",
            "PgPvp3",
            "PgPvp2",
        }));
    }

    /// <summary>
    /// The filters of a log query run in the database, and the result is the same as if all rows were loaded and filtered
    /// afterwards: same entries, same order. That includes other letters than ASCII, the wildcards of the database, many
    /// entries of the same time, and entries which aren't written yet.
    /// </summary>
    [Test]
    public void FilteredQueryReturnsTheSameAsFilteringAllRows()
    {
        var random = new Random(37);
        var from = new DateTime(2026, 12, 17, 2, 0, 0, DateTimeKind.Utc);
        var serials = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        string[] names = ["Hero", "HERO_1", "heroX1", "Đức Anh", "đức anh", "50%off", "50xoff", "back\\slash", "Ánh", "bot", " spaced ", string.Empty];
        string[] items = ["Wings +9", "wings +9", "Kiếm Rồng", "KIẾM RỒNG", "100% luck", "Jewel_of_Bless", "Jewel of Bless", string.Empty];
        T Pick<T>(IReadOnlyList<T> values) => values[random.Next(values.Count)];

        ActivityLogEntry NewEntry(int i) => new()
        {
            Id = $"{Pick(new[] { "a", "B", "_", "é" })}-{i:D5}",

            // Many share a time, and some differ by less than the microsecond which the database keeps.
            TimestampUtc = from.AddSeconds(random.Next(300)).AddTicks(random.Next(12)),
            Kind = Pick(new[] { ActivityKind.Trade, ActivityKind.Loot, ActivityKind.PvpKill }),
            PvpMode = Pick(new ActivityPvpMode?[] { null, ActivityPvpMode.Field, ActivityPvpMode.Arena }),
            Account = Pick(names),
            PartnerAccount = Pick(names),
            Character = Pick(names),
            PartnerCharacter = Pick(names),
            ItemSummary = Pick(items),
            Details = Pick(items),
            ItemSerials = string.Join(',', serials.Take(random.Next(4)).Select(s => s.ToString("N"))),
            IsBot = random.Next(4) == 0,
        };

        var store = ActivityLogStore.Open(this._storeKey);
        var entries = Enumerable.Range(0, 3000).Select(NewEntry).ToList();
        foreach (var entry in entries.Take(2900))
        {
            Assert.That(store.Enqueue(entry, 30), Is.True);
        }

        Assert.That(store.FlushPending(), Is.EqualTo(2900));
        foreach (var entry in entries.Skip(2900))
        {
            Assert.That(store.Enqueue(entry, 30), Is.True); // stay in the queue
        }

        // A store which can't filter in the database loads all rows, as before.
        var recorder = new RecordingBackend(this._backend);
        var allRowsKey = Path.Combine(Path.GetTempPath(), $"actlog-all-{Guid.NewGuid():N}.jsonl");
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(allRowsKey)!, recorder);
        var allRowsStore = ActivityLogStore.Open(allRowsKey);
        foreach (var entry in entries.Skip(2900))
        {
            Assert.That(allRowsStore.Enqueue(entry, 30), Is.True);
        }

        var texts = names.Concat(items).Concat(["he", "ero_", "%", "_", "\\", "đức", "ĐỨC", "rồng", "ánh", "off", "none at all", serials[1].ToString("N").ToUpperInvariant()]).ToArray();
        var found = 0;
        for (var i = 0; i < 400; i++)
        {
            string? MaybeText() => random.Next(4) == 0 ? Pick(texts) : null;
            var query = new ActivityLogQuery
            {
                Account = MaybeText(),
                PairAccount = MaybeText(),
                Character = MaybeText(),
                Item = MaybeText(),
                ItemSerial = random.Next(6) == 0 ? Pick(serials) : null,
                Kind = random.Next(4) == 0 ? ActivityKind.Trade : null,
                PvpMode = random.Next(6) == 0 ? ActivityPvpMode.Arena : null,
                FromUtc = random.Next(3) == 0 ? from.AddSeconds(random.Next(300)).AddTicks(random.Next(12)) : null,
                ToUtc = random.Next(3) == 0 ? from.AddSeconds(random.Next(300)).AddTicks(random.Next(12)) : null,
                ExcludeBots = random.Next(4) == 0,
                RequireAccount = random.Next(4) == 0,
                ExcludedAccounts = random.Next(6) == 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bot" } : null,
                AllowedKinds = random.Next(6) == 0 ? new HashSet<ActivityKind> { ActivityKind.Loot, ActivityKind.Trade } : null,
                MaxResults = Pick(new[] { 0, 1, 3, 99, 100, 250, 2000 }),
                Unlimited = random.Next(5) == 0,
            };

            var expected = allRowsStore.Query(query).Select(e => (e.Id, e.TimestampUtc)).ToList();
            Assert.That(
                store.Query(query).Select(e => (e.Id, e.TimestampUtc)).ToList(),
                Is.EqualTo(expected),
                System.Text.Json.JsonSerializer.Serialize(query));
            found += expected.Count > 0 ? 1 : 0;
        }

        Assert.That(found, Is.GreaterThan(100), "enough of the queries find something");
        Assert.That(recorder.LoadAllCalls, Is.EqualTo(400));
    }

    /// <summary>A log query doesn't load the whole log: only rows which match, and no more pages than the result needs.</summary>
    [Test]
    public void FilteredQueryLoadsOnlyTheRowsItNeeds()
    {
        var recorder = new RecordingBackend(this._backend) { CanFilter = true };
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(this._storeKey)!, recorder);
        var store = ActivityLogStore.Open(this._storeKey);
        var from = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 1000; i++)
        {
            store.Enqueue(
                new ActivityLogEntry { TimestampUtc = from.AddSeconds(i), Kind = ActivityKind.Loot, Account = i % 100 == 0 ? "needle_acc" : "needleXacc", ItemSummary = "Wings" },
                30);
        }

        store.FlushPending();

        var rare = store.Query(new ActivityLogQuery { Account = "NEEDLE_", FromUtc = from });
        Assert.That(rare, Has.Count.EqualTo(10));
        Assert.That(recorder.LoadedRows, Is.EqualTo(10), "only the matching rows are read");

        recorder.LoadedRows = 0;
        var newest = store.Query(new ActivityLogQuery { FromUtc = from, MaxResults = 250 });
        Assert.That(newest, Has.Count.EqualTo(250));
        Assert.That(newest[0].TimestampUtc, Is.EqualTo(from.AddSeconds(999)));
        Assert.That(recorder.LoadedRows, Is.LessThanOrEqualTo(251), "older rows are left in the database");
        Assert.That(recorder.LoadAllCalls, Is.Zero);
    }

    private async Task ExecMaintenanceAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._baseConn) { Database = "postgres" }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>Counts what is read from the database, and can hide that it filters.</summary>
    private sealed class RecordingBackend(PostgresHnmoPlayerStateRowBackend inner) : IHnmoPlayerStateRowQueryBackend
    {
        public bool CanFilter { get; init; }

        public int LoadAllCalls { get; private set; }

        public int LoadedRows { get; set; }

        public void EnsureSchema() => inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            this.LoadAllCalls++;
            return inner.LoadAll(feature);
        }

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityFilteredPage(HnmoActivityRowFilter filter, HnmoFeatureRow? after, int limit)
        {
            var rows = this.CanFilter ? inner.LoadActivityFilteredPage(filter, after, limit) : null;
            this.LoadedRows += rows?.Count ?? 0;
            return rows;
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes) => inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => inner.CountArchivedRows(feature);

        public HnmoFeatureRow? FindRow(string feature, string scopeId) => inner.FindRow(feature, scopeId);

        public IReadOnlyList<HnmoFeatureRow> LoadScopePage(string feature, string scopePrefix, int offset, int limit) => inner.LoadScopePage(feature, scopePrefix, offset, limit);
    }
}
