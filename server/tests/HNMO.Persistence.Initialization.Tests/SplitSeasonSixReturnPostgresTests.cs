// <copyright file="SplitSeasonSixReturnPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// Tests the move of Season 6.3 into its own database and the way back with a real PostgreSQL server,
/// gated by <c>HNMO_TEST_POSTGRES=1</c> (matching <see cref="SplitSeasonSixMigratorPostgresTests"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class SplitSeasonSixReturnPostgresTests
{
    private const string Legacy = "00000000-0000-0000-0000-000000000010";
    private const string Deleted = "00000000-0000-0000-0000-000000000011";
    private const string NewShared = "0198aaaa-0000-7000-8000-000000000012";
    private const string NewRealm = "0198bbbb-0000-7000-8000-000000000013";
    private const string WebsiteOnly = "0198aaaa-0000-7000-8000-000000000014";
    private const string Bot = "0198bbbb-0000-7000-8000-000000000015";

    private string? _template;

    private string _shared = null!;

    private string _realm = null!;

    private string _save = null!;

    /// <summary>Creates the reusable template database once for all tests in this fixture.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            return;
        }

        var (template, _) = SplitSeasonSixMigratorPostgresTests.BuildIsolatedDatabasePair();
        this._template = template;
        await PostgresBootstrap.CreateDatabaseAsync(this._template, CancellationToken.None).ConfigureAwait(false);
        await using (var ef = new EntityDataContext { ConnectionStringOverride = this._template })
        {
            await ef.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(this._template).ConfigureAwait(false);
        await PostgresMissedWelcomeCoins.SkipOnNewDatabaseAsync(this._template).ConfigureAwait(false); // as on every server of 1.0.8
        await SplitSeasonSixMigratorPostgresTests.SeedSampleLegacyRowsAsync(this._template).ConfigureAwait(false);
        await RunAsync(
            this._template,
            $"""
             DELETE FROM data."CashShopCoinGrant";
             DELETE FROM hnmo.shared_plugin_setting;
             INSERT INTO data."HnmoArenaAccount" ("Login", "Points") VALUES ('legacy1', 77);
             INSERT INTO config."CharacterClass" SELECT (json_populate_record(NULL::config."CharacterClass", {RowJson("config", "CharacterClass", "'Id', '00000000-0000-0000-0000-0000000000c1', 'GameConfigurationId', '00000000-0000-0000-0000-000000000001'")})).*;
             """).ConfigureAwait(false);
        await AddAccountAsync(this._template, Deleted, "deleted").ConfigureAwait(false);
        await RunAsync(this._template, $"""UPDATE data."Account" SET "VaultId" = '{NewId(Legacy, "a0")}' WHERE "Id" = '{Legacy}';""", $"""INSERT INTO data."ItemStorage" ("Id", "Money") VALUES ('{NewId(Legacy, "a0")}', 500);""").ConfigureAwait(false);
        await AddCharacterAsync(this._template, Legacy, "Hero", 1000).ConfigureAwait(false);
        await AddCharacterAsync(this._template, Deleted, "Ghost", 2000).ConfigureAwait(false);
        await RunAsync(
            this._template,
            $"""
             INSERT INTO guild."Guild" ("Id", "Name", "Score") VALUES ('00000000-0000-0000-0000-0000000000d1', 'Guild', 1);
             INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status") VALUES ('{NewId(Legacy, "c0")}', '00000000-0000-0000-0000-0000000000d1', 128), ('{NewId(Deleted, "c0")}', '00000000-0000-0000-0000-0000000000d1', 0);
             INSERT INTO friend."Friend" ("Id", "CharacterId", "FriendId", "Accepted", "RequestOpen") VALUES (gen_random_uuid(), '{NewId(Legacy, "c0")}', '{NewId(Deleted, "c0")}', true, false);
             INSERT INTO data."LetterHeader" ("Id", "ReceiverId", "CharacterId", "LetterDate", "ReadFlag") VALUES ('00000000-0000-0000-0000-0000000000e1', '{NewId(Deleted, "c0")}', '{NewId(Deleted, "c0")}', now(), false);
             INSERT INTO data."LetterBody" SELECT (json_populate_record(NULL::data."LetterBody", {RowJson("data", "LetterBody", "'Id', gen_random_uuid(), 'HeaderId', '00000000-0000-0000-0000-0000000000e1', 'SenderAppearanceId', NULL")})).*;
             """).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
    }

    /// <summary>Drops the reusable template database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        if (this._template is null)
        {
            return;
        }

        await SplitSeasonSixMigratorPostgresTests.DropDatabaseIfExistsAsync(this._template).ConfigureAwait(false);
        this._template = null;
    }

    /// <summary>Clones a fresh shared database with a played world from the template database.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        (this._shared, this._realm) = SplitSeasonSixMigratorPostgresTests.BuildIsolatedDatabasePair();
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-return-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._save);
        await CloneDatabaseFromTemplateAsync(this._template!, this._shared).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(this._save, "hnmo-state.json"), """{ "version": 1, "sections": { "events": { "count": 1 }, "hostPause": { "on": false }, "s9Events": { "x": 1 } } }""").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(this._save, "hnmo-worlds.json"), """{ "Worlds": [ "one" ] }""").ConfigureAwait(false);
    }

    private static async Task CloneDatabaseFromTemplateAsync(string templateConnectionString, string targetConnectionString)
    {
        var templateName = Name(templateConnectionString);
        var targetName = Name(targetConnectionString);
        var adminConnStr = With(targetConnectionString, "postgres");
        await using var conn = new NpgsqlConnection(adminConnStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var killCmd = new NpgsqlCommand(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{templateName.Replace("'", "''", StringComparison.Ordinal)}' AND pid <> pg_backend_pid();",
            conn);
        await killCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{targetName}\" TEMPLATE \"{templateName}\";", conn);
        await createCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>Removes the databases and files.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        if (this._shared is null)
        {
            return;
        }

        foreach (var old in await this.ListOldAsync().ConfigureAwait(false))
        {
            await SplitSeasonSixMigratorPostgresTests.DropDatabaseIfExistsAsync(With(this._shared, old.Name)).ConfigureAwait(false);
        }

        foreach (var season in new[] { "s9", "arena", "classic" })
        {
            await SplitSeasonSixMigratorPostgresTests.DropDatabaseIfExistsAsync(this.SeasonOf(season)).ConfigureAwait(false);
        }

        await SplitSeasonSixMigratorPostgresTests.DropDatabaseIfExistsAsync(this._realm).ConfigureAwait(false);
        await SplitSeasonSixMigratorPostgresTests.DropDatabaseIfExistsAsync(this._shared).ConfigureAwait(false);
        Directory.Delete(this._save, true);
    }

    /// <summary>
    /// What was played, bought and changed in the new mode is there after the way back, for accounts of both times; what
    /// was deleted stays deleted; and the data of the other realms isn't touched.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EverythingOfTheNewModeComesBackAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await this.PlayInTheNewModeAsync().ConfigureAwait(false);

        var result = await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false);

        Assert.That(result.Returned, Is.True);
        var old = await this.ListOldAsync().ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(this._shared);
        await conn.OpenAsync().ConfigureAwait(false);
        async Task<string> TextAsync(string sql)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToString(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture)!;
        }

        var account = await TextAsync($"""SELECT concat_ws('|', "PasswordHash", "WCoinC", "WCoinP", "GoblinPoints", "VaultPassword", "TimeZone") FROM data."Account" WHERE "Id" = '{Legacy}'""").ConfigureAwait(false);
        // Sorted by the character codes: the sorting of a language differs between the databases.
        var characters = await TextAsync("""SELECT string_agg(a."LoginName" || ':' || c."Name" || ':' || c."Experience", ',' ORDER BY c."Name" COLLATE "C") FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" """).ConfigureAwait(false);
        var accounts = await TextAsync("""SELECT string_agg("LoginName", ',' ORDER BY "LoginName" COLLATE "C") FROM data."Account" """).ConfigureAwait(false);
        var newId = await TextAsync("""SELECT "Id" FROM data."Account" WHERE "LoginName" = 'newbie'""").ConfigureAwait(false);
        var items = await TextAsync("""SELECT string_agg(COALESCE(c."Name", a."LoginName") || ':' || i."ItemSlot", ',' ORDER BY i."ItemSlot", c."Name" COLLATE "C") FROM data."Item" i LEFT JOIN data."Character" c ON c."InventoryId" = i."ItemStorageId" LEFT JOIN data."Account" a ON a."VaultId" = i."ItemStorageId" """).ConfigureAwait(false);
        var vaults = await TextAsync("""SELECT string_agg(a."LoginName" || ':' || s."Money", ',' ORDER BY a."LoginName" COLLATE "C") FROM data."Account" a JOIN data."ItemStorage" s ON s."Id" = a."VaultId" """).ConfigureAwait(false);
        var jewels = await TextAsync("""SELECT a."LoginName" || ':' || j."Count" FROM data."JewelBankBalance" j JOIN data."Account" a ON a."Id" = j."AccountId" """).ConfigureAwait(false);
        var grants = await TextAsync("""SELECT string_agg("Reference" || ':' || ("AppliedAt" IS NOT NULL), ',' ORDER BY "Reference" COLLATE "C") FROM data."CashShopCoinGrant" """).ConfigureAwait(false);
        var reason = await TextAsync("""SELECT "Reason" FROM data."CashShopCoinGrant" WHERE "Reference" LIKE 'vipdaily:%2026-12-23' """).ConfigureAwait(false);
        var features = await TextAsync("""SELECT string_agg(feature || ':' || scope_id || ':' || (payload_json ->> 'v'), ',' ORDER BY feature COLLATE "C", scope_id COLLATE "C") FROM hnmo.player_feature_state WHERE payload_json ? 'v'""").ConfigureAwait(false);
        var operations = await TextAsync("""SELECT string_agg("Kind" || ':' || "PendingCount", ',' ORDER BY "Kind" COLLATE "C") FROM data."AssetOperation" """).ConfigureAwait(false);
        var guild = await TextAsync("""SELECT count(*) || ':' || (SELECT "Score" FROM guild."Guild") || ':' || (SELECT count(*) FROM friend."Friend") || ':' || (SELECT count(*) FROM data."LetterBody") FROM guild."GuildMember" """).ConfigureAwait(false);
        var arena = await TextAsync("""SELECT "Login" || ':' || "Points" FROM data."HnmoArenaAccount" """).ConfigureAwait(false);
        var ledger = await TextAsync("SELECT status FROM hnmo.hnmo_split_migration").ConfigureAwait(false);
        var chat = await TextAsync("SELECT string_agg(text, ',' ORDER BY id) FROM hnmo.chat_log").ConfigureAwait(false);
        var newN = NewShared.Replace("-", string.Empty, StringComparison.Ordinal);
        var state = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(this._save, "hnmo-state.json")).ConfigureAwait(false))!["sections"]!;
        Assert.Multiple(() =>
        {
            Assert.That(account, Is.EqualTo("newhash|500|31|50|1234|7"), "password and coins of the shared database, vault password of the realm");
            Assert.That(characters, Is.EqualTo("bot1:BotHero:5,legacy1:Hero:9000,newbie:NewHero:10"));
            Assert.That(accounts, Is.EqualTo("bot1,legacy1,newbie,website"));
            Assert.That(newId, Is.EqualTo(NewShared));
            Assert.That(items, Is.EqualTo("BotHero:12,Hero:12,NewHero:12,Hero:13,website:20"));
            Assert.That(vaults, Is.EqualTo("legacy1:900,website:5"));
            Assert.That(jewels, Is.EqualTo("newbie:3"));
            Assert.That(grants, Is.EqualTo($"manual:2:false,vip-daily:s6:{newN}:2026-12-22:false,vipdaily:{newN}:2026-12-22:true,vipdaily:{newN}:2026-12-23:false"), "each coin is paid once");
            Assert.That(reason, Does.Contain(NewShared).And.Not.Contain(NewRealm));
            Assert.That(features, Is.EqualTo($"accounts.softDelete:x:shared,moderation.ban:x:shared,multiVault.account:{newN}:realm"));
            Assert.That(operations, Is.EqualTo("realm:0,shared:0"));
            Assert.That(guild, Is.EqualTo("1:99:0:0"), "the guild, without the deleted character, its friends and letters");
            Assert.That(arena, Is.EqualTo("legacy1:77"));
            Assert.That(ledger, Is.EqualTo(SplitSeasonSixMigrator.StatusRolledBack));
            Assert.That(chat, Is.EqualTo("hello,later"));
            Assert.That(state["events"]!["count"]!.GetValue<int>(), Is.EqualTo(2), "changed by Season 6.3");
            Assert.That(state["hostPause"]!["on"]!.GetValue<bool>(), Is.True, "changed by the shared programs");
            Assert.That(state["s9Events"], Is.Not.Null);
            Assert.That(File.ReadAllText(Path.Combine(this._save, "hnmo-worlds.json")), Does.Contain("two"));
            Assert.That(File.Exists(Path.Combine(this._save, "s6", "hnmo-state.json")), Is.False);
            Assert.That(old.Select(o => o.Database), Is.EquivalentTo(new[] { Name(this._shared), Name(this._realm) }), "both databases are kept");
            Assert.That(old.All(o => o.SizeBytes > 0), Is.True);
        });

        // And it can move again, with the current data.
        await conn.CloseAsync().ConfigureAwait(false);
        await this.MoveAsync().ConfigureAwait(false);
        Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'NewHero'""").ConfigureAwait(false), Is.EqualTo(10));
        Assert.That(await File.ReadAllTextAsync(Path.Combine(this._save, "s6", "hnmo-state.json")).ConfigureAwait(false), Does.Contain("\"count\": 2"));
    }

    /// <summary>An account in the bin keeps its characters both ways, so the host can still restore it, and nobody can sign in with it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnAccountInTheBinKeepsItsCharactersAsync()
    {
        const int banned = (int)HNMO.DataModel.Entities.AccountState.Banned;
        const string bin = "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'accounts.softDelete' AND scope_id = 'legacy1'";
        var state = $"""SELECT count(*) FROM data."Account" WHERE "Id" = '{Legacy}' AND "State" = {banned}""";
        var hero = $"""SELECT count(*) FROM data."Character" WHERE "Name" = 'Hero' AND "AccountId" = '{Legacy}'""";
        await RunAsync(
            this._shared,
            $$"""
             UPDATE data."Account" SET "State" = {{banned}} WHERE "Id" = '{{Legacy}}';
             INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('accounts.softDelete', 'legacy1', '{}', now()) ON CONFLICT DO NOTHING;
             """).ConfigureAwait(false);

        await this.MoveAsync().ConfigureAwait(false);
        var moved = (await CountAsync(this._realm, hero).ConfigureAwait(false), await CountAsync(this._shared, state).ConfigureAwait(false), await CountAsync(this._shared, bin).ConfigureAwait(false));
        await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false);
        var back = (await CountAsync(this._shared, hero).ConfigureAwait(false), await CountAsync(this._shared, state).ConfigureAwait(false), await CountAsync(this._shared, bin).ConfigureAwait(false));

        Assert.That(moved, Is.EqualTo((1, 1, 1)));
        Assert.That(back, Is.EqualTo((1, 1, 1)));
    }

    /// <summary>
    /// Settings of the whole server which were changed in the new mode are used by the old mode after the way back, and
    /// the next move starts with what was set last.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedSettingsComeBackAsync()
    {
        const string changed = "0198cccc-0000-7000-8000-000000000001";
        const string added = "0198cccc-0000-7000-8000-000000000002";
        const string own = "0198cccc-0000-7000-8000-000000000003";
        await RunAsync(
            this._shared,
            $"""
             INSERT INTO config."PlugInConfiguration" ("Id", "GameConfigurationId", "TypeId", "IsActive", "CustomConfiguration") VALUES
             (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '{changed}', true, 'before'),
             (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '{own}', true, 'before');
             """).ConfigureAwait(false);
        await this.MoveAsync().ConfigureAwait(false);
        await PostgresBootstrap.EnsureSharedSchemaAsync(this._shared).ConfigureAwait(false);
        await RunAsync(this._shared, $"INSERT INTO hnmo.shared_plugin_setting VALUES ('{changed}', false, 'after', now()), ('{added}', true, NULL, now());").ConfigureAwait(false);
        await RunAsync(this._realm, $"""UPDATE config."PlugInConfiguration" SET "CustomConfiguration" = 'realm' WHERE "TypeId" = '{own}';""").ConfigureAwait(false);

        await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false);

        async Task<long> RowsAsync(string type, string where) => await CountAsync(this._shared, $"""SELECT count(*) FROM config."PlugInConfiguration" WHERE "TypeId" = '{type}' AND "GameConfigurationId" = '00000000-0000-0000-0000-000000000001' AND {where}""").ConfigureAwait(false);
        Assert.That(await RowsAsync(changed, "NOT \"IsActive\" AND \"CustomConfiguration\" = 'after'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await RowsAsync(added, "\"IsActive\" AND \"CustomConfiguration\" IS NULL").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await RowsAsync(own, "\"CustomConfiguration\" = 'realm'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._shared, "SELECT count(*) FROM hnmo.shared_plugin_setting").ConfigureAwait(false), Is.Zero);
    }

    /// <summary>The way back changes nothing when it can't be completed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFailedReturnChangesNothingAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await this.PlayInTheNewModeAsync().ConfigureAwait(false);

        // A second account with the same name: its rows can't be given to one shared account.
        await RunAsync(this._realm, """DROP INDEX IF EXISTS data."IX_Account_LoginName"; DROP INDEX IF EXISTS data.ix_account_login_name_lower;""").ConfigureAwait(false);
        await AddAccountAsync(this._realm, "0198bbbb-0000-7000-8000-000000000099", "Newbie").ConfigureAwait(false);

        Assert.That(async () => await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Throws.InstanceOf<Exception>());

        Assert.Multiple(async () =>
        {
            Assert.That(await CountAsync(this._shared, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1000));
            Assert.That(await CountAsync(this._shared, "SELECT count(*) FROM hnmo.hnmo_split_migration WHERE status = 'completed'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(9000));
            Assert.That(await File.ReadAllTextAsync(Path.Combine(this._save, "hnmo-state.json")).ConfigureAwait(false), Does.Not.Contain("\"count\": 2"));
            Assert.That(File.Exists(Path.Combine(this._save, "s6", "hnmo-state.json")), Is.True);
            Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty, "the unused copies don't pile up");
        });
        Assert.That(await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.AccountWithTwoPartners, "newbie")).Or.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.AccountWithTwoPartners, "Newbie, newbie")).Or.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.AccountWithTwoPartners, "newbie, Newbie")));
    }

    /// <summary>A login name which was changed in the shared account list keeps its characters, vault and letters on the way back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARenamedAccountKeepsItsCharactersOnTheWayBackAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await RunAsync(this._shared, $"""UPDATE data."Account" SET "LoginName" = 'renamed' WHERE "Id" = '{Legacy}';""").ConfigureAwait(false);
        await RunAsync(this._realm, """UPDATE data."Character" SET "Experience" = 9000 WHERE "Name" = 'Hero';""").ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));

        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" = 'renamed' AND c."Name" = 'Hero' AND c."Experience" = 9000""").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._shared, """SELECT s."Money" FROM data."Account" a JOIN data."ItemStorage" s ON s."Id" = a."VaultId" WHERE a."LoginName" = 'renamed'""").ConfigureAwait(false), Is.EqualTo(500));
        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM data."LetterHeader" """).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM data."Account" """).ConfigureAwait(false), Is.EqualTo(2));
    }

    /// <summary>
    /// An account which only Season 6.3 has, and which nobody deleted, isn't dropped with its characters: the way back names
    /// it and changes nothing. That is what an account import into this season's database left, and a login name which was
    /// changed for an account that got its own id in Season 6.3.
    /// </summary>
    /// <param name="isRenamed">Whether the login name was changed; else the account was imported.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnAccountWithoutPartnerStopsTheWayBackAsync(bool isRenamed)
    {
        await this.MoveAsync().ConfigureAwait(false);
        await AddAccountAsync(this._realm, NewRealm, "newbie").ConfigureAwait(false);
        await AddCharacterAsync(this._realm, NewRealm, "NewHero", 10).ConfigureAwait(false);
        if (isRenamed)
        {
            await AddAccountAsync(this._shared, NewShared, "othername").ConfigureAwait(false);
        }

        var result = await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.AccountWithoutPartner, "newbie")));
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.True);
        Assert.That(await CountAsync(this._realm, """SELECT count(*) FROM data."Character" WHERE "Name" = 'NewHero'""").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM data."Character" WHERE "Name" IN ('Hero', 'Ghost')""").ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty);

        // What the message asks for: an account with exactly this login name.
        await RunAsync(this._shared, $"""DELETE FROM data."Account" WHERE "Id" = '{NewShared}';""").ConfigureAwait(false);
        await AddAccountAsync(this._shared, NewShared, "newbie").ConfigureAwait(false);
        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));
        Assert.That(await CountAsync(this._shared, $"""SELECT count(*) FROM data."Character" WHERE "Name" = 'NewHero' AND "AccountId" = '{NewShared}'""").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>A table which this version doesn't know isn't left behind silently, in either direction.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnknownTableStopsTheMoveAndTheWayBackAsync()
    {
        const string create = "CREATE TABLE hnmo.something_new (id int);";
        await RunAsync(this._shared, create).ConfigureAwait(false);
        Assert.That(await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.UnknownTable, "hnmo.something_new")));
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);

        await RunAsync(this._shared, "DROP TABLE hnmo.something_new;").ConfigureAwait(false);
        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));

        await RunAsync(this._realm, create).ConfigureAwait(false);
        Assert.That(await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.UnknownTable, "hnmo.something_new")));
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.True);
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A row which refers to nothing stops the move before the new mode begins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ABrokenReferenceStopsTheMoveAsync()
    {
        await RunAsync(this._shared, $"""SET session_replication_role = replica; UPDATE data."Character" SET "InventoryId" = gen_random_uuid() WHERE "Name" = 'Hero';""").ConfigureAwait(false);

        var result = await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Detail, Does.Contain("Character"));
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);
        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM data."Character" """).ConfigureAwait(false), Is.EqualTo(2));
    }

    /// <summary>
    /// A server which starts by itself, without the launcher, doesn't take over an old copy either: the shared database can have
    /// been played on since it was made.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AStaleCopyIsNeverTakenOverAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await SplitSeasonSixMigratorPostgresTests.SetLedgerStatusAsync(this._shared, SplitSeasonSixMigrator.StatusCopyCommitted).ConfigureAwait(false);
        await RunAsync(this._shared, """UPDATE data."Character" SET "Experience" = 1500 WHERE "Name" = 'Hero';""").ConfigureAwait(false);

        var result = await SplitSeasonSixMigrator.MigrateIfNeededAsync(new SplitSeasonSixMigrationOptions(this._shared, this._realm, true, true, SaveDirectory: this._save)).ConfigureAwait(false);

        Assert.That(result.Outcome, Is.EqualTo(SplitMigrationOutcome.Migrated));
        Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1500));
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Has.Count.EqualTo(1), "the old copy is set aside");
    }

    /// <summary>Nobody can play while the world comes back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheReturnIsRefusedWhileAProgramIsConnectedAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await using var program = new NpgsqlConnection(this._shared);
        await program.OpenAsync().ConfigureAwait(false);

        Assert.That(
            async () => await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false),
            Throws.InstanceOf<PostgresException>().With.Property("SqlState").EqualTo("55006"));
        Assert.That(await CountAsync(this._shared, "SELECT count(*) FROM hnmo.hnmo_split_migration WHERE status = 'completed'").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>There is nothing to bring back when Season 6.3 never moved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheReturnDoesNothingWithoutAMoveAsync()
    {
        var result = await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false);
        Assert.That(result.Returned, Is.False);
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A database which a newer version changed isn't touched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheReturnIsRefusedForANewerDatabaseAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await RunAsync(this._realm, """INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('29990101000000_Later', '99.0');""").ConfigureAwait(false);

        Assert.That(async () => await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Throws.InvalidOperationException.With.Message.Contains("29990101000000_Later"));
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// A move which was interrupted starts over with the current data, whatever it left behind, and keeps the half copy.
    /// </summary>
    /// <param name="status">The status which the interrupted move left.</param>
    /// <returns>The task.</returns>
    [TestCase(SplitSeasonSixMigrator.StatusInProgress)]
    [TestCase(SplitSeasonSixMigrator.StatusCopyCommitted)]
    [TestCase(SplitSeasonSixMigrator.StatusFailed)]
    public async Task AnInterruptedMoveStartsOverWithTheCurrentDataAsync(string status)
    {
        await this.MoveAsync().ConfigureAwait(false);
        await SplitSeasonSixMigratorPostgresTests.SetLedgerStatusAsync(this._shared, status).ConfigureAwait(false);

        // The games opened on the shared database again.
        await RunAsync(this._shared, """UPDATE data."Character" SET "Experience" = 1500 WHERE "Name" = 'Hero';""").ConfigureAwait(false);

        await this.MoveAsync().ConfigureAwait(false);

        var old = await this.ListOldAsync().ConfigureAwait(false);
        Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1500));
        Assert.That(old.Select(o => o.Database), Is.EqualTo(new[] { Name(this._realm) }));
        Assert.That(await CountAsync(With(this._shared, old[0].Name), """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1000));
    }

    /// <summary>
    /// The bank details scenario: the host changes a setting on the Shared Host's panel while the move fails, corrects it in the
    /// old mode, and the next move works. The correction counts, for every season.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettingsOfAFailedMoveDontComeBackLaterAsync()
    {
        const string bank = "c4f1a7d2-3b8e-4e59-9a16-7d2e5b3c8f41";
        await this.AddSeasonNineAsync().ConfigureAwait(false);
        await this.AddSettingAsync(this._shared, bank, "account 1").ConfigureAwait(false);
        await this.AddSettingAsync(this.SeasonNine, bank, "account 1").ConfigureAwait(false);
        await RunAsync(this._shared, $"INSERT INTO hnmo.shared_plugin_setting VALUES ('{bank}', true, 'account 2', now());").ConfigureAwait(false);
        await this.FailMovesAsync("RAISE EXCEPTION 'power cut';", "completed").ConfigureAwait(false);
        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.False);

        // The old mode starts: the change isn't lost, and the table is empty.
        Assert.That(await SharedSettingsTransfer.BringBackAsync(this._shared).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await SettingAsync(this._shared, bank).ConfigureAwait(false), Is.EqualTo("account 2"));
        Assert.That(await SettingAsync(this.SeasonNine, bank).ConfigureAwait(false), Is.EqualTo("account 2"));

        await RunAsync(this._shared, $"""UPDATE config."PlugInConfiguration" SET "CustomConfiguration" = 'account 3' WHERE "TypeId" = '{bank}';""").ConfigureAwait(false);
        await RunAsync(this._shared, "DROP TRIGGER fail_move ON hnmo.hnmo_split_migration;").ConfigureAwait(false);
        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));
        Assert.That(await CountAsync(this._shared, "SELECT count(*) FROM hnmo.shared_plugin_setting").ConfigureAwait(false), Is.Zero);
        Assert.That(await SettingAsync(this._shared, bank).ConfigureAwait(false), Is.EqualTo("account 3"), "The Shared Host reads this one while its table is empty.");
    }

    /// <summary>
    /// With Season 6.3 off, its data doesn't move. What the host set on the Shared Host's panel is there after the way back.
    /// </summary>
    /// <param name="hasWorld">Whether there is a Season 6.3 world at all.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SettingsComeBackWhileSeasonSixIsOffAsync(bool hasWorld)
    {
        const string name = "5b7e2c1a-9d43-4f6e-8a21-3c0f7d9b4e62";
        const string website = "7a3e9c51-2d84-4b6f-9e07-51c8d2a4f6b3";
        await this.AddSeasonNineAsync().ConfigureAwait(false);
        await this.AddSettingAsync(this.SeasonNine, name, "old name").ConfigureAwait(false);
        await this.AddSettingAsync(this.SeasonNine, website, "website").ConfigureAwait(false);
        if (hasWorld)
        {
            await this.AddSettingAsync(this._shared, website, "stale").ConfigureAwait(false);
        }
        else
        {
            await RunAsync(this._shared, """TRUNCATE config."GameConfiguration" CASCADE;""").ConfigureAwait(false);
        }

        // The Shared Host starts: Season 9 was the main season, so its settings are the ones the host knows.
        Assert.That(await SharedSettingsTransfer.TakeOverFromPrimarySeasonAsync(this._shared, "s9").ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(await SharedSettingsTransfer.TakeOverFromPrimarySeasonAsync(this._shared, "s9").ConfigureAwait(false), Is.Zero);
        var store = new PostgresSharedPlugInSettingsStore(this._shared);
        Assert.That((await store.GetAsync(Guid.Parse(name)).ConfigureAwait(false))!.CustomConfiguration, Is.EqualTo("old name"));
        if (!hasWorld)
        {
            Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.NothingToMove));
        }

        await store.UpsertAsync(new HNMO.Interfaces.SharedPlugInSettingRecord(Guid.Parse(name), true, "new name", DateTime.UtcNow)).ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.True);

        Assert.That(await SettingAsync(this.SeasonNine, name).ConfigureAwait(false), Is.EqualTo("new name"));
        Assert.That(await SettingAsync(this.SeasonNine, website).ConfigureAwait(false), Is.EqualTo("website"));
        Assert.That(await SettingAsync(this._shared, name).ConfigureAwait(false), Is.EqualTo(hasWorld ? "new name" : null));
        Assert.That(await SettingAsync(this._shared, website).ConfigureAwait(false), Is.EqualTo(hasWorld ? "stale" : null), "Nobody changed it, so Season 6.3 keeps its own.");
        Assert.That(await CountAsync(this._shared, "SELECT count(*) FROM hnmo.shared_plugin_setting").ConfigureAwait(false), Is.Zero);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Both parts of the activity log, the Shared Host's bans and bank transfers, and what Season 6.3 wrote itself (news, gift
    /// codes, second passwords) are there after the way back.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BothPartsOfTheDataComeBackAsync()
    {
        const string insert = "INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES";
        await RunAsync(this._shared, $$"""{{insert}} ('activityLog.entry', 'before', '{"v":0}', now()), ('giftBox.send', 'gone', '{"v":0}', now());""").ConfigureAwait(false);
        await this.MoveAsync().ConfigureAwait(false);
        await RunAsync(this._shared, $$"""{{insert}} ('activityLog.entry', 'panel', '{"v":1}', now()), ('moderation.ban', 'y', '{"v":1}', now());""").ConfigureAwait(false);
        await RunAsync(this._realm, $$"""DELETE FROM hnmo.player_feature_state WHERE scope_id = 'gone'; {{insert}} ('activityLog.entry', 'game', '{"v":2}', now()), ('giftBox.send', 'x', '{"v":2}', now());""").ConfigureAwait(false);
        var shared = Path.Combine(this._save, "hnmo-state.json");
        var realm = Path.Combine(this._save, "s6", "hnmo-state.json");
        await SetSectionsAsync(shared, ("bankTopUps", "\"open\""), ("bankTopUpReceipts", "\"paid\""), ("websiteMail", "\"mail\"")).ConfigureAwait(false);
        await SetSectionsAsync(realm, ("news", "\"post\""), ("giftCodes", "\"code\""), ("accountSafety", "\"locks\"")).ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));

        async Task<long> RowsAsync(string feature, string scope) => await CountAsync(this._shared, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = '{feature}' AND scope_id = '{scope}'").ConfigureAwait(false);
        foreach (var (feature, scope) in new[] { ("activityLog.entry", "before"), ("activityLog.entry", "panel"), ("activityLog.entry", "game"), ("moderation.ban", "y"), ("giftBox.send", "x") })
        {
            Assert.That(await RowsAsync(feature, scope).ConfigureAwait(false), Is.EqualTo(1), $"{feature} {scope}");
        }

        Assert.That(await RowsAsync("giftBox.send", "gone").ConfigureAwait(false), Is.Zero);
        var sections = JsonNode.Parse(await File.ReadAllTextAsync(shared).ConfigureAwait(false))!["sections"]!.AsObject();
        Assert.That(
            new[] { "bankTopUps", "bankTopUpReceipts", "websiteMail", "news", "giftCodes", "accountSafety" }.Select(k => (string?)sections[k]),
            Is.EqualTo(new[] { "open", "paid", "mail", "post", "code", "locks" }));
    }

    /// <summary>If both sides changed the same data, nothing is dropped silently: the way back stops and names it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DataWhichWasChangedTwiceStopsTheWayBackAsync()
    {
        const string insert = "INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES";
        await this.MoveAsync().ConfigureAwait(false);
        await RunAsync(this._shared, $$"""{{insert}} ('multiVault.account', 'x', '{"v":1}', now());""").ConfigureAwait(false);
        await RunAsync(this._realm, $$"""{{insert}} ('multiVault.account', 'x', '{"v":2}', now());""").ConfigureAwait(false);

        Assert.That(await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false), Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.ChangedTwice, "multiVault.account")));

        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.account' AND payload_json::text LIKE '%1%'""").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._realm, """SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.account' AND payload_json::text LIKE '%2%'""").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// A try which fails or loses the connection, also after the copy was committed, leaves the shared database as it was; the
    /// next one works with the data of that time. A copy which can be deleted at once doesn't stay on the disk.
    /// </summary>
    /// <param name="status">The step which fails.</param>
    /// <param name="losesConnection">Whether the connection is lost.</param>
    /// <returns>The task.</returns>
    [TestCase("copy_committed", false)]
    [TestCase("copy_committed", true)]
    [TestCase("completed", false)]
    [TestCase("completed", true)]
    public async Task AMoveWhichFailsAfterTheCommitIsRepeatedAsync(string status, bool losesConnection)
    {
        await this.FailMovesAsync(losesConnection ? "PERFORM pg_terminate_backend(pg_backend_pid());" : "RAISE EXCEPTION 'no';", status).ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.False);

        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);
        Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._realm).ConfigureAwait(false), Is.EqualTo(losesConnection));
        await RunAsync(this._shared, """DROP TRIGGER fail_move ON hnmo.hnmo_split_migration; UPDATE data."Character" SET "Experience" = 1500 WHERE "Name" = 'Hero';""").ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));
        Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1500));
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Has.Count.EqualTo(losesConnection ? 1 : 0));
    }

    /// <summary>The way back which loses the connection at its commit changes nothing, and works the next time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWayBackWhichLosesTheConnectionIsRepeatedAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await RunAsync(this._realm, """UPDATE data."Character" SET "Experience" = 9000 WHERE "Name" = 'Hero';""").ConfigureAwait(false);
        await this.FailMovesAsync("PERFORM pg_terminate_backend(pg_backend_pid());", "rolled_back", "CONSTRAINT TRIGGER fail_move AFTER UPDATE", "DEFERRABLE INITIALLY DEFERRED").ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.False);

        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.True);
        Assert.That(await CountAsync(this._shared, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1000));
        await RunAsync(this._shared, "DROP TRIGGER fail_move ON hnmo.hnmo_split_migration;").ConfigureAwait(false);
        await Task.Delay(1100).ConfigureAwait(false); // the names of the copies have the second

        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));
        Assert.That(await CountAsync(this._shared, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(9000));
    }

    /// <summary>Two moves at once: one does it, the other one waits and finds it done.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoMovesAtOnceMoveOnceAsync()
    {
        var results = await Task.WhenAll(
            WorldDataMove.MoveAsync(this._shared, this._realm, this._save),
            WorldDataMove.MoveAsync(this._shared, this._realm, this._save)).ConfigureAwait(false);

        Assert.That(results.Select(r => r.Reason), Is.EquivalentTo(new[] { WorldDataMoveReason.Moved, WorldDataMoveReason.AlreadyDone }));
        Assert.That(await this.ListOldAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await CountAsync(this._realm, """SELECT "Experience" FROM data."Character" WHERE "Name" = 'Hero'""").ConfigureAwait(false), Is.EqualTo(1000));
    }

    /// <summary>The databases of Season 9, the Arena and Classic next to it aren't touched by the move and the way back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheOtherSeasonsAreNotTouchedAsync()
    {
        await this.AddSeasonNineAsync().ConfigureAwait(false);
        foreach (var season in new[] { "arena", "classic" })
        {
            await RunAsync(this._shared, $"CREATE DATABASE \"{Name(this.SeasonOf(season))}\" TEMPLATE \"{Name(this.SeasonNine)}\";").ConfigureAwait(false);
        }

        await this.MoveAsync().ConfigureAwait(false);
        await this.PlayInTheNewModeAsync().ConfigureAwait(false);
        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));

        foreach (var season in new[] { "s9", "arena", "classic" })
        {
            Assert.That(await CountAsync(this.SeasonOf(season), """SELECT "Experience" FROM data."Character" WHERE "Name" = 'NineHero'""").ConfigureAwait(false), Is.EqualTo(42), season);
            Assert.That(await CountAsync(this.SeasonOf(season), """SELECT count(*) FROM data."Account" """).ConfigureAwait(false), Is.EqualTo(1), season);
        }
    }

    /// <summary>Daily VIP coins which weren't paid before the move are paid once, by the shared database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenDailyCoinsAreOnlyPaidByTheSharedDatabaseAsync()
    {
        await RunAsync(this._shared, $"""INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "CoinType", "CreatedAt", "Reference") VALUES (gen_random_uuid(), '{Legacy}', 10, 0, now(), 'vipdaily:{Legacy.Replace("-", string.Empty, StringComparison.Ordinal)}:2026-12-22');""").ConfigureAwait(false);

        await this.MoveAsync().ConfigureAwait(false);

        const string open = """SELECT count(*) FROM data."CashShopCoinGrant" WHERE "AppliedAt" IS NULL""";
        Assert.That(await CountAsync(this._shared, open).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAsync(this._realm, open).ConfigureAwait(false), Is.Zero);
        Assert.That(await CountAsync(this._realm, """SELECT count(*) FROM data."CashShopCoinGrant" """).ConfigureAwait(false), Is.EqualTo(1), "so that it can't be claimed twice");
    }

    /// <summary>
    /// A host without Season 6.3 changes the mode without a copy. When Season 6.3 is played for the first time after that,
    /// its world comes back too.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWorldWhichBeganInTheNewModeComesBackAsync()
    {
        await RunAsync(this._shared, """UPDATE data."Account" SET "VaultId" = NULL; """).ConfigureAwait(false);
        await RunAsync(this._shared, """TRUNCATE config."GameConfiguration", data."Character", data."ItemStorage", guild."Guild", friend."Friend" CASCADE;""").ConfigureAwait(false);
        await RunAsync(this._shared, """DELETE FROM data."Account"; """).ConfigureAwait(false);
        await AddAccountAsync(this._shared, Legacy, "legacy1").ConfigureAwait(false);

        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.NothingToMove));
        Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._realm).ConfigureAwait(false), Is.False);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.True, "an older version must not make a second world");

        // Back at once: nothing to bring.
        Assert.That((await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.True);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);

        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Ok, Is.True);
        await PostgresBootstrap.CreateDatabaseAsync(this._realm, CancellationToken.None).ConfigureAwait(false);
        await using (var ef = new EntityDataContext { ConnectionStringOverride = this._realm })
        {
            await ef.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(this._realm).ConfigureAwait(false);
        await SplitSeasonSixMigratorPostgresTests.SeedSampleLegacyRowsAsync(this._realm).ConfigureAwait(false);

        var result = await WorldDataMove.MoveBackAsync(this._shared, this._realm, this._save).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new WorldDataMoveResult(true, WorldDataMoveReason.Moved)));
        Assert.That(await CountAsync(this._shared, """SELECT count(*) FROM config."GameConfiguration" """).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>Coins which are on their way between two seasons stop the move before anything is written.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenCoinTransfersStopTheMoveAsync()
    {
        await RunAsync(this._shared, "CREATE TABLE prepared_test (id int);").ConfigureAwait(false);
        try
        {
            await RunAsync(this._shared, "BEGIN; INSERT INTO prepared_test VALUES (1); PREPARE TRANSACTION 'hnmo-return-test';").ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == "55000")
        {
            Assert.Ignore("max_prepared_transactions is 0 here.");
        }

        try
        {
            var result = await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(new WorldDataMoveResult(false, WorldDataMoveReason.OpenCoinTransfers, "1")));
            Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._realm).ConfigureAwait(false), Is.False);
            Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);
        }
        finally
        {
            await RunAsync(this._shared, "ROLLBACK PREPARED 'hnmo-return-test';").ConfigureAwait(false);
        }

        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.Moved));
        Assert.That((await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.AlreadyDone));
    }

    /// <summary>
    /// Without prepared transactions no season could start after the move, so it isn't begun. Runs only on a PostgreSQL with
    /// <c>max_prepared_transactions = 0</c>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutPreparedTransactionsNothingIsMovedAsync()
    {
        if (await ConnectionConfigurator.DetectPreparedTransactionsAsync(this._shared, CancellationToken.None).ConfigureAwait(false) != 0)
        {
            Assert.Ignore("max_prepared_transactions isn't 0 here.");
        }

        var result = await WorldDataMove.MoveAsync(this._shared, this._realm, this._save).ConfigureAwait(false);

        Assert.That(result.Reason, Is.EqualTo(WorldDataMoveReason.NoPreparedTransactions));
        Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._realm).ConfigureAwait(false), Is.False);
        Assert.That(await WorldDataMoveGuard.IsMovedAsync(this._shared).ConfigureAwait(false), Is.False);
    }

    /// <summary>A database user without the needed rights is named before anything is written.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingRightsStopTheMoveAsync()
    {
        var role = "hnmo_move_" + Guid.NewGuid().ToString("N")[..8];
        await RunAsync(this._shared, $"CREATE ROLE {role} LOGIN PASSWORD 'x';").ConfigureAwait(false);
        try
        {
            await RunAsync(this._shared, $"GRANT USAGE ON SCHEMA hnmo TO {role};").ConfigureAwait(false);
            var user = new NpgsqlConnectionStringBuilder(this._shared) { Username = role, Password = "x" }.ConnectionString;

            Assert.That((await WorldDataMove.MoveAsync(user, With(user, Name(this._realm)), this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.NoRights));
            await RunAsync(this._shared, $"ALTER ROLE {role} CREATEDB;").ConfigureAwait(false);
            Assert.That((await WorldDataMove.MoveAsync(user, With(user, Name(this._realm)), this._save).ConfigureAwait(false)).Reason, Is.EqualTo(WorldDataMoveReason.NoRights));
            Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._realm).ConfigureAwait(false), Is.False);
        }
        finally
        {
            await RunAsync(this._shared, $"DROP OWNED BY {role}; DROP ROLE {role};").ConfigureAwait(false);
        }
    }

    /// <summary>Only databases which were set aside can be deleted as old worlds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyOldWorldsCanBeDeletedAsync()
    {
        await this.MoveAsync().ConfigureAwait(false);
        await SplitSeasonSixReturn.ReturnAsync(this._shared, this._realm, this._save).ConfigureAwait(false);
        var names = new[] { Name(this._shared), Name(this._realm) };
        var old = await this.ListOldAsync().ConfigureAwait(false);

        Assert.That(await OldWorldDatabase.DeleteAsync(this._shared, Name(this._shared), names).ConfigureAwait(false), Is.False);
        Assert.That(await OldWorldDatabase.DeleteAsync(this._shared, "postgres", names).ConfigureAwait(false), Is.False);
        Assert.That(await OldWorldDatabase.DeleteAsync(this._shared, old[0].Name, names).ConfigureAwait(false), Is.True);
        Assert.That((await this.ListOldAsync().ConfigureAwait(false)).Select(o => o.Name), Is.EqualTo(new[] { old[1].Name }));
        Assert.That(await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(this._shared).ConfigureAwait(false), Is.True);
    }

    private static string Name(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString).Database!;

    private static string With(string connectionString, string database) => new NpgsqlConnectionStringBuilder(connectionString) { Database = database, Pooling = false }.ConnectionString;

    /// <summary>An id which belongs to an account, e.g. of its vault.</summary>
    private static string NewId(string accountId, string kind) => accountId[..^4] + kind + accountId[^2..];

    /// <summary>SQL of a JSON row with zero values for all columns which need one.</summary>
    private static string RowJson(string schema, string table, string values) => $"""
        (SELECT json_object_agg(key, value) FROM (
            SELECT column_name::text AS key, to_json(CASE WHEN udt_name IN ('varchar', 'text') THEN '' WHEN udt_name = 'bool' THEN 'false' WHEN udt_name = 'uuid' THEN '00000000-0000-0000-0000-000000000000' WHEN udt_name = 'bytea' THEN '\x' WHEN udt_name IN ('timestamptz', 'interval') THEN CASE udt_name WHEN 'interval' THEN '0' ELSE '2026-01-01' END ELSE '0' END) AS value
            FROM information_schema.columns
            WHERE table_schema = '{schema}' AND table_name = '{table}' AND is_nullable = 'NO' AND NOT json_build_object({values})::jsonb ? column_name
            UNION ALL SELECT key, value FROM json_each(json_build_object({values}))) c)
        """;

    private static Task AddAccountAsync(string connectionString, string id, string login)
        => RunAsync(connectionString, $"""INSERT INTO data."Account" SELECT (json_populate_record(NULL::data."Account", {RowJson("data", "Account", $"'Id', '{id}', 'LoginName', '{login}', 'PasswordHash', 'hash'")})).*;""");

    private static Task AddCharacterAsync(string connectionString, string accountId, string name, int experience)
        => RunAsync(
            connectionString,
            $"""
             INSERT INTO data."ItemStorage" ("Id", "Money") VALUES ('{NewId(accountId, "b0")}', 1);
             INSERT INTO data."Item" SELECT (json_populate_record(NULL::data."Item", {RowJson("data", "Item", $"'Id', gen_random_uuid(), 'ItemStorageId', '{NewId(accountId, "b0")}', 'ItemSlot', 12")})).*;
             INSERT INTO data."Character" SELECT (json_populate_record(NULL::data."Character", {RowJson("data", "Character", $"'Id', '{NewId(accountId, "c0")}', 'AccountId', '{accountId}', 'InventoryId', '{NewId(accountId, "b0")}', 'CharacterClassId', '00000000-0000-0000-0000-0000000000c1', 'Name', '{name}', 'Experience', {experience}")})).*;
             """);

    private static async Task RunAsync(string connectionString, params string[] reversedSql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        foreach (var sql in reversedSql.Reverse())
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private static async Task<int> CountAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        return await SplitSeasonSixMigratorPostgresTests.ScalarIntAsync(conn, sql).ConfigureAwait(false);
    }

    private string SeasonNine => this.SeasonOf("s9");

    private static async Task<string?> SettingAsync(string connectionString, string type)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"""SELECT "CustomConfiguration" FROM config."PlugInConfiguration" WHERE "TypeId" = '{type}';""", conn);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }

    private static async Task SetSectionsAsync(string path, params (string Key, string Json)[] sections)
    {
        var state = JsonNode.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false))!;
        foreach (var (key, json) in sections)
        {
            state["sections"]![key] = JsonNode.Parse(json);
        }

        await File.WriteAllTextAsync(path, state.ToJsonString()).ConfigureAwait(false);
    }

    private string SeasonOf(string season) => With(this._shared, HNMO.Interfaces.HnmoSeasonInstance.DatabaseNameFor(season, Name(this._shared)));

    private async Task AddSettingAsync(string connectionString, string type, string settings)
        => await RunAsync(connectionString, $"""INSERT INTO config."PlugInConfiguration" ("Id", "GameConfigurationId", "TypeId", "IsActive", "CustomConfiguration") VALUES (gen_random_uuid(), '00000000-0000-0000-0000-000000000001', '{type}', true, '{settings}');""").ConfigureAwait(false);

    /// <summary>Makes a step of the move fail, as the database sees it.</summary>
    private async Task FailMovesAsync(string how, string status, string kind = "TRIGGER fail_move BEFORE UPDATE", string when = "")
    {
        await using (var conn = new NpgsqlConnection(this._shared))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var ledger = new NpgsqlCommand(SplitSeasonSixMigrator.LedgerSchemaSql, conn);
            await ledger.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await RunAsync(
            this._shared,
            $"""
             CREATE OR REPLACE FUNCTION hnmo.fail_move() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN {how} RETURN NEW; END $f$;
             CREATE {kind} ON hnmo.hnmo_split_migration {when} FOR EACH ROW WHEN (NEW.status = '{status}') EXECUTE FUNCTION hnmo.fail_move();
             ALTER TABLE hnmo.hnmo_split_migration ENABLE ALWAYS TRIGGER fail_move;
             """).ConfigureAwait(false);
    }

    private async Task AddSeasonNineAsync()
    {
        await PostgresBootstrap.CreateDatabaseAsync(this.SeasonNine, CancellationToken.None).ConfigureAwait(false);
        await using (var ef = new EntityDataContext { ConnectionStringOverride = this.SeasonNine })
        {
            await ef.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(this.SeasonNine).ConfigureAwait(false);
        await SplitSeasonSixMigratorPostgresTests.SeedSampleLegacyRowsAsync(this.SeasonNine).ConfigureAwait(false);
        await RunAsync(this.SeasonNine, $"""INSERT INTO config."CharacterClass" SELECT (json_populate_record(NULL::config."CharacterClass", {RowJson("config", "CharacterClass", "'Id', '00000000-0000-0000-0000-0000000000c1', 'GameConfigurationId', '00000000-0000-0000-0000-000000000001'")})).*;""").ConfigureAwait(false);
        await AddCharacterAsync(this.SeasonNine, Legacy, "NineHero", 42).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
    }

    private async Task MoveAsync()
    {
        var result = await SplitSeasonSixMigrator.MigrateIfNeededAsync(new SplitSeasonSixMigrationOptions(this._shared, this._realm, true, true, SaveDirectory: this._save, StartOver: true)).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(SplitMigrationOutcome.Migrated));
    }

    private Task<System.Collections.Generic.IReadOnlyList<OldWorldDatabaseInfo>> ListOldAsync()
        => OldWorldDatabase.ListAsync(this._shared, [Name(this._shared), Name(this._realm)]);

    private async Task PlayInTheNewModeAsync()
    {
        // The shared programs: passwords, coins, registrations, deletions, bans.
        await AddAccountAsync(this._shared, NewShared, "newbie").ConfigureAwait(false);
        await AddAccountAsync(this._shared, WebsiteOnly, "website").ConfigureAwait(false);
        var newN = NewShared.Replace("-", string.Empty, StringComparison.Ordinal);
        await RunAsync(
            this._shared,
            $$"""
             UPDATE data."Account" SET "PasswordHash" = 'newhash', "WCoinC" = 500, "WCoinP" = 31 WHERE "Id" = '{{Legacy}}';
             DELETE FROM data."LetterBody";
             DELETE FROM data."Account" WHERE "Id" = '{{Deleted}}';
             INSERT INTO data."ItemStorage" ("Id", "Money") VALUES ('{{NewId(WebsiteOnly, "a0")}}', 5);
             INSERT INTO data."Item" SELECT (json_populate_record(NULL::data."Item", {{RowJson("data", "Item", $"'Id', gen_random_uuid(), 'ItemStorageId', '{NewId(WebsiteOnly, "a0")}', 'ItemSlot', 20")}})).*;
             UPDATE data."Account" SET "VaultId" = '{{NewId(WebsiteOnly, "a0")}}' WHERE "Id" = '{{WebsiteOnly}}';
             INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "CoinType", "CreatedAt", "Reference") VALUES
                 (gen_random_uuid(), '{{NewShared}}', 10, 0, now(), 'vip-daily:s6:{{newN}}:2026-12-22'),
                 (gen_random_uuid(), '{{Legacy}}', 10, 0, now(), 'manual:2');
             INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "PendingCount", "Source", "CreatedAt") VALUES (gen_random_uuid(), '{{Legacy}}', 'shared', '', 0, 'website', now());
             INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('moderation.ban', 'x', '{"v":"shared"}', now()), ('accounts.softDelete', 'x', '{"v":"shared"}', now()), ('accounts.purgedTombstones', 'deleted', '{}', now());
             """).ConfigureAwait(false);

        // Season 6.3: the new account got another id when it entered, and there are bots.
        await AddAccountAsync(this._realm, NewRealm, "newbie").ConfigureAwait(false);
        await AddCharacterAsync(this._realm, NewRealm, "NewHero", 10).ConfigureAwait(false);
        await AddAccountAsync(this._realm, Bot, "bot1").ConfigureAwait(false);
        await AddCharacterAsync(this._realm, Bot, "BotHero", 5).ConfigureAwait(false);
        var realmN = NewRealm.Replace("-", string.Empty, StringComparison.Ordinal);
        await RunAsync(
            this._realm,
            $$"""
             UPDATE data."Account" SET "IsBot" = true WHERE "Id" = '{{Bot}}';
             UPDATE data."Account" SET "VaultPassword" = '1234', "TimeZone" = 7, "WCoinC" = 1 WHERE "Id" = '{{Legacy}}';
             UPDATE data."ItemStorage" SET "Money" = 900 WHERE "Id" = '{{NewId(Legacy, "a0")}}';
             UPDATE data."Character" SET "Experience" = 9000 WHERE "Name" = 'Hero';
             INSERT INTO data."Item" SELECT (json_populate_record(NULL::data."Item", {{RowJson("data", "Item", $"'Id', gen_random_uuid(), 'ItemStorageId', '{NewId(Legacy, "b0")}', 'ItemSlot', 13")}})).*;
             UPDATE guild."Guild" SET "Score" = 99;
             INSERT INTO data."JewelBankBalance" ("Id", "AccountId", "JewelKey", "Count") VALUES (gen_random_uuid(), '{{NewRealm}}', 'bless', 3);
             INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "PendingCount", "Source", "CreatedAt") VALUES (gen_random_uuid(), '{{NewRealm}}', 'realm', '', 0, 'game', now());
             INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "CoinType", "CreatedAt", "Reference", "Reason") VALUES
                 (gen_random_uuid(), '{{NewRealm}}', 10, 0, now(), 'vipdaily:{{realmN}}:2026-12-22', '{"AccountId":"{{NewRealm}}"}'),
                 (gen_random_uuid(), '{{NewRealm}}', 10, 0, now(), 'vipdaily:{{realmN}}:2026-12-23', '{"AccountId":"{{NewRealm}}"}');
             INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('multiVault.account', '{{realmN}}', '{"v":"realm"}', now()), ('moderation.ban', 'x', '{"v":"old"}', now());
             INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, text) VALUES (now(), 0, 'Lorencia', 'NewHero', '{{NewRealm}}', 0, 'later');
             """).ConfigureAwait(false);

        var state = Path.Combine(this._save, "hnmo-state.json");
        await File.WriteAllTextAsync(state, (await File.ReadAllTextAsync(state).ConfigureAwait(false)).Replace("\"on\": false", "\"on\": true", StringComparison.Ordinal)).ConfigureAwait(false);
        var realmState = Path.Combine(this._save, "s6", "hnmo-state.json");
        await File.WriteAllTextAsync(realmState, (await File.ReadAllTextAsync(realmState).ConfigureAwait(false)).Replace("\"count\": 1", "\"count\": 2", StringComparison.Ordinal)).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(this._save, "s6", "hnmo-worlds.json"), """{ "Worlds": [ "one", "two" ] }""").ConfigureAwait(false);
    }
}
