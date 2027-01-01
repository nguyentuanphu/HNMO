// <copyright file="PendingRestartBannerAndToastTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.Threading.Tasks;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit and bUnit tests for <see cref="LiveReloadToastHelper"/>, <see cref="PendingRestartCoordinator"/>,
/// and <see cref="PendingRestartBanner"/> (<c>LR-AS-01..02</c>, <c>LR-T02</c>, <c>LR-T04..T06</c>).
/// </summary>
[TestFixture]
public sealed class PendingRestartBannerAndToastTests
{
    /// <summary>Verifies green EN/VI live-apply toast for all 9 hot-reload domains and fail-closed error toast.</summary>
    [Test]
    public void LiveReloadToastHelperShowsLocalizedSuccessAndErrorToasts()
    {
        var toast = new Mock<IToastService>();

        foreach (LiveReloadDomain domain in Enum.GetValues<LiveReloadDomain>())
        {
            LiveReloadToastHelper.ShowResultToast(
                toast.Object,
                new LiveReloadResult(true, domain, 1, 25),
                CultureInfo.GetCultureInfo("en"));
            LiveReloadToastHelper.ShowResultToast(
                toast.Object,
                new LiveReloadResult(true, domain, 1, 25),
                CultureInfo.GetCultureInfo("vi"));
        }

        toast.Verify(t => t.ShowSuccess(It.Is<string>(s => s.Contains("Saved & applied live — no restart needed", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Exactly(9));
        toast.Verify(t => t.ShowSuccess(It.Is<string>(s => s.Contains("Đã lưu và áp dụng ngay — không cần khởi động lại", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Exactly(9));

        LiveReloadToastHelper.ShowResultToast(
            toast.Object,
            new LiveReloadResult(false, LiveReloadDomain.RatesAndDrops, 1, 10),
            CultureInfo.GetCultureInfo("en"));
        LiveReloadToastHelper.ShowResultToast(
            toast.Object,
            new LiveReloadResult(false, LiveReloadDomain.RatesAndDrops, 1, 10),
            CultureInfo.GetCultureInfo("vi"));

        toast.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("previous settings remain active", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
        toast.Verify(t => t.ShowError(It.Is<string>(s => s.Contains("cấu hình cũ vẫn đang chạy", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
    }

    /// <summary>LR-T04: Marking all 3 restart-required domains multiple times renders exactly one deduplicated yellow banner.</summary>
    [Test]
    public void PendingRestartBannerDeduplicatesAndRendersSingleBannerInEnAndVi()
    {
        var coordinator = new PendingRestartCoordinator();
        coordinator.MarkRestartRequired("s6", RestartRequiredDomain.SeasonEnableDisable);
        coordinator.MarkRestartRequired("s6", RestartRequiredDomain.NetworkPortsOrDatabase);
        coordinator.MarkRestartRequired("s6", RestartRequiredDomain.MapTerrainOrUpgrade);
        coordinator.MarkRestartRequired("s6", RestartRequiredDomain.SeasonEnableDisable);

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var ctx = new BunitContext())
            {
                ctx.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
                var cut = ctx.Render<PendingRestartBanner>(p => p.Add(x => x.RealmKey, "s6"));

                Assert.That(cut.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
                var domainsText = cut.Find("#pending-restart-domains").TextContent;
                Assert.That(domainsText, Does.Contain("Season").And.Contain("Ports / DB").And.Contain("Map / Upgrade"));
                Assert.That(cut.Markup, Does.Not.Contain("github." + "com").IgnoreCase);
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var ctx = new BunitContext())
            {
                ctx.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
                var cut = ctx.Render<PendingRestartBanner>(p => p.Add(x => x.RealmKey, "s6"));
                var domainsText = cut.Find("#pending-restart-domains").TextContent;
                Assert.That(domainsText, Does.Contain("Season").And.Contain("Cổng / CSDL").And.Contain("Bản đồ / Nâng cấp"));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>LR-T05: Non-administrator is refused; administrator triggers 10s restart, clears banner, and shows green toast.</summary>
    [Test]
    public async Task PendingRestartApplyRequiresAdministratorAndClearsOnRestart()
    {
        var restartedRealm = string.Empty;
        var coordinator = new PendingRestartCoordinator((realm, _) =>
        {
            restartedRealm = realm;
            return Task.FromResult(true);
        });
        coordinator.MarkRestartRequired("s6", RestartRequiredDomain.SeasonEnableDisable);

        var toast = new Mock<IToastService>();

        // Non-administrator refused
        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
            ctx.Services.AddSingleton(toast.Object);
            var cut = ctx.Render<PendingRestartBanner>(p => p
                .Add(x => x.RealmKey, "s6")
                .Add(x => x.IsAdministratorOverride, false));

            await cut.Find("#pending-restart-apply-btn").ClickAsync();
            Assert.That(restartedRealm, Is.Empty);
            Assert.That(cut.Find("#pending-restart-error"), Is.Not.Null);
            Assert.That(cut.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
        }

        // Administrator triggers restart & clears banner
        using (var ctx = new BunitContext())
        {
            ctx.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
            ctx.Services.AddSingleton(toast.Object);
            var cut = ctx.Render<PendingRestartBanner>(p => p
                .Add(x => x.RealmKey, "s6")
                .Add(x => x.IsAdministratorOverride, true));

            await cut.Find("#pending-restart-apply-btn").ClickAsync();
            Assert.That(restartedRealm, Is.EqualTo("s6"));
            Assert.That(cut.FindAll("#pending-restart-banner"), Is.Empty);
            toast.Verify(t => t.ShowSuccess(It.Is<string>(s => s.Contains("Season restarted & new settings active", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
        }
    }

    /// <summary>Verifies default realm pending restart survives a simulated page reload and clears on server restart.</summary>
    [Test]
    public void PendingRestartBannerPersistsAcrossReloadAndClearsAfterRestart()
    {
        var coordinator = new PendingRestartCoordinator();
        coordinator.MarkRestartRequired("default", RestartRequiredDomain.NetworkPortsOrDatabase);

        using (var firstCircuit = new BunitContext())
        {
            firstCircuit.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
            var cut = firstCircuit.Render<PendingRestartBanner>();
            Assert.That(cut.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
        }

        // Simulated browser reload (new circuit, same singleton coordinator).
        using (var reloadedCircuit = new BunitContext())
        {
            reloadedCircuit.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
            var cut = reloadedCircuit.Render<PendingRestartBanner>();
            Assert.That(cut.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
        }

        // Simulated server restart (fresh coordinator).
        var afterRestartCoordinator = new PendingRestartCoordinator();
        using (var postRestartCircuit = new BunitContext())
        {
            postRestartCircuit.Services.AddSingleton<IPendingRestartCoordinator>(afterRestartCoordinator);
            var cut = postRestartCircuit.Render<PendingRestartBanner>();
            Assert.That(cut.FindAll("#pending-restart-banner"), Is.Empty);
        }
    }

    /// <summary>Verifies Settings domain renders localized text and ClearPendingRestartDomains only clears specified domains.</summary>
    [Test]
    public void ClearPendingRestartDomainsOnlyClearsReloadedDomains()
    {
        var coordinator = new PendingRestartCoordinator();
        coordinator.MarkRestartRequired("default", RestartRequiredDomain.NetworkPortsOrDatabase);
        coordinator.MarkRestartRequired("default", RestartRequiredDomain.Settings);
        coordinator.MarkRestartRequired("default", RestartRequiredDomain.MapTerrainOrUpgrade);

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IPendingRestartCoordinator>(coordinator);
            var cut = ctx.Render<PendingRestartBanner>();
            Assert.That(cut.Find("#pending-restart-domains").TextContent, Does.Contain("Cài đặt"));

            coordinator.ClearPendingRestartDomains("default", RestartRequiredDomain.Settings, RestartRequiredDomain.MapTerrainOrUpgrade);
            Assert.That(coordinator.GetPendingDomains("default"), Is.EqualTo(new[] { RestartRequiredDomain.NetworkPortsOrDatabase }));
            Assert.That(cut.Find("#pending-restart-domains").TextContent, Does.Not.Contain("Cài đặt").And.Contain("Cổng / CSDL"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }
}
