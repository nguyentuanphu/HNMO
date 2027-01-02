// <copyright file="EscrowPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Admin page route and configuration defaults check for <see cref="EscrowContracts"/>.
/// </summary>
[TestFixture]
public class EscrowPageTests
{
    /// <summary>Verifies <see cref="EscrowContracts"/> exposes route <c>/escrow-contracts</c> and safe defaults.</summary>
    [Test]
    public void RegistersRouteAndDefaults()
    {
        var routeAttr = typeof(EscrowContracts)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/escrow-contracts"));

        var cfg = new EscrowConfiguration();
        Assert.That(cfg.Enabled, Is.False);
        Assert.That(cfg.DirectVndEnabled, Is.False);
        Assert.That(cfg.DirectVndComplianceAcknowledged, Is.False);
        Assert.That(cfg.HostVndEnabled, Is.False);
        Assert.That(cfg.HostVndComplianceAcknowledged, Is.False);
        Assert.That(cfg.TradeCreditEnabled, Is.False);
        Assert.That(cfg.TradeCreditComplianceAcknowledged, Is.False);
        Assert.That(cfg.RequireSecondPassword, Is.True);
        Assert.That(cfg.BannedItems, Is.Not.Empty);
        Assert.That(cfg.AllowedCurrencies, Does.Contain(EscrowCurrency.WCoinC));
        Assert.That(cfg.AllowedCurrencies, Does.Contain(EscrowCurrency.Zen));

        var webhookMethod = typeof(HNMO.Web.AdminPanel.API.WebsiteEscrowController).GetMethod("DirectWebhookAsync");
        Assert.That(webhookMethod, Is.Not.Null);
        var csvMethod = typeof(HNMO.Web.AdminPanel.API.WebsiteEscrowController).GetMethod("ExportTradeCreditCsvAsync");
        Assert.That(csvMethod, Is.Not.Null);
    }

    /// <summary>Verifies <see cref="EscrowContracts"/> shows Fee Breakdown, allows Admin Cancel on Frozen/FrozenByAdmin contracts, and cancels cleanly.</summary>
    [Test]
    public async Task FrozenDirectVndContractsRenderCancelAndFeeBreakdownAndCancelCleanlyAsync()
    {
        var storeFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-ui-{Guid.NewGuid():N}.json");
        try
        {
            var store = EscrowStore.Open(storeFile);
            store.Mutate(data =>
            {
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-FRZ1",
                    Mode = "DirectVnd",
                    Status = EscrowContractStatus.Frozen,
                    FrozenByAdmin = true,
                    SellerLogin = "seller1",
                    SellerCharacter = "S1",
                    PriceCurrency = EscrowCurrency.WCoinC,
                    PriceAmount = 100_000,
                    FeeAmount = 5_000,
                    FeePayer = EscrowFeePayer.Seller,
                    BuyerTotalDebit = 100_000,
                    NetSellerProceeds = 95_000,
                    DirectVnd = new EscrowDirectVndDetails { SellerBondCoins = 200, SellerBondCurrency = EscrowCurrency.WCoinC },
                });
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-FRZ2",
                    Mode = "DirectVnd",
                    Status = EscrowContractStatus.ReservedForPayment,
                    FrozenByAdmin = true,
                    SellerLogin = "seller2",
                    SellerCharacter = "S2",
                    AcceptedByLogin = "buyer2",
                    AcceptedByCharacter = "B2",
                    PriceCurrency = EscrowCurrency.WCoinC,
                    PriceAmount = 200_000,
                    FeeAmount = 10_000,
                    FeePayer = EscrowFeePayer.Split,
                    BuyerTotalDebit = 205_000,
                    NetSellerProceeds = 195_000,
                });
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-FRZ3",
                    Mode = "HostVnd",
                    Status = EscrowContractStatus.Frozen,
                    StatusBeforeFreeze = EscrowContractStatus.ReservedForPayment,
                    FrozenByAdmin = true,
                    SellerLogin = "seller3",
                    AcceptedByLogin = "buyer3",
                    HostVnd = new EscrowHostVndDetails { PaidAtUtc = DateTime.UtcNow, PayoutStatus = "RefundOwed" },
                });
                data.FeeLedger.Add(new EscrowFeeLedgerEntry
                {
                    ContractId = "C-FRZ1",
                    Mode = "DirectVnd",
                    Currency = "WCoinC",
                    FeeAmount = 5_000,
                    TimestampSydney = "2026-12-16 10:00",
                });
                return (true, true);
            });

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(EscrowContractsPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, FileName = storeFile });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            var executor = AdminOperationTestServices.CreateExecutor();
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-contracts-table"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

            Assert.That(page.FindAll("#escrow-unfreeze-C-FRZ1"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#escrow-unfreeze-C-FRZ3"), Is.Empty, "its money is owed back: it isn't sold any more");
            Assert.That(page.FindAll("#escrow-cancel-C-FRZ3"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#escrow-cancel-C-FRZ1"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#escrow-cancel-C-FRZ2"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#escrow-fee-currency-totals").TextContent, Does.Contain("WCoinC: 5,000"));
            Assert.That(page.Find("#escrow-contracts-table").TextContent, Does.Contain("200 WCoinC"));

            await page.Find("#escrow-cancel-C-FRZ2").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(() =>
            {
                var updated = store.Read(d => d.Contracts.Single(x => x.ContractId == "C-FRZ2"));
                Assert.That(updated.Status, Is.EqualTo(EscrowContractStatus.Cancelled));
            }, TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (File.Exists(storeFile))
            {
                File.Delete(storeFile);
            }

            if (File.Exists(storeFile + ".bak"))
            {
                File.Delete(storeFile + ".bak");
            }
        }
    }

    /// <summary>The host sees money to send back, also of a contract which isn't among the newest 100, and marks it; a cash-out is refused only with a reason.</summary>
    [Test]
    public async Task MoneyToSendBackIsShownAndMarkedAsync()
    {
        var storeFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-late-{Guid.NewGuid():N}.json");
        try
        {
            var store = EscrowStore.Open(storeFile);
            store.Mutate(data =>
            {
                for (var i = 0; i < 100; i++)
                {
                    data.Contracts.Add(new EscrowContract { ContractId = $"C-NEW{i}", CreatedAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddHours(5), Status = EscrowContractStatus.Open, SellerLogin = "seller" });
                }

                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-OLD",
                    Mode = "HostVnd",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-30),
                    Status = EscrowContractStatus.Cancelled,
                    SellerLogin = "seller",
                    AcceptedByLogin = "buyer2",
                    PriceAmount = 600_000,
                    HostVnd = new EscrowHostVndDetails { PayoutStatus = "RefundOwed", PaymentReference = "HNMO-NEW1", PaidAtUtc = DateTime.UtcNow.AddDays(-29) },
                    LatePayments = [new EscrowLatePayment { Id = "LP-1", PaymentReference = "HNMO-OLD1", BuyerLogin = "buyer1", AmountVnd = 1_000, TxId = "sepay:5", ReceivedAtUtc = DateTime.UtcNow }],
                });
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-LAPSED",
                    Mode = "DirectVnd",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-31),
                    Status = EscrowContractStatus.Completed,
                    SellerLogin = "seller",
                    AcceptedByLogin = "buyer4",
                    PriceAmount = 700_000,
                    DirectVnd = new EscrowDirectVndDetails { LapsedReservations = [new EscrowLapsedReservation { Id = "LR-1", BuyerLogin = "buyer3", PaymentReference = "HNMO-OLD3", LapsedAtUtc = DateTime.UtcNow.AddHours(-2), ClaimedAtUtc = DateTime.UtcNow.AddHours(-1), ClaimReason = "money sent" }] },
                });
                data.TradeCreditCashOuts.Add(new TradeCreditCashOutRequest { RequestId = "TC-1", AccountLogin = "seller", BankAccountNumber = "wrong", GrossUnits = 100, FeeUnits = 5, NetUnits = 95, NetVnd = 95_000, CreatedAtUtc = DateTime.UtcNow });
                return (true, true);
            });

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(EscrowContractsPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, FileName = storeFile });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            var executor = AdminOperationTestServices.CreateExecutor();
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.Find("#escrow-late-payments-table").TextContent, Does.Contain("buyer1").And.Contain("1,000 VND")), TimeSpan.FromSeconds(10));

            // Nothing is marked without the bank reference and without a reason.
            Assert.That(page.Find("#escrow-lapsed-claims-table").TextContent, Does.Contain("buyer3").And.Contain("700,000 VND").And.Contain("HNMO-OLD3").And.Contain("money sent"));
            await page.Find("#escrow-lapsed-settled-LR-1").ClickAsync(new());
            Assert.That(store.Read(d => d.Contracts.Single(c => c.ContractId == "C-LAPSED").DirectVnd!.LapsedReservations), Has.Count.EqualTo(1));
            await page.Find("#escrow-late-refunded-LP-1").ClickAsync(new());
            await page.Find("#escrow-refunded-C-OLD").ClickAsync(new());
            await page.Find("#escrow-tc-refuse-TC-1").ClickAsync(new());
            Assert.That(store.Read(d => d.Contracts.Single(c => c.ContractId == "C-OLD").LatePayments.Single().RefundedAtUtc), Is.Null);
            Assert.That(store.Read(d => d.TradeCreditCashOuts.Single().Status), Is.EqualTo("Queued"));

            page.Find("#escrow-payout-ref").Change("BACK-1");
            await page.Find("#escrow-late-refunded-LP-1").ClickAsync(new());
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-late-payments-table"), Is.Empty), TimeSpan.FromSeconds(5));
            Assert.That(store.Read(d => d.Contracts.Single(c => c.ContractId == "C-OLD").HostVnd!.PayoutStatus), Is.EqualTo("RefundOwed"), "the other refund is its own step");
            await page.Find("#escrow-refunded-C-OLD").ClickAsync(new());
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-refunded-C-OLD"), Is.Empty), TimeSpan.FromSeconds(5));
            Assert.That(store.Read(d => d.Contracts.Single(c => c.ContractId == "C-OLD").HostVnd!.PayoutStatus), Is.EqualTo("Refunded"));

            page.Find("#escrow-admin-note").Change("wrong bank account");
            await page.Find("#escrow-lapsed-settled-LR-1").ClickAsync(new());
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-lapsed-claims-table"), Is.Empty), TimeSpan.FromSeconds(5));
            await page.Find("#escrow-tc-refuse-TC-1").ClickAsync(new());
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-tc-refuse-TC-1"), Is.Empty), TimeSpan.FromSeconds(5));
            Assert.That(store.Read(d => d.TradeCreditCashOuts.Single().Status), Is.EqualTo("Refused"));
            Assert.That(store.Read(d => d.TradeCreditAccounts["seller"].SpendableUnits), Is.EqualTo(100));
        }
        finally
        {
            File.Delete(storeFile);
            File.Delete(storeFile + ".bak");
        }
    }

    /// <summary>A contract which was paid during a hold stays in the host's list, also when it isn't among the newest 100, and says so in words.</summary>
    /// <param name="culture">The language of the page.</param>
    /// <param name="expected">The text of the status.</param>
    /// <returns>A task.</returns>
    [TestCase("en", "buyer has paid, waiting for the hold to end")]
    [TestCase("vi", "buyer đã trả tiền, đang chờ gỡ giữ")]
    public async Task PaymentOnHoldIsShownInWordsAsync(string culture, string expected)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var storeFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-hold-{Guid.NewGuid():N}.json");
        try
        {
            EscrowStore.Open(storeFile).Mutate(data =>
            {
                for (var i = 0; i < 100; i++)
                {
                    data.Contracts.Add(new EscrowContract { ContractId = $"C-NEW{i}", CreatedAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddHours(5), Status = EscrowContractStatus.Open, SellerLogin = "seller" });
                }

                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-HOLD",
                    Mode = "HostVnd",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-30),
                    Status = EscrowContractStatus.Frozen,
                    FrozenByAdmin = true,
                    SellerLogin = "seller",
                    AcceptedByLogin = "buyer",
                    HostVnd = new EscrowHostVndDetails { PayoutStatus = EscrowHostVndEngine.PaidOnHoldStatus, PaidOnHoldVnd = 50_000 },
                });
                return (true, true);
            });

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(EscrowContractsPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, FileName = storeFile });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            var executor = AdminOperationTestServices.CreateExecutor();
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.Find("#escrow-host-payouts-table").TextContent, Does.Contain("C-HOLD").And.Contain(expected)), TimeSpan.FromSeconds(10));
            Assert.That(page.Find("#escrow-host-payouts-table").TextContent, Does.Not.Contain(EscrowHostVndEngine.PaidOnHoldStatus));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
            File.Delete(storeFile);
            File.Delete(storeFile + ".bak");
        }
    }

    /// <summary>The ban of the losing account is written to the shared account list as well, so that the next login in Season 9, Arena or Classic doesn't undo it.</summary>
    [Test]
    [NonParallelizable]
    public async Task BanOfTheLosingAccountIsSavedInTheSharedAccountListAsync()
    {
        const string loser = "seller1";
        var storeFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-ban-{Guid.NewGuid():N}.json");
        var previousShared = SharedAccountStore.Current;
        try
        {
            EscrowStore.Open(storeFile).Mutate(data =>
            {
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-DSP1",
                    Mode = "DirectVnd",
                    Status = EscrowContractStatus.Disputed,
                    SellerLogin = loser,
                    SellerCharacter = "S1",
                    AcceptedByLogin = "buyer1",
                    AcceptedByCharacter = "B1",
                    DirectVnd = new EscrowDirectVndDetails(),
                });
                return (true, true);
            });

            var season = new InMemoryPersistenceContextProvider();
            var shared = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = season.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(EscrowContractsPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, FileName = storeFile });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            foreach (var provider in new[] { season, shared })
            {
                using var setup = provider.CreateNewPlayerContext(config);
                setup.CreateNew<Account>().LoginName = loser;
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var sharedStore = new Mock<ISharedAccountStore>();
            var sharedPersistence = sharedStore.As<ISharedPersistenceContextProvider>();
            sharedPersistence.SetupGet(s => s.IsSeparateDatabase).Returns(true);
            sharedPersistence
                .Setup(s => s.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
                .Returns((GameConfiguration c) => shared.CreateNewPlayerContext(c));
            sharedPersistence
                .Setup(s => s.CreateSharedPlayerContext(It.IsAny<GameConfiguration?>()))
                .Returns((GameConfiguration? c) => shared.CreateNewPlayerContext(c!));
            SharedAccountStore.Current = sharedStore.Object;

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => season.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            var executor = AdminOperationTestServices.CreateExecutor();
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(season);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(new PluginWriteOperations(season, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }));
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-dispute-C-DSP1"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            await page.Find("#escrow-ban-loser").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
            await page.Find("#escrow-dispute-C-DSP1 .btn-success").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            foreach (var (provider, name) in new[] { (season, "season"), (shared, "shared account list") })
            {
                using var read = provider.CreateNewPlayerContext(config);
                var account = await read.GetAccountByLoginNameAsync(loser).ConfigureAwait(false);
                Assert.That(account!.State, Is.EqualTo(AccountState.Banned), name);
            }
        }
        finally
        {
            SharedAccountStore.Current = previousShared;
            File.Delete(storeFile);
            File.Delete(storeFile + ".bak");
        }
    }

    /// <summary>Verifies cumulative fee totals survive FeeLedger trimming and admin audit entries record on Escrow and Market actions.</summary>
    [Test]
    public async Task CumulativeFeeTotalsBeyondLedgerCapAndAuditLogsWorkForEscrowAndMarketAsync()
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var escrowFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-cum-{Guid.NewGuid():N}.json");
        var marketFile = Path.Combine(Path.GetTempPath(), $"hnmo-market-aud-{Guid.NewGuid():N}.json");
        try
        {
            EscrowStore.Open(escrowFile).Mutate(data =>
            {
                data.FeeTotalsInitialized = true;
                data.CumulativeFeeTotals["WCoinC"] = 125_000;
                data.FeeLedger.Add(new EscrowFeeLedgerEntry
                {
                    ContractId = "C-CUM1",
                    Mode = "Coins",
                    Currency = "WCoinC",
                    FeeAmount = 5_000,
                    TimestampSydney = "2026-12-16 10:00",
                });
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-CUM1",
                    Mode = "Coins",
                    Status = EscrowContractStatus.Open,
                    SellerLogin = "seller1",
                    SellerCharacter = "S1",
                    PriceCurrency = EscrowCurrency.WCoinC,
                    PriceAmount = 100_000,
                    ExpiresAtUtc = DateTime.UtcNow.AddHours(24),
                });
                return (true, true);
            });

            var marketCfg = new MarketConfiguration { AllowWCoinC = true, FileName = marketFile };
            var marketEngine = new MarketEngine(marketCfg, MarketStore.Open(marketFile), enabled: true);
            Assert.That(marketEngine.CreateListing("seller1", "S1", new MarketItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris", NameVi = "Dao" }, MarketCurrency.WCoinC, 500, DateTime.UtcNow, out var createdListing), Is.EqualTo(MarketListResult.Success));
            var marketListingId = createdListing!.Id;

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var escrowPlug = setup.CreateNew<PlugInConfiguration>();
                escrowPlug.TypeId = typeof(EscrowContractsPlugIn).GUID;
                escrowPlug.IsActive = true;
                escrowPlug.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, FileName = escrowFile });
                config.PlugInConfigurations.Add(escrowPlug);

                var marketPlug = setup.CreateNew<PlugInConfiguration>();
                marketPlug.TypeId = typeof(MarketPlugIn).GUID;
                marketPlug.IsActive = true;
                marketPlug.CustomConfiguration = JsonSerializer.Serialize(marketCfg);
                config.PlugInConfigurations.Add(marketPlug);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, MarketPlugIn>();
            var audit = new InMemoryAdminAuditRepository();
            var executor = AdminOperationTestServices.CreateExecutor(audit: audit);
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton<IAdminAuditRepository>(audit);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<Market>>(NullLogger<Market>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var escrowPage = context.Render<EscrowContracts>();
            escrowPage.WaitForAssertion(() => Assert.That(escrowPage.FindAll("#escrow-fee-currency-totals"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            Assert.That(escrowPage.Find("#escrow-fee-currency-totals").TextContent, Does.Contain("WCoinC: 125,000"));
            await escrowPage.Find("#escrow-cancel-C-CUM1").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            var marketPage = context.Render<Market>();
            marketPage.WaitForAssertion(() => Assert.That(marketPage.FindAll("button").Any(b => b.TextContent.Contains("Cancel & return")), Is.True), TimeSpan.FromSeconds(10));
            await marketPage.FindAll("button").First(b => b.TextContent.Contains("Cancel & return")).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            var (entries, _) = await audit.ReadAsync(0, 20).ConfigureAwait(false);
            Assert.That(entries.Any(e => e.Operation == "escrow.cancel" && e.Outcome == "Succeeded" && e.ArgumentsJson.Contains("C-CUM1", StringComparison.Ordinal)), Is.True);
            Assert.That(entries.Any(e => e.Operation == "market.cancel_listing" && e.Outcome == "Succeeded" && e.ArgumentsJson.Contains(marketListingId, StringComparison.Ordinal)), Is.True);
            Assert.That(ActivityLogStore.Open().Query(new ActivityLogQuery { Kind = ActivityKind.Administration }).Any(e => e.Details.Contains(marketListingId, StringComparison.Ordinal)), Is.True);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            foreach (var f in new[] { escrowFile, escrowFile + ".bak", marketFile, marketFile + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }

    /// <summary>Verifies EscrowContracts renders searchable Trade Credit ledger, updated Shift+C help, and player TradeCredit history exposure on /api/website/escrow/account.</summary>
    /// <returns>Test task.</returns>
    [Test]
    public async Task TradeCreditLedgerTableFiltersBySearchAndKindAndAccountApiExposesPlayerHistoryAsync()
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var escrowFile = Path.Combine(Path.GetTempPath(), $"hnmo_tc_ledger_{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new EscrowConfiguration
            {
                Enabled = true,
                TradeCreditComplianceAcknowledged = true,
                TradeCreditEnabled = true,
                TradeCreditVndPerUnit = 1000,
                FileName = escrowFile,
            };
            var store = EscrowStore.Open(escrowFile);
            var tc = new EscrowTradeCreditEngine(cfg, store);
            var now = DateTime.UtcNow;
            Assert.That(tc.TopUpCredit("alice", 50, "REF-ALICE-01", now).Error, Is.EqualTo("Ok"));
            Assert.That(tc.TopUpCredit("bob", 25, "REF-BOB-99", now).Error, Is.EqualTo("Ok"));

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var escrowPlug = setup.CreateNew<PlugInConfiguration>();
                escrowPlug.TypeId = typeof(EscrowContractsPlugIn).GUID;
                escrowPlug.IsActive = true;
                escrowPlug.CustomConfiguration = JsonSerializer.Serialize(cfg);
                config.PlugInConfigurations.Add(escrowPlug);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var acctCtx = provider.CreateNewPlayerContext(config))
            {
                var acct = acctCtx.CreateNew<HNMO.DataModel.Entities.Account>();
                acct.LoginName = "alice";
                acct.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");
                await acctCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            var executor = AdminOperationTestServices.CreateExecutor();
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-tc-ledger-table"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            Assert.That(page.Markup, Does.Contain("Shift+C or /contract"));
            Assert.That(page.Markup, Does.Not.Contain("D -&gt; Contract"));

            var tableText = page.Find("#escrow-tc-ledger-table").TextContent;
            Assert.That(tableText, Does.Contain("REF-ALICE-01"));
            Assert.That(tableText, Does.Contain("REF-BOB-99"));

            page.Find("#tc-ledger-search").Input("REF-ALICE");
            var filteredText = page.Find("#escrow-tc-ledger-table").TextContent;
            Assert.That(filteredText, Does.Contain("REF-ALICE-01"));
            Assert.That(filteredText, Does.Not.Contain("REF-BOB-99"));

            var controller = new WebsiteEscrowController(provider, source.Object, serverProvider.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var accountRes = (ContentResult)await controller.AccountAsync(new WebsiteEscrowController.EscrowAccountRequest("alice", "pass123")).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(accountRes.Content!);
            Assert.That(doc.RootElement.GetProperty("tradeCreditEnabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("tradeCreditAccount").GetProperty("spendableUnits").GetInt64(), Is.EqualTo(50));
            var myLedger = doc.RootElement.GetProperty("tradeCreditLedger").EnumerateArray().Select(e => e.GetProperty("reference").GetString()).ToList();
            Assert.That(myLedger, Does.Contain("REF-ALICE-01"));
            Assert.That(myLedger, Does.Not.Contain("REF-BOB-99"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            foreach (var f in new[] { escrowFile, escrowFile + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }

    /// <summary>Verifies EscrowContracts and Market admin mutations fail closed via AdminOperationExecutor when durable audit storage fails.</summary>
    /// <returns>Test task.</returns>
    [Test]
    public async Task EscrowAndMarketAdminMutations_FailClosedWhenAuditRepositoryFailsAsync()
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var escrowFile = Path.Combine(Path.GetTempPath(), $"hnmo_esc_auditfail_{Guid.NewGuid():N}.json");
        var marketFile = Path.Combine(Path.GetTempPath(), $"hnmo_mkt_auditfail_{Guid.NewGuid():N}.json");
        try
        {
            var escrowCfg = new EscrowConfiguration { Enabled = true, FileName = escrowFile };
            var escrowStore = EscrowStore.Open(escrowFile);
            escrowStore.Mutate(d =>
            {
                d.Contracts.Add(new EscrowContract
                {
                    ContractId = "C-FAIL1",
                    SellerLogin = "seller1",
                    SellerCharacter = "CharS",
                    Status = EscrowContractStatus.Frozen,
                    FrozenByAdmin = true,
                    StatusBeforeFreeze = EscrowContractStatus.Open,
                    PriceCurrency = EscrowCurrency.Zen,
                    PriceAmount = 1000,
                    Items = [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 7, NameEn = "Kris" }],
                    CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5),
                    ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                });
                return (true, true);
            });

            var marketCfg = new MarketConfiguration { AllowWCoinC = true, FileName = marketFile };
            var marketStore = MarketStore.Open(marketFile);
            var marketEngine = new MarketEngine(marketCfg, marketStore, enabled: true);
            Assert.That(marketEngine.CreateListing("seller1", "CharS", new MarketItemSnapshot { Group = 12, Number = 15, NameEn = "Jewel of Chaos", NameVi = "Ngọc Hỗn Nguyên" }, MarketCurrency.WCoinC, 500, DateTime.UtcNow, out var createdListing), Is.EqualTo(MarketListResult.Success));
            var listingId = createdListing!.Id;

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var escrowPlug = setup.CreateNew<PlugInConfiguration>();
                escrowPlug.TypeId = typeof(EscrowContractsPlugIn).GUID;
                escrowPlug.IsActive = true;
                escrowPlug.CustomConfiguration = JsonSerializer.Serialize(escrowCfg);
                config.PlugInConfigurations.Add(escrowPlug);

                var marketPlug = setup.CreateNew<PlugInConfiguration>();
                marketPlug.TypeId = typeof(MarketPlugIn).GUID;
                marketPlug.IsActive = true;
                marketPlug.CustomConfiguration = JsonSerializer.Serialize(marketCfg);
                config.PlugInConfigurations.Add(marketPlug);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, MarketPlugIn>();

            var caller = new Mock<IAdminOperationContext>();
            caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AdminActor("admin-1", "host", "panel", [AdminRoles.Administrator]));
            var failingAudit = new Mock<IAdminAuditRepository>();
            failingAudit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Audit DB offline"));
            var executor = new AdminOperationExecutor(caller.Object, failingAudit.Object, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings { IsDemo = false });
            var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);
            var toast = new Mock<IToastService>();

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(executor);
            context.Services.AddSingleton(toast.Object);
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<Market>>(NullLogger<Market>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var escrowPage = context.Render<EscrowContracts>();
            escrowPage.WaitForAssertion(() => Assert.That(escrowPage.FindAll("#escrow-cancel-C-FAIL1"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            await escrowPage.Find("#escrow-cancel-C-FAIL1").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            var marketPage = context.Render<Market>();
            marketPage.WaitForAssertion(() => Assert.That(marketPage.FindAll("button").Any(b => b.TextContent.Contains("Cancel & return")), Is.True), TimeSpan.FromSeconds(10));
            await marketPage.FindAll("button").First(b => b.TextContent.Contains("Cancel & return")).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            Assert.That(escrowStore.Read(d => d.Contracts.Single(c => c.ContractId == "C-FAIL1").Status), Is.EqualTo(EscrowContractStatus.Frozen));
            Assert.That(marketStore.Read(d => d.Listings.Any(l => l.Id == listingId)), Is.True);
            toast.Verify(t => t.ShowError(It.Is<string>(msg => msg.Contains("Audit storage is unavailable", StringComparison.Ordinal))), Times.Exactly(2));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            foreach (var f in new[] { escrowFile, escrowFile + ".bak", marketFile, marketFile + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }

    /// <summary>Changing one value and saving keeps every other setting, also those which the page doesn't show.</summary>
    /// <returns>Test task.</returns>
    [Test]
    public async Task SavingOneChangedValueKeepsTheRestAsync()
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-keep-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new EscrowConfiguration
            {
                Enabled = true,
                FileName = file,
                FeePercent = 3.5,
                MinFee = 2,
                MaxFee = 900,
                FeePayer = EscrowFeePayer.Split,
                AllowedCurrencies = [EscrowCurrency.Zen, EscrowCurrency.JewelSoul],
                DefaultDeadlineHours = 48,
                BannedItems = ["13:20", "Some Sword", "14/13"],
                MinAccountAgeDays = 9,
                RequireSecondPassword = false,
                DirectVndComplianceAcknowledged = true,
                DirectVndServiceFeePercent = 1.5,
                DirectVndMaxReceiptBytes = 1234,
                HostVndBankAccountNumber = "000111",
                HostVndPaymentWindowMinutes = 44,
                TradeCreditCashOutFeePercent = 7.5,
            };
            var (context, plugin) = await CreatePageContextAsync(cfg).ConfigureAwait(false);
            using var disposable = context;
            var page = context.Render<EscrowContracts>();
            page.WaitForState(() => page.FindAll("#escrow-save").Count == 1, TimeSpan.FromSeconds(10));

            await page.Find("#escrow-max-open").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "7" }).ConfigureAwait(false);
            await page.Find("#escrow-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
            page.WaitForState(() => Saved(plugin).MaxOpenContractsPerAccount == 7, TimeSpan.FromSeconds(10));

            cfg.MaxOpenContractsPerAccount = 7;
            cfg.ClassicOptInMigrated = true;
            Assert.That(JsonSerializer.Serialize(Saved(plugin)), Is.EqualTo(JsonSerializer.Serialize(cfg)));
            Assert.That(plugin.IsActive, Is.True);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            DeleteStore(file);
        }
    }

    /// <summary>The banned items are chosen with pictures; names and the other entries stay, and all are saved in one list.</summary>
    /// <returns>Test task.</returns>
    [Test]
    public async Task BannedItemsAreChosenByPictureAndKeepTheirNamesAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-banned-{Guid.NewGuid():N}.json");
        try
        {
            var (context, plugin) = await CreatePageContextAsync(new EscrowConfiguration { Enabled = true, FileName = file, BannedItems = ["13:20", "Some Sword"] }).ConfigureAwait(false);
            using var disposable = context;
            var page = context.Render<EscrowContracts>();
            page.WaitForState(() => page.FindAll("#escrow-banned").Count == 1, TimeSpan.FromSeconds(10));
            ObjectsField Field() => page.FindComponents<ObjectsField>().Single(field => field.Instance.Id == "escrow-banned-items").Instance;

            Assert.That(page.Find("#escrow-banned").GetAttribute("value"), Is.EqualTo("Some Sword"));
            Assert.That(Field().Objects, Is.EqualTo(new[] { (13, 20) }));

            await page.Find("#escrow-banned").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Some Sword, Some Shield; 14/13" }).ConfigureAwait(false);
            Assert.That(Field().Objects, Is.EqualTo(new[] { (13, 20), (14, 13) }), "a typed number becomes a picture");
            await page.InvokeAsync(() => Field().OnRemove.InvokeAsync((13, 20))).ConfigureAwait(false);
            await page.InvokeAsync(() => Field().OnAdd.InvokeAsync((0, 1))).ConfigureAwait(false);
            await page.InvokeAsync(() => Field().OnAdd.InvokeAsync((0, 1))).ConfigureAwait(false);
            Assert.That(page.Find("#escrow-banned").GetAttribute("value"), Is.EqualTo("Some Sword, Some Shield"));

            await page.Find("#escrow-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
            page.WaitForState(() => Saved(plugin).BannedItems.Contains("0:1"), TimeSpan.FromSeconds(10));
            Assert.That(Saved(plugin).BannedItems, Is.EqualTo(new[] { "Some Sword", "Some Shield", "14/13", "0:1" }));
        }
        finally
        {
            DeleteStore(file);
        }
    }

    /// <summary>The real-money switches stay locked until the host has ticked the law notice.</summary>
    /// <returns>Test task.</returns>
    [Test]
    public async Task RealMoneySwitchesNeedTheLawNoticeAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-law-{Guid.NewGuid():N}.json");
        try
        {
            var (context, _) = await CreatePageContextAsync(new EscrowConfiguration { Enabled = true, FileName = file }).ConfigureAwait(false);
            using var disposable = context;
            var page = context.Render<EscrowContracts>();
            page.WaitForState(() => page.FindAll("#escrow-save").Count == 1, TimeSpan.FromSeconds(10));
            foreach (var kind in new[] { "direct", "host", "tc" })
            {
                Assert.That(page.Find($"#escrow-{kind}-enabled").HasAttribute("disabled"), Is.True, kind);
                await page.Find($"#escrow-{kind}-understand").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
                Assert.That(page.Find($"#escrow-{kind}-enabled").HasAttribute("disabled"), Is.False, kind);
            }
        }
        finally
        {
            DeleteStore(file);
        }
    }

    /// <summary>The page says in both languages what the fee does, who sells what and whom the host has to pay, without a table.</summary>
    /// <param name="language">The language.</param>
    /// <param name="feeText">The words about the fee.</param>
    /// <param name="contractText">The words about a contract.</param>
    /// <param name="payoutText">The words about a payout.</param>
    /// <param name="ledgerText">The words about a line of the credit book.</param>
    /// <returns>Test task.</returns>
    [TestCase("en", "The fee is 2.5% of the price, at least 1, paid by the seller. For a price of 1,000 the buyer pays 1,000 and the seller gets 975.", "seller1 (S1) sells Blade +7 and 3 × Jewel of Bless for 500,000 VND", "Pay 475,000 VND to seller1", "alice: +50 credits (50,000 VND), Bought")]
    [TestCase("vi", "Phí là 2.5% giá bán, ít nhất 1, người bán trả. Với giá 1,000, người mua trả 1,000 và người bán nhận 975.", "seller1 (S1) bán Kiếm thử +7 và 3 × Ngọc Ước Nguyện với giá 500,000 VND", "Trả 475,000 VND cho seller1", "alice: +50 tín dụng (50,000 VND), Nạp tiền")]
    public async Task SaysInPlainWordsWhatHappensAsync(string language, string feeText, string contractText, string payoutText, string ledgerText)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-words-{Guid.NewGuid():N}.json");
        var holder = Guid.NewGuid();
        try
        {
            EscrowStore.Open(file).Mutate(data =>
            {
                var blade = new EscrowItemSnapshot { Group = 0, Number = 1, Level = 7, NameEn = "Blade", NameVi = "Kiếm thử" };
                data.Contracts.Add(new EscrowContract
                {
                    ContractId = "HV-WORDS",
                    Mode = EscrowHostVndEngine.ModeName,
                    Status = EscrowContractStatus.Completed,
                    SellerLogin = "seller1",
                    SellerCharacter = "S1",
                    AcceptedByLogin = "buyer1",
                    Items = [blade],
                    EscrowedJewels = [new EscrowJewelLine { JewelKey = "bless", Quantity = 3 }],
                    PriceCurrency = EscrowCurrency.Zen,
                    PriceAmount = 500_000,
                    FeeAmount = 25_000,
                    BuyerTotalDebit = 500_000,
                    NetSellerProceeds = 475_000,
                    HostVnd = new EscrowHostVndDetails { PayoutStatus = "Queued", HostFeeVnd = 25_000, NetSellerPayoutVnd = 475_000 },
                });
                data.FeeLedger.Add(new EscrowFeeLedgerEntry { ContractId = "HV-WORDS", Mode = EscrowHostVndEngine.ModeName, Currency = "VND", FeeAmount = 25_000 });
                data.StuckBoundItems.Add(new EscrowOwedDelivery { ContractId = "C-STUCK", Items = [blade] });
                data.StuckBoundItems.Add(new EscrowOwedDelivery { ContractId = "C-NOLOGIN", Items = [new EscrowItemSnapshot { Group = 0, Number = 1, HeldByAccountId = holder }] });
                data.StuckBoundItems.Add(new EscrowOwedDelivery { ContractId = "C-LOGIN", Items = [new EscrowItemSnapshot { Group = 0, Number = 1, HeldByAccountId = holder, HeldByLogin = "alice" }] });
                data.Reputations["seller1"] = new EscrowReputationEntry { LoginName = "seller1", Completed = 2, Score = 20 };
                data.TradeCreditCashOuts.Add(new TradeCreditCashOutRequest { AccountLogin = "alice", GrossUnits = 10, FeeUnits = 5, NetUnits = 5, NetVnd = 5_000 });
                data.TradeCreditLedger.Add(new TradeCreditLedgerEntry { AccountLogin = "alice", Kind = "TopUp", Units = 50, VndAmount = 50_000, Reference = "REF-1" });
                return (true, true);
            });

            var (context, _) = await CreatePageContextAsync(new EscrowConfiguration { Enabled = true, FileName = file });
            using var disposable = context;
            var page = context.Render<EscrowContracts>();
            page.WaitForState(() => page.FindAll("#escrow-contracts-table .edit-row").Count == 1, TimeSpan.FromSeconds(10));

            Assert.That(page.Find("#escrow-fee-card .event-card__summary").TextContent, Does.Contain(feeText));
            Assert.That(page.Find("#escrow-contracts-table summary").TextContent, Does.Contain(contractText).And.Contain("HV-WORDS"));
            Assert.That(page.Find("#escrow-host-payouts-table").TextContent, Does.Contain(payoutText));
            Assert.That(page.Find("#escrow-tc-ledger-table").TextContent, Does.Contain(ledgerText));
            Assert.That(page.FindAll("#escrow-tc-cashouts-table button"), Has.Count.EqualTo(3), "paid, refuse and correct the bank account");
            Assert.That(page.Find("[data-escrow-stuck] button").HasAttribute("disabled"), Is.True, "without a known account nothing can be returned");
            Assert.That(page.Find("#escrow-stuck-bound").TextContent, Does.Contain(language == "vi" ? "Người ký gửi: tài khoản không rõ" : "Put in by: unknown account").And.Contain("alice").And.Not.Contain(holder.ToString()));
            Assert.That(page.Find("#escrow-fee-ledger-table").TextContent, Does.Contain("25,000 VND"));
            Assert.That(page.Find("#escrow-reputation-table").TextContent, Does.Contain("seller1"));
            Assert.That(page.FindAll("table"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            DeleteStore(file);
        }
    }

    private static EscrowConfiguration Saved(PlugInConfiguration plugin) => JsonSerializer.Deserialize<EscrowConfiguration>(plugin.CustomConfiguration!)!;

    private static void DeleteStore(string file)
    {
        foreach (var f in new[] { file, file + ".bak" })
        {
            if (File.Exists(f))
            {
                File.Delete(f);
            }
        }
    }

    private static async Task<(BunitContext Context, PlugInConfiguration PlugIn)> CreatePageContextAsync(EscrowConfiguration configuration)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        var plugin = setup.CreateNew<PlugInConfiguration>();
        plugin.TypeId = typeof(EscrowContractsPlugIn).GUID;
        plugin.IsActive = true;
        plugin.CustomConfiguration = JsonSerializer.Serialize(configuration);
        config.PlugInConfigurations.Add(plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, EscrowContractsPlugIn>();
        var executor = AdminOperationTestServices.CreateExecutor();
        var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns([]);

        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(serverProvider.Object);
        context.Services.AddSingleton(writes);
        context.Services.AddSingleton(executor);
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.AddAdministratorAuthorization();
        return (context, plugin);
    }
}
