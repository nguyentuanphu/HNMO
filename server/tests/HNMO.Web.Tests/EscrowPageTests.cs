// <copyright file="EscrowPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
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
            var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(serverProvider.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<EscrowContracts>>(NullLogger<EscrowContracts>.Instance);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAdministratorAuthorization();

            var page = context.Render<EscrowContracts>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#escrow-contracts-table"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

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
}
