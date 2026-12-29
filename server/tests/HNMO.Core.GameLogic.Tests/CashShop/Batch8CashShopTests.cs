// <copyright file="Batch8CashShopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #8 DB-backed cash-shop snapshots, sockets, boost-started messages, origins, activity logging, and test-speed-up gift checks.</summary>
[TestFixture]
internal sealed class Batch8CashShopTests : CashShopTestBase
{
    /// <summary>Resets global registries after each test.</summary>
    [TearDown]
    public void TearDownRegistries()
    {
        ItemTraceRegistry.ResetForTests();
        CashShopTestSpeedUpTracker.ResetForTests();
        CashShopBoughtProduct.ClearCacheForTests();
    }

    /// <summary>Persisted snapshot columns survive an in-process cache clear and catalog edits/removals; deleted items with snapshots do not fall back to catalog.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SnapshotColumnsSurviveRestartAndCatalogMutationAsync()
    {
        var originalDef = this.Thing(14, 1);
        var mutatedDef = this.Thing(14, 2);
        var product = Product(10, originalDef, price: 100, quantity: 1);
        product.ItemLevel = 7;
        product.Duration = TimeSpan.FromHours(5);
        var expectedExpiry = this.World.Clock.UtcNow + TimeSpan.FromHours(5);

        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);

        var stored = (await this.StoredAsync().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(CashShopBoughtProduct.HasSnapshot(stored), Is.True);
            Assert.That(stored.ItemGroup, Is.EqualTo((byte)14));
            Assert.That(stored.ItemNumber, Is.EqualTo((short)1));
            Assert.That(stored.ItemLevel, Is.EqualTo((byte)7));
            Assert.That(stored.Quantity, Is.EqualTo(1));
            Assert.That(stored.Duration, Is.EqualTo(TimeSpan.FromHours(5)));
        });

        // Simulate restart: wipe static cache and mutate + clear live shop catalog.
        CashShopBoughtProduct.ClearCacheForTests();
        product.ItemDefinition = mutatedDef;
        product.ItemLevel = 0;
        product.Duration = TimeSpan.Zero;
        this.Shop.Packages.Clear();

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        var delivered = this.Player.Inventory!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(delivered.Definition, Is.SameAs(originalDef));
            Assert.That(delivered.Level, Is.EqualTo((byte)7));
            Assert.That(delivered.ExpiresAtUtc, Is.EqualTo(expectedExpiry));
        });
    }

    /// <summary>A storage item whose snapshot columns are populated refuses delivery when its item definition was removed from game config (no fallback to catalog).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SnapshotMissingItemDefinitionDoesNotFallbackToCatalogAsync()
    {
        var originalDef = this.Thing(14, 42);
        var replacementDef = this.Thing(14, 43);
        var product = Product(10, originalDef, price: 100);
        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);

        // Remove original item definition from configuration, while leaving catalog pointing to replacementDef.
        this.World.Configuration.Items.Remove(originalDef);
        product.ItemDefinition = replacementDef;

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "use ItemNotFound" }));
            Assert.That(this.Player.Inventory!.Items, Is.Empty);
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>Legacy storage entries with null snapshot columns continue to fall back to the live catalog.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyRowWithoutSnapshotFallsBackToCatalogAsync()
    {
        var def = this.Thing(14, 50);
        var product = Product(10, def, price: 100);
        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);

        var legacy = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        legacy.AccountId = ((Model.Account)this.Player.Account!).Id;
        legacy.ProductSequence = product.ProductSequence;
        legacy.PriceSequence = product.PriceSequence;
        legacy.AddedAt = this.World.Clock.UtcNow;
        Assert.That(CashShopBoughtProduct.HasSnapshot(legacy), Is.False);

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(this.Player.Inventory!.Items.Single().Definition, Is.SameAs(def));
        });
    }

    /// <summary>Socketed items delivered from the cash shop open sockets matching MaximumSockets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SocketedItemOpensConfiguredSocketsOnDeliveryAsync()
    {
        var socketDef = this.Kind(0);
        (socketDef.Group, socketDef.Number, socketDef.Durability, socketDef.MaximumSockets) = (0, 10, 60, 3);
        this.World.Configuration.Items.Add(socketDef);
        var normalDef = this.Kind(0);
        (normalDef.Group, normalDef.Number, normalDef.Durability, normalDef.MaximumSockets) = (0, 11, 40, 0);
        this.World.Configuration.Items.Add(normalDef);

        this.Package(1, Product(10, socketDef), Product(11, normalDef));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.Actions.BuyAsync(this.Player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();

        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);

        var delivered = this.Player.Inventory!.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(delivered.Single(x => x.Definition == socketDef).SocketCount, Is.EqualTo(3));
            Assert.That(delivered.Single(x => x.Definition == normalDef).SocketCount, Is.EqualTo(0));
        });
    }

    /// <summary>Activating a timed boost emits the localized boost-started message in both English and Vietnamese.</summary>
    /// <param name="cultureName">Culture ISO code to verify.</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task TimedBoostEmitsLocalizedBoostStartedMessageAsync(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            this.Player.Account!.LanguageIsoCode = cultureName;
            this.Player.Account = this.Player.Account;

            var effectDef = new Model.MagicEffectDefinition
            {
                Id = Guid.NewGuid(),
                Number = 140,
                SubType = 60,
                Name = "Seal of Ascension||vi=Bùa Thăng Cấp",
            };
            var boostVal = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
            boostVal.ConstantValue.Value = 10f;
            effectDef.PowerUpDefinitions.Add(new Model.PowerUpDefinition
            {
                Id = Guid.NewGuid(),
                TargetAttribute = Stats.DefenseBase,
                Boost = boostVal,
            });
            this.World.Configuration.MagicEffects.Add(effectDef);

            var kind = this.Thing(14, 70);
            kind.ConsumeEffect = effectDef;
            var product = Product(10, kind);
            product.Duration = TimeSpan.FromHours(1);

            var log = await this.BuyAndUseAsync(product).ConfigureAwait(false);
            var expectedText = string.Format(culture, PlayerMessage.CashShopBoostStarted, effectDef.Name.GetTranslation(culture));
            Assert.Multiple(() =>
            {
                Assert.That(log[^1], Is.EqualTo("use Success"));
                Assert.That(log, Has.Member($"BlueNormal: {expectedText}"));
                Assert.That(expectedText, Does.Contain(cultureName == "vi" ? "Bùa Thăng Cấp" : "Seal of Ascension"));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    /// <summary>Cash-shop item delivery records an ItemOriginRecord, and buy/use emit structured activity logs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeliveryRecordsItemOriginAndBuyUseActivityLogsAsync()
    {
        var traceStore = new CapturingTraceStore();
        ItemTraceRegistry.Configure(traceStore);

        this.Player.Account!.LoginName = "buyer1";
        this.Player.SelectedCharacter!.Name = "Hero1";

        var def = this.Thing(14, 15);
        var product = Product(10, def, price: 100);
        product.ItemLevel = 4;
        this.Package(1, product);

        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);

        var delivered = this.Player.Inventory!.Items.Single();
        var origin = traceStore.Origins.Single();
        Assert.Multiple(() =>
        {
            Assert.That(origin.Serial, Is.EqualTo(delivered.Serial));
            Assert.That(origin.SourceKind, Is.EqualTo("cashshop"));
            Assert.That(origin.Group, Is.EqualTo(14));
            Assert.That(origin.Number, Is.EqualTo(15));
            Assert.That(origin.Level, Is.EqualTo(4));
            Assert.That(origin.OwnerAccount, Is.EqualTo("buyer1"));
            Assert.That(origin.OwnerCharacter, Is.EqualTo("Hero1"));
            Assert.That(this.World.Logger.Messages.Any(l => l.Contains("Cash shop purchase:", StringComparison.Ordinal)), Is.True);
            Assert.That(this.World.Logger.Messages.Any(l => l.Contains("Cash shop item used:", StringComparison.Ordinal)), Is.True);
        });
    }

    /// <summary>Accounts marked as having used the test speed-up cannot send gifts by default, while self-buys remain allowed and the toggle can disable the guard.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TestSpeedUpBlocksGiftingByDefaultWithoutBlockingSelfBuyAsync()
    {
        var friend = await this.EnterFriendAsync().ConfigureAwait(false);
        await using (friend.ConfigureAwait(false))
        {
            this.Package(1, Product(10, this.Thing(14, 1), price: 100));
            await this.OpenAsync().ConfigureAwait(false);

            var buyerAccountId = ((Model.Account)this.Player.Account!).Id;
            CashShopTestSpeedUpTracker.MarkUsed(buyerAccountId);
            this.Views.TakeLog();

            // Gift blocked by default.
            await this.Actions.GiftAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, friend.SelectedCharacter!.Name, "hi").ConfigureAwait(false);
            var blockedLog = this.Views.TakeLog();
            Assert.Multiple(() =>
            {
                Assert.That(blockedLog, Has.Member($"BlueNormal: {PlayerMessage.CashShopGiftBlockedAfterTestSpeedUp}"));
                Assert.That(blockedLog, Has.Member("gift RefusedByPlugIn"));
                Assert.That(this.Player.Account.WCoinC, Is.EqualTo(1000));
            });

            // Self-buy still succeeds.
            await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog()[0], Is.EqualTo("buy Success"));

            // Disabling the conservative toggle allows gifting again.
            this.Settings.BlockGiftingAfterTestSpeedUp = false;
            await this.Actions.GiftAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, friend.SelectedCharacter!.Name, "hi").ConfigureAwait(false);
            Assert.That(this.Views.TakeLog()[0], Is.EqualTo("gift Success"));
        }
    }

    private sealed class CapturingTraceStore : IItemTraceStore
    {
        public List<ItemOriginRecord> Origins { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            this.Origins.AddRange(origins);
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken)
            => Task.FromResult(this.Origins.FirstOrDefault(x => x.Serial == serial));

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
    }
}
