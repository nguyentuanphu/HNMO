// <copyright file="MoneySwitchDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that money, payment, escrow, and trading plug-ins and switches stay OFF by default after
/// database initialization and in configuration defaults (i076-i083, i126).
/// </summary>
[TestFixture]
public class MoneySwitchDefaultsTests
{
    /// <summary>
    /// Fresh Season 6 database initialization leaves every real-money and trading plug-in inactive in
    /// <see cref="PlugInConfiguration"/> and all sub-switches OFF.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task InitializedDatabaseLeavesMoneyAndTradingPlugInsInactiveAsync()
    {
        Type[] moneyAndTradingPlugIns =
        [
            typeof(BankTopUpPlugIn),
            typeof(EscrowContractsPlugIn),
            typeof(MarketPlugIn),
            typeof(OfflineTradePlugIn),
            typeof(PlayerShopCurrenciesFeaturePlugIn),
            typeof(GoblinPointsForPlayTimePlugIn),
        ];

        foreach (var plugInType in moneyAndTradingPlugIns)
        {
            Assert.That(typeof(IDisabledByDefault).IsAssignableFrom(plugInType), Is.True, plugInType.Name);
        }

        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, true)
            .ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var gameConfig = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var byTypeId = gameConfig.PlugInConfigurations.ToDictionary(p => p.TypeId);

        foreach (var plugInType in moneyAndTradingPlugIns)
        {
            Assert.That(byTypeId.TryGetValue(plugInType.GUID, out var stored), Is.True, plugInType.Name);
            Assert.That(stored!.IsActive, Is.False, $"{plugInType.Name} must initialize inactive");
        }

        var (escrowExists, escrowActive, escrowConfig) = await PlugInSettings
            .ReadStoredAsync<EscrowConfiguration>(provider, typeof(EscrowContractsPlugIn), default)
            .ConfigureAwait(false);
        Assert.That(escrowExists, Is.True);
        Assert.That(escrowActive, Is.False);

        var escrow = escrowConfig ?? new EscrowConfiguration();
        Assert.That(escrow.Enabled, Is.False);
        Assert.That(escrow.DirectVndEnabled, Is.False);
        Assert.That(escrow.HostVndEnabled, Is.False);
        Assert.That(escrow.TradeCreditEnabled, Is.False);
        Assert.That(escrow.RequireSecondPassword, Is.True);
        Assert.That(EscrowDirectVndEngine.IsCompliantAndEnabled(escrow), Is.False);
        Assert.That(EscrowHostVndEngine.IsCompliantAndEnabled(escrow), Is.False);
        Assert.That(EscrowTradeCreditEngine.IsCompliantAndEnabled(escrow), Is.False);

        Assert.That(await PlugInSettings.ReadActiveAsync<BankTopUpConfiguration>(provider, typeof(BankTopUpPlugIn), default).ConfigureAwait(false), Is.Null);
        Assert.That(await PlugInSettings.ReadActiveAsync<MarketConfiguration>(provider, typeof(MarketPlugIn), default).ConfigureAwait(false), Is.Null);

        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-money-defaults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new HnmoStateStore(tempDir);
            var stripe = new WebsiteStripeTestSettings(store, new EphemeralDataProtectionProvider());
            var form = stripe.Read();
            Assert.That(form.Enabled, Is.False);
            Assert.That(stripe.CanCheckout, Is.False);
            Assert.Throws<ArgumentException>(() =>
                stripe.Save(true, "https://example.test", "sk_live_notallowed123", "whsec_test123"));

            var moneyGates = new MoneyGateSettingsStore(store).Read();
            Assert.That(moneyGates.BankTopUp, Is.False);
            Assert.That(moneyGates.DirectVndEscrow, Is.False);
            Assert.That(moneyGates.HostVndEscrow, Is.False);
            Assert.That(moneyGates.TradeCredit, Is.False);
            Assert.That(moneyGates.LiveCardPayments, Is.False);
            Assert.That(moneyGates.PayOs, Is.False);
            Assert.That(moneyGates.IsAnyRealMoneyGateEnabled, Is.False);

            var liveTopUpStore = new WebsiteTestTopUpStore(store);
            Assert.That(liveTopUpStore.CanRun, Is.False);
            Assert.That(liveTopUpStore.Settings.BankSimulationEnabled, Is.False);
            Assert.That(liveTopUpStore.PublicSettings.BankSimulationEnabled, Is.False);
            Assert.That(liveTopUpStore.PublicSettings.Packages, Is.Empty);

            var demoTopUpStore = new WebsiteTestTopUpStore(store, new AdminAuditSettings { IsDemo = true });
            Assert.That(demoTopUpStore.Settings.BankSimulationEnabled, Is.False);
            Assert.That(demoTopUpStore.PublicSettings.BankSimulationEnabled, Is.False);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
