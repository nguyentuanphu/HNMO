// <copyright file="SeasonAccountContentsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>Reads what accounts own from real databases of Season 6.3, Season 9, Arena and Classic 0.97d.</summary>
[TestFixture]
[NonParallelizable]
internal class SeasonAccountContentsPostgresTests
{
    private const string FeatureTable = "CREATE SCHEMA IF NOT EXISTS hnmo; CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT, scope_id TEXT, payload_json JSONB, updated_at_utc TIMESTAMPTZ); ";
    private const string GiftLetter = FeatureTable + "INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) SELECT 'giftBox.letter', replace(\"Id\"::text, '-', '') || ':0123456789abcdef0123456789abcdef', '{\"expiresAtUtc\": null}', now() FROM data.\"Account\"";

    private string _database = string.Empty;
    private NpgsqlConnectionStringBuilder _server = null!;

    private string SplitSeasonSix => this._database + "_s6";

    /// <summary>Finds the server when <c>HNMO_TEST_POSTGRES=1</c>.</summary>
    [SetUp]
    public void FindServer()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        using var context = new EntityDataContext();
        this._server = new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString()) { Pooling = false };
        this._database = "contents" + Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>Removes the databases of the test.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task RemoveDatabasesAsync()
    {
        if (this._database.Length == 0)
        {
            return;
        }

        await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{this.SplitSeasonSix}\" WITH (FORCE)").ConfigureAwait(false);
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{this.NameOf(season.Key)}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The panel of every season finds the characters and vault items of all other seasons, whether these run or not:
    /// only their databases are asked. Season 6.3's own are left to the caller.
    /// </summary>
    /// <param name="openSeason">The season whose panel is open.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryPanelFindsTheOtherSeasonsAsync(
        [Values(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic)] string openSeason)
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "OnlySix", 1, 0).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonNine, "Player", 2, 0).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.Arena, "nothing", 0, 0).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.Classic, "PLAYER", 1, 3).ConfigureAwait(false);

        var contents = await this.ReadAsync(openSeason).ConfigureAwait(false);

        Assert.That(contents, Has.Count.EqualTo(1));
        Assert.That(contents["player"], Is.EqualTo(new SeasonAccountContent(3, 3)));
    }

    /// <summary>
    /// After the split, new Season 6.3 characters are only in <c>_s6</c>; every panel finds them, also Season 6.3's own.
    /// </summary>
    /// <param name="openDatabase">What the name of the open panel's database ends with.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharactersOfTheSplitSeasonSixAreFoundAsync([Values("", "_s6", "_s9", "_arena", "_classic")] string openDatabase)
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "player", 0, 0).ConfigureAwait(false);
        await this.CreateDatabaseAsync(this.SplitSeasonSix, "Player", 2, 1).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonNine, "player", 1, 0).ConfigureAwait(false);
        if (openDatabase is "_arena" or "_classic")
        {
            // The database of the open panel is always there.
            await this.CreateDatabaseAsync(this._database + openDatabase, "player", 0, 0).ConfigureAwait(false);
        }

        var contents = await this.ReadDatabaseAsync(this._database + openDatabase).ConfigureAwait(false);

        Assert.That(contents, Has.Count.EqualTo(1));
        Assert.That(contents["player"], Is.EqualTo(new SeasonAccountContent(3, 1)));
    }

    /// <summary>Season 6.3's own database is there but can't be read, or is being restored: an error, never "nothing found".</summary>
    /// <param name="beingRestored">Whether a backup is restored; otherwise it refuses to answer.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableSplitSeasonSixIsAnErrorAsync([Values] bool beingRestored)
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "player", 0, 0).ConfigureAwait(false);
        var (_, backup) = PostgresBootstrap.CreateSnapshotCopyNames(this.SplitSeasonSix);
        await this.ExecuteAsync("postgres", $"CREATE DATABASE \"{(beingRestored ? backup : this.SplitSeasonSix)}\" ALLOW_CONNECTIONS false").ConfigureAwait(false);
        try
        {
            Assert.That(
                async () => await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false),
                beingRestored ? Throws.InvalidOperationException : Throws.InstanceOf<NpgsqlException>());
        }
        finally
        {
            await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{backup}\"").ConfigureAwait(false);
        }
    }

    /// <summary>A host who never used the other seasons has no databases of them; that is no error.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingSeasonsOwnNothingAsync()
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "six", 1, 0).ConfigureAwait(false);
        Assert.That(await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A database which is there but refuses to answer is an error, never "nothing found".</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableSeasonIsAnErrorAsync()
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.Classic, "player", 1, 0).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "six", 0, 0).ConfigureAwait(false);
        await this.ExecuteAsync("postgres", $"ALTER DATABASE \"{this.NameOf(HnmoSeasonInstance.Classic)}\" ALLOW_CONNECTIONS false").ConfigureAwait(false);

        Assert.That(async () => await this.ReadAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false), Throws.InstanceOf<NpgsqlException>());
    }

    /// <summary>While a season's backup is restored its database is away for a moment: that is not "never set up".</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonBeingRestoredIsAnErrorAsync()
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.Arena, "player", 1, 0).ConfigureAwait(false);
        var (_, backup) = PostgresBootstrap.CreateSnapshotCopyNames(this.NameOf(HnmoSeasonInstance.Arena));
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "six", 0, 0).ConfigureAwait(false);
        await this.ExecuteAsync("postgres", $"ALTER DATABASE \"{this.NameOf(HnmoSeasonInstance.Arena)}\" RENAME TO \"{backup}\"").ConfigureAwait(false);
        try
        {
            Assert.That(async () => await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Throws.InvalidOperationException);
        }
        finally
        {
            await this.ExecuteAsync("postgres", $"DROP DATABASE \"{backup}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>A season's database without the game's tables is damaged or half restored, not empty.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseWithoutTablesIsAnErrorAsync()
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "six", 0, 0).ConfigureAwait(false);
        await this.ExecuteAsync("postgres", $"CREATE DATABASE \"{this.NameOf(HnmoSeasonInstance.SeasonNine)}\"").ConfigureAwait(false);
        Assert.That(async () => await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Throws.InstanceOf<PostgresException>());
    }

    /// <summary>Everything else of value counts, in Season 6.3 as well, also when a switched-off season lacks newer tables.</summary>
    /// <param name="season">The season whose database holds it.</param>
    /// <param name="sql">Adds it for the account.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherValuablesCountAsync(
        [Values(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic)] string season,
        [Values(
            "UPDATE data.\"ItemStorage\" SET \"Money\" = 1",
            "INSERT INTO data.\"AccountAttributeGrant\" (\"Id\", \"AccountId\", \"Value\") SELECT gen_random_uuid(), \"Id\", 1 FROM data.\"Account\"",
            "INSERT INTO data.\"JewelBankBalance\" (\"Id\", \"AccountId\", \"JewelKey\", \"Count\") SELECT gen_random_uuid(), \"Id\", 'bless', 1 FROM data.\"Account\"",
            "CREATE SCHEMA IF NOT EXISTS hnmo; CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (feature TEXT, scope_id TEXT, payload_json JSONB, updated_at_utc TIMESTAMPTZ); INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) VALUES ('multiVault.storage', 'PLAYER:2', '{}', now())",
            "UPDATE data.\"Account\" SET \"IsVaultExtended\" = true",
            "INSERT INTO data.\"AccountCharacterClass\" (\"AccountId\", \"CharacterClassId\") SELECT a.\"Id\", c.\"Id\" FROM data.\"Account\" a, config.\"CharacterClass\" c",
            "INSERT INTO data.\"CashShopCoinGrant\" (\"Id\", \"AccountId\", \"CoinType\", \"Amount\", \"Reference\", \"CreatedAt\") SELECT gen_random_uuid(), \"Id\", 0, 5, 'topup-1', now() FROM data.\"Account\"",
            GiftLetter)] string sql)
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "player", 0, 0).ConfigureAwait(false);
        await this.CreateSeasonAsync(HnmoSeasonInstance.Classic, "Player", 0, 0).ConfigureAwait(false);
        await this.ExecuteAsync(this.NameOf(HnmoSeasonInstance.Classic), "DROP TABLE data.\"CashShopStorageItem\"").ConfigureAwait(false);
        Assert.That(await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.Empty);

        await this.ExecuteAsync(this.NameOf(season), sql).ConfigureAwait(false);

        var contents = await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
        Assert.That(contents["player"], Is.EqualTo(new SeasonAccountContent(0, 0, true)));
    }

    /// <summary>Welcome coins, and gifts which were collected or ran out, don't keep an account for ever.</summary>
    /// <param name="sql">What happened to the gift, or the welcome coins.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task WhatIsOverOrGivenToEverybodyDoesNotCountAsync(
        [Values(
            GiftLetter + "; UPDATE hnmo.player_feature_state SET payload_json = '{\"expiresAtUtc\": \"2026-01-01T00:00:00Z\"}'",
            GiftLetter + "; INSERT INTO data.\"CashShopCoinGrant\" (\"Id\", \"AccountId\", \"CoinType\", \"Amount\", \"Reference\", \"CreatedAt\", \"AppliedAt\") SELECT gen_random_uuid(), a.\"Id\", 0, 5, 'mail:' || x.scope_id, now(), now() FROM data.\"Account\" a, hnmo.player_feature_state x",
            "INSERT INTO data.\"CashShopCoinGrant\" (\"Id\", \"AccountId\", \"CoinType\", \"Amount\", \"Reference\", \"CreatedAt\") SELECT gen_random_uuid(), \"Id\", 0, 5, 'welcome-welcome', now() FROM data.\"Account\"")] string sql)
    {
        await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, "player", 0, 0).ConfigureAwait(false);
        await this.ExecuteAsync(this.NameOf(HnmoSeasonInstance.SeasonSix), sql).ConfigureAwait(false);
        Assert.That(await this.ReadAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.Empty);
    }

    private string NameOf(string season) => HnmoSeasonInstance.DatabaseNameFor(season, this._database);

    private string ConnectionStringOf(string database) => new NpgsqlConnectionStringBuilder(this._server.ConnectionString) { Database = database }.ConnectionString;

    private ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadAsync(string openSeason)
        => this.ReadDatabaseAsync(this.NameOf(openSeason));

    private ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadDatabaseAsync(string openDatabase)
        => new PostgresSeasonAccountContents(this.ConnectionStringOf(openDatabase)).ReadOtherSeasonsAsync();

    private Task CreateSeasonAsync(string season, string login, int characters, int vaultItems)
        => this.CreateDatabaseAsync(this.NameOf(season), login, characters, vaultItems);

    private async Task CreateDatabaseAsync(string database, string login, int characters, int vaultItems)
    {
        // The real tables, without their data: the columns the reader asks for must be those of the game.
        using var context = new EntityDataContext { ConnectionStringOverride = this.ConnectionStringOf(database) };
        await context.Database.MigrateAsync().ConfigureAwait(false);
        var account = new EntityFramework.Model.Account { Id = Guid.NewGuid(), LoginName = login, PasswordHash = "-", RegistrationDate = DateTime.UtcNow };
        var vault = new EntityFramework.Model.ItemStorage { Id = Guid.NewGuid() };
        account.RawVault = vault;
        context.Add(account);
        for (var i = 0; i < vaultItems; i++)
        {
            vault.RawItems.Add(new EntityFramework.Model.Item { Id = Guid.NewGuid(), ItemSlot = (byte)i });
        }

        var characterClass = new EntityFramework.Model.CharacterClass { Id = Guid.NewGuid(), Name = "Class" };
        context.Add(characterClass);
        for (var i = 0; i < characters; i++)
        {
            account.RawCharacters.Add(new EntityFramework.Model.Character { Id = Guid.NewGuid(), Name = $"Hero{i}", CharacterSlot = (byte)i, CharacterClassId = characterClass.Id });
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionStringOf(database));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
