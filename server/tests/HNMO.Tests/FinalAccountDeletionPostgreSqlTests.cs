// <copyright file="FinalAccountDeletionPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// The final deletion of an account with a database per season, against a real PostgreSQL server: the shared database, two
/// seasons as copies of it, and two seasons which never ran. It runs where <c>HNMO_TEST_POSTGRES</c> is set.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class FinalAccountDeletionPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const string Login = "test0";

    private const string GuildAndLetterSql = """
        CREATE TEMP TABLE mine AS SELECT c."Id", row_number() OVER (ORDER BY c."Id") AS nr FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" = 'test0';
        CREATE TEMP TABLE others AS SELECT c."Id", row_number() OVER (ORDER BY c."Id") AS nr FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" <> 'test0';
        INSERT INTO guild."Guild" ("Id", "Name", "Score") VALUES ('00000000-0000-0000-0000-0000000000b1', 'Together', 0), ('00000000-0000-0000-0000-0000000000b2', 'Alone', 0);
        INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status") SELECT "Id", '00000000-0000-0000-0000-0000000000b1', 2 FROM mine WHERE nr = 1;
        INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status") SELECT "Id", '00000000-0000-0000-0000-0000000000b1', 1 FROM others WHERE nr <= 2;
        INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status") SELECT "Id", '00000000-0000-0000-0000-0000000000b2', 2 FROM mine WHERE nr = 2;
        INSERT INTO friend."Friend" ("Id", "CharacterId", "FriendId", "Accepted", "RequestOpen") SELECT '00000000-0000-0000-0000-0000000000c1', o."Id", m."Id", true, false FROM mine m, others o WHERE m.nr = 1 AND o.nr = 1;
        INSERT INTO data."AppearanceData" ("Id", "Pose", "FullAncientSetEquipped") VALUES ('00000000-0000-0000-0000-0000000000d1', 0, false);
        INSERT INTO data."LetterHeader" ("Id", "ReceiverId", "LetterDate", "ReadFlag", "SenderName", "Subject") SELECT '00000000-0000-0000-0000-0000000000d2', "Id", now(), false, 'x', 'y' FROM mine WHERE nr = 1;
        INSERT INTO data."LetterBody" ("Id", "HeaderId", "SenderAppearanceId", "Message", "Animation", "Rotation") VALUES ('00000000-0000-0000-0000-0000000000d3', '00000000-0000-0000-0000-0000000000d2', '00000000-0000-0000-0000-0000000000d1', 'z', 0, 0);
        """;

    private static readonly string[] Seasons = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic];

    private string Template => new NpgsqlConnectionStringBuilder(this.DatabaseConnection).Database!;

    private string Shared => this.Template + "_x";

    private string Server => new NpgsqlConnectionStringBuilder(this.DatabaseConnection) { Database = "postgres", Pooling = false }.ConnectionString;

    private PostgresFinalAccountDeletion Deletion => new(this.ConnectionOf(null), NullLogger<PostgresFinalAccountDeletion>.Instance);

    /// <summary>Makes the shared database and two seasons as copies of the test's database.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task CreateDatabasesAsync()
    {
        await this.DropDatabasesAsync().ConfigureAwait(false);
        foreach (var season in Seasons.Append(null))
        {
            await ExecuteAsync(this.Server, $"CREATE DATABASE \"{this.NameOf(season)}\" TEMPLATE \"{this.Template}\"").ConfigureAwait(false);
        }

        await this.SetStateAsync(AccountState.Banned).ConfigureAwait(false);
    }

    /// <summary>Drops the copies.</summary>
    /// <returns>A task.</returns>
    [TearDown]
    public async Task DropDatabasesAsync()
    {
        if (this.HasDatabase)
        {
            NpgsqlConnection.ClearAllPools();
            foreach (var season in Seasons.Append(null))
            {
                await ExecuteAsync(this.Server, $"DROP DATABASE IF EXISTS \"{this.NameOf(season)}\" WITH (FORCE)").ConfigureAwait(false);
            }
        }
    }

    /// <summary>Everything of the account is gone in each season, and nothing of anybody else.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletesTheAccountInEverySeasonAsync()
    {
        foreach (var season in Seasons)
        {
            await ExecuteAsync(this.ConnectionOf(season), GuildAndLetterSql).ConfigureAwait(false);
        }

        var before = await this.CountAsync(Seasons[0]).ConfigureAwait(false);
        var others = await this.ScalarAsync(Seasons[0], "SELECT count(*) FROM data.\"Character\" c JOIN data.\"Account\" a ON a.\"Id\" = c.\"AccountId\" WHERE a.\"LoginName\" <> 'test0'").ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync("TEST0").ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));
        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{Login}'").ConfigureAwait(false), Is.Zero);
        foreach (var season in Seasons)
        {
            var after = await this.CountAsync(season).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(after.Accounts, Is.EqualTo(before.Accounts - 1), season);
                Assert.That(after.Orphans, Is.EqualTo(before.Orphans), "no storage, item, letter or appearance without an owner stays behind");
                Assert.That(after.Letters, Is.Zero, "the letters of the deleted characters");
            });
            Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM data.\"Character\" c JOIN data.\"Account\" a ON a.\"Id\" = c.\"AccountId\"").ConfigureAwait(false), Is.EqualTo(others));
            Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM data.\"Character\" WHERE \"AccountId\" IS NULL").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM friend.\"Friend\"").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM guild.\"Guild\" WHERE \"Name\" = 'Alone'").ConfigureAwait(false), Is.Zero, "an empty guild goes");
            Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM guild.\"GuildMember\" m JOIN guild.\"Guild\" g ON g.\"Id\" = m.\"GuildId\" WHERE g.\"Name\" = 'Together' AND m.\"Status\" = 2").ConfigureAwait(false), Is.EqualTo(1), "another member leads the guild");
        }

        // Again, as after an interruption at the very end.
        Assert.That(await this.Deletion.DeleteAsync(Login).ConfigureAwait(false), Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));
    }

    /// <summary>Vault pages which aren't in use and items which didn't fit go too, but never those of another account.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletesItemsKeptOutsideTheAccountAsync()
    {
        var season = Seasons[0];
        await ExecuteAsync(this.ConnectionOf(season), PostgresBootstrap.SharedSchemaSql + """
            INSERT INTO data."ItemStorage" ("Id", "Money") VALUES ('00000000-0000-0000-0000-0000000000e1', 5), ('00000000-0000-0000-0000-0000000000e2', 6);
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc)
            SELECT 'multiVault.account', 'TEST0', jsonb_build_object('StorageIds', jsonb_build_object('0', a."VaultId", '1', '00000000-0000-0000-0000-0000000000e1', '2', (SELECT "VaultId" FROM data."Account" WHERE "LoginName" = 'test1'))), now()
            FROM data."Account" a WHERE a."LoginName" = 'test0';
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('multiVault.account', 'test01', '{"StorageIds":{"1":"00000000-0000-0000-0000-0000000000e2"}}', now()),
                ('multiVault.storage', 'test0:1', '{}', now()), ('multiVault.storage', 'test01:1', '{}', now()),
                ('itemStacks.account', 'test0', '{}', now()),
                ('storage.overflow.items', 'test0|someone|Inventory', '[]', now()), ('storage.overflow.items', 'test01|someone|Inventory', '[]', now()),
                ('gm.permissions', 'test0', '{}', now());
            """).ConfigureAwait(false);

        Assert.That(await this.Deletion.DeleteAsync(Login).ConfigureAwait(false), Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));

        Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM data.\"ItemStorage\" WHERE \"Id\" = '00000000-0000-0000-0000-0000000000e1'").ConfigureAwait(false), Is.Zero, "the second page");
        Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM data.\"ItemStorage\" WHERE \"Id\" = '00000000-0000-0000-0000-0000000000e2'").ConfigureAwait(false), Is.EqualTo(1), "a page of test01");
        Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = 'test1' AND \"VaultId\" IS NOT NULL").ConfigureAwait(false), Is.EqualTo(1), "a wrong id never takes another account's vault");
        Assert.That(await this.ScalarAsync(season, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature <> 'gm.permissions'").ConfigureAwait(false), Is.EqualTo(3), "the rows of test01");
    }

    /// <summary>A login which may not open the database of another season gets told so, and nothing is deleted.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RefusedAccessIsToldApartFromADatabaseWhichIsAwayAsync()
    {
        var role = "hnmo_refused_" + Guid.NewGuid().ToString("N")[..8];
        var password = Guid.NewGuid().ToString("N");
        await ExecuteAsync(this.Server, $"CREATE ROLE {role} LOGIN PASSWORD '{password}' IN ROLE CURRENT_USER; REVOKE CONNECT ON DATABASE \"{this.NameOf(HnmoSeasonInstance.Classic)}\" FROM PUBLIC, CURRENT_USER;").ConfigureAwait(false);
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(this.ConnectionOf(null)) { Username = role, Password = password }.ConnectionString;
            var result = await new PostgresFinalAccountDeletion(connection, NullLogger<PostgresFinalAccountDeletion>.Instance).DeleteAsync(Login).ConfigureAwait(false);

            Assert.That((result.Obstacle, result.HasDeleted), Is.EqualTo((FinalAccountDeletionObstacle.AccessRefused, false)));
            foreach (var season in Seasons.Append(null))
            {
                Assert.That(await this.HasAccountAsync(season).ConfigureAwait(false), Is.True);
            }
        }
        finally
        {
            await ExecuteAsync(this.Server, $"DROP ROLE {role}").ConfigureAwait(false);
        }
    }

    /// <summary>When a later season can't be changed, the shared account stays, and the next try goes on.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GoesOnAfterAnInterruptionAsync()
    {
        await ExecuteAsync(this.ConnectionOf(Seasons[1]), """
            CREATE FUNCTION data.refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER refuse BEFORE DELETE ON data."Account" FOR EACH ROW EXECUTE FUNCTION data.refuse();
            """).ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(FinalAccountDeletionObstacle.DatabaseUnavailable, Seasons[1], true)));
        Assert.That(await this.HasAccountAsync(Seasons[0]).ConfigureAwait(false), Is.False);
        Assert.That(await this.HasAccountAsync(Seasons[1]).ConfigureAwait(false), Is.True);
        Assert.That(await this.HasAccountAsync(null).ConfigureAwait(false), Is.True, "the shared account goes last");
        var characters = await this.ScalarAsync(Seasons[1], "SELECT count(*) FROM data.\"Character\" c JOIN data.\"Account\" a ON a.\"Id\" = c.\"AccountId\" WHERE a.\"LoginName\" = 'test0'").ConfigureAwait(false);
        Assert.That(characters, Is.Not.Zero, "a season loses all or nothing");
        await ExecuteAsync(this.ConnectionOf(Seasons[1]), "DROP TRIGGER refuse ON data.\"Account\";").ConfigureAwait(false);
        Assert.That(await this.Deletion.DeleteAsync(Login).ConfigureAwait(false), Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));
        Assert.That(await this.HasAccountAsync(Seasons[1]).ConfigureAwait(false), Is.False);
        Assert.That(await this.HasAccountAsync(null).ConfigureAwait(false), Is.False);
    }

    /// <summary>An open coin change, an open sale and an account which isn't banned stop the deletion before anything is gone.</summary>
    /// <param name="obstacle">The obstacle.</param>
    /// <param name="season">The season it is found in.</param>
    /// <returns>A task.</returns>
    [TestCase("coins", null)]
    [TestCase("sale", HnmoSeasonInstance.Classic)]
    [TestCase("restored", null)]
    [TestCase("two-spellings", HnmoSeasonInstance.Classic)]
    [TestCase("two-spellings", null)]
    [TestCase("bot", HnmoSeasonInstance.Classic)]
    public async Task DeletesNothingWhenSomethingIsOpenAsync(string obstacle, string? season)
    {
        await using var other = new NpgsqlConnection(this.ConnectionOf(null));
        await other.OpenAsync().ConfigureAwait(false);
        await using var transaction = await other.BeginTransactionAsync().ConfigureAwait(false);
        switch (obstacle)
        {
            case "coins": // as a prepared coin change, which holds the row
                await using (var command = new NpgsqlCommand($"UPDATE data.\"Account\" SET \"WCoinC\" = \"WCoinC\" + 1 WHERE \"LoginName\" = '{Login}'", other))
                {
                    await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                break;
            case "sale":
                await ExecuteAsync(this.ConnectionOf(season!), PostgresBootstrap.SharedSchemaSql + """
                    INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc)
                    SELECT 'playerStore.pendingSale', 'sale', jsonb_build_object('sellerCharacterId', c."Id"), now()
                    FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" = 'test0' LIMIT 1;
                    """).ConfigureAwait(false);
                break;
            case "two-spellings":
                await ExecuteAsync(this.ConnectionOf(season), $"DROP INDEX IF EXISTS data.ix_account_login_name_lower; UPDATE data.\"Account\" SET \"LoginName\" = 'TEST0' WHERE \"LoginName\" = 'test1';").ConfigureAwait(false);
                break;
            case "bot":
                await ExecuteAsync(this.ConnectionOf(season), $"UPDATE data.\"Account\" SET \"IsBot\" = true WHERE \"LoginName\" = '{Login}';").ConfigureAwait(false);
                break;
            default:
                await this.SetStateAsync(AccountState.Normal).ConfigureAwait(false);
                break;
        }

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);

        var expected = obstacle switch
        {
            "restored" => FinalAccountDeletionObstacle.NotBanned,
            "two-spellings" or "bot" => FinalAccountDeletionObstacle.NotOnePlayer,
            _ => FinalAccountDeletionObstacle.OpenPayment,
        };
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(expected, season, false)));
        foreach (var name in Seasons.Append(null))
        {
            Assert.That(await this.HasAccountAsync(name).ConfigureAwait(false), Is.True, name ?? "shared");
        }
    }

    /// <summary>Personal leftovers are deleted in split-DB and single-DB modes while proof of money and items stays.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletesPersonalLeftoversInSeasonAndSingleDbWhileKeepingProofRowsAsync()
    {
        var accountId = await this.AccountIdAsync(null, Login).ConfigureAwait(false);
        var seedSql = $$"""
            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, expires_at_utc TIMESTAMPTZ NULL, PRIMARY KEY (feature, scope_id));
            CREATE TABLE IF NOT EXISTS hnmo.archived_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, archived_at_utc TIMESTAMPTZ NOT NULL);
            CREATE TABLE IF NOT EXISTS hnmo.chat_log (id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, time_utc TIMESTAMPTZ NOT NULL, server_id INT NOT NULL, map_name TEXT NOT NULL, sender TEXT NOT NULL, account_id UUID NOT NULL, kind INT NOT NULL, receiver TEXT NULL, text TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS data."HnmoOnlinePlayer" ("Login" text PRIMARY KEY, "Character" text NOT NULL, "Season" text NOT NULL, "ServerId" integer NOT NULL, "UpdatedUtc" timestamp with time zone NOT NULL);
            CREATE TABLE IF NOT EXISTS data."HnmoLicensedLogin" ("Login" text NOT NULL, "Season" text NOT NULL, "UpdatedUtc" timestamp with time zone NOT NULL, PRIMARY KEY ("Login", "Season"));
            CREATE TABLE IF NOT EXISTS data."HnmoSeasonLogin" ("Login" text NOT NULL, "Season" text NOT NULL, "Holder" text NOT NULL, "ExpiresAtUtc" timestamp with time zone NOT NULL, PRIMARY KEY ("Login", "Season"));
            CREATE TABLE IF NOT EXISTS data."HnmoCrossWhisper" ("Id" bigserial PRIMARY KEY, "From" text NOT NULL, "FromSeason" text NOT NULL, "ToSeason" text NOT NULL, "ToCharacter" text NOT NULL, "Text" text NOT NULL, "CreatedUtc" timestamp with time zone NOT NULL);
            CREATE TABLE IF NOT EXISTS data."HnmoArenaAccount" ("Login" text PRIMARY KEY, "Points" integer NOT NULL DEFAULT 0, "EarnedDay" text NOT NULL DEFAULT '', "EarnedToday" integer NOT NULL DEFAULT 0, "Rating" integer NULL);

            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('offlineWhispers.queue', 'C1', '{}'::jsonb, now()),
                ('missions.account', '{{Login}}', '{}'::jsonb, now()),
                ('accountSafety.account', '{{Login}}', '{}'::jsonb, now()),
                ('activityLog.entry', '{{Login}}:1', '{}'::jsonb, now()),
                ('accounts.purgedTombstones', '{{Login}}', '{}'::jsonb, now()),
                ('moderation.salt', 'identity', '{"salt":"abc"}'::jsonb, now()),
                ('moderation.ban', 'netban1', '{"id":"netban1","kind":4,"targetKey":"ip:hash"}'::jsonb, now()),
                ('offlineWhispers.queue', 'OtherChar', '{}'::jsonb, now());
            INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc) VALUES
                ('onboarding.account', '{{Login}}', '{}'::jsonb, now(), now()),
                ('onboarding.account', 'test1', '{}'::jsonb, now(), now());
            INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text) VALUES
                (now(), 0, 'Lorencia', 'C1', '{{accountId}}', 0, NULL, 'hi'),
                (now(), 0, 'Lorencia', 'OtherChar', '00000000-0000-0000-0000-000000000099', 0, NULL, 'keep');
            INSERT INTO data."HnmoOnlinePlayer" VALUES ('{{Login}}', 'C1', 's6', 0, now()), ('test1', 'C2', 's6', 0, now());
            INSERT INTO data."HnmoLicensedLogin" VALUES ('{{Login}}', 's6', now()), ('test1', 's6', now());
            INSERT INTO data."HnmoSeasonLogin" VALUES ('{{Login}}', 's6', 'h1', now() + interval '2 minutes'), ('test1', 's6', 'h1', now() + interval '2 minutes');
            INSERT INTO data."HnmoCrossWhisper" ("From", "FromSeason", "ToSeason", "ToCharacter", "Text", "CreatedUtc") VALUES ('C1', 's6', 'arena', 'C2', 'hello', now()), ('OtherChar', 's6', 'arena', 'Other', 'keep', now());
            INSERT INTO data."HnmoArenaAccount" ("Login") VALUES ('{{Login}}'), ('test1');
            """;

        foreach (var db in Seasons.Append(null))
        {
            await ExecuteAsync(
                this.ConnectionOf(db),
                $"UPDATE data.\"Character\" SET \"Name\" = 'C1' WHERE \"Id\" = (SELECT c.\"Id\" FROM data.\"Character\" c JOIN data.\"Account\" a ON a.\"Id\" = c.\"AccountId\" WHERE a.\"LoginName\" = '{Login}' LIMIT 1);").ConfigureAwait(false);
            await ExecuteAsync(this.ConnectionOf(db), seedSql).ConfigureAwait(false);
        }

        // 1. Split-DB DeleteAsync cleans season & shared leftovers while keeping proof and other players.
        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));

        foreach (var db in new string?[] { Seasons[0], null })
        {
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature IN ('missions.account', 'accountSafety.account') AND scope_id = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'offlineWhispers.queue' AND scope_id = 'C1'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'activityLog.entry' AND scope_id = '{Login}:1'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'accounts.purgedTombstones' AND scope_id = '{Login}'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.salt' AND scope_id = 'identity'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.ban' AND scope_id = 'netban1'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM hnmo.archived_feature_state WHERE scope_id = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM hnmo.chat_log WHERE account_id = '{accountId}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM data.\"HnmoOnlinePlayer\" WHERE \"Login\" = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM data.\"HnmoLicensedLogin\" WHERE \"Login\" = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM data.\"HnmoSeasonLogin\" WHERE \"Login\" = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM data.\"HnmoCrossWhisper\" WHERE \"From\" = 'C1'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, $"SELECT count(*) FROM data.\"HnmoArenaAccount\" WHERE \"Login\" = '{Login}'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.chat_log WHERE sender = 'OtherChar'").ConfigureAwait(false), Is.EqualTo(1));
        }

        // 2. Single-DB DeleteLeftoversAsync cleans the same personal leftovers on a standalone DB.
        await ExecuteAsync(this.ConnectionOf(null), $$"""
            INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text) VALUES (now(), 0, 'Lorencia', '{{Login}}', '{{accountId}}', 0, NULL, 'single');
            INSERT INTO data."HnmoOnlinePlayer" VALUES ('{{Login}}', 'C1', 's6', 0, now());
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('missions.account', '{{Login}}', '{}'::jsonb, now());
            """).ConfigureAwait(false);
        await this.Deletion.DeleteLeftoversAsync(Login, accountId, [], []).ConfigureAwait(false);
        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM hnmo.chat_log WHERE account_id = '{accountId}'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM data.\"HnmoOnlinePlayer\" WHERE \"Login\" = '{Login}'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'missions.account' AND scope_id = '{Login}'").ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// Deleting an account whose character name matches another account's login (and vice versa) deletes only its own rows.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletesOnlyOwnedLeftoversWhenCharacterNameMatchesAnotherAccountsLoginAsync()
    {
        var bobAccId = Guid.NewGuid();
        var aliceAccId = Guid.NewGuid();
        var bobCharId = Guid.NewGuid();
        var aliceCharId = Guid.NewGuid();
        var seedAccountsSql = $$"""
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "VaultPassword", "IsTemplate", "IsBot")
            VALUES
                ('{{bobAccId}}', 'bob', '', '', '', now(), {{(int)AccountState.Banned}}, 0, false, '', false, false),
                ('{{aliceAccId}}', 'alice', '', '', '', now(), {{(int)AccountState.Banned}}, 0, false, '', false, false);
            INSERT INTO data."Character" ("Id", "AccountId", "Name", "CharacterSlot", "CreateDate", "Experience", "MasterExperience", "LevelUpPoints", "MasterLevelUpPoints", "PositionX", "PositionY", "PlayerKillCount", "CharacterClassId", "State", "StateRemainingSeconds", "CharacterStatus", "Pose", "UsedFruitPoints", "UsedNegFruitPoints", "InventoryExtensions")
            VALUES
                ('{{aliceCharId}}', '{{bobAccId}}', 'Alice', 0, now(), 0, 0, 0, 0, 125, 125, 0, (SELECT "CharacterClassId" FROM data."Character" LIMIT 1), 0, 0, 0, 0, 0, 0, 0),
                ('{{bobCharId}}', '{{aliceAccId}}', 'Bob', 0, now(), 0, 0, 0, 0, 125, 125, 0, (SELECT "CharacterClassId" FROM data."Character" LIMIT 1), 0, 0, 0, 0, 0, 0, 0);
            """;
        var seedFeatureSql = $$"""
            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, expires_at_utc TIMESTAMPTZ NULL, PRIMARY KEY (feature, scope_id));
            CREATE TABLE IF NOT EXISTS hnmo.archived_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, archived_at_utc TIMESTAMPTZ NOT NULL);
            CREATE TABLE IF NOT EXISTS hnmo.chat_log (id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, time_utc TIMESTAMPTZ NOT NULL, server_id INT NOT NULL, map_name TEXT NOT NULL, sender TEXT NOT NULL, account_id UUID NOT NULL, kind INT NOT NULL, receiver TEXT NULL, text TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS data."HnmoCrossWhisper" ("Id" bigserial PRIMARY KEY, "From" text NOT NULL, "FromSeason" text NOT NULL, "ToSeason" text NOT NULL, "ToCharacter" text NOT NULL, "Text" text NOT NULL, "CreatedUtc" timestamp with time zone NOT NULL);

            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('multiVault.account', 'bob', '{}'::jsonb, now()),
                ('multiVault.storage', 'bob:0', '{}'::jsonb, now()),
                ('itemStacks.account', 'bob', '{}'::jsonb, now()),
                ('storage.overflow.items', 'bob|Alice|vault', '{}'::jsonb, now()),
                ('customRanks.character', 'alice', '{}'::jsonb, now()),
                ('multiVault.account', 'alice', '{}'::jsonb, now()),
                ('multiVault.storage', 'alice:0', '{}'::jsonb, now()),
                ('itemStacks.account', 'alice', '{}'::jsonb, now()),
                ('storage.overflow.items', 'alice|Bob|vault', '{}'::jsonb, now()),
                ('customRanks.character', 'bob', '{}'::jsonb, now()),
                ('moderation.salt', 'identity', '{"salt":"server-salt"}'::jsonb, now()),
                ('moderation.ban', 'net1', '{"id":"net1","kind":4,"targetKey":"ip:abc"}'::jsonb, now()),
                ('moderation.ban', 'acc1', '{"id":"acc1","kind":0,"targetKey":"alice"}'::jsonb, now()),
                ('moderation.ban', 'char1', '{"id":"char1","kind":1,"targetKey":"bob"}'::jsonb, now());
            INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text) VALUES
                (now(), 0, 'Lorencia', 'Alice', '{{bobAccId}}', 0, NULL, 'bob-msg'),
                (now(), 0, 'Lorencia', 'Bob', '{{aliceAccId}}', 0, NULL, 'alice-msg');
            INSERT INTO data."HnmoCrossWhisper" ("From", "FromSeason", "ToSeason", "ToCharacter", "Text", "CreatedUtc") VALUES
                ('Alice', 's6', 'arena', 'Other', 'from-alice-char', now()),
                ('Bob', 's6', 'arena', 'Other', 'from-bob-char', now());
            """;

        foreach (var db in new string?[] { Seasons[0], null })
        {
            await ExecuteAsync(this.ConnectionOf(db), seedAccountsSql).ConfigureAwait(false);
            await ExecuteAsync(this.ConnectionOf(db), seedFeatureSql).ConfigureAwait(false);
        }

        // Delete alice (whose character is named Bob): bob's vault pages, stacks, overflow, rank (Alice), and chat must stay!
        var delAlice = await this.Deletion.DeleteAsync("alice").ConfigureAwait(false);
        Assert.That(delAlice, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));

        foreach (var db in new string?[] { Seasons[0], null })
        {
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.account' AND scope_id = 'bob'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.storage' AND scope_id = 'bob:0'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'itemStacks.account' AND scope_id = 'bob'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'storage.overflow.items' AND scope_id = 'bob|Alice|vault'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'customRanks.character' AND scope_id = 'alice'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.chat_log WHERE text = 'bob-msg'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM data.\"HnmoCrossWhisper\" WHERE \"Text\" = 'from-alice-char'").ConfigureAwait(false), Is.EqualTo(1));

            // alice's rows + character Bob's rank/chat/bans are gone; salt + network ban stay.
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.account' AND scope_id = 'alice'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'customRanks.character' AND scope_id = 'bob'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.chat_log WHERE text = 'alice-msg'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM data.\"HnmoCrossWhisper\" WHERE \"Text\" = 'from-bob-char'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.ban' AND scope_id IN ('acc1', 'char1')").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.salt' AND scope_id = 'identity'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.ban' AND scope_id = 'net1'").ConfigureAwait(false), Is.EqualTo(1));
        }

        // Now delete bob (whose character is named Alice): all remaining bob/Alice rows go, salt + network ban still stay.
        var delBob = await this.Deletion.DeleteAsync("bob").ConfigureAwait(false);
        Assert.That(delBob, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));

        foreach (var db in new string?[] { Seasons[0], null })
        {
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE scope_id IN ('bob', 'bob:0', 'bob|Alice|vault', 'alice')").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.chat_log WHERE text = 'bob-msg'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM data.\"HnmoCrossWhisper\" WHERE \"Text\" = 'from-alice-char'").ConfigureAwait(false), Is.Zero);
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.salt' AND scope_id = 'identity'").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await this.ScalarAsync(db, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'moderation.ban' AND scope_id = 'net1'").ConfigureAwait(false), Is.EqualTo(1));
        }
    }

    /// <summary>
    /// When a retry runs after the account was already deleted, character-id rows are still deleted, while
    /// character-name rows whose name now belongs to a new character are kept.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RetryAfterFailedCleanup_DeletesOldCharacterRowsWhileSkippingRecreatedCharacterNameAsync()
    {
        var oldAccId = Guid.NewGuid();
        var recreatedCharId = Guid.NewGuid();
        var oldOnlyCharId = Guid.NewGuid();
        var newOwnerCharId = Guid.NewGuid();

        await ExecuteAsync(this.ConnectionOf(null), $$"""
            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, expires_at_utc TIMESTAMPTZ NULL, PRIMARY KEY (feature, scope_id));
            CREATE TABLE IF NOT EXISTS hnmo.chat_log (id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, time_utc TIMESTAMPTZ NOT NULL, server_id INT NOT NULL, map_name TEXT NOT NULL, sender TEXT NOT NULL, account_id UUID NOT NULL, kind INT NOT NULL, receiver TEXT NULL, text TEXT NOT NULL);

            INSERT INTO data."Character" ("Id", "AccountId", "Name", "CharacterSlot", "CreateDate", "Experience", "MasterExperience", "LevelUpPoints", "MasterLevelUpPoints", "PositionX", "PositionY", "PlayerKillCount", "CharacterClassId", "State", "StateRemainingSeconds", "CharacterStatus", "Pose", "UsedFruitPoints", "UsedNegFruitPoints", "InventoryExtensions")
            SELECT '{{newOwnerCharId}}', a."Id", 'NewHero', 9, now(), 0, 0, 0, 0, 125, 125, 0, (SELECT "CharacterClassId" FROM data."Character" LIMIT 1), 0, 0, 0, 0, 0, 0, 0
            FROM data."Account" a WHERE a."LoginName" = 'test1';

            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('missions.char', '{{recreatedCharId:D}}', '{}'::jsonb, now()),
                ('missions.char', '{{oldOnlyCharId:D}}', '{}'::jsonb, now()),
                ('customRanks.character', 'newhero', '{}'::jsonb, now()),
                ('customRanks.character', 'oldhero', '{}'::jsonb, now());
            INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text) VALUES
                (now(), 0, 'Lorencia', 'NewHero', '{{Guid.NewGuid()}}', 0, NULL, 'new-hero-chat'),
                (now(), 0, 'Lorencia', 'OldHero', '{{Guid.NewGuid()}}', 0, NULL, 'old-hero-chat');
            """).ConfigureAwait(false);

        await this.Deletion.DeleteLeftoversAsync(
            "retrychar",
            oldAccId,
            [recreatedCharId, oldOnlyCharId],
            ["NewHero", "OldHero"]).ConfigureAwait(false);

        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'missions.char' AND scope_id IN ('{recreatedCharId:D}', '{oldOnlyCharId:D}')").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'customRanks.character' AND scope_id = 'oldhero'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM hnmo.chat_log WHERE text = 'old-hero-chat'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'customRanks.character' AND scope_id = 'newhero'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM hnmo.chat_log WHERE text = 'new-hero-chat'").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// When a login name is re-registered while a retry record is pending, retry cleanup does not delete the new
    /// account or any rows keyed by that login name.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RetryAfterFailedCleanup_DoesNotTouchReregisteredLoginAccountOrLoginRowsAsync()
    {
        var oldAccId = Guid.NewGuid();
        var newAccId = Guid.NewGuid();
        var oldCharId = Guid.NewGuid();

        await ExecuteAsync(this.ConnectionOf(null), $$"""
            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT NOT NULL, scope_id TEXT NOT NULL, payload_json JSONB NOT NULL, updated_at_utc TIMESTAMPTZ NOT NULL, expires_at_utc TIMESTAMPTZ NULL, PRIMARY KEY (feature, scope_id));
            CREATE TABLE IF NOT EXISTS data."HnmoOnlinePlayer" ("Login" text PRIMARY KEY, "Character" text NOT NULL, "Season" text NOT NULL, "ServerId" integer NOT NULL, "UpdatedUtc" timestamp with time zone NOT NULL);

            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "VaultPassword", "IsTemplate", "IsBot")
            VALUES ('{{newAccId}}', 'reregister', '', '', '', now(), 0, 0, false, '', false, false);

            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES
                ('multiVault.account', 'reregister', '{}'::jsonb, now()),
                ('missions.char', '{{oldCharId:D}}', '{}'::jsonb, now());
            INSERT INTO data."HnmoOnlinePlayer" VALUES ('reregister', 'NewChar', 's6', 0, now());
            """).ConfigureAwait(false);

        await this.Deletion.DeleteLeftoversAsync(
            "reregister",
            oldAccId,
            [oldCharId],
            ["OldChar"]).ConfigureAwait(false);

        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM data.\"Account\" WHERE \"Id\" = '{newAccId}'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'multiVault.account' AND scope_id = 'reregister'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync(null, "SELECT count(*) FROM data.\"HnmoOnlinePlayer\" WHERE \"Login\" = 'reregister'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync(null, $"SELECT count(*) FROM hnmo.player_feature_state WHERE feature = 'missions.char' AND scope_id = '{oldCharId:D}'").ConfigureAwait(false), Is.Zero);
    }

    private string NameOf(string? season) => season is null ? this.Shared : HnmoSeasonInstance.DatabaseNameFor(season, this.Shared, splitSeasonSix: true);

    private string ConnectionOf(string? season) => new NpgsqlConnectionStringBuilder(this.DatabaseConnection) { Database = this.NameOf(season), Pooling = false }.ConnectionString;

    private Task SetStateAsync(AccountState state) => ExecuteAsync(this.ConnectionOf(null), $"UPDATE data.\"Account\" SET \"State\" = {(int)state} WHERE \"LoginName\" = '{Login}';");

    private async Task<bool> HasAccountAsync(string? season) => await this.ScalarAsync(season, $"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{Login}'").ConfigureAwait(false) == 1;

    private async Task<(long Accounts, long Orphans, long Letters)> CountAsync(string season)
        => (await this.ScalarAsync(season, "SELECT count(*) FROM data.\"Account\"").ConfigureAwait(false),
            await this.ScalarAsync(season, """
                SELECT (SELECT count(*) FROM data."ItemStorage" s WHERE NOT EXISTS (SELECT 1 FROM data."Account" WHERE "VaultId" = s."Id") AND NOT EXISTS (SELECT 1 FROM data."Character" WHERE "InventoryId" = s."Id"))
                    + (SELECT count(*) FROM data."Item" i WHERE i."ItemStorageId" IS NULL)
                    + (SELECT count(*) FROM data."AppearanceData" a WHERE NOT EXISTS (SELECT 1 FROM data."LetterBody" WHERE "SenderAppearanceId" = a."Id"))
                """).ConfigureAwait(false),
            await this.ScalarAsync(season, "SELECT (SELECT count(*) FROM data.\"LetterHeader\") + (SELECT count(*) FROM data.\"LetterBody\")").ConfigureAwait(false));

    private async Task<Guid> AccountIdAsync(string? season, string login)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionOf(season));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT \"Id\" FROM data.\"Account\" WHERE \"LoginName\" = @login", connection);
        command.Parameters.AddWithValue("login", login);
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task<long> ScalarAsync(string? season, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionOf(season));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false));
    }
}
