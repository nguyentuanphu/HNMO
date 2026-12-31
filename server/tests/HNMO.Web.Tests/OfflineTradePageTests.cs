// <copyright file="OfflineTradePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using Bunit;
using HNMO.GameLogic.Engagement;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Configuration persistence tests for <see cref="OffTrade"/> and <see cref="OfflineTradePlugIn"/>.
/// </summary>
[TestFixture]
public class OfflineTradePageTests
{
    /// <summary>Verifies Off-Trade is off by default and round-trips updated settings via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ReadsDefaultOffStateAndPersistsUpdatedSettings()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(OfflineTradePlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (_, activeBefore, savedBefore) = await PlugInSettings.ReadStoredAsync<OfflineTradeConfiguration>(
            persistence,
            typeof(OfflineTradePlugIn),
            default).ConfigureAwait(false);
        Assert.That(activeBefore, Is.False);
        Assert.That(savedBefore, Is.Null);

        using (var editCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var stored = (await editCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .First(r => r.TypeId == typeof(OfflineTradePlugIn).GUID);
            stored.IsActive = true;
            stored.CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                AllowCoinCurrencies = true,
                MaxDurationHours = 72,
                OpenFeeZen = 25000,
                SaleFeePercent = 15,
                StopWhenSoldOut = false,
                MinimumLevel = 50,
                AllowedMapNumbers = [0, 2, 3],
            });
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, activeAfter, savedAfter) = await PlugInSettings.ReadStoredAsync<OfflineTradeConfiguration>(
            persistence,
            typeof(OfflineTradePlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(activeAfter, Is.True);
        Assert.That(savedAfter, Is.Not.Null);
        Assert.That(savedAfter!.SafeZoneOnly, Is.False);
        Assert.That(savedAfter.AllowCoinCurrencies, Is.True);
        Assert.That(savedAfter.MaxDurationHours, Is.EqualTo(72));
        Assert.That(savedAfter.OpenFeeZen, Is.EqualTo(25000));
        Assert.That(savedAfter.SaleFeePercent, Is.EqualTo(15));
        Assert.That(savedAfter.StopWhenSoldOut, Is.False);
        Assert.That(savedAfter.MinimumLevel, Is.EqualTo(50));
        Assert.That(savedAfter.AllowedMapNumbers, Is.EqualTo(new short[] { 0, 2, 3 }));
    }

    /// <summary>Verifies the Hub store switch controls whether #ot-sale-fee is usable in EN and VI.</summary>
    [TestCase(false, "en")]
    [TestCase(true, "vi")]
    public void OffTradePage_DisablesSaleFeeWhenHubOff_AndEnablesWhenHubOn(bool hubEnabled, string culture)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(Array.Empty<IManageableServer>());
        var tempPath = Path.Combine(Path.GetTempPath(), $"hnmo-eng-{Guid.NewGuid():N}.json");
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: hubEnabled ? [EngagementFeatureIds.OffStore] : [],
            DisabledFeatures: [],
            Revision: 10,
            IssuedAt: now.AddHours(-1),
            ExpiresAt: now.AddDays(7),
            Message: "valid");
        var engService = new EngagementAdminSettingsService(tempPath, () => policy, () => now);

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            ctx.Services.AddSingleton(serverProvider.Object);
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<OffTrade>>(NullLogger<OffTrade>.Instance);
            ctx.Services.AddSingleton(engService);

            var cut = ctx.Render<OffTrade>();
            var input = cut.Find("#ot-sale-fee");
            Assert.That(input.HasAttribute("disabled"), Is.EqualTo(!hubEnabled));
            if (culture == "vi")
            {
                Assert.That(cut.Markup, Does.Contain("Phí mỗi giao dịch bán (%)"));
                Assert.That(cut.Markup, Does.Contain("cửa hàng bán bằng ngọc không thu phí"));
            }
            else
            {
                Assert.That(cut.Markup, Does.Contain("Fee on each sale (%)"));
                Assert.That(cut.Markup, Does.Contain("stores selling for jewels have no fee"));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
