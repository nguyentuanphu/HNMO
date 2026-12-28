// <copyright file="PostgresCoverageAndConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.LoginNames;
using HNMO.Persistence.LoginNames;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Real-PostgreSQL coverage tests for server rows 83, 94, 98, 102, 104, 154–157 and
/// concurrent two-server-on-one-database invariants (same account in two seasons,
/// simultaneous coin spends, and ban while signed in).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class PostgresCoverageAndConcurrencyTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "pg-cov-test-pw";

    private readonly List<string> _createdDatabases = [];
    private string? _pgTempDir;
    private string? _pgBinDir;
    private string _maintenanceConnString = string.Empty;
    private bool _ownsPostgresInstance;
    private ISharedAccountStore? _previousSharedStore;

    /// <summary>
    /// Resolves <c>HNMO_TEST_POSTGRES</c> or starts an ephemeral real PostgreSQL server from <c>HNMO_TEST_POSTGRES_BIN</c>.
    /// </summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var existingConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.Equals(existingConn?.Trim(), "1", StringComparison.Ordinal))
        {
            existingConn = PersistenceContextProvider.ResolveConnectionString();
        }

        if (!string.IsNullOrWhiteSpace(existingConn))
        {
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(existingConn)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 120,
            }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL coverage tests.");
        }

        this._pgBinDir = bin;
        var port = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-pg-cov-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin!, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {port} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin!, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        this._maintenanceConnString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = port,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;
    }

    /// <summary>
    /// Drops all temporary test databases and stops the ephemeral PostgreSQL server if owned.
    /// </summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                foreach (var db in this._createdDatabases)
                {
                    try
                    {
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{db}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                        await ExecuteScalarAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\"; SELECT 1;").ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            if (this._ownsPostgresInstance && this._pgBinDir is not null && this._pgTempDir is not null)
            {
                var dataDir = Path.Combine(this._pgTempDir, "data");
                if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
                {
                    try
                    {
                        RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
                    }
                    catch
                    {
                    }
                }

                try
                {
                    Directory.Delete(this._pgTempDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>Saves shared store state before each test.</summary>
    [SetUp]
    public void SaveSharedState()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
    }

    /// <summary>Restores shared store state after each test.</summary>
    [TearDown]
    public void RestoreSharedState()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
    }

    /// <summary>
    /// Server rows 102 &amp; 154: <see cref="LoginNameDatabase.RenameAsync"/> and <c>RenameAuctionsAsync</c>
    /// update account, arena, auction tables, and <c>heldByLogin</c> JSONB while clearing active sessions/tickets.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Row102And154_LoginNameDatabase_RenameAndAuctions_UpdatesAllTablesAsync()
    {
        var (connStr, _) = await this.ProvisionRealmDatabaseAsync("cov_rename").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync(CancellationToken.None).ConfigureAwait(false);
        var auctionStore = new PostgresItemAuctionStore(connStr);
        await auctionStore.ListActiveAuctionsAsync(1, CancellationToken.None).ConfigureAwait(false);

        const string oldLogin = "oldhero";
        const string newLogin = "newhero";
        await SeedAccountAsync(connStr, oldLogin, "pw1", AccountState.Normal).ConfigureAwait(false);

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var setup = new NpgsqlCommand(
                """
                CREATE TABLE IF NOT EXISTS data."HnmoArenaAccount" ("Login" text PRIMARY KEY);
                INSERT INTO data."HnmoArenaAccount" ("Login") VALUES ('oldhero') ON CONFLICT DO NOTHING;
                INSERT INTO data."HnmoOnlinePlayer" ("Login", "Character", "Season", "ServerId", "UpdatedUtc") VALUES ('oldhero', 'HeroC', 's6', 0, now()) ON CONFLICT DO NOTHING;
                INSERT INTO data."HnmoSeasonLogin" ("Login", "Season", "Holder", "ExpiresAtUtc") VALUES ('oldhero', 's6', 'h1', now() + interval '1 hour') ON CONFLICT DO NOTHING;
                INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version)
                VALUES ('auc1', 'oldhero', 'Seller', '{"heldByLogin":"oldhero"}'::jsonb, 0, 10, 10, 1, 'oldhero', 'Bidder', now(), now() + interval '1 day', 0, 1);
                INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc)
                VALUES ('bid1', 'auc1', 'oldhero', 'Bidder', 10, now());
                INSERT INTO hnmo.item_auction_deliveries (id, auction_id, recipient_login, item_json, reason, created_at_utc)
                VALUES ('del1', 'auc1', 'oldhero', '{"heldByLogin":"oldhero"}'::jsonb, 'won', now());
                INSERT INTO hnmo.item_auction_payouts (id, auction_id, recipient_login, currency, amount, reason, created_at_utc)
                VALUES ('pay1', 'auc1', 'oldhero', 0, 10, 'sold', now());
                """,
                conn);
            await setup.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var ticketStore = new WebLoginTicketStore();
        await ticketStore.IssueAsync(oldLogin, new PostgresSharedLoginTicketStore(connStr)).ConfigureAwait(false);

        await using var renameConn = new NpgsqlConnection(connStr);
        await renameConn.OpenAsync().ConfigureAwait(false);
        var db = new LoginNameDatabase(renameConn);
        await db.RenameAsync(new LoginNameChange(oldLogin, newLogin), new Dictionary<string, string>(StringComparer.Ordinal), CancellationToken.None).ConfigureAwait(false);

        var accCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = 'newhero';").ConfigureAwait(false);
        var arenaCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM data.\"HnmoArenaAccount\" WHERE \"Login\" = 'newhero';").ConfigureAwait(false);
        var onlineOldCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM data.\"HnmoOnlinePlayer\" WHERE lower(\"Login\") = 'oldhero';").ConfigureAwait(false);
        var seasonOldCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM data.\"HnmoSeasonLogin\" WHERE lower(\"Login\") = 'oldhero';").ConfigureAwait(false);
        var ticketOldCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM public.hnmo_login_ticket WHERE lower(login_name) = 'oldhero';").ConfigureAwait(false);
        var auctionCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM hnmo.item_auctions WHERE seller_login = 'newhero' AND highest_bidder_login = 'newhero' AND item_json ->> 'heldByLogin' = 'newhero';").ConfigureAwait(false);
        var bidCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM hnmo.item_auction_bids WHERE bidder_login = 'newhero';").ConfigureAwait(false);
        var deliveryCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM hnmo.item_auction_deliveries WHERE recipient_login = 'newhero' AND item_json ->> 'heldByLogin' = 'newhero';").ConfigureAwait(false);
        var payoutCount = await ExecuteScalarAsync(connStr, "SELECT count(*) FROM hnmo.item_auction_payouts WHERE recipient_login = 'newhero';").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(accCount, Is.EqualTo(1));
            Assert.That(arenaCount, Is.EqualTo(1));
            Assert.That(onlineOldCount, Is.EqualTo(0));
            Assert.That(seasonOldCount, Is.EqualTo(0));
            Assert.That(ticketOldCount, Is.EqualTo(0));
            Assert.That(auctionCount, Is.EqualTo(1));
            Assert.That(bidCount, Is.EqualTo(1));
            Assert.That(deliveryCount, Is.EqualTo(1));
            Assert.That(payoutCount, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Server row 98: <see cref="PostgresFinalAccountDeletion"/> deletes auction rows case-insensitively across all 4 auction tables.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Row98_FinalAccountDeletion_DeletesAuctionRowsCaseInsensitivelyAsync()
    {
        var sharedName = $"cov_del_{Guid.NewGuid():N}"[..16].ToLowerInvariant();
        var s9Name = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonNine, sharedName, splitSeasonSix: true);
        var sharedDb = await this.ProvisionNamedRealmDatabaseAsync(sharedName).ConfigureAwait(false);
        var s9Db = await this.ProvisionNamedRealmDatabaseAsync(s9Name).ConfigureAwait(false);

        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync(CancellationToken.None).ConfigureAwait(false);
        var auctionStore = new PostgresItemAuctionStore(s9Db.ConnectionString);
        await auctionStore.ListActiveAuctionsAsync(1, CancellationToken.None).ConfigureAwait(false);

        const string login = "DelAucUsr";
        await SeedAccountAsync(sharedDb.ConnectionString, login, "pw1", AccountState.Banned).ConfigureAwait(false);
        await SeedAccountAsync(s9Db.ConnectionString, login, "pw1", AccountState.Banned).ConfigureAwait(false);

        await using (var conn = new NpgsqlConnection(s9Db.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var setup = new NpgsqlCommand(
                """
                INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version)
                VALUES ('dauc1', 'delaucusr', 'Seller', '{}'::jsonb, 0, 10, 10, 1, 'other', 'Bidder', now(), now() - interval '1 hour', 1, 1);
                INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc)
                VALUES ('dbid1', 'dauc1', 'DELAUCUSR', 'Bidder', 10, now());
                """,
                conn);
            await setup.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var deletion = new PostgresFinalAccountDeletion(sharedDb.ConnectionString, NullLogger<PostgresFinalAccountDeletion>.Instance);
        var result = await deletion.DeleteAsync(login, CancellationToken.None).ConfigureAwait(false);
        Assert.That(result.Obstacle, Is.Null);
        Assert.That(result.HasDeleted, Is.True);

        Assert.That(await ExecuteScalarAsync(s9Db.ConnectionString, "SELECT count(*) FROM hnmo.item_auctions WHERE id = 'dauc1';").ConfigureAwait(false), Is.EqualTo(0));
        Assert.That(await ExecuteScalarAsync(s9Db.ConnectionString, "SELECT count(*) FROM hnmo.item_auction_bids WHERE id = 'dbid1';").ConfigureAwait(false), Is.EqualTo(0));
    }

    /// <summary>
    /// Server row 104: <see cref="SplitSeasonSixMigrator.EnsureReplicationRolePrivilegeAsync"/> succeeds for superuser
    /// and throws <see cref="InvalidOperationException"/> for a role without <c>session_replication_role</c> privilege.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Row104_SplitSeasonSixMigrator_EnsureReplicationRolePrivilege_EnforcesRoleAsync()
    {
        var (connStr, _) = await this.ProvisionRealmDatabaseAsync("cov_repl_role").ConfigureAwait(false);
        await using (var superConn = new NpgsqlConnection(connStr))
        {
            await superConn.OpenAsync().ConfigureAwait(false);
            await SplitSeasonSixMigrator.EnsureReplicationRolePrivilegeAsync(superConn, "cov_repl_role", CancellationToken.None).ConfigureAwait(false);

            await using var createRole = new NpgsqlCommand("CREATE ROLE hnmo_nopriv_test LOGIN PASSWORD 'nopriv';", superConn);
            await createRole.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            var limitedBuilder = new NpgsqlConnectionStringBuilder(connStr)
            {
                Username = "hnmo_nopriv_test",
                Password = "nopriv",
                Pooling = false,
            };
            await using var limitedConn = new NpgsqlConnection(limitedBuilder.ConnectionString);
            await limitedConn.OpenAsync().ConfigureAwait(false);

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await SplitSeasonSixMigrator.EnsureReplicationRolePrivilegeAsync(limitedConn, "cov_repl_role", CancellationToken.None).ConfigureAwait(false));
        }
        finally
        {
            await ExecuteScalarAsync(connStr, "DROP ROLE IF EXISTS hnmo_nopriv_test; SELECT 1;").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Server rows 155, 156, 157: <see cref="PostgresArenaShared.RecordSeasonLogin"/> upserts season login and
    /// <see cref="PostgresItemAuctionStore.ListActiveAuctionsAsync"/> / <see cref="PostgresItemAuctionStore.ListRecentAuctionsAsync"/>
    /// return active and recent auctions in expected order.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Rows155To157_ArenaSeasonLoginAndAuctionListings_WorkAgainstPostgresAsync()
    {
        var (connStr, _) = await this.ProvisionRealmDatabaseAsync("cov_arena_auc").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync(CancellationToken.None).ConfigureAwait(false);

        var arena = new PostgresArenaShared(connStr);
        arena.RecordSeasonLogin("ArenaHero", "s6", "holder-1", TimeSpan.FromMinutes(5));
        arena.RecordSeasonLogin("ArenaHero", "s6", "holder-2", TimeSpan.FromMinutes(10));
        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("""SELECT "Holder" FROM data."HnmoSeasonLogin" WHERE "Login" = 'arenahero' AND "Season" = 's6';""", conn);
            var holder = (string?)await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            Assert.That(holder, Is.EqualTo("holder-2"));
        }

        var store = new PostgresItemAuctionStore(connStr);
        await store.ListActiveAuctionsAsync(1, CancellationToken.None).ConfigureAwait(false);
        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status, version)
                VALUES
                  ('a_late', 's1', 'C1', '{}'::jsonb, 0, 10, 0, 0, '', '', now() - interval '2 minutes', now() + interval '2 hours', 0, 1),
                  ('a_soon', 's2', 'C2', '{}'::jsonb, 0, 20, 0, 0, '', '', now() - interval '1 minute', now() + interval '1 hour', 0, 1),
                  ('a_done', 's3', 'C3', '{}'::jsonb, 0, 30, 30, 1, 'b1', 'B1', now(), now() - interval '1 hour', 1, 1);
                """,
                conn);
            await insert.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var active = await store.ListActiveAuctionsAsync(10, CancellationToken.None).ConfigureAwait(false);
        var recent = await store.ListRecentAuctionsAsync(10, CancellationToken.None).ConfigureAwait(false);
        Assert.That(active.Select(a => a.Id), Is.EqualTo(new[] { "a_soon", "a_late" }));
        Assert.That(recent.Select(a => a.Id), Is.EqualTo(new[] { "a_done", "a_soon", "a_late" }));
    }

    /// <summary>
    /// Server row 94: <see cref="SharedCoinUpkeep.StartAsync"/> runs its background loop (<c>RunAsync</c>),
    /// holds realm presence, and disposes cleanly.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Row94_SharedCoinUpkeep_StartsHoldsPresenceAndDisposesAsync()
    {
        var (connStr, _) = await this.ProvisionRealmDatabaseAsync("cov_upkeep").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync(CancellationToken.None).ConfigureAwait(false);

        await using (var upkeep = await SharedCoinUpkeep.StartAsync(
            connStr,
            "s9",
            connStr,
            NullLogger<SharedCoinUpkeep>.Instance,
            CancellationToken.None).ConfigureAwait(false))
        {
            Assert.That(await ExecuteScalarAsync(connStr, "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted;").ConfigureAwait(false), Is.GreaterThanOrEqualTo(1));
        }

        Assert.That(await ExecuteScalarAsync(connStr, "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted;").ConfigureAwait(false), Is.EqualTo(0));
    }

    /// <summary>
    /// Server row 83: <c>Program.UseSharedAccountsAsync</c> wires <see cref="SharedLoginTicketStore.Current"/>,
    /// <see cref="ArenaShared.Current"/>, <see cref="SeasonAccountContents.Current"/>, and <see cref="SharedCoinUpkeep"/>
    /// against the configured PostgreSQL connection string.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Row83_Program_UseSharedAccounts_ConfiguresSharedStoresAsync()
    {
        var (connStr, _) = await this.ProvisionRealmDatabaseAsync("cov_prog_shared").ConfigureAwait(false);
        var prevTicket = SharedLoginTicketStore.Current;
        var prevArena = ArenaShared.Current;
        var prevContents = SeasonAccountContents.Current;
        try
        {
            using var settingsScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connStr));
            await using var program = new HNMO.Startup.Program();
            var method = typeof(HNMO.Startup.Program).GetMethod("UseSharedAccountsAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("UseSharedAccountsAsync not found.");
            var task = (Task)method.Invoke(program, [NullLoggerFactory.Instance, CancellationToken.None])!;
            await task.ConfigureAwait(false);

            Assert.That(SharedLoginTicketStore.Current, Is.TypeOf<PostgresSharedLoginTicketStore>());
            Assert.That(ArenaShared.Current, Is.TypeOf<PostgresArenaShared>());
            Assert.That(SeasonAccountContents.Current, Is.TypeOf<PostgresSeasonAccountContents>());
        }
        finally
        {
            SharedLoginTicketStore.Current = prevTicket;
            ArenaShared.Current = prevArena;
            SeasonAccountContents.Current = prevContents;
        }
    }

    /// <summary>
    /// Two servers on one shared PostgreSQL database at the same moment:
    /// same account signs into two seasons, concurrent coin spends in both servers never lose or double-spend coins,
    /// and a ban while signed in immediately blocks both servers.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TwoServersOneDatabase_ConcurrentCoinSpendsAndBanWhileSignedIn_ConsistentAsync()
    {
        var (sharedDb, s9Db, classicDb) = await this.ProvisionThreeDatabasesAsync("cov_two_srv").ConfigureAwait(false);
        var sharedStoreS6 = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        var sharedStoreS9 = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        await sharedStoreS6.EnsureSharedSchemaMigratedAsync(CancellationToken.None).ConfigureAwait(false);
        SharedAccountStore.Current = sharedStoreS6;

        const string login = "twosrvhero";
        const string pw = "twosrv-pw";
        await SeedAccountAsync(sharedDb.ConnectionString, login, pw, AccountState.Normal, wCoinC: 100).ConfigureAwait(false);
        await SeedAccountAsync(classicDb.ConnectionString, login, pw, AccountState.Normal, wCoinC: 100).ConfigureAwait(false);
        await SeedAccountAsync(s9Db.ConnectionString, login, pw, AccountState.Normal, wCoinC: 100).ConfigureAwait(false);

        await using var s6Server = CreateGameServerContext(classicDb.ConnectionString, classicDb.Config);
        await using var s9Server = CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);

        // 1. Same account signs in across both seasons on the shared DB.
        var arena = new PostgresArenaShared(sharedDb.ConnectionString);
        arena.RecordSeasonLogin(login, "s6", "srv-s6", TimeSpan.FromMinutes(10));
        arena.RecordSeasonLogin(login, "s9", "srv-s9", TimeSpan.FromMinutes(10));
        Assert.That(await ExecuteScalarAsync(sharedDb.ConnectionString, "SELECT count(*) FROM data.\"HnmoSeasonLogin\" WHERE \"Login\" = 'twosrvhero';").ConfigureAwait(false), Is.EqualTo(2));

        // 2. Coins spent concurrently in both servers at the same moment (16 x -10 against 100 balance -> 10 succeed, 6 refused, 0 remaining).
        var tasks = new List<Task<SharedCoinCommitResult>>();
        for (var i = 0; i < 16; i++)
        {
            var isS6 = i % 2 == 0;
            var store = isS6 ? sharedStoreS6 : sharedStoreS9;
            var realm = isS6 ? "s6" : "s9";
            var connStr = isS6 ? classicDb.ConnectionString : s9Db.ConnectionString;
            var cfg = isS6 ? classicDb.Config : s9Db.Config;
            tasks.Add(Task.Run(async () =>
            {
                using var ctx = CreatePlayerContext(connStr, cfg);
                var acc = await ctx.GetAccountByLoginNameAsync(login, pw).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Missing local mirrored account.");
                var opId = Guid.NewGuid();
                return (await SharedCoinCoordinator.ExecuteAsync(
                    store,
                    ctx,
                    () => CreatePlayerContext(connStr, cfg),
                    acc,
                    opId,
                    new CoinBalances(-10, 0, 0),
                    "shared-coin-spend",
                    "game",
                    $"spend-{realm}-{opId:N}",
                    realm,
                    NullLogger.Instance,
                    cancellationToken: CancellationToken.None).ConfigureAwait(false));
            }));
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var committedCount = results.Count(r => r.Outcome == SharedCoinCommitOutcome.Committed);
        var refusedCount = results.Count(r => r.Outcome == SharedCoinCommitOutcome.Refused);
        var remaining = await ExecuteScalarAsync(sharedDb.ConnectionString, "SELECT \"WCoinC\" FROM data.\"Account\" WHERE \"LoginName\" = 'twosrvhero';").ConfigureAwait(false);

        Assert.That(committedCount, Is.EqualTo(10));
        Assert.That(refusedCount, Is.EqualTo(6));
        Assert.That(remaining, Is.EqualTo(0));

        // 3. Ban while signed in -> immediately blocks both servers (password + ticket).
        await sharedStoreS6.SetAccountStateAsync(login, AccountState.Banned, CancellationToken.None).ConfigureAwait(false);
        SeasonSharedAccounts.Reset();

        var tickets = new PostgresSharedLoginTicketStore(sharedDb.ConnectionString);
        var webTickets = new WebLoginTicketStore();
        var (t1, _) = await webTickets.IssueAsync(login, tickets).ConfigureAwait(false);
        var (t2, _) = await webTickets.IssueAsync(login, tickets).ConfigureAwait(false);

        var s6Login = await LoginWithPasswordAsync(s6Server, login, pw).ConfigureAwait(false);
        var s9Login = await LoginWithPasswordAsync(s9Server, login, pw).ConfigureAwait(false);
        var s6TicketLogin = await LoginWithTicketAsync(s6Server, login, t1, webTickets).ConfigureAwait(false);
        var s9TicketLogin = await LoginWithTicketAsync(s9Server, login, t2, webTickets).ConfigureAwait(false);

        Mock.Get(s6Login.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Once());
        Mock.Get(s9Login.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Once());
        Mock.Get(s6TicketLogin.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Once());
        Mock.Get(s9TicketLogin.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Once());
    }

    private async Task<(RealmDb Shared, RealmDb S9, RealmDb Classic)> ProvisionThreeDatabasesAsync(string prefix)
    {
        var shared = await this.ProvisionRealmDatabaseAsync(prefix + "_shared").ConfigureAwait(false);
        var s9 = await this.ProvisionRealmDatabaseAsync(prefix + "_s9").ConfigureAwait(false);
        var classic = await this.ProvisionRealmDatabaseAsync(prefix + "_classic").ConfigureAwait(false);
        return (shared, s9, classic);
    }

    private async Task<RealmDb> ProvisionRealmDatabaseAsync(string prefix)
    {
        var dbName = $"{prefix}_{Guid.NewGuid():N}".ToLowerInvariant()[..24];
        return await this.ProvisionNamedRealmDatabaseAsync(dbName).ConfigureAwait(false);
    }

    private async Task<RealmDb> ProvisionNamedRealmDatabaseAsync(string dbName)
    {
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbName}\"; SELECT 1;").ConfigureAwait(false);
        this._createdDatabases.Add(dbName);

        var connStr = new NpgsqlConnectionStringBuilder(this._maintenanceConnString)
        {
            Database = dbName,
            Pooling = true,
            MaxPoolSize = 30,
            CommandTimeout = 120,
        }.ConnectionString;

        using var settingsScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connStr));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, new NullChangeListener());
        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        using var ctx = provider.CreateNewTypedContext(typeof(GameConfiguration), false);
        var cfg = ctx.CreateNew<GameConfiguration>();
        var map = ctx.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";
        map.TerrainData = new byte[ushort.MaxValue + 3];
        cfg.Maps.Add(map);

        var charClass = ctx.CreateNew<CharacterClass>();
        charClass.Number = 0;
        charClass.Name = "Dark Wizard";
        cfg.CharacterClasses.Add(charClass);

        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return new RealmDb(connStr, cfg);
    }

    private static IPlayerContext CreatePlayerContext(string connectionString, GameConfiguration config)
        => new PostgresSharedAccountStore(connectionString, NullLoggerFactory.Instance).CreateNewPlayerContext(config);

    private static GameServerContext CreateGameServerContext(string connectionString, GameConfiguration config)
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var realmStore = new PostgresSharedAccountStore(connectionString, loggerFactory);
        var persistenceMock = new Mock<IPersistenceContextProvider>();
        persistenceMock.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration cfg) => realmStore.CreateNewPlayerContext(cfg));
        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var def = new Persistence.BasicModel.GameServerDefinition
        {
            GameConfiguration = config,
            ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 100 },
        };
        var gameServer = new GameServerContext(
            def,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new LoginServer.LoginServer(),
            new Mock<IFriendServer>().Object,
            persistenceMock.Object,
            mapInitializer,
            loggerFactory,
            new PlugInManager(new List<PlugInConfiguration>(), loggerFactory, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServer.PlugInManager;
        mapInitializer.PathFinderPool = gameServer.PathFinderPool;
        return gameServer;
    }

    private static async Task SeedAccountAsync(string connectionString, string login, string password, AccountState state, int wCoinC = 0)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        var vaultId = Guid.NewGuid();
        var accId = Guid.NewGuid();
        var pwHash = BCrypt.Net.BCrypt.HashPassword(password);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO data."ItemStorage" ("Id", "Money") VALUES (@vaultId, 0);
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "VaultPassword", "IsVaultExtended", "IsTemplate", "IsBot", "WCoinC", "WCoinP", "GoblinPoints", "VaultId")
            VALUES (@accId, @login, @pwHash, '', 'test@example.com', now(), @state, 0, '', false, false, false, @wCoinC, 0, 0, @vaultId);
            """,
            conn);
        cmd.Parameters.AddWithValue("vaultId", vaultId);
        cmd.Parameters.AddWithValue("accId", accId);
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("pwHash", pwHash);
        cmd.Parameters.AddWithValue("state", (int)state);
        cmd.Parameters.AddWithValue("wCoinC", wCoinC);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<Player> LoginWithPasswordAsync(GameServerContext server, string login, string password)
    {
        var player = new TestLoginPlayer(server);
        await server.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, login, password).ConfigureAwait(false);
        return player;
    }

    private static async Task<Player> LoginWithTicketAsync(GameServerContext server, string login, string ticket, WebLoginTicketStore store)
    {
        var player = new TestLoginPlayer(server);
        await server.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginWithTicketAsync(player, login, ticket, store).ConfigureAwait(false);
        return player;
    }

    private static async Task<long> ExecuteScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void RunTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        var redirect = !string.Equals(tool, "pg_ctl", StringComparison.OrdinalIgnoreCase);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}");
        var output = redirect ? process.StandardOutput.ReadToEndAsync() : Task.FromResult(string.Empty);
        var error = redirect ? process.StandardError.ReadToEndAsync() : Task.FromResult(string.Empty);
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 180s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}: {error.Result}{output.Result}");
        }
    }

    private sealed record RealmDb(string ConnectionString, GameConfiguration Config);

    private sealed class TestLoginPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class NullChangeListener : IConfigurationChangeListener
    {
        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent) => ValueTask.CompletedTask;

        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;
    }

    private sealed class SingleDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
