// <copyright file="ClassicCashShopAndVipTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// C4 tests covering Classic Cash Shop OFF-by-default &amp; 0.97d-only catalog, server packet refusal when disabled,
/// 0.97d client suitability for VIP handlers, and two-phase coordinated shared WCoin VIP purchases.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicCashShopAndVipTests
{
    private ISharedAccountStore? _previousSharedStore;

    /// <summary>Captures shared account state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        SeasonSharedAccounts.Reset();
    }

    /// <summary>Restores shared account state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        SeasonSharedAccounts.Reset();
    }

    /// <summary>
    /// A new Season 6.3 server and a new Season 9 server (the same data with all S9 updates) have the cash shop on by
    /// default. Classic keeps it off, see the next test.
    /// </summary>
    /// <param name="seasonNine">Whether the S9 updates are applied.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NewSeasonSixAndNineServersHaveTheCashShopOnAsync(bool seasonNine)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        if (seasonNine)
        {
            var updates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(SeasonNineUpdatePlugInBase).IsAssignableFrom(t))
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(t, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, [(Func<bool>)(() => true)], null)!)
                .ToList();
            var installed = updates.SelectMany(u => u.DependsOn).Select(d => d.Key).Distinct().Where(k => updates.All(u => u.Key != k)).ToDictionary(k => k, _ => int.MaxValue);
            foreach (var update in DataUpdateService.OrderByDependencies(updates, installed))
            {
                await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
            }
        }

        Assert.That(config.PlugInConfigurations.Single(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID).IsActive, Is.True);
        Assert.That(config.CashShopConfiguration?.Packages.Any(p => p.IsForSale), Is.True, "the open shop sells something");
    }

    /// <summary>
    /// Classic 0.97d initialization keeps Cash Shop disabled by default and removes all non-0.97d packages
    /// from its separate catalog (leaving zero non-classic packages and zero packages for sale by default).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ClassicInitializer_HasCashShopOffAndNoNonClassicPackagesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var initializer = new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var cashShopPlugin = config.PlugInConfigurations.Single(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID);
        Assert.That(cashShopPlugin.IsActive, Is.False, "Classic must disable CashShopFeaturePlugIn by default.");

        var catalog = config.CashShopConfiguration;
        Assert.That(catalog, Is.Not.Null);

        var nonClassicPackages = catalog!.Packages
            .Where(pkg => pkg.Products.Any(pr => pr.ItemDefinition is not { IsActive: true }))
            .Select(pkg => $"{pkg.PackageSequence}:{pkg.Name}")
            .ToList();
        Assert.That(nonClassicPackages, Is.Empty, "Classic CashShop catalog must contain no non-0.97d or inactive-item packages.");

        var sellableByDefault = catalog.Packages.Where(pkg => pkg.IsForSale).Select(pkg => pkg.PackageSequence).ToList();
        Assert.That(sellableByDefault, Is.Empty, "Classic CashShop catalog must keep packages off sale by default.");
    }

    /// <summary>
    /// A Classic 0.97d game client (season 0, episode 97) must be allowed to use the 0xF5 group handler and VIP
    /// request/view handlers while modern 106.3 sub-handlers remain unsuitable.
    /// </summary>
    [Test]
    public void ClassicClient097d_PacketGroupAllowsVipWhileKeeping106_3CommandsBlocked()
    {
        var gameServerAssembly = typeof(GameServerContext).Assembly;
        var chatGroupType = gameServerAssembly.GetType("HNMO.GameServer.MessageHandler.ChatCommandGroupHandlerPlugIn")!;
        var vipRequestType = gameServerAssembly.GetType("HNMO.GameServer.MessageHandler.HnmoVipRequestHandlerPlugIn")!;
        var vipViewType = gameServerAssembly.GetType("HNMO.GameServer.RemoteView.HnmoVipViewPlugIn")!;
        var s9SystemsViewType = gameServerAssembly.GetType("HNMO.GameServer.RemoteView.HnmoMarketViewPlugIn")!;

        var classicClient = new ClientVersion(0, 97, ClientLanguage.English);
        Assert.Multiple(() =>
        {
            Assert.That(classicClient.IsPlugInSuitable(chatGroupType), Is.True, "0xF5 group handler must accept 0.97d client for VIP packets.");
            Assert.That(classicClient.IsPlugInSuitable(vipRequestType), Is.True, "VIP request handler must accept 0.97d client.");
            Assert.That(classicClient.IsPlugInSuitable(vipViewType), Is.True, "VIP view plugin must accept 0.97d client.");
            Assert.That(classicClient.IsPlugInSuitable(s9SystemsViewType), Is.False, "106.3-only handlers must stay unsuitable for 0.97d client.");
        });
    }

    /// <summary>
    /// When <see cref="CashShopFeaturePlugIn"/> is deactivated (as on Classic), all Cash Shop actions
    /// (Open, Buy, Gift, ShowStorage, UseStorageItem, ShowPoints) refuse execution and make zero mutations.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CashShopDisabled_RefusesOpenBuyGiftStorageAndPointsPacketsAsync()
    {
        var game = GameContextTestHelper.CreateGameContext();
        using var setup = game.PersistenceContextProvider.CreateNewContext();

        var swordDef = setup.CreateNew<ItemDefinition>();
        swordDef.Group = 0;
        swordDef.Number = 0;
        swordDef.Name = "Kris";
        swordDef.Width = 1;
        swordDef.Height = 2;
        swordDef.IsActive = true;
        game.Configuration.Items.Add(swordDef);

        var cashConfig = setup.CreateNew<CashShopConfiguration>();
        var pkg = setup.CreateNew<CashShopPackage>();
        pkg.PackageSequence = 10;
        pkg.CoinType = CashShopCoinType.WCoinC;
        pkg.Price = 50;
        pkg.IsForSale = true;
        var prod = setup.CreateNew<CashShopProduct>();
        prod.ProductSequence = 1;
        prod.PriceSequence = 1;
        prod.Price = 50;
        prod.Quantity = 1;
        prod.ItemDefinition = swordDef;
        pkg.Products.Add(prod);
        cashConfig.Packages.Add(pkg);
        game.Configuration.CashShopConfiguration = cashConfig;

        var cashShopPlugIn = game.Configuration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID);
        if (cashShopPlugIn is not null)
        {
            cashShopPlugIn.IsActive = false;
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(game).ConfigureAwait(false);
        try
        {
            var account = player.PersistenceContext.CreateNew<Account>();
            account.LoginName = "c4shop";
            account.WCoinC = 500;
            player.Account = account;
            await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);

            var actions = new CashShopActions();
            await actions.OpenAsync(player).ConfigureAwait(false);
            Assert.That(player.IsCashShopOpen, Is.False);
            viewMock.Verify(v => v.ShowOpenResultAsync(false), Times.Once);

            await actions.BuyAsync(player, 10, 1, CashShopCoinType.WCoinC).ConfigureAwait(false);
            await actions.GiftAsync(player, 10, 1, CashShopCoinType.WCoinC, player.SelectedCharacter!.Name, "hi").ConfigureAwait(false);
            await actions.ShowPointsAsync(player).ConfigureAwait(false);
            await actions.ShowStorageAsync(player, 1, false).ConfigureAwait(false);
            await actions.UseStorageItemAsync(player, 0, 1).ConfigureAwait(false);

            Assert.That(account.WCoinC, Is.EqualTo(500));
            // A refusal gets an answer, so that the client doesn't wait; nothing is sold.
            viewMock.Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);
            viewMock.Verify(v => v.ShowBuyResultAsync(It.IsAny<CashShopBuyResult>()), Times.Once);
            viewMock.Verify(v => v.ShowGiftResultAsync(CashShopGiftResult.NotForSale), Times.Once);
            viewMock.Verify(v => v.ShowGiftResultAsync(It.IsAny<CashShopGiftResult>()), Times.Once);
            viewMock.Verify(v => v.ShowPointsAsync(It.IsAny<Account>()), Times.Never);
            viewMock.Verify(v => v.ShowStorageAsync(It.IsAny<IReadOnlyList<CashShopStorageItem>>(), It.IsAny<int>(), It.IsAny<bool>()), Times.Never);
            viewMock.Verify(v => v.ShowUseResultAsync(It.IsAny<CashShopUseResult>()), Times.Never);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// In-game Classic VIP purchases must coordinate shared WCoin through <see cref="ICoordinatedSharedCoinStore"/>
    /// two-phase commit: if canonical shared balance was spent concurrently on another realm, the purchase must be
    /// refused (not left Pending or granted locally) and later saves must not commit unpaid grants.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task VipGameActions_WithCoordinatedSharedCoinStore_UsesTwoPhaseCommitAndRefusesInsufficientCanonicalCoinsAsync()
    {
        var game = GameContextTestHelper.CreateGameContext();
        using (var setup = game.PersistenceContextProvider.CreateNewContext())
        {
            foreach (var attribute in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
            {
                game.Configuration.Attributes.Add(setup.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description));
            }

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(game).ConfigureAwait(false);
        try
        {
            var account = player.PersistenceContext.CreateNew<Account>();
            account.LoginName = "vip2pc";
            account.WCoinC = 1000; // stale local mirror
            player.Account = account;
            await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            var canonicalStore = new InMemoryCoordinatedSharedCoinStore(initialWCoinC: 150)
            {
                ConcurrentSpendOnFirstPrepare = 100, // Simulates concurrent S6 spend right before 2PC prepare!
            };
            SharedAccountStore.Current = canonicalStore;

            var config = new VipConfiguration { Enabled = true };
            var store = VipStateStore.CreateInMemory();
            var actions = new VipGameActions(config, store);
            var level = config.Levels[0]; // 100 WCoinC for 7 days
            using var stateDoc = System.Text.Json.JsonDocument.Parse((await actions.HandleAsync(player, new("state")).ConfigureAwait(false))!);
            var offerToken = stateDoc.RootElement.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;
            var request = new VipGameRequest("purchase", Guid.NewGuid(), level.Id, 7, offerToken);

            var replyJson = await actions.HandleAsync(player, request).ConfigureAwait(false);
            Assert.That(replyJson, Is.Not.Null);

            using var doc = System.Text.Json.JsonDocument.Parse(replyJson!);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("Refused"), "Insufficient canonical coins must return Refused, never Applied/Pending.");
            Assert.That(canonicalStore.PrepareCallCount, Is.EqualTo(1), "VIP purchase must enter two-phase SharedCoinCoordinator prepare.");
            Assert.That(canonicalStore.CommitCallCount, Is.Zero);
            Assert.That(account.AttributeGrants, Is.Empty, "Refused 2PC VIP purchase must clean up local grants.");

            // Subsequent progress save must NOT persist any leftover VIP grants!
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(account.AttributeGrants, Is.Empty);

            // Top up canonical coins -> fresh request commits atomically via 2PC!
            await canonicalStore.AddCoinsAsync(account.LoginName, new CoinBalances(100, 0, 0)).ConfigureAwait(false);
            var okReplyJson = await actions.HandleAsync(player, new VipGameRequest("purchase", Guid.NewGuid(), level.Id, 7, offerToken)).ConfigureAwait(false);
            using var okDoc = System.Text.Json.JsonDocument.Parse(okReplyJson!);
            Assert.That(okDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo("Applied"));
            Assert.That(canonicalStore.PrepareCallCount, Is.EqualTo(2));
            Assert.That(canonicalStore.CommitCallCount, Is.EqualTo(1));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class InMemoryCoordinatedSharedCoinStore : ICoordinatedSharedCoinStore
    {
        private int _wCoinC;

        public InMemoryCoordinatedSharedCoinStore(int initialWCoinC) => this._wCoinC = initialWCoinC;

        public int ConcurrentSpendOnFirstPrepare { get; set; }

        public int PrepareCallCount { get; private set; }

        public int CommitCallCount { get; private set; }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedAccount?>(new SharedAccount(
                loginName, "h", string.Empty, string.Empty, AccountState.Normal, "en", null, new CoinBalances(this._wCoinC, 0, 0)));

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            if (this._wCoinC + change.WCoinC < 0)
            {
                return ValueTask.FromResult<CoinBalances?>(null);
            }

            this._wCoinC += change.WCoinC;
            return ValueTask.FromResult<CoinBalances?>(new CoinBalances(this._wCoinC, 0, 0));
        }

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedCoinGrantApplyResult?>(new SharedCoinGrantApplyResult(new CoinBalances(this._wCoinC, 0, 0), default, 0));

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
        {
            this.PrepareCallCount++;
            if (this.ConcurrentSpendOnFirstPrepare > 0)
            {
                this._wCoinC = Math.Max(0, this._wCoinC - this.ConcurrentSpendOnFirstPrepare);
                this.ConcurrentSpendOnFirstPrepare = 0;
            }

            if (this._wCoinC + change.WCoinC < 0)
            {
                return ValueTask.FromResult<PreparedCoinTransaction?>(null);
            }

            var before = new CoinBalances(this._wCoinC, 0, 0);
            var after = new CoinBalances(before.WCoinC + change.WCoinC, before.WCoinP + change.WCoinP, before.GoblinPoints + change.GoblinPoints);
            return ValueTask.FromResult<PreparedCoinTransaction?>(new PreparedCoinTransaction(gid, before, after, new NoopAsyncDisposable()));
        }

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            this.CommitCallCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<string>>([]);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(new NoopAsyncDisposable());

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(new NoopAsyncDisposable());

        private sealed class NoopAsyncDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
