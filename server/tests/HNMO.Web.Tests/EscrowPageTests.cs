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
    [TestCase("en", "Paid, waiting for the hold to end")]
    [TestCase("vi", "Đã trả tiền, đang chờ gỡ giữ")]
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

    /// <summary>Verifies EscrowContracts renders searchable Trade Credit ledger, updated Shift+F6 help, and player TradeCredit history exposure on /api/website/escrow/account.</summary>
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
            Assert.That(page.Markup, Does.Contain("Shift+F6 or /contract"));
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
}
