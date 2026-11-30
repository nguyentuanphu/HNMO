// <copyright file="IllusionTempleTicketRolesPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// The move of the Illusion Temple items against a real PostgreSQL database, through the update service as the server uses
/// it: a blocked move leaves every row as it was (and the version marker too); a move which is allowed commits the
/// definitions, the drops, the shop, the temples' ticket and the version marker together, and no item row is touched.
/// They run only with <c>HNMO_TEST_POSTGRES=1</c> against a database server which holds nothing else (see the guard in the
/// set-up): the database <c>hnmo</c> of the connection settings is created again from the migrations.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class IllusionTempleTicketRolesPostgresTests
{
    private const string Marker = "hnmo-illusion-ticket-test";

    /// <summary>The shop items without their slot: a shop item may be moved to a free slot, nothing else about it changes.</summary>
    private const string ShopRows = "SELECT \"Id\", \"DefinitionId\", \"Level\", \"Durability\", \"ItemStorageId\" FROM data.\"Item\" WHERE \"ItemStorageId\" IN (SELECT \"MerchantStoreId\" FROM config.\"MonsterDefinition\" WHERE \"MerchantStoreId\" IS NOT NULL) ORDER BY \"Id\"";

    private PersistenceContextProvider _provider = null!;

    private GameConfiguration _configuration = null!;

    private string _connectionString = null!;

    private Guid _conflictItemId;

    private Guid _fineItemId;

    /// <summary>Creates the database from the migrations, makes it look like one of the old roles and puts two players into it.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateLegacyDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        this._connectionString = ReadConnectionString();
        await AssertDedicatedTestServerAsync(this._connectionString).ConfigureAwait(false);

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        await ExecuteAsync(this._connectionString, $"COMMENT ON DATABASE hnmo IS '{Marker}'").ConfigureAwait(false);

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await new VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        // The roles of before: 13-51 is the 1x2 "Covenant" (the ticket), 13-50 the 2x2 "Scroll of Blood".
        using (var context = this._provider.CreateNewContext())
        {
            var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            var covenant = config.Items.Single(item => item is { Group: 13, Number: 50 });
            var scroll = config.Items.Single(item => item is { Group: 13, Number: 51 });
            (covenant.Width, scroll.Width) = (scroll.Width, covenant.Width);
            (covenant.Height, scroll.Height) = (scroll.Height, covenant.Height);
            (covenant.Name, scroll.Name) = (scroll.Name, covenant.Name);
            foreach (var group in config.DropItemGroups.Where(group => group.PossibleItems.Contains(covenant) && group.PossibleItems.Count == 1).ToList())
            {
                group.PossibleItems.Remove(covenant);
                group.PossibleItems.Add(scroll);
            }

            var marker = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(entry => entry.Key == new IllusionTempleDataUpdatePlugIn().Key);
            marker.Version = 2;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        // Loaded the way the server loads it.
        var source = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._provider);
        this._configuration = (GameConfiguration)await source.GetOwnerAsync().ConfigureAwait(false);

        var ticket = this._configuration.Items.Single(item => item is { Group: 13, Number: 51 });
        using var players = this._provider.CreateNewPlayerContext(this._configuration);
        this._fineItemId = this.AddPlayer(players, "illfine", ticket, 12);
        this._conflictItemId = this.AddPlayer(players, "illlast", ticket, 19); // the last column: a 2x2 hangs over
        await players.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Removes the dedicated database again.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionString is null || Environment.GetEnvironmentVariable("HNMO_TEST_KEEP_DB") == "1")
        {
            return;
        }

        await using var connection = new NpgsqlConnection(WithDatabase(this._connectionString, "postgres"));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS hnmo WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>The move stops where an item would not fit: the database is the same afterwards, the marker too.</summary>
    /// <returns>A task.</returns>
    [Test, Order(1)]
    public async Task ABlockedMoveChangesNoRowAsync()
    {
        var before = await this.DumpAsync().ConfigureAwait(false);

        var service = await this.RunAsync(new IllusionTempleDataUpdatePlugIn { AllowRelocation = false }).ConfigureAwait(false);

        var after = await this.DumpAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(service.BlockedUpdates, Has.Count.EqualTo(1));
            Assert.That(service.BlockedUpdates[0].Report, Does.Contain(this._conflictItemId.ToString()));
            Assert.That(service.BlockedUpdates[0].Report, Does.Contain("slot 19"));
            Assert.That(after, Is.EqualTo(before), "every relevant row is as it was");
            Assert.That(after, Does.Contain("marker=2"));
        });
    }

    /// <summary>The move which is allowed commits everything together and touches no player item row (a shop item may get another slot).</summary>
    /// <returns>A task.</returns>
    [Test, Order(2)]
    public async Task AnAllowedMoveCommitsDefinitionsDropsBindingAndMarkerTogetherAsync()
    {
        var before = await this.DumpAsync().ConfigureAwait(false);
        var itemsBefore = await QueryAsync(this._connectionString, "SELECT \"Id\", \"ItemSlot\", \"DefinitionId\", \"Level\", \"Durability\", \"ItemStorageId\" FROM data.\"Item\" WHERE \"ItemStorageId\" NOT IN (SELECT \"MerchantStoreId\" FROM config.\"MonsterDefinition\" WHERE \"MerchantStoreId\" IS NOT NULL) ORDER BY \"Id\"").ConfigureAwait(false);

        var shopBefore = await QueryAsync(this._connectionString, ShopRows).ConfigureAwait(false);

        var service = await this.RunAsync(new IllusionTempleDataUpdatePlugIn { AllowRelocation = true }).ConfigureAwait(false);

        var after = await this.DumpAsync().ConfigureAwait(false);
        var shopAfter = await QueryAsync(this._connectionString, ShopRows).ConfigureAwait(false);
        var itemsAfter = await QueryAsync(this._connectionString, "SELECT \"Id\", \"ItemSlot\", \"DefinitionId\", \"Level\", \"Durability\", \"ItemStorageId\" FROM data.\"Item\" WHERE \"ItemStorageId\" NOT IN (SELECT \"MerchantStoreId\" FROM config.\"MonsterDefinition\" WHERE \"MerchantStoreId\" IS NOT NULL) ORDER BY \"Id\"").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(service.BlockedUpdates, Is.Empty);
            Assert.That(after, Is.Not.EqualTo(before));
            Assert.That(after, Does.Contain("marker=4"));
            Assert.That(after, Does.Match(@"13/50/Illusion Sorcerer Covenant[^\n]*/1x2/"));
            Assert.That(after, Does.Match(@"13/51/Scroll of Blood[^\n]*/2x2/"));
            Assert.That(itemsAfter, Is.EqualTo(itemsBefore), "no player item row was changed, moved or removed");
            Assert.That(shopAfter, Is.EqualTo(shopBefore), "every shop item is still there with its definition, level and durability (only its slot may differ)");
            Assert.That(itemsAfter, Does.Contain(this._conflictItemId.ToString()));
            Assert.That(itemsAfter, Does.Contain(this._fineItemId.ToString()));
        });
    }

    /// <summary>A second run changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test, Order(3)]
    public async Task ARepeatedMoveChangesNothingAsync()
    {
        var before = await this.DumpAsync().ConfigureAwait(false);

        await this.RunAsync(new IllusionTempleDataUpdatePlugIn { AllowRelocation = true }).ConfigureAwait(false);

        Assert.That(await this.DumpAsync().ConfigureAwait(false), Is.EqualTo(before));
    }

    private static string ReadConnectionString()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ConnectionSettings.xml"));
        var start = text.IndexOf("<ConnectionString>", StringComparison.Ordinal) + "<ConnectionString>".Length;
        return text[start..text.IndexOf("</ConnectionString>", start, StringComparison.Ordinal)];
    }

    private static string WithDatabase(string connectionString, string database)
    {
        return new NpgsqlConnectionStringBuilder(connectionString) { Database = database }.ToString();
    }

    /// <summary>
    /// Refuses to run against anything but a server which exists only for this test: local, and no database on it which
    /// is not a system database or a database this test made (carrying its marker).
    /// </summary>
    private static async Task AssertDedicatedTestServerAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.That(builder.Host, Is.AnyOf("localhost", "127.0.0.1"), "only a local server may be used");
        var rows = await QueryAsync(WithDatabase(connectionString, "postgres"), "SELECT datname || '|' || coalesce(shobj_description(oid, 'pg_database'), '') FROM pg_database WHERE datname NOT IN ('postgres', 'template0', 'template1')").ConfigureAwait(false);
        foreach (var row in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.That(row.TrimEnd('\r'), Does.EndWith("|" + Marker), $"the server holds a database which is not this test's: {row.Split('|')[0]}");
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(WithDatabase(connectionString, "postgres"));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<string> QueryAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var text = new StringBuilder();
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            for (var column = 0; column < reader.FieldCount; column++)
            {
                text.Append(column == 0 ? string.Empty : "|").Append(reader.GetValue(column));
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    private Guid AddPlayer(IPlayerContext context, string login, ItemDefinition ticket, byte slot)
    {
        var account = context.CreateNew<Account>();
        account.LoginName = login;
        account.PasswordHash = "hash";
        account.Vault = context.CreateNew<ItemStorage>();
        var characterClass = this._configuration.CharacterClasses.First(c => c is { CanGetCreated: true, HomeMap: not null });
        var character = context.CreateNew<Character>();
        character.Name = login + "c";
        character.CharacterClass = characterClass;
        character.CurrentMap = characterClass.HomeMap;
        character.CreateDate = DateTime.UtcNow;
        character.KeyConfiguration = new byte[30];
        character.Inventory = context.CreateNew<ItemStorage>();
        account.Characters.Add(character);
        var item = context.CreateNew<Item>();
        item.Definition = ticket;
        item.Level = 3;
        item.ItemSlot = slot;
        item.Durability = 1;
        character.Inventory.Items.Add(item);
        return ((HNMO.Persistence.IIdentifiable)item).Id;
    }

    /// <summary>Runs the update through the update service with a new context, as the server does at start-up.</summary>
    private async Task<DataUpdateService> RunAsync(IConfigurationUpdatePlugIn update)
    {
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        var service = new DataUpdateService(provider, new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null));
        await service.ApplyUpdatesAsync([update], new Progress<(Guid, bool)>()).ConfigureAwait(false);
        return service;
    }

    /// <summary>Everything the move can change, read with SQL (not through the entities), as one text.</summary>
    private async Task<string> DumpAsync()
    {
        var text = new StringBuilder();
        text.AppendLine("defs:").Append(await QueryAsync(this._connectionString, "SELECT \"Group\" || '/' || \"Number\" || '/' || \"Name\"::text || '/' || \"Width\" || 'x' || \"Height\" || '/' || \"DropsFromMonsters\" || '/' || \"DropLevel\" FROM config.\"ItemDefinition\" WHERE \"Group\" = 13 AND \"Number\" IN (50, 51) ORDER BY \"Number\"").ConfigureAwait(false));
        text.AppendLine("drops:").Append(await QueryAsync(this._connectionString, "SELECT g.\"ItemLevel\" || '/' || d.\"Number\" FROM config.\"DropItemGroup\" g JOIN config.\"DropItemGroupItemDefinition\" l ON l.\"DropItemGroupId\" = g.\"Id\" JOIN config.\"ItemDefinition\" d ON d.\"Id\" = l.\"ItemDefinitionId\" WHERE d.\"Group\" = 13 AND d.\"Number\" IN (50, 51) ORDER BY 1").ConfigureAwait(false));
        text.AppendLine("temples:").Append(await QueryAsync(this._connectionString, "SELECT m.\"GameLevel\" || '/' || t.\"Number\" FROM config.\"MiniGameDefinition\" m JOIN config.\"ItemDefinition\" t ON t.\"Id\" = m.\"TicketItemId\" WHERE m.\"Type\" = " + (int)MiniGameType.IllusionTemple + " ORDER BY 1").ConfigureAwait(false));
        text.AppendLine("marker=" + (await QueryAsync(this._connectionString, "SELECT \"Version\" FROM config.\"ConfigurationUpdate\" WHERE \"Key\" = '" + new IllusionTempleDataUpdatePlugIn().Key + "'").ConfigureAwait(false)).Trim());
        return text.ToString();
    }
}
