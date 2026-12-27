// <copyright file="MaintenanceToolsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.IO;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// The maintenance tools with real databases: the in-memory store hands out complete accounts, PostgreSQL lists them
/// without their characters and items.
/// </summary>
[TestFixture(HnmoSeasonInstance.SeasonSix)]
[TestFixture(HnmoSeasonInstance.SeasonNine)]
[TestFixture(HnmoSeasonInstance.Arena)]
[TestFixture(HnmoSeasonInstance.Classic)]
[NonParallelizable]
public sealed class MaintenanceToolsPostgresTests(string openSeason)
{
    private const long TooMuchExperience = 1_000_000_000_000;
    private static readonly string[] Logins = ["empty", "sixchar", "otherchar", "sixvault"];

    private readonly string _database = "maint" + Guid.NewGuid().ToString("N")[..8];
    private string _server = string.Empty;
    private ISharedAccountStore? _previousStore;
    private ISeasonAccountContents? _previousContents;
    private (IDatabaseConnectionSettingProvider Database, PersistenceContextProvider Provider, GameConfiguration Configuration) _six;
    private (IDatabaseConnectionSettingProvider Database, PersistenceContextProvider Provider, GameConfiguration Configuration) _open;

    /// <summary>
    /// Creates Season 6.3 and one other season: the open one, or for Season 6.3's panel Classic, which nobody runs any more.
    /// </summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabasesAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { } server || !server.Contains('=', StringComparison.Ordinal))
        {
            Assert.Ignore("Needs a PostgreSQL server; set HNMO_TEST_POSTGRES to its connection string.");
            return;
        }

        this._server = server;
        this._previousStore = SharedAccountStore.Current;
        this._previousContents = SeasonAccountContents.Current;
        var otherSeason = openSeason == HnmoSeasonInstance.SeasonSix ? HnmoSeasonInstance.Classic : openSeason;
        this._six = await this.CreateSeasonAsync(HnmoSeasonInstance.SeasonSix, 400).ConfigureAwait(false);
        var other = await this.CreateSeasonAsync(otherSeason, 350).ConfigureAwait(false);
        this._open = openSeason == HnmoSeasonInstance.SeasonSix ? this._six : other;
        SharedAccountStore.Current = openSeason == HnmoSeasonInstance.SeasonSix ? null : new PostgresSharedAccountStore(this.ConnectionStringOf(HnmoSeasonInstance.SeasonSix));
        SeasonAccountContents.Current = new PostgresSeasonAccountContents(this.ConnectionStringOf(openSeason));

        await AddAccountAsync(this._six, "empty", null, 0).ConfigureAwait(false);
        await AddAccountAsync(this._six, "sixchar", "InSix", 0).ConfigureAwait(false);
        await AddAccountAsync(this._six, "sixvault", null, 2).ConfigureAwait(false);
        await AddAccountAsync(this._six, "otherchar", null, 0).ConfigureAwait(false);
        await AddAccountAsync(other, "OtherChar", "InOther", 0).ConfigureAwait(false);
        await AddAccountAsync(other, "empty", null, 0).ConfigureAwait(false);
    }

    /// <summary>Removes the databases and the shared state.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task RemoveDatabasesAsync()
    {
        if (this._server.Length == 0)
        {
            return;
        }

        SharedAccountStore.Current = this._previousStore;
        SeasonAccountContents.Current = this._previousContents;
        foreach (var login in Logins)
        {
            AccountDeletionStore.Remove(login);
        }

        NpgsqlConnection.ClearAllPools();
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            await this.ReadNumberAsync("postgres", $"DROP DATABASE IF EXISTS \"{this.NameOf(season.Key)}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>Only the really empty account is listed and banned, in the shared database; nobody else is touched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CleanUpBansOnlyTheEmptyAccountAsync()
    {
        using var connection = ConnectionConfigurator.UseTemporarily(this._open.Database);
        var operations = this.CreateOperations();
        var preview = await operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false);
        Assert.That(preview.Select(a => a.LoginName), Is.EqualTo(new[] { "empty" }));

        // Zen in the storage of another season protects the account as well.
        var otherSeason = this.NameOf(openSeason == HnmoSeasonInstance.SeasonSix ? HnmoSeasonInstance.Classic : openSeason);
        const string Zen = "UPDATE data.\"ItemStorage\" SET \"Money\" = {0} WHERE \"Id\" = (SELECT \"VaultId\" FROM data.\"Account\" WHERE \"LoginName\" = 'empty') RETURNING 1";
        await this.ReadNumberAsync(otherSeason, string.Format(Zen, 5)).ConfigureAwait(false);
        Assert.That(await operations.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false), Has.None.Matches<MaintenanceAccountCandidate>(a => a.LoginName == "empty"));
        await this.ReadNumberAsync(otherSeason, string.Format(Zen, 0)).ConfigureAwait(false);

        var withVaults = await operations.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(withVaults.Select(a => (a.LoginName, a.VaultItemCount)), Is.EquivalentTo(new[] { ("empty", 0), ("sixvault", 2) }));

        Assert.That(await operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, Logins, default).ConfigureAwait(false), Is.EqualTo(1));

        const string Banned = "SELECT count(*) FROM data.\"Account\" WHERE \"State\" = {0}";
        var six = this.NameOf(HnmoSeasonInstance.SeasonSix);
        Assert.That(await this.ReadNumberAsync(six, string.Format(Banned, (int)AccountState.Banned)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ReadNumberAsync(six, "SELECT \"State\" FROM data.\"Account\" WHERE \"LoginName\" = 'empty'").ConfigureAwait(false), Is.EqualTo((int)AccountState.Banned));
        Assert.That(AccountDeletionStore.FindByLogin("empty")?.PreviousState, Is.EqualTo(AccountState.Normal));
    }

    /// <summary>The experience tool finds and corrects the open season's character, and no other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExperienceIsCorrectedInTheOpenSeasonOnlyAsync()
    {
        using var connection = ConnectionConfigurator.UseTemporarily(this._open.Database);
        var operations = this.CreateOperations();
        var inSix = openSeason == HnmoSeasonInstance.SeasonSix;
        var preview = await operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(preview.Select(i => i.CharacterName), Is.EqualTo(new[] { inSix ? "InSix" : "InOther" }));
        Assert.That(await operations.FixExperienceIssuesAsync(preview.Select(i => i.CharacterId).ToList(), default).ConfigureAwait(false), Is.EqualTo(1));

        const string Experience = "SELECT \"Experience\" FROM data.\"Character\"";
        var other = this.NameOf(inSix ? HnmoSeasonInstance.Classic : openSeason);
        Assert.That(await this.ReadNumberAsync(this.NameOf(HnmoSeasonInstance.SeasonSix), Experience).ConfigureAwait(false), inSix ? Is.EqualTo(preview[0].FixedExperience) : Is.EqualTo(TooMuchExperience));
        Assert.That(await this.ReadNumberAsync(other, Experience).ConfigureAwait(false), inSix ? Is.EqualTo(TooMuchExperience) : Is.EqualTo(preview[0].FixedExperience));
        Assert.That(await operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The database finds two items with the same serial in the open season; the newer one is removed there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CopyIsRemovedInTheOpenSeasonAsync()
    {
        var name = this.NameOf(openSeason);
        using var connection = ConnectionConfigurator.UseTemporarily(this._open.Database);
        await AddAccountAsync(this._open, "copies", null, 2).ConfigureAwait(false);
        const string OfCopies = "\"ItemStorageId\" = (SELECT \"VaultId\" FROM data.\"Account\" WHERE \"LoginName\" = 'copies')";
        await this.ReadNumberAsync(name, $"UPDATE data.\"Item\" SET \"Serial\" = '5e000000-0000-7000-8000-000000000001' WHERE {OfCopies} RETURNING 1").ConfigureAwait(false);
        if (openSeason != HnmoSeasonInstance.SeasonSix)
        {
            // The copies of another season belong to its own panel.
            await this.ReadNumberAsync(this.NameOf(HnmoSeasonInstance.SeasonSix), "UPDATE data.\"Item\" SET \"Serial\" = '5e000000-0000-7000-8000-000000000002' RETURNING 1").ConfigureAwait(false);
        }

        var items = await this.ReadNumberAsync(name, "SELECT count(*) FROM data.\"Item\"").ConfigureAwait(false);

        // An option must go with its item.
        await this.ReadNumberAsync(name, $"INSERT INTO data.\"ItemOptionLink\" (\"Id\", \"ItemId\", \"Level\", \"Index\") SELECT gen_random_uuid(), \"Id\", 1, 0 FROM data.\"Item\" WHERE {OfCopies} RETURNING 1").ConfigureAwait(false);
        var stateFile = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"duplicates-{Guid.NewGuid():N}.json");
        var operations = this.CreateOperations();
        var preview = await operations.PreviewDuplicateItemsAsync(stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Select(i => (i.AccountLogin, i.Place, i.IsSuspicious)), Is.EqualTo(new[] { ("copies", "vault", false), ("copies", "vault", true) }));
        Assert.That(await operations.RemoveDuplicateItemsAsync([preview[1].ItemId], stateFile, default).ConfigureAwait(false), Has.Property("Removed").EqualTo(1).And.Property("Errors").Empty);

        Assert.That(await operations.PreviewDuplicateItemsAsync(stateFile, default).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ReadNumberAsync(name, $"SELECT count(*) FROM data.\"Item\" WHERE \"Id\" = '{preview[0].ItemId}' AND {OfCopies}").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ReadNumberAsync(name, "SELECT count(*) FROM data.\"Item\"").ConfigureAwait(false), Is.EqualTo(items - 1));
        Assert.That(await this.ReadNumberAsync(name, "SELECT count(*) FROM data.\"ItemOptionLink\"").ConfigureAwait(false), Is.EqualTo(1));
        await this.ReadNumberAsync(name, "DELETE FROM data.\"Account\" WHERE \"LoginName\" = 'copies' RETURNING 1").ConfigureAwait(false);
    }

    private static async Task AddAccountAsync((IDatabaseConnectionSettingProvider Database, PersistenceContextProvider Provider, GameConfiguration Configuration) season, string login, string? character, int vaultItems)
    {
        using var connection = ConnectionConfigurator.UseTemporarily(season.Database);
        using var context = season.Provider.CreateNewPlayerContext(season.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = login;
        account.PasswordHash = "-";
        account.EMail = string.Empty;
        account.RegistrationDate = DateTime.UtcNow.AddDays(-400);
        account.Vault = context.CreateNew<ItemStorage>();
        for (var i = 0; i < vaultItems; i++)
        {
            var item = context.CreateNew<Item>();
            item.Definition = season.Configuration.Items.First();
            item.ItemSlot = (byte)i;
            account.Vault.Items.Add(item);
        }

        if (character is not null)
        {
            var created = context.CreateNew<Character>();
            created.Name = character;
            created.CharacterClass = season.Configuration.CharacterClasses.First();
            created.CurrentMap = season.Configuration.Maps.First();
            created.Inventory = context.CreateNew<ItemStorage>();
            created.Experience = TooMuchExperience;
            created.Attributes.Add(context.CreateNew<StatAttribute>(season.Configuration.Attributes.First(a => a.Id == Stats.Level.Id), 10f));
            account.Characters.Add(created);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private MaintenanceToolsOperations CreateOperations()
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._open.Configuration);
        return new MaintenanceToolsOperations(this._open.Provider, source.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, itemSerials: new PostgresItemSerialDatabase(this.ConnectionStringOf(openSeason)));
    }

    private async Task<(IDatabaseConnectionSettingProvider Database, PersistenceContextProvider Provider, GameConfiguration Configuration)> CreateSeasonAsync(string season, short maximumLevel)
    {
        await this.ReadNumberAsync("postgres", $"CREATE DATABASE \"{this.NameOf(season)}\"").ConfigureAwait(false);
        var database = new OneDatabase(this.ConnectionStringOf(season));
        using var connection = ConnectionConfigurator.UseTemporarily(database);
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        using (var context = provider.CreateNewContext())
        {
            var configuration = context.CreateNew<GameConfiguration>();
            configuration.MaximumLevel = maximumLevel;
            configuration.ExperienceFormula = "10 * level * level";
            configuration.Attributes.Add(context.CreateNew<AttributeDefinition>(Stats.Level.Id, Stats.Level.Designation, Stats.Level.Description));
            var map = context.CreateNew<GameMapDefinition>();
            map.Name = "Map";
            map.TerrainData = new byte[ushort.MaxValue + 3];
            configuration.Maps.Add(map);
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.Name = "Class";
            characterClass.HomeMap = map;
            configuration.CharacterClasses.Add(characterClass);
            var item = context.CreateNew<ItemDefinition>();
            item.Name = "Apple";
            item.Width = 1;
            item.Height = 1;
            configuration.Items.Add(item);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        IDataSource<GameConfiguration> source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        return (database, provider, await source.GetOwnerAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false));
    }

    private string NameOf(string season) => HnmoSeasonInstance.DatabaseNameFor(season, this._database);

    private string ConnectionStringOf(string season) => new NpgsqlConnectionStringBuilder(this._server) { Database = this.NameOf(season), Pooling = false }.ConnectionString;

    private async Task<long> ReadNumberAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._server) { Database = database, Pooling = false }.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false) ?? 0L, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class OneDatabase(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
