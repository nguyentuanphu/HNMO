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

    /// <summary>Binds a fresh activity log store key to the real PostgreSQL backend before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        this._storeKey = Path.Combine(Path.GetTempPath(), $"actlog-pg-{Guid.NewGuid():N}.jsonl");
        var resolved = HnmoStateStore.ResolveStateFilePath(this._storeKey)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(resolved, this._backend);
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

    private async Task ExecMaintenanceAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._baseConn) { Database = "postgres" }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
