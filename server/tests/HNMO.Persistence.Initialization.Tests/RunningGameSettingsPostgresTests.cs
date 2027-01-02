// <copyright file="RunningGameSettingsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Settings are saved into a real PostgreSQL database, with the caches and the change listener of a running server, and reach the
/// running game. Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which
/// may create databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
/// <param name="season">The season key (<see cref="HnmoSeasonInstance.SeasonSix"/>, <see cref="HnmoSeasonInstance.Classic"/>, <see cref="HnmoSeasonInstance.SeasonNine"/>, or <see cref="HnmoSeasonInstance.Arena"/>).</param>
[TestFixture(HnmoSeasonInstance.SeasonSix)]
[TestFixture(HnmoSeasonInstance.Classic)]
[TestFixture(HnmoSeasonInstance.SeasonNine)]
[TestFixture(HnmoSeasonInstance.Arena)]
[NonParallelizable]
public class RunningGameSettingsPostgresTests(string season)
{
    private readonly string _databaseName = "hnmo_running_game_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _running = null!;

    /// <summary>Creates the database with the data of the season.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the settings of a running game.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        // HnmoSeasonInstance.Current is read once per process from HNMO_SEASON, so s6/s9/arena must each run in a matching process.
        if (!string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(HnmoSeasonInstance.Current, season, StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore($"Run with {HnmoSeasonInstance.EnvironmentVariableName}={season} in its own process (current process is {HnmoSeasonInstance.Current}).");
        }

        // Like the server program: what a page saves goes to the objects which the running game uses.
        PersistenceContextProvider? provider = null;
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => provider!), IConfigurationChangePublisher.None);
        provider = new PersistenceContextProvider(new NullLoggerFactory(), listener);
        this._contextProvider = provider;
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        if (string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase))
        {
            await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        provider.ResetCache();
        using var start = provider.CreateNewConfigurationContext();
        this._running = (await start.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// The general settings are saved: the running game has the new value, and still its cash shop, castle siege and duels.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GeneralSettingsTakeNothingAwayAsync()
    {
        var shop = this._running.CashShopConfiguration;
        var siege = this._running.CastleSiegeConfiguration;
        var duel = this._running.DuelConfiguration;
        Assert.That(shop, Is.Not.Null);
        if (!string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase))
        {
            Assert.That(siege, Is.Not.Null);
            Assert.That(duel, Is.Not.Null);
        }

        if (string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
            || string.Equals(season, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            var thirdWingsChance = this._running.Monsters
                .SelectMany(m => m.ItemCraftings)
                .Single(c => c.Number == 39)
                .SimpleCraftingSettings!.ResultItemExcellentOptionChance;
            var expectedChance = string.Equals(season, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)
                ? (byte)0
                : (byte)10;
            Assert.That(thirdWingsChance, Is.EqualTo(expectedChance), $"Crafting #39 ResultItemExcellentOptionChance mismatch for {season}");
        }

        for (var i = 0; i < 3; i++)
        {
            await this.SaveAsync(configuration => configuration.ExperienceRate += 1).ConfigureAwait(false);
        }

        Assert.That(this._running.CashShopConfiguration, Is.SameAs(shop));
        Assert.That(this._running.CastleSiegeConfiguration, Is.SameAs(siege));
        Assert.That(this._running.DuelConfiguration, Is.SameAs(duel));
    }

    /// <summary>
    /// A package of the cash shop is changed: the running game sells it for the new price, with the items it uses itself.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ChangedPackageReachesTheRunningGameAsync()
    {
        var running = this._running.CashShopConfiguration!.Packages.First(p => p.Products.Count > 0);
        var product = running.Products.First();
        var products = running.Products.ToList();
        var (isForSale, price, productPrice) = (running.IsForSale, running.Price, product.Price);

        await this.SaveAsync(configuration =>
        {
            var package = configuration.CashShopConfiguration!.Packages.Single(p => p.GetId() == running.GetId());
            package.IsForSale = !package.IsForSale;
            package.Price += 7;
            package.Products.Single(p => p.GetId() == product.GetId()).Price += 9;
        }).ConfigureAwait(false);

        Assert.That(running.IsForSale, Is.EqualTo(!isForSale));
        Assert.That(running.Price, Is.EqualTo(price + 7));
        Assert.That(product.Price, Is.EqualTo(productPrice + 9));
        Assert.That(running.Products, Is.EquivalentTo(products));
        Assert.That(products.Select(p => p.ItemDefinition).OfType<ItemDefinition>().Distinct(), Is.SubsetOf(this._running.Items));
    }

    /// <summary>
    /// A skill is saved: the running game keeps the settings of its area and gets a changed value of them.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ChangedSkillKeepsItsAreaAsync()
    {
        var running = this._running.Skills.First(s => s.AreaSkillSettings is not null);
        var area = running.AreaSkillSettings!;
        var (range, delay) = (running.Range, area.EffectRange);

        await this.SaveAsync(configuration => configuration.Skills.Single(s => s.GetId() == running.GetId()).Range++).ConfigureAwait(false);
        Assert.That(running.Range, Is.EqualTo(range + 1));
        Assert.That(running.AreaSkillSettings, Is.SameAs(area));

        await this.SaveAsync(configuration => configuration.Skills.Single(s => s.GetId() == running.GetId()).AreaSkillSettings!.EffectRange++).ConfigureAwait(false);
        Assert.That(area.EffectRange, Is.EqualTo(delay + 1));
        Assert.That(running.AreaSkillSettings, Is.SameAs(area));
    }

    /// <summary>
    /// The reward of a quest is changed: the running game gives the new amount.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ChangedQuestRewardReachesTheRunningGameAsync()
    {
        var running = this._running.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.Rewards).FirstOrDefault();
        if (running is null)
        {
            Assert.Ignore("This season has no quests with rewards.");
        }

        var value = running!.Value;
        await this.SaveAsync(configuration => configuration.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.Rewards)
            .Single(r => r.GetId() == running.GetId()).Value++).ConfigureAwait(false);
        Assert.That(running.Value, Is.EqualTo(value + 1));
    }

    /// <summary>
    /// A value of an object of the type is changed and saved: the same object of the running game has it. Preferably, it's an
    /// object which the lists of the search and of the general editors don't have.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>A task.</returns>
    [TestCaseSource(typeof(ConfigurationParts), nameof(ConfigurationParts.GetTypes))]
    public async Task ChangedValueReachesTheRunningGameAsync(Type type)
    {
        var property = type.GetProperties().FirstOrDefault(p => p.CanWrite
            && !p.IsDefined(typeof(TransientAttribute))
            && (p.PropertyType == typeof(int) || p.PropertyType == typeof(byte) || p.PropertyType == typeof(short) || p.PropertyType == typeof(ushort)
                || p.PropertyType == typeof(long) || p.PropertyType == typeof(float) || p.PropertyType == typeof(double) || p.PropertyType == typeof(bool)));
        var known = GameConfigurationHelper.Enumerables.TryGetValue(type, out var enumerable)
            ? enumerable(this._running).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance)
            : [];
        var running = ConfigurationParts.Of(this._running)
            .Where(part => ConfigurationParts.GetModelType(part) == type)
            .OrderBy(part => known.Contains(part))
            .FirstOrDefault();
        if (property is null || running is null)
        {
            Assert.Ignore($"{type.Name}: no simple value, or this season has no such object.");
        }

        var old = property!.GetValue(running);
        var changed = old is bool flag ? !flag : Convert.ChangeType(Convert.ToDouble(old) > 0 ? Convert.ToDouble(old) - 1 : 1, property.PropertyType);
        await this.SaveAsync(configuration => property.SetValue(
            ConfigurationParts.Of(configuration).Single(part => ConfigurationParts.GetModelType(part) == type && part.GetId() == running!.GetId()),
            changed)).ConfigureAwait(false);
        Assert.That(property.GetValue(running), Is.EqualTo(changed), $"{type.Name}.{property.Name}");
    }

    /// <summary>
    /// A monster's value which the host changed and which was saved without its name keeps the host's number: saved, updated
    /// by the update of the event monsters, saved again and read with a new context, twice.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AChangedMonsterValueWithoutNameSurvivesTheUpdateAsync()
    {
        // An own provider: the running game of the other tests keeps its objects.
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        short[] numbers = [300, 301, 302, 303, 466];
        var expected = string.Empty;
        await InNewContextAsync(provider, configuration =>
        {
            for (var i = 0; i < numbers.Length; i++)
            {
                var values = configuration.Monsters.Single(m => m.Number == numbers[i]).Attributes.OrderBy(a => a.AttributeDefinition!.Id).ToList();
                values[i].Value = 23456;
            }

            expected = Describe(configuration);
            foreach (var value in numbers.SelectMany(n => configuration.Monsters.Single(m => m.Number == n).Attributes))
            {
                value.AttributeDefinition = null;
            }
        }).ConfigureAwait(false);
        await InNewContextAsync(provider, configuration => Assert.That(configuration.Monsters.Single(m => m.Number == 300).Attributes.Select(a => a.AttributeDefinition), Is.All.Null)).ConfigureAwait(false);

        for (var run = 0; run < 2; run++)
        {
            provider.ResetCache();
            using (var context = provider.CreateNewContext())
            {
                var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
                UpdatePlugInBase update = string.Equals(season, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase)
                    ? new EventMonsterValuesUpdatePlugIn097d()
                    : new EventMonsterValuesUpdatePlugInSeason6();
                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
                Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
            }

            await InNewContextAsync(provider, configuration => Assert.That(Describe(configuration), Is.EqualTo(expected))).ConfigureAwait(false);
        }

        string Describe(GameConfiguration configuration) => string.Join('\n', numbers.Select(n => $"{n}: " + string.Join(';', configuration.Monsters.Single(m => m.Number == n).Attributes.Select(a => $"{a.AttributeDefinition?.Id}={a.Value}").Order(StringComparer.Ordinal))));
    }

    private static async Task InNewContextAsync(PersistenceContextProvider provider, Action<GameConfiguration> action)
    {
        provider.ResetCache();
        using var context = provider.CreateNewContext();
        action((await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single());
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task SaveAsync(Action<GameConfiguration> change)
    {
        using var page = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._contextProvider);
        change((GameConfiguration)await page.GetOwnerAsync().ConfigureAwait(false));
        var context = await page.GetContextAsync(CancellationToken.None).ConfigureAwait(false);
        var start = Stopwatch.GetTimestamp();
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        await TestContext.Out.WriteLineAsync($"Saved in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms").ConfigureAwait(false);
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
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
