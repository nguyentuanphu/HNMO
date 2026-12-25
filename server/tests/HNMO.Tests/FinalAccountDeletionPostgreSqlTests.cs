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
/// seasons as copies of it, and two seasons which never ran (needs <c>HNMO_TEST_POSTGRES</c>).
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

    /// <summary>An account with an open auction as seller is kept.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KeepsTheAccountWhenItHasAnOpenAuctionAsync()
    {
        var store = new PostgresItemAuctionStore(this.ConnectionOf(Seasons[0]));
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "del_open_seller",
                SellerLogin = Login,
                SellerCharacter = "Seller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13 },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddHours(1),
                Status = AuctionStatus.Active,
            },
            5).ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(FinalAccountDeletionObstacle.OpenPayment, Seasons[0], false)));
        Assert.That(await this.HasAccountAsync(Seasons[0]).ConfigureAwait(false), Is.True);
    }

    /// <summary>An account with a highest active bid holding Zen is kept.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KeepsTheAccountWhenItHasAnOpenAuctionBidAsync()
    {
        var store = new PostgresItemAuctionStore(this.ConnectionOf(Seasons[0]));
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "del_open_bid",
                SellerLogin = "test1",
                SellerCharacter = "Seller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13 },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddHours(1),
                Status = AuctionStatus.Active,
            },
            5).ConfigureAwait(false);
        await store.PlaceBidAsync("del_open_bid", Login, "Bidder", 1000, 100, 5, 0, now).ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(FinalAccountDeletionObstacle.OpenPayment, Seasons[0], false)));
        Assert.That(await this.HasAccountAsync(Seasons[0]).ConfigureAwait(false), Is.True);
    }

    /// <summary>An account with a pending auction delivery is kept.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KeepsTheAccountWhenItHasAPendingAuctionDeliveryAsync()
    {
        var store = new PostgresItemAuctionStore(this.ConnectionOf(Seasons[0]));
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        await ExecuteAsync(
            this.ConnectionOf(Seasons[0]),
            $"INSERT INTO hnmo.item_auction_deliveries (id, auction_id, recipient_login, item_json, reason, created_at_utc) VALUES ('del_d1', 'a1', '{Login}', '{{}}'::jsonb, 'won', now());")
            .ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(FinalAccountDeletionObstacle.OpenPayment, Seasons[0], false)));
        Assert.That(await this.HasAccountAsync(Seasons[0]).ConfigureAwait(false), Is.True);
    }

    /// <summary>An account with a pending auction payout is kept.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KeepsTheAccountWhenItHasAPendingAuctionPayoutAsync()
    {
        var store = new PostgresItemAuctionStore(this.ConnectionOf(Seasons[0]));
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        await ExecuteAsync(
            this.ConnectionOf(Seasons[0]),
            $"INSERT INTO hnmo.item_auction_payouts (id, auction_id, recipient_login, currency, amount, reason, created_at_utc) VALUES ('del_p1', 'a1', '{Login}', 0, 1000, 'sale', now());")
            .ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(FinalAccountDeletionObstacle.OpenPayment, Seasons[0], false)));
        Assert.That(await this.HasAccountAsync(Seasons[0]).ConfigureAwait(false), Is.True);
    }

    /// <summary>When nothing is open, rows in all four auction tables are deleted with the account while others stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeletesClosedAuctionRowsInAllFourTablesWhenNothingIsOpenAsync()
    {
        var store = new PostgresItemAuctionStore(this.ConnectionOf(Seasons[0]));
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        await ExecuteAsync(
            this.ConnectionOf(Seasons[0]),
            $$"""
            INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, highest_bidder_login, highest_bidder_character, created_at_utc, ends_at_utc, status)
            VALUES ('closed_mine', '{{Login}}', 'S', '{}'::jsonb, 0, 100, 100, 1, 'test1', 'B', now(), now(), 2),
                   ('closed_other', 'test1', 'S2', '{}'::jsonb, 0, 100, 0, 0, '', '', now(), now(), 3);
            INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc)
            VALUES ('b_mine', 'closed_mine', '{{Login}}', 'S', 100, now()),
                   ('b_other', 'closed_mine', 'test1', 'B', 200, now());
            """).ConfigureAwait(false);

        var result = await this.Deletion.DeleteAsync(Login).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)));
        Assert.That(await this.ScalarAsync(Seasons[0], $"SELECT count(*) FROM hnmo.item_auctions WHERE seller_login = '{Login}' OR highest_bidder_login = '{Login}'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(Seasons[0], $"SELECT count(*) FROM hnmo.item_auction_bids WHERE bidder_login = '{Login}'").ConfigureAwait(false), Is.Zero);
        Assert.That(await this.ScalarAsync(Seasons[0], "SELECT count(*) FROM hnmo.item_auctions WHERE id = 'closed_other'").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ScalarAsync(Seasons[0], "SELECT count(*) FROM hnmo.item_auction_bids WHERE id = 'b_other'").ConfigureAwait(false), Is.EqualTo(1));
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

    private async Task<long> ScalarAsync(string? season, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionOf(season));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false));
    }
}
