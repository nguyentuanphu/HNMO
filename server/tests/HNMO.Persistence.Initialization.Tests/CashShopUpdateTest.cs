// <copyright file="CashShopUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Captions;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests the initialization of the cash shop configuration for new and existing season 6 databases.
/// </summary>
[TestFixture]
internal class CashShopUpdateTest
{
    /// <summary>
    /// The packages which a new server sells: 72 permanent ones and the time-limited ones whose items exist.
    /// </summary>
    private const int PackagesForSale = 197;

    private const int PermanentPackagesForSale = 72;

    /// <summary>
    /// The packages of the items which delivery plugins apply: the Summoner and Rage Fighter
    /// Character Cards, the Magic Backpack and the Vault Expansion Certificate, for WCoin (C) and (P).
    /// </summary>
    private static readonly int[] DeliveryPackages = [126, 127, 258, 259, 260, 261, 263, 264];

    /// <summary>
    /// Old package names link by their script number even when database ids differ, without replacing custom names.
    /// </summary>
    [Test]
    public async Task PackageNamesLinkAndTranslateWithoutChangingTheCatalogAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var packages = gameConfiguration.CashShopConfiguration!.Packages.ToList();
        var chinese = CultureInfo.GetCultureInfo("zh-CN");
        Assert.That(packages, Has.All.Matches<CashShopPackage>(p =>
            p.Name.SourceKey?.StartsWith("CashShopPackageNames/", StringComparison.Ordinal) is true));
        var reference = CaptionLinkReference.Create(gameConfiguration);
        var original = packages.ToDictionary(p => p.PackageSequence, p => p.Name);
        var catalog = packages.Select(p => (p.PackageSequence, p.Price, p.CoinType, p.IsForSale, p.IsGiftable, p.IsBundle, Products: p.Products.ToArray())).ToArray();
        foreach (var package in packages)
        {
            package.SetGuid(Guid.NewGuid());
            package.Name = new LocalizedString(package.Name.ValueInNeutralLanguage);
        }

        var customized = packages.Single(p => p.PackageSequence == 3);
        customized.Name = "Custom ticket";
        var customTranslation = packages.Single(p => p.PackageSequence == 4);
        customTranslation.Name = customTranslation.Name.WithTranslation(chinese, "自定义药水");
        var result = ConfigurationCaptions.LinkSourceKeys(gameConfiguration, reference);
        Assert.That(result.Linked, Is.EqualTo(packages.Count - 1));
        Assert.That(result.SkippedBecauseOfCustomizedNeutralText, Is.EqualTo(1));
        Assert.That(customized.Name.SourceKey, Is.Null);
        Assert.That(customTranslation.Name.GetOwnTranslation(chinese), Is.EqualTo("自定义药水"));
        Assert.That(packages.Single(p => p.PackageSequence == 6).Name.GetOwnTranslation(chinese), Is.Null);
        var changes = ConfigurationCaptions.DetermineChanges(gameConfiguration)
            .Where(change => change.CultureName == chinese.Name && change.IsRecommended).ToList();
        ConfigurationCaptions.ApplyChanges(gameConfiguration, changes.Select(change => change.Id));
        foreach (var package in packages.Where(p => p != customized && p != customTranslation))
        {
            Assert.That(package.Name.GetOwnTranslation(chinese), Is.EqualTo(original[package.PackageSequence].GetOwnTranslation(chinese)));
            Assert.That(package.Name.ValueInNeutralLanguage, Is.EqualTo(original[package.PackageSequence].ValueInNeutralLanguage));
        }

        Assert.That(customTranslation.Name.GetOwnTranslation(chinese), Is.EqualTo("自定义药水"));
        Assert.That(ConfigurationCaptions.LinkSourceKeys(gameConfiguration, reference).Linked, Is.Zero);
        Assert.That(ConfigurationCaptions.DetermineChanges(gameConfiguration).Any(change => change.CultureName == chinese.Name && change.IsRecommended), Is.False);
        Assert.That(packages.Select(p => (p.PackageSequence, p.Price, p.CoinType, p.IsForSale, p.IsGiftable, p.IsBundle, Products: p.Products.ToArray())), Is.EqualTo(catalog));
    }

    /// <summary>
    /// Duplicate script numbers on either side cannot identify an old package safely.
    /// </summary>
    /// <param name="duplicateReference">Whether the reference rather than the target has duplicate numbers.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void DuplicatePackageNumbersAreNotLinked(bool duplicateReference)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        GameConfiguration CreateConfiguration(bool reference)
        {
            var configuration = context.CreateNew<GameConfiguration>();
            configuration.CashShopConfiguration = context.CreateNew<CashShopConfiguration>();
            for (var i = 0; i < (reference == duplicateReference ? 2 : 1); i++)
            {
                var package = context.CreateNew<CashShopPackage>();
                package.PackageSequence = 6;
                package.Name = reference
                    ? LocalizedString.FromResource(() => Properties.CashShopPackageNames.SDBoostAura)
                    : new LocalizedString("SD Boost Aura");
                configuration.CashShopConfiguration.Packages.Add(package);
            }

            return configuration;
        }

        var reference = CreateConfiguration(true);
        var existing = CreateConfiguration(false);
        Assert.That(ConfigurationCaptions.LinkSourceKeys(existing, reference).Linked, Is.Zero);
        Assert.That(existing.CashShopConfiguration!.Packages, Has.All.Matches<CashShopPackage>(p => p.Name.SourceKey is null));
    }

    /// <summary>
    /// Tests that a freshly initialized database contains the cash shop configuration
    /// which matches the cash shop script 512.2012.084 of the game client.
    /// </summary>
    [Test]
    public async Task FreshDatabaseContainsCashShopAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        var configuration = gameConfiguration.CashShopConfiguration;
        Assert.That(configuration, Is.Not.Null);
        Assert.That(configuration!.ScriptSaleZone, Is.EqualTo(512));
        Assert.That(configuration.ScriptYear, Is.EqualTo(2012));
        Assert.That(configuration.ScriptYearId, Is.EqualTo(84));
        Assert.That(configuration.Packages, Has.Count.EqualTo(PackagesForSale));
        Assert.That(configuration.Packages.Select(p => p.PackageSequence), Is.Unique);
        Assert.That(configuration.Packages, Has.All.Matches<CashShopPackage>(p => p.Products.Select(product => product.PriceSequence).Distinct().Count() == p.Products.Count));
        Assert.That(
            configuration.Packages.Where(p => p.IsForSale).SelectMany(p => p.Products),
            Has.All.Matches<CashShopProduct>(product => product.ItemDefinition is not null && product.CanBeDelivered()));
        Assert.That(configuration.Packages.Count(p => p.IsForSale && p.Products.All(product => product.Duration == TimeSpan.Zero)), Is.EqualTo(PermanentPackagesForSale));
        Assert.That(configuration.Packages.Count(p => p.IsForSale), Is.EqualTo(PackagesForSale));
        Assert.That(configuration.Packages.Where(p => DeliveryPackages.Contains(p.PackageSequence)), Has.All.Matches<CashShopPackage>(p => p.IsForSale));

        var seal = configuration.Packages.Single(p => p.PackageSequence == 122);
        Assert.That(seal.Name.ValueInNeutralLanguage, Is.EqualTo("Seal of Wealth"));
        Assert.That(seal.CoinType, Is.EqualTo(CashShopCoinType.WCoinC));
        Assert.That(seal.IsBundle, Is.False);
        Assert.That(seal.Products.Select(p => p.Duration), Is.EquivalentTo(new[] { TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromDays(7), TimeSpan.FromDays(30) }));
    }

    /// <summary>
    /// Tests that the update adds the cash shop configuration to an existing database
    /// which doesn't have it yet, and that applying it twice doesn't change anything.
    /// </summary>
    [Test]
    public async Task UpdateAddsCashShopToExistingDatabaseAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        gameConfiguration.CashShopConfiguration = null;

        var update = new AddCashShopUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var configuration = gameConfiguration.CashShopConfiguration;
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(configuration, Is.Not.Null);
        Assert.That(gameConfiguration.CashShopConfiguration, Is.SameAs(configuration));
        Assert.That(configuration!.Packages, Has.Count.EqualTo(PackagesForSale));
    }

    /// <summary>
    /// Tests that the update assigns the items of the delivery plugins to the products of a configuration
    /// which was created without these items, and puts their
    /// packages on sale. Applying it twice doesn't add the items twice.
    /// </summary>
    [Test]
    public async Task UpdateAssignsDeliveryItemsToExistingCatalogAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        var deliveryItems = gameConfiguration.Items.Where(IsDeliveryItem).ToList();
        foreach (var package in configuration.Packages.Where(p => DeliveryPackages.Contains(p.PackageSequence)))
        {
            package.IsForSale = false;
            package.Products.ToList().ForEach(product => product.ItemDefinition = null);
        }

        deliveryItems.ForEach(item => gameConfiguration.Items.Remove(item));

        var update = new AddCashShopUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.Items.Count(IsDeliveryItem), Is.EqualTo(4));
        Assert.That(configuration.Packages.Count(p => p.IsForSale), Is.EqualTo(PackagesForSale));
        Assert.That(
            configuration.Packages.Where(p => DeliveryPackages.Contains(p.PackageSequence)).SelectMany(p => p.Products),
            Has.All.Matches<CashShopProduct>(product => product.ItemDefinition is { } item && IsDeliveryItem(item)));
    }

    /// <summary>
    /// An existing server keeps selling exactly what it sold: everything time-limited goes off, applying it twice
    /// changes nothing.
    /// </summary>
    [Test]
    public async Task ExistingServerKeepsTimeLimitedPackagesOffAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        var sold = configuration.Packages.Where(p => p.IsForSale && p.Products.All(product => product.CanBeDeliveredPermanently())).Select(p => p.PackageSequence).ToList();

        var update = new KeepTimeLimitedPackagesOffUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(sold, Has.Count.EqualTo(PermanentPackagesForSale));
        Assert.That(configuration.Packages.Where(p => p.IsForSale).Select(p => p.PackageSequence), Is.EquivalentTo(sold));
        Assert.That(configuration.Packages, Has.Count.EqualTo(PackagesForSale));
    }

    /// <summary>An updated server sells the same packages as a new one; what the host took off sale stays off.</summary>
    [Test]
    public async Task UpdatedServerSellsTheTimeLimitedPackagesAsync()
    {
        const int permanentPackage = 260;
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        configuration.Packages.Single(p => p.PackageSequence == permanentPackage).IsForSale = false;

        await new SellTimeLimitedPackagesUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(configuration.Packages.Where(p => !p.IsForSale).Select(p => p.PackageSequence), Is.EqualTo(new[] { permanentPackage }));
    }

    /// <summary>A host who put a time-limited package on sale has chosen, so the update changes nothing.</summary>
    [Test]
    public async Task ChoiceOfTheHostStaysAsync()
    {
        const int chosenPackage = 122;
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        configuration.Packages.Single(p => p.PackageSequence == chosenPackage).IsForSale = true;

        await new SellTimeLimitedPackagesUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(configuration.Packages.Count(p => p.IsForSale), Is.EqualTo(PermanentPackagesForSale + 1));
    }

    /// <summary>A package without a price isn't given away.</summary>
    [Test]
    public async Task FreeTimeLimitedPackageStaysOffAsync()
    {
        const int freePackage = 122;
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        configuration.Packages.Single(p => p.PackageSequence == freePackage).Products.First().Price = 0;

        await new SellTimeLimitedPackagesUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(configuration.Packages.Where(p => !p.IsForSale).Select(p => p.PackageSequence), Is.EqualTo(new[] { freePackage }));
    }

    /// <summary>
    /// A package which a host edited to have permanent and time-limited options keeps selling the permanent ones; the
    /// time-limited ones move into an own package which is off, so a bought one is still found by its price option.
    /// </summary>
    [Test]
    public async Task MixedPackageOfAHostIsSplitAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        var package = configuration.Packages.Single(p => p.PackageSequence == 122);
        package.IsForSale = true;
        var permanent = package.Products.First();
        permanent.Duration = TimeSpan.Zero;
        var timed = package.Products.Where(p => p != permanent).ToList();

        await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(package.IsForSale, Is.True);
        Assert.That(package.Products, Is.EqualTo(new[] { permanent }));
        var added = configuration.Packages.Single(p => p.Products.Contains(timed[0]));
        Assert.That(added.IsForSale, Is.False);
        Assert.That(added.Products, Is.EquivalentTo(timed));
        Assert.That(configuration.Packages.Select(p => p.PackageSequence), Is.Unique);
    }

    /// <summary>
    /// An existing server gets the charms, talismans, the Varka ticket and the Goblin Points with the same data as a new
    /// one; only packages without a time limit go on sale, and applying the update twice changes nothing.
    /// </summary>
    [Test]
    public async Task ExistingServerGetsTheCharmsAsync()
    {
        static bool IsNew(ItemDefinition item) => item.Group == 13 && item.Number is 69 or 70 or 127 or 128 or 129 or 130 or 132 or 134 || item is { Group: 14, Number: 120 };
        static string Describe(ItemDefinition item) => $"{item.Group}:{item.Number} {item.Name.ValueInNeutralLanguage} {item.Width}x{item.Height} {item.Durability} "
            + $"{item.IsTradable}{item.IsDroppable}{item.IsSellableToNpc}{item.IsPersonalStoreSellable}{item.IsRepairable} "
            + string.Join(',', item.BasePowerUpAttributes.Select(p => $"{p.TargetAttribute!.Id}={p.BaseValue}{p.AggregateType}"));

        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        await new KeepTimeLimitedPackagesOffUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var expectedItems = gameConfiguration.Items.Where(IsNew).Select(Describe).Order().ToList();
        var expectedSale = configuration.Packages.Where(p => p.IsForSale).Select(p => p.PackageSequence).ToList();
        var expectedPoints = configuration.Packages.SelectMany(p => p.Products).Where(p => p.ItemDefinition is { Group: 14, Number: 120 }).Select(p => (p.PriceSequence, p.Quantity)).ToList();
        Assert.That(expectedItems, Has.Count.EqualTo(9));
        Assert.That(expectedPoints, Has.Count.EqualTo(8));

        // The state of a server from before the items existed.
        foreach (var package in configuration.Packages)
        {
            foreach (var product in package.Products.Where(p => p.ItemDefinition is { } item && IsNew(item)).ToList())
            {
                product.Quantity = 1;
                product.ItemDefinition = null;
                package.IsForSale = false;
            }
        }

        gameConfiguration.Items.Where(IsNew).ToList().ForEach(item => gameConfiguration.Items.Remove(item));
        gameConfiguration.Attributes.Remove(gameConfiguration.Attributes.Single(a => a.Id == Stats.BonusItemDropRate.Id));

        var update = new AddCashShopCharmsUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.Items.Where(IsNew).Select(Describe).Order(), Is.EqualTo(expectedItems));
        Assert.That(configuration.Packages.Where(p => p.IsForSale).Select(p => p.PackageSequence), Is.EquivalentTo(expectedSale));
        Assert.That(configuration.Packages.SelectMany(p => p.Products).Where(p => p.ItemDefinition is { Group: 14, Number: 120 }).Select(p => (p.PriceSequence, p.Quantity)), Is.EquivalentTo(expectedPoints));
        Assert.That(gameConfiguration.Attributes.Count(a => a.Id == Stats.BonusItemDropRate.Id), Is.EqualTo(1));
    }

    /// <summary>
    /// An existing server loses the packages which only consist of missing items, and the six bundles lose their ticket
    /// and its price. A package which the host changed stays as it is; applying the update twice changes nothing.
    /// </summary>
    [Test]
    public async Task ExistingServerLosesTheGoldChannelPackagesAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var configuration = gameConfiguration.CashShopConfiguration!;
        var expected = configuration.Packages.Select(Describe).ToList();

        // The state of a server from before: the ticket is a product without an item, and nothing time-limited is on sale.
        foreach (var (sequence, productSequence, priceSequence, price, days) in new[] { (146, 98, 156, 600, 7), (144, 98, 156, 600, 7), (2224, 1352, 1556, 1125, 30), (2223, 1352, 1556, 1125, 30), (2222, 1352, 1556, 1125, 30), (2221, 1352, 1556, 1125, 30) })
        {
            var bundle = configuration.Packages.Single(p => p.PackageSequence == sequence);
            bundle.IsForSale = false;
            bundle.Price += price;
            AddProduct(bundle, productSequence, priceSequence, price, 1, TimeSpan.FromDays(days));
        }

        AddPackage(391, "Rare Item Ticket 8", 100000, 506, 585);
        var changed = AddPackage(390, "Rare Item Ticket 11", 5, 505, 584);
        AddPackage(187, "Premium Service", 0, 149, 209).CoinType = CashShopCoinType.WCoinC;
        configuration.Packages.Single(p => p.PackageSequence == 187).IsGiftable = false;

        var update = new RemoveGoldChannelPackagesUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(configuration.Packages, Does.Contain(changed), "The host changed its price.");
        Assert.That(configuration.Packages.Where(p => p != changed).Select(Describe), Is.EquivalentTo(expected));
        Assert.That(configuration.Packages.Single(p => p.PackageSequence == 146).IsForSale, Is.False, "It's time-limited, so the host decides.");

        static string Describe(CashShopPackage package) => $"{package.PackageSequence} {package.Price} {string.Join(',', package.Products.Select(p => p.PriceSequence).Order())}";

        CashShopPackage AddPackage(int sequence, string name, int price, int productSequence, int priceSequence)
        {
            var package = context.CreateNew<CashShopPackage>();
            package.PackageSequence = sequence;
            package.Name = name;
            package.Price = price;
            package.CoinType = CashShopCoinType.GoblinPoints;
            package.IsGiftable = true;
            configuration.Packages.Add(package);
            AddProduct(package, productSequence, priceSequence, price, 1, TimeSpan.Zero);
            return package;
        }

        void AddProduct(CashShopPackage package, int productSequence, int priceSequence, int price, int quantity, TimeSpan duration)
        {
            var product = context.CreateNew<CashShopProduct>();
            product.ProductSequence = productSequence;
            product.PriceSequence = priceSequence;
            product.Price = price;
            product.Quantity = quantity;
            product.Duration = duration;
            package.Products.Add(product);
        }
    }

    /// <summary>
    /// The game clients show the packages, contents and prices of their script, so it has to match what the server sells.
    /// </summary>
    [Test]
    public async Task ClientScriptMatchesTheCatalogAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        var relativePath = Path.Combine("client", "src", "bin", "Data", "InGameShopScript", "512.2012.084", "IBSPackage.txt");
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, relativePath)))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null, relativePath);
        var script = File.ReadAllLines(Path.Combine(directory!.FullName, relativePath), System.Text.Encoding.Latin1)
            .Select(line => line.Split('@'))
            .Where(fields => fields.Length > 23)
            .Select(fields => $"{fields[2]} {fields[5]} {string.Join(',', fields[19].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order())}")
            .Distinct();
        var catalog = gameConfiguration.CashShopConfiguration!.Packages
            .Select(package => $"{package.PackageSequence} {package.Price} {string.Join(',', package.Products.Select(p => p.ProductSequence).Distinct().Order())}");

        Assert.That(script, Is.EquivalentTo(catalog));
    }

    /// <summary>
    /// Only the charms of the cash shop give their power-ups in the bag: no other item of a version may have power-ups
    /// without a slot to wear it. Version 0.97d has the items of Season 6, but the charms are not active there.
    /// </summary>
    /// <param name="initialization">The data initialization of the version.</param>
    /// <param name="charms">The number of its active charms.</param>
    [TestCase(typeof(Version075.DataInitialization), 0)]
    [TestCase(typeof(Version095d.DataInitialization), 0)]
    [TestCase(typeof(Version097d.DataInitialization), 0)]
    [TestCase(typeof(VersionSeasonSix.DataInitialization), 5)]
    public async Task OnlyCharmsWorkInTheBagAsync(Type initialization, int charms)
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var data = (IDataInitializationPlugIn)Activator.CreateInstance(initialization, contextProvider, new NullLoggerFactory())!;
        await data.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var items = gameConfiguration.Items.Where(item => item.ItemSlot is null && item.BasePowerUpAttributes.Count > 0).ToList();
        Assert.That(items.Count(item => item.IsActive), Is.EqualTo(charms));
        Assert.That(items, Has.All.Matches<ItemDefinition>(item => item.Group == 13 && item.Number is >= 128 and <= 134));
    }

    private static bool IsDeliveryItem(DataModel.Configuration.Items.ItemDefinition item)
    {
        return item.Group == 14 && item.Number is 91 or 162 or 163 or 169;
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeason6ConfigurationAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        return (context, gameConfiguration);
    }
}
