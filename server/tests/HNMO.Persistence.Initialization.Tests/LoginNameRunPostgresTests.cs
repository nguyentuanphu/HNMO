// <copyright file="LoginNameRunPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.LoginNames;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The change of a login name (i404) on a real PostgreSQL (<c>HNMO_TEST_POSTGRES=1</c>), with the databases and files of
/// all four seasons.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class LoginNameRunPostgresTests
{
    private const string Old = "MiXed";
    private const string New = "FreshOne";
    private const string Shared = "hnmo_rename_test";
    private const string Template = "hnmo_rename_template";
    private static readonly string[] Databases = [Shared, Shared + "_s6", Shared + "_s9", Shared + "_arena", Shared + "_classic"];

    private string _server = string.Empty;
    private string _save = string.Empty;

    /// <summary>Creates the empty database which all are copies of.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateTemplateAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs PostgreSQL; set HNMO_TEST_POSTGRES=1.");
        }

        if (!ConnectionConfigurator.IsInitialized)
        {
            await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(default).ConfigureAwait(false);
        }

        this._server = new NpgsqlConnectionStringBuilder(PersistenceContextProvider.ResolveConnectionString()) { Pooling = false }.ConnectionString;
        await this.RunAsync("postgres", $"DROP DATABASE IF EXISTS {Template} WITH (FORCE)").ConfigureAwait(false);
        await this.RunAsync("postgres", $"CREATE DATABASE {Template}").ConfigureAwait(false);
        await using var context = new EntityDataContext();
        await this.RunAsync(Template, context.Database.GenerateCreateScript()).ConfigureAwait(false);
        await this.RunAsync(Template, PostgresBootstrap.SharedSchemaSql).ConfigureAwait(false);
        await this.RunAsync(Template, PostgresArenaShared.SchemaSql).ConfigureAwait(false);
        await new PostgresItemAuctionStore(new NpgsqlConnectionStringBuilder(this._server) { Database = Template }.ConnectionString).EnsureSchemaAsync().ConfigureAwait(false);
    }

    /// <summary>Removes the databases.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task RemoveAsync()
    {
        if (this._server.Length > 0)
        {
            foreach (var name in Databases.Append(Template))
            {
                await this.RunAsync("postgres", $"DROP DATABASE IF EXISTS {name} WITH (FORCE)").ConfigureAwait(false);
            }
        }
    }

    /// <summary>Gives each test an account in all seasons.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._save = Directory.CreateTempSubdirectory("hnmo-rename-").FullName;
        foreach (var name in Databases)
        {
            await this.RunAsync("postgres", $"DROP DATABASE IF EXISTS {name} WITH (FORCE)").ConfigureAwait(false);
            await this.RunAsync("postgres", $"CREATE DATABASE {name} TEMPLATE {Template}").ConfigureAwait(false);
            foreach (var login in new[] { Old, "other" })
            {
                await this.InsertAsync(name, "data", "Account", ("Id", IdOf(login)), ("LoginName", login)).ConfigureAwait(false);
            }
        }

        // Shared: what belongs to the account in every season.
        await this.GrantAsync("welcome-mixed", null).ConfigureAwait(false);
        await this.GrantAsync("invite:other:MiXed", "Invited MiXed, level 200").ConfigureAwait(false);
        await this.GrantAsync("topup:casso:77", null).ConfigureAwait(false);
        await this.GrantAsync($"vip:{IdOf(Old):N}:{Guid.Empty:N}", """{"Kind":"vip-wallet-v1","Intent":{"Plan":{"LoginName":"MIXED"},"Membership":{"LoginName":"MIXED"}}}""").ConfigureAwait(false);
        await this.RowAsync(Shared, "accounts.lastLogin", "mixed", """{"at":1}""").ConfigureAwait(false);
        await this.RowAsync(Shared, "websiteTracker.optOut", Convert.ToHexString(SHA256.HashData("MIXED"u8)), "true").ConfigureAwait(false);
        await this.RowAsync(Shared, "activityLog.entry", "e1", """{"account":"MiXed"}""").ConfigureAwait(false);
        await this.RunAsync(Shared, """INSERT INTO data."HnmoArenaAccount" ("Login", "Points") VALUES ('mixed', 70), ('other', 3)""").ConfigureAwait(false);
        await this.RunAsync(Shared, """INSERT INTO data."HnmoLicensedLogin" VALUES ('mixed', 's6', now())""").ConfigureAwait(false);
        await this.RunAsync(Shared, """INSERT INTO data."HnmoSeasonLogin" VALUES ('mixed', 's6', 'h1', now() + interval '2 minutes')""").ConfigureAwait(false);
        foreach (var name in Databases)
        {
            await this.RunAsync(
                name,
                """
                INSERT INTO hnmo.item_auctions VALUES
                    ('sold', 'MiXed', 'Hero', '{"heldByLogin":"MiXed"}', 0, 1, 1, 1, 'other', 'Friend', now(), now(), 0),
                    ('wanted', 'other', 'Friend', '{"heldByLogin":"other"}', 0, 1, 1, 1, 'MiXed', 'Hero', now(), now(), 0);
                INSERT INTO hnmo.item_auction_bids VALUES ('b1', 'wanted', 'MiXed', 'Hero', 1, now()), ('b2', 'sold', 'other', 'Friend', 1, now());
                INSERT INTO hnmo.item_auction_deliveries VALUES ('d1', 'x', 'MiXed', '{"heldByLogin":"other"}', 'won', now()), ('d2', 'y', 'other', '{"heldByLogin":"MiXed"}', 'won', now());
                INSERT INTO hnmo.item_auction_payouts VALUES ('p1', 'x', 'MiXed', 0, 5, 'sold', now()), ('p2', 'y', 'other', 0, 6, 'sold', now());
                """).ConfigureAwait(false);
            await this.RowAsync(name, "itemStacks.account", Old, """{"Unlocked":["potion"]}""").ConfigureAwait(false);
            await this.RowAsync(name, "giftCodes.claims", "code1", """["a:mixed","a:other","c:mixed"]""").ConfigureAwait(false);

            // Given already: the reference which proves it is only in the file of the season.
            await this.InsertAsync(name, "data", "AssetOperation", ("Id", GoodsId($"giftcode:{name}:a:mixed:goods")), ("AccountId", IdOf(Old)), ("Kind", "giftcode")).ConfigureAwait(false);
            await this.InsertAsync(name, "data", "AssetOperation", ("Id", Guid.NewGuid()), ("AccountId", IdOf(Old)), ("Kind", "s6-event-reward"), ("PendingCount", 1), ("Detail", """{"RewardId":"r","LoginName":"MiXed","Zen":5}""")).ConfigureAwait(false);
        }

        foreach (var (folder, database) in new[] { (string.Empty, Shared), ("s6", Databases[1]), ("s9", Databases[2]), ("arena", Databases[3]), ("classic", Databases[4]) })
        {
            var state = """{"version":1,"sections":{"mountChain":{"Accounts":{"MiXed":{"Unlocked":{}},"other":{"Unlocked":{}}}},"giftCodes":{"Owed":{"c1":[{"Reference":"giftcode:@database:a:mixed:goods"}]},"Log":[{"Login":"MiXed"}]},"news":{"Text":"MiXed"}}}""".Replace("@database", database, StringComparison.Ordinal);
            this.Write(Path.Combine(folder, "hnmo-state.json"), state);
            this.Write(Path.Combine(folder, "hnmo-state.json.bak"), state);
        }

        this.Write("hnmo-settings.json", """{"HostLoginName":"MiXed","HostGameAccounts":["MiXed"],"GiftDelegates":[{"LoginName":"MiXed","GameAccounts":["MiXed"]}]}""");
        this.Write("hnmo-worlds.json", """{"Transfers":[{"AccountLogin":"MiXed","OperatorName":"MiXed"}]}""");
        this.Write("test-accounts.json", """["MiXed","other"]""");
        this.Write("import-backups/b1.json", """{"CreatedAccountLogins":["other","MiXed"]}""");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(this.PathOf("hnmo-settings.json"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Assert.That(LoginRenameRequests.TryAdd(this._save, Old, New, "admin", DateTime.UtcNow), Is.True);
    }

    /// <summary>Removes the files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._save.Length > 0)
        {
            Directory.Delete(this._save, recursive: true);
        }
    }

    /// <summary>The new name is everywhere, the logs keep the old one, and nobody can take the old one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangesTheNameEverywhereAsync()
    {
        Assert.That(await this.StartAsync().ConfigureAwait(false), Is.True);

        var request = LoginRenameRequests.Read(this._save).Single();
        Assert.That((request.State, request.Backup), Is.EqualTo((LoginRenameState.Done, "backup-1")), request.Detail);
        var all = await this.SnapshotAsync().ConfigureAwait(false);
        var left = all.Split('\n').Where(l => l.Contains(Old, StringComparison.OrdinalIgnoreCase)).ToList();
        string[] stays =
        [
            "activityLog.entry", // a log
            "accounts.purgedTombstones", // the old name is kept
            "giftCodes.claims", // the character with the same name
            "Invited MiXed", // a log
            "\"Log\":[{\"Login\":\"MiXed\"}]", // a log
            "\"HostLoginName\"", // an admin, not a player
            "[{\"LoginName\":\"MiXed\",\"GameAccounts\":[\"FreshOne\"]}]", // an admin, whose player account changed
            "\"OperatorName\"", // an admin, not a player
        ];
        Assert.Multiple(async () =>
        {
            Assert.That(left.Where(l => !stays.Any(s => l.Contains(s, StringComparison.Ordinal))), Is.Empty);
            foreach (var name in Databases)
            {
                Assert.That(await this.TextAsync(name, "SELECT string_agg(\"LoginName\", ',' ORDER BY \"LoginName\") FROM data.\"Account\"").ConfigureAwait(false), Is.EqualTo("FreshOne,other"), name);
                Assert.That(await this.TextAsync(name, "SELECT payload_json::text FROM hnmo.player_feature_state WHERE feature = 'giftCodes.claims'").ConfigureAwait(false), Is.EqualTo("""["a:freshone", "a:other", "c:mixed"]"""), name);
                Assert.That(await this.TextAsync(name, "SELECT string_agg(concat_ws(' ', id, seller_login, item_json ->> 'heldByLogin', highest_bidder_login), ', ' ORDER BY id) FROM hnmo.item_auctions").ConfigureAwait(false), Is.EqualTo("sold FreshOne FreshOne other, wanted other other FreshOne"), name);
                Assert.That(await this.TextAsync(name, "SELECT string_agg(concat_ws(' ', id, recipient_login, item_json ->> 'heldByLogin'), ', ' ORDER BY id) FROM hnmo.item_auction_deliveries").ConfigureAwait(false), Is.EqualTo("d1 FreshOne other, d2 other FreshOne"), name);
                Assert.That(await this.TextAsync(name, "SELECT string_agg(id || ' ' || recipient_login, ', ' ORDER BY id) FROM hnmo.item_auction_payouts").ConfigureAwait(false), Is.EqualTo("p1 FreshOne, p2 other"), name);
                Assert.That(await this.TextAsync(name, "SELECT scope_id FROM hnmo.player_feature_state WHERE feature = 'itemStacks.account'").ConfigureAwait(false), Is.EqualTo(New), name);
                Assert.That(await this.TextAsync(name, $"SELECT count(*)::text FROM data.\"AssetOperation\" WHERE \"Id\" = '{GoodsId($"giftcode:{name}:a:freshone:goods")}'").ConfigureAwait(false), Is.EqualTo("1"), name + ": the goods would be given once more");
                Assert.That(await this.TextAsync(name, "SELECT \"Detail\" FROM data.\"AssetOperation\" WHERE \"PendingCount\" > 0").ConfigureAwait(false), Does.Contain("\"LoginName\":\"FreshOne\""), name);
            }

            Assert.That(await this.TextAsync(Shared, "SELECT string_agg(\"Reference\", ' ' ORDER BY \"Reference\") FROM data.\"CashShopCoinGrant\"").ConfigureAwait(false), Is.EqualTo($"invite:other:FreshOne topup:casso:77 vip:{IdOf(Old):N}:{Guid.Empty:N} welcome-freshone"));
            Assert.That(await this.TextAsync(Shared, "SELECT \"Reason\" FROM data.\"CashShopCoinGrant\" WHERE \"Reference\" LIKE 'vip%'").ConfigureAwait(false), Is.EqualTo("""{"Kind":"vip-wallet-v1","Intent":{"Plan":{"LoginName":"FRESHONE"},"Membership":{"LoginName":"FRESHONE"}}}"""));
            Assert.That(await this.TextAsync(Shared, "SELECT \"Points\"::text FROM data.\"HnmoArenaAccount\" WHERE \"Login\" = 'freshone'").ConfigureAwait(false), Is.EqualTo("70"));
            Assert.That(await this.TextAsync(Shared, "SELECT count(*)::text FROM data.\"HnmoLicensedLogin\"").ConfigureAwait(false), Is.EqualTo("0"));
            Assert.That(await this.TextAsync(Shared, "SELECT count(*)::text FROM data.\"HnmoSeasonLogin\"").ConfigureAwait(false), Is.EqualTo("0"));
            Assert.That(await this.TextAsync(Shared, "SELECT scope_id FROM hnmo.player_feature_state WHERE feature = 'accounts.purgedTombstones'").ConfigureAwait(false), Is.EqualTo("mixed"));
            Assert.That(await this.TextAsync(Shared, "SELECT scope_id FROM hnmo.player_feature_state WHERE feature = 'websiteTracker.optOut'").ConfigureAwait(false), Is.EqualTo(Convert.ToHexString(SHA256.HashData("FRESHONE"u8))));
            if (!OperatingSystem.IsWindows())
            {
                Assert.That(File.GetUnixFileMode(this.PathOf("hnmo-settings.json")), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "it has the host's passwords");
            }
        });

        Assert.That(LoginRenameRequests.TryAdd(this._save, New, Old, "admin", DateTime.UtcNow), Is.True);
        Assert.That(await this.StartAsync().ConfigureAwait(false), Is.True);
        Assert.That(LoginRenameRequests.Read(this._save)[^1].Reason, Is.EqualTo(LoginRenameReason.NameUsedBefore), "the old name is kept");
    }

    /// <summary>
    /// HNMO is ended before each step in turn: the seasons stay closed for this start, the next one goes on, and the end is
    /// the same as without a stop.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GoesOnAfterAStopAtEveryStepAsync()
    {
        var steps = new List<string>();
        Assert.That(await this.StartAsync(steps.Add).ConfigureAwait(false), Is.True);
        var expected = await this.SnapshotAsync().ConfigureAwait(false);
        Assert.That(steps, Has.Count.GreaterThan(20));
        for (var i = 0; i < steps.Count; i++)
        {
            this.TearDown();
            await this.SetUpAsync().ConfigureAwait(false);
            Assert.ThrowsAsync<OperationCanceledException>(() => this.StartAsync(StopAt(i, new OperationCanceledException())), steps[i]);
            Assert.That(await this.StartAsync().ConfigureAwait(false), Is.True, steps[i]);
            Assert.That(LoginRenameRequests.Read(this._save).Single().State, Is.EqualTo(LoginRenameState.Done), steps[i]);
            Assert.That(await this.SnapshotAsync().ConfigureAwait(false), Is.EqualTo(expected), steps[i]);
        }
    }

    /// <summary>
    /// Each step fails in turn: everything gets the old name again and the seasons open. The same when HNMO is ended while
    /// it takes the change back.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TakesEverythingBackWhenAStepFailsAsync()
    {
        var before = await this.SnapshotAsync().ConfigureAwait(false);
        var steps = new List<string>();
        Assert.That(await this.StartAsync(steps.Add).ConfigureAwait(false), Is.True);
        for (var i = 1; i < steps.Count - 1; i++)
        {
            this.TearDown();
            await this.SetUpAsync().ConfigureAwait(false);
            var isStoppedToo = i % 2 == 1;
            if (isStoppedToo)
            {
                var failure = StopAt(i, new IOException("disk"));
                var stop = StopAt(i + 1 + i, new OperationCanceledException());
                Assert.ThrowsAsync<OperationCanceledException>(
                    () => this.StartAsync(step =>
                    {
                        stop(step);
                        failure(step);
                    }),
                    steps[i]);
                Assert.That(LoginRenameRequests.Read(this._save).Single().State, Is.EqualTo(LoginRenameState.Undoing), steps[i]);
            }

            Assert.That(await this.StartAsync(isStoppedToo ? null : StopAt(i, new IOException("disk"))).ConfigureAwait(false), Is.True, steps[i]);
            var request = LoginRenameRequests.Read(this._save).Single();
            Assert.That((request.State, request.Reason, request.Detail), Is.EqualTo((LoginRenameState.Refused, LoginRenameReason.Failed, "disk")), steps[i]);
            Assert.That(await this.SnapshotAsync().ConfigureAwait(false), Is.EqualTo(before), steps[i]);
        }
    }

    /// <summary>When the way back fails too, the seasons stay closed until a later start has finished it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonsStayClosedWhileTheNameIsHalfChangedAsync()
    {
        var before = await this.SnapshotAsync().ConfigureAwait(false);
        var isChanged = false;
        Assert.That(await this.StartAsync(Fail).ConfigureAwait(false), Is.False);
        Assert.That(LoginRenameRequests.Read(this._save).Single().State, Is.EqualTo(LoginRenameState.Undoing));
        Assert.That(await this.StartAsync().ConfigureAwait(false), Is.True);
        Assert.That(await this.SnapshotAsync().ConfigureAwait(false), Is.EqualTo(before));

        void Fail(string step)
        {
            isChanged |= step.StartsWith("file", StringComparison.Ordinal);
            if (isChanged && !step.StartsWith("note", StringComparison.Ordinal))
            {
                throw new IOException("disk");
            }
        }
    }

    /// <summary>What stops the change before it starts: nothing is changed, the seasons open, and the host sees why.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="database">The database.</param>
    /// <param name="sql">What makes it impossible.</param>
    /// <returns>The task.</returns>
    [TestCase(LoginRenameReason.NameTaken, "_classic", "UPDATE data.\"Account\" SET \"LoginName\" = 'FRESHONE' WHERE \"LoginName\" = 'other'")]
    [TestCase(LoginRenameReason.TwoSpellings, "_s9", "UPDATE data.\"Account\" SET \"LoginName\" = 'MIXED' WHERE \"LoginName\" = 'other'")]
    [TestCase(LoginRenameReason.NotAPlayer, "", "UPDATE data.\"Account\" SET \"IsBot\" = true WHERE \"LoginName\" = 'MiXed'")]
    [TestCase(LoginRenameReason.NotAPlayer, "", "INSERT INTO hnmo.player_feature_state VALUES ('accounts.softDelete', 'mixed', '{\"loginName\":\"MiXed\"}', now())")]
    [TestCase(LoginRenameReason.NotAPlayer, "_s6", "INSERT INTO hnmo.shared_plugin_setting VALUES (gen_random_uuid(), true, '{\"ProofOfConceptAccounts\":\"bot1, mixed\"}', now())")]
    [TestCase(LoginRenameReason.NameUsedBefore, "", "INSERT INTO hnmo.player_feature_state VALUES ('accounts.purgedTombstones', 'freshone', '{}', now())")]
    [TestCase(LoginRenameReason.NameUsedBefore, "", "INSERT INTO data.\"HnmoArenaAccount\" (\"Login\") VALUES ('freshone')")]
    [TestCase(LoginRenameReason.NameUsedBefore, "", "UPDATE data.\"CashShopCoinGrant\" SET \"Reference\" = 'welcome-freshone' WHERE \"Reference\" = 'topup:casso:77'")]
    [TestCase(LoginRenameReason.NameUsedBefore, "_arena", "INSERT INTO hnmo.player_feature_state VALUES ('multiVault.storage', 'freshone:1', '{}', now())")]
    [TestCase(LoginRenameReason.PaymentOpen, "_s9", "INSERT INTO hnmo.player_feature_state VALUES ('playerStore.pendingSale', 'x', '{\"buyerLogin\":\"mixed\"}', now())")]
    [TestCase(LoginRenameReason.PaymentOpen, "", "INSERT INTO hnmo.player_feature_state VALUES ('vip', 'x', '{\"WalletIntents\":{\"a\":{\"Plan\":{\"LoginName\":\"MIXED\"}}},\"Payments\":{}}', now())")]
    [TestCase(LoginRenameReason.NotFound, "*", "DELETE FROM data.\"AssetOperation\"; DELETE FROM data.\"CashShopCoinGrant\"; DELETE FROM data.\"Account\" WHERE \"LoginName\" = 'MiXed'")]
    public async Task RefusesAsync(string reason, string database, string sql)
    {
        foreach (var name in database == "*" ? Databases : [Shared + database])
        {
            await this.RunAsync(name, sql).ConfigureAwait(false);
        }

        await this.AssertRefusedAsync(reason).ConfigureAwait(false);
    }

    /// <summary>A finished VIP purchase is no open payment.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FinishedVipPurchaseIsNoObstacleAsync()
    {
        await this.RowAsync(Shared, "vip", "x", """{"WalletIntents":{"a":{"Plan":{"LoginName":"MIXED"}}},"Payments":{"a":{}},"RemovalIntents":{"b":{"LoginName":"MIXED"}},"RemovedOperations":["b"]}""").ConfigureAwait(false);
        Assert.That(await this.StartAsync().ConfigureAwait(false), Is.True);
        Assert.That(LoginRenameRequests.Read(this._save).Single().State, Is.EqualTo(LoginRenameState.Done));
    }

    /// <summary>The same in the files: a damaged one, one where the new name is known, and a bank's report which waits.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="file">The file.</param>
    /// <param name="text">Its text.</param>
    /// <returns>The task.</returns>
    [TestCase(LoginRenameReason.CannotRead, "s9/hnmo-state.json", "{\"sections\":")]
    [TestCase(LoginRenameReason.NameUsedBefore, "classic/hnmo-state.json", """{"sections":{"mountChain":{"Accounts":{"freshone":{}}}}}""")]
    [TestCase(LoginRenameReason.PaymentOpen, "topup-reports/a.json", """{"body":"NAP mixed 50000"}""")]
    [TestCase(LoginRenameReason.PaymentOpen, "s6/hnmo-state.json", """{"sections":{"jewelBank":{"PendingWithdrawals":[{"LoginName":"MiXed"}]}}}""")]
    public async Task RefusesForAFileAsync(string reason, string file, string text)
    {
        this.Write(file, text);
        await this.AssertRefusedAsync(reason).ConfigureAwait(false);
    }

    /// <summary>Without a backup the change doesn't start, but one which was interrupted goes on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NeedsABackupOnlyToStartAsync()
    {
        await this.AssertRefusedAsync(LoginRenameReason.NoBackup, backup: null).ConfigureAwait(false);
        Assert.That(LoginRenameRequests.TryAdd(this._save, Old, New, "admin", DateTime.UtcNow), Is.True);
        Assert.ThrowsAsync<OperationCanceledException>(() => this.StartAsync(StopAt(3, new OperationCanceledException())));
        Assert.That(await this.StartAsync(backup: null).ConfigureAwait(false), Is.True);
        Assert.That(LoginRenameRequests.Read(this._save)[^1].State, Is.EqualTo(LoginRenameState.Done));
    }

    /// <summary>With a damaged list nobody knows whether a change is half done.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DamagedListKeepsTheSeasonsClosedAsync()
    {
        this.Write(LoginRenameRequests.FileName, "{");
        Assert.That(await this.StartAsync().ConfigureAwait(false), Is.False);
    }

    private static Action<string> StopAt(int number, Exception exception)
    {
        var count = 0;
        return _ =>
        {
            if (count++ == number)
            {
                throw exception;
            }
        };
    }

    private static Guid IdOf(string login) => new(MD5.HashData(Encoding.UTF8.GetBytes(login)));

    private static Guid GoodsId(string reference) => new(SHA256.HashData(Encoding.UTF8.GetBytes("giftcode:goods:" + reference)).AsSpan(0, 16));

    private string PathOf(string file) => Path.Combine(this._save, file);

    private void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.PathOf(file))!);
        File.WriteAllText(this.PathOf(file), text);
    }

    private Task<bool> StartAsync(Action<string>? beforeStep = null, string? backup = "backup-1")
        => new LoginNameRun(new NpgsqlConnectionStringBuilder(this._server) { Database = Shared }.ConnectionString, this._save, this.PathOf("hnmo-settings.json"), NullLogger.Instance) { BeforeStep = beforeStep }
            .RunAsync(backup, CancellationToken.None);

    private async Task AssertRefusedAsync(string reason, string? backup = "backup-1")
    {
        var before = await this.SnapshotAsync().ConfigureAwait(false);
        Assert.That(await this.StartAsync(backup: backup).ConfigureAwait(false), Is.True, "HNMO starts with the old name");
        var request = LoginRenameRequests.Read(this._save).Single();
        Assert.That((request.State, request.Reason), Is.EqualTo((LoginRenameState.Refused, reason)), request.Detail);
        Assert.That(await this.SnapshotAsync().ConfigureAwait(false), Is.EqualTo(before));
    }

    /// <summary>Everything in the databases and files as one text, without the times, versions and random ids.</summary>
    private async Task<string> SnapshotAsync()
    {
        var all = new StringBuilder();
        foreach (var name in Databases)
        {
            foreach (var sql in new[]
                     {
                         "SELECT \"Id\" || ' ' || \"LoginName\" FROM data.\"Account\"",
                         "SELECT \"Reference\" || ' ' || coalesce(\"Reason\", '') FROM data.\"CashShopCoinGrant\"",
                         "SELECT CASE WHEN \"PendingCount\" > 0 THEN 'waiting' ELSE \"Id\"::text END || ' ' || coalesce(\"Detail\", '') FROM data.\"AssetOperation\"",
                         "SELECT \"Login\" || ' ' || \"Points\" FROM data.\"HnmoArenaAccount\"",
                         "SELECT concat_ws(' ', id, seller_login, highest_bidder_login, item_json) FROM hnmo.item_auctions",
                         "SELECT concat_ws(' ', id, bidder_login) FROM hnmo.item_auction_bids",
                         "SELECT concat_ws(' ', id, recipient_login, item_json) FROM hnmo.item_auction_deliveries",
                         "SELECT concat_ws(' ', id, recipient_login) FROM hnmo.item_auction_payouts",
                         "SELECT feature || ' ' || scope_id || ' ' || (payload_json - 'purgedAtUtc')::text FROM hnmo.player_feature_state WHERE jsonb_typeof(payload_json) = 'object'",
                         "SELECT feature || ' ' || scope_id || ' ' || payload_json::text FROM hnmo.player_feature_state WHERE jsonb_typeof(payload_json) <> 'object'",
                     })
            {
                all.AppendLine(name).AppendLine(await this.TextAsync(name, $"SELECT string_agg(t, E'\\n' ORDER BY t) FROM ({sql}) AS x(t)").ConfigureAwait(false));
            }
        }

        foreach (var file in Directory.GetFiles(this._save, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(LoginRenameRequests.FileName, StringComparison.Ordinal) && !f.EndsWith(".lock", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var text = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            try
            {
                // One line for each property at the top, whatever the file's own lines.
                text = JsonNode.Parse(text) is JsonObject json ? string.Join('\n', json.Select(p => $"\"{p.Key}\": {p.Value?.ToJsonString()}")) : JsonNode.Parse(text)!.ToJsonString();
            }
            catch (System.Text.Json.JsonException)
            {
                // A damaged one is compared as it is.
            }

            all.AppendLine(Path.GetRelativePath(this._save, file)).AppendLine(text);
        }

        return all.ToString();
    }

    private Task GrantAsync(string reference, string? reason)
        => this.InsertAsync(Shared, "data", "CashShopCoinGrant", ("Id", Guid.NewGuid()), ("AccountId", IdOf(Old)), ("Reference", reference), ("Reason", reason));

    private async Task RowAsync(string database, string feature, string scope, string json)
    {
        await using var connection = await this.OpenAsync(database).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("INSERT INTO hnmo.player_feature_state VALUES (@f, @s, @j::jsonb, now())", connection);
        command.Parameters.AddWithValue("f", feature);
        command.Parameters.AddWithValue("s", scope);
        command.Parameters.AddWithValue("j", json);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>Inserts a row; the other columns which need a value get an empty one.</summary>
    private async Task InsertAsync(string database, string schema, string table, params (string Column, object? Value)[] values)
    {
        await using var connection = await this.OpenAsync(database).ConfigureAwait(false);
        var needed = new List<(string Column, string Empty)>();
        await using (var read = new NpgsqlCommand($"SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = '{schema}' AND table_name = '{table}' AND is_nullable = 'NO' AND column_default IS NULL", connection))
        await using (var reader = await read.ExecuteReaderAsync().ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                var empty = reader.GetString(1) switch
                {
                    "boolean" => "false",
                    "uuid" => "gen_random_uuid()",
                    var type when type.StartsWith("timestamp", StringComparison.Ordinal) => "now()",
                    var type when type.StartsWith("character", StringComparison.Ordinal) || type == "text" => "''",
                    _ => "0",
                };
                needed.Add((reader.GetString(0), empty));
            }
        }

        needed.RemoveAll(n => values.Any(v => v.Column == n.Column));
        var columns = values.Select(static v => v.Column).Concat(needed.Select(static n => n.Column)).Select(static c => $"\"{c}\"");
        var parameters = values.Select(static (_, i) => $"@p{i}").Concat(needed.Select(static n => n.Empty));
        await using var command = new NpgsqlCommand($"INSERT INTO {schema}.\"{table}\" ({string.Join(',', columns)}) VALUES ({string.Join(',', parameters)})", connection);
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.Add(new NpgsqlParameter($"p{i}", values[i].Value ?? DBNull.Value));
        }

        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<string> TextAsync(string database, string sql)
    {
        await using var connection = await this.OpenAsync(database).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as string ?? string.Empty;
    }

    private async Task RunAsync(string database, string sql)
    {
        await using var connection = await this.OpenAsync(database).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<NpgsqlConnection> OpenAsync(string database)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._server) { Database = database }.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        return connection;
    }
}
