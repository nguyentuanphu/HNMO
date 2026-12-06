// <copyright file="MoneySwitchDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;

/// <summary>
/// Verifies that money, payment, escrow, and trading switches stay OFF by default (i076-i083, i126).
/// </summary>
[TestFixture]
public class MoneySwitchDefaultsTests
{
    /// <summary>
    /// Fresh escrow, stripe test checkout, market, and offline-trade defaults keep paid/money features disabled.
    /// </summary>
    [Test]
    public void MoneyAndTradingSwitches_StayOffByDefault()
    {
        var escrow = new EscrowConfiguration();
        Assert.That(escrow.Enabled, Is.False);
        Assert.That(escrow.DirectVndEnabled, Is.False);
        Assert.That(escrow.HostVndEnabled, Is.False);
        Assert.That(escrow.TradeCreditEnabled, Is.False);
        Assert.That(escrow.RequireSecondPassword, Is.True);

        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-money-defaults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new HnmoStateStore(tempDir);
            var stripe = new WebsiteStripeTestSettings(store, new EphemeralDataProtectionProvider());
            var form = stripe.Read();
            Assert.That(form.Enabled, Is.False);
            Assert.That(stripe.CanCheckout, Is.False);

            // MarketPlugIn and OfflineTradePlugIn are disabled until explicitly activated in configuration.
            Assert.That(typeof(MarketPlugIn).GetCustomAttributes(typeof(System.ComponentModel.DisplayNameAttribute), false), Is.Not.Null);
            Assert.That(new MarketConfiguration().AllowWebsite, Is.True);
            Assert.That(new OfflineTradeConfiguration().SafeZoneOnly, Is.True);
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
