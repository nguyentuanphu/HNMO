// <copyright file="CashShopCatalogPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// The cash shop page switches many packages in a real PostgreSQL database, with the caches and the change listener of a
/// running server. Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which
/// may create databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
/// <param name="classic">Whether the data is the one of Classic; otherwise, of Season 6.3.</param>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
public class CashShopCatalogPostgresTests(bool classic)
{
    private readonly string _databaseName = "hnmo_shop_page_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates the database with the data of the season.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the cash shop page.");
        }

        var settings = new NpgsqlConnectionStringBuilder(connectionString) { Database = this._databaseName, CommandTimeout = 120 };
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(settings.ConnectionString));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        PersistenceContextProvider? provider = null;
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => provider!), IConfigurationChangePublisher.None);
        provider = new PersistenceContextProvider(new NullLoggerFactory(), listener);
        this._contextProvider = provider;
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        if (classic)
        {
            await new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        provider.ResetCache();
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
    /// All packages go off sale, then all which can be delivered go on sale. The database and the running game have it at once,
    /// and nothing but the sale changes.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AllPackagesGoOffAndOnSaleAsync()
    {
        GameConfiguration running;
        using (var start = this._contextProvider.CreateNewConfigurationContext())
        {
            running = (await start.GetAsync<GameConfiguration>().ConfigureAwait(true)).Single();
        }

        var before = await this.ReadCatalogAsync().ConfigureAwait(true);
        var deliverable = running.CashShopConfiguration!.Packages.Count(p => CashShopCatalogCheck.CanBeSold(p, classic));
        Assert.That(deliverable, Is.GreaterThan(1));

        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._contextProvider);
        var owner = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(true);
        var shop = owner.PlugInConfigurations.First(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID);
        shop.IsActive = true;
        await (await dataSource.GetContextAsync(default).ConfigureAwait(true)).SaveChangesAsync().ConfigureAwait(true);

        var toasts = new Mock<IToastService>();
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.Configure<RequestLocalizationOptions>(options => options.AddSupportedUICultures("en"));
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        context.Services.AddSingleton<IDataSource<GameConfiguration>>(dataSource);
        context.Services.AddSingleton(Mock.Of<ILookupController>());
        context.Services.AddSingleton(toasts.Object);
        context.Services.AddSingleton(Mock.Of<ILogger<CashShopCatalog>>());
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.CashShopSwitch>();
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.CashShopBannerCard>();

        var cut = context.Render<CashShopCatalog>(parameters => parameters.Add(p => p.ClassicModeOverride, classic));
        cut.WaitForState(() => cut.FindAll("#cashshop-take-off-sale").Count == 1, TimeSpan.FromSeconds(30));

        await cut.Find("#cashshop-take-off-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-sale-confirm").ClickAsync().ConfigureAwait(true);
        cut.WaitForState(() => cut.FindAll("#cashshop-sale-question").Count == 0, TimeSpan.FromSeconds(30));
        var off = await this.ReadCatalogAsync().ConfigureAwait(true);
        Assert.That(off.Values.Count(p => p.IsForSale), Is.Zero, "the database");
        Assert.That(running.CashShopConfiguration.Packages.Count(p => p.IsForSale), Is.Zero, "the running game");

        await cut.Find("#cashshop-put-on-sale").ClickAsync().ConfigureAwait(true);
        await cut.Find("#cashshop-sale-confirm").ClickAsync().ConfigureAwait(true);
        cut.WaitForState(() => cut.FindAll("#cashshop-sale-question").Count == 0, TimeSpan.FromSeconds(30));
        var on = await this.ReadCatalogAsync().ConfigureAwait(true);

        Assert.Multiple(() =>
        {
            Assert.That(on.Values.Count(p => p.IsForSale), Is.EqualTo(deliverable), "the database");
            Assert.That(running.CashShopConfiguration.Packages.Count(p => p.IsForSale), Is.EqualTo(deliverable), "the running game");
            Assert.That(on.ToDictionary(p => p.Key, p => p.Value.Others), Is.EqualTo(before.ToDictionary(p => p.Key, p => p.Value.Others)), "the rest of the catalog");
        });
        toasts.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Exactly(2));
        toasts.Verify(t => t.ShowError(It.IsAny<string>()), Times.Never);
    }

    private async Task<Dictionary<Guid, (bool IsForSale, string Others)>> ReadCatalogAsync()
    {
        using var database = new PersistenceContextProvider(new NullLoggerFactory(), null).CreateNewContext();
        var configuration = (await database.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        return configuration.CashShopConfiguration!.Packages.ToDictionary(
            package => package.GetId(),
            package => (package.IsForSale, string.Create(
                CultureInfo.InvariantCulture,
                $"{package.PackageSequence} {package.Name.Value} {package.Price} {package.CoinType} {package.IsGiftable} {package.IsBundle}: ")
                + string.Join("; ", package.Products.OrderBy(p => p.PriceSequence).ThenBy(p => p.ProductSequence).Select(p => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{p.ProductSequence} {p.PriceSequence} {p.Price} {p.ItemDefinition?.GetId()} {p.ItemLevel} {p.Quantity} {p.Duration}")))));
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
