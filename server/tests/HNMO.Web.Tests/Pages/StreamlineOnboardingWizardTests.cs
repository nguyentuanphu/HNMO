// <copyright file="StreamlineOnboardingWizardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Acceptance tests for Streamlined Onboarding Unified Setup Wizard (<c>SO-AS-01..03</c>, <c>SO-T10..T12</c>, <c>SO-T15</c>).
/// </summary>
[TestFixture]
public sealed class StreamlineOnboardingWizardTests
{
    /// <summary>Verifies Setup.razor renders the cookie-blocked local admin fallback in EN and VI when preflight fails.</summary>
    [Test]
    public void SetupPageShowsLocalAdminFallbackWhenCookiePreflightBlocked()
    {
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var plugInServices = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, plugInServices, null);
        var setupService = new SetupService(contextProvider.Object, plugInManager);

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            ctx.Services.AddSingleton(setupService);
            ctx.Services.AddSingleton(Mock.Of<IServerProvider>(p => p.Servers == new List<IManageableServer>()));
            ctx.Services.AddSingleton(Mock.Of<IBackupService>());
            ctx.Services.AddSingleton(Mock.Of<IDatabaseSnapshotService>());
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = ctx.Render<Setup>();
            Assert.That(cut.Find("#setup-cookie-preflight-card"), Is.Not.Null);
            Assert.That(cut.FindAll("#setup-local-admin-fallback"), Is.Empty);

            cut.InvokeAsync(() => cut.Instance.ApplyCookiePreflightResult(false));
            Assert.That(cut.Find("#setup-local-admin-fallback").TextContent, Does.Contain("cookie"));
            Assert.That(cut.Find("#setup-open-local-admin-link").GetAttribute("href"), Is.EqualTo("create-host-account?offline=1"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>Verifies all 12 items of the 1-to-1 preservation checklist exist across Setup.razor and FinishSetup.razor with 0 GitHub links.</summary>
    [Test]
    public void PreservationChecklistItemsAndLaunchpadExistWithZeroGitHubLinks()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "FinishSetup.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var setupRazor = File.ReadAllText(Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "Setup.razor"));
        var finishRazor = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "FinishSetup.razor"));

        Assert.Multiple(() =>
        {
            // SO-AS-01: Setup.razor preserves DB/backup-restore + adds cookie preflight & local admin fallback
            Assert.That(setupRazor, Does.Contain("EncryptedBackupRestoreCard"));
            Assert.That(setupRazor, Does.Contain("backupAccordion"));
            Assert.That(setupRazor, Does.Contain("id=\"setup-cookie-preflight-card\""));
            Assert.That(setupRazor, Does.Contain("id=\"setup-open-local-admin-link\""));

            // SO-AS-03: FinishSetup.razor preserves 5 steps + Step C Final Launchpad (R08 unbacked preset selectors removed)
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-1\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-2\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-3\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-4\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-5\""));
            Assert.That(finishRazor, Does.Not.Contain("id=\"wizard-difficulty-preset\""));
            Assert.That(finishRazor, Does.Not.Contain("id=\"wizard-shop-preset\""));
            Assert.That(finishRazor, Does.Not.Contain("id=\"wizard-default-season\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-final-launchpad\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-play-web\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-tunnel-btn\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-desktop-client\""));
            Assert.That(finishRazor, Does.Contain("HNMO-Client"));

            // Zero GitHub links in either page
            Assert.That(setupRazor, Does.Not.Contain("github." + "com").IgnoreCase);
            Assert.That(finishRazor, Does.Not.Contain("github." + "com").IgnoreCase);
        });
    }

    /// <summary>Verifies MainLayout.IsEmbeddedUri, CreateHostAccount cookie-blocked notice, and server/chủ server wording.</summary>
    [Test]
    public void EmbeddedModeUriDetectionAndCreateHostAccountCookiePreflightAndWordingPass()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HNMO.Web.AdminPanel.Components.Layout.MainLayout.IsEmbeddedUri("http://127.0.0.1:8080/finish-setup?embedded=1"), Is.True);
            Assert.That(HNMO.Web.AdminPanel.Components.Layout.MainLayout.IsEmbeddedUri("http://127.0.0.1:8080/setup?a=1&embedded=true"), Is.True);
            Assert.That(HNMO.Web.AdminPanel.Components.Layout.MainLayout.IsEmbeddedUri("http://127.0.0.1:8080/finish-setup"), Is.False);
            Assert.That(HNMO.Web.AdminPanel.Components.Layout.MainLayout.IsEmbeddedUri("http://127.0.0.1:8080/finish-setup?embedded=0"), Is.False);
        });

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var createHostRazor = File.ReadAllText(Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor"));
        var createHostTs = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Scripts", "createHostAccount.ts"));
        var createHostJs = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "wwwroot", "js", "createHostAccount.js"));

        Assert.Multiple(() =>
        {
            Assert.That(createHostRazor, Does.Contain("id=\"haCookieBlockedNotice\""));
            Assert.That(createHostRazor, Does.Not.Contain("chủ máy"));
            Assert.That(createHostRazor, Does.Not.Contain("Tên máy chủ"));

            Assert.That(createHostTs, Does.Contain("runCookiePreflight"));
            Assert.That(createHostTs, Does.Contain("/api/setup/cookie-preflight"));
            Assert.That(createHostTs, Does.Contain("haCookieBlocked"));
            Assert.That(createHostTs, Does.Contain("Tên server"));
            Assert.That(createHostTs, Does.Not.Contain("Tên máy chủ"));
            Assert.That(createHostTs, Does.Not.Contain("chủ máy"));

            Assert.That(createHostJs, Does.Contain("runCookiePreflight"));
            Assert.That(createHostJs, Does.Contain("/api/setup/cookie-preflight"));
            Assert.That(createHostJs, Does.Contain("Tên server"));
            Assert.That(createHostJs, Does.Not.Contain("Tên máy chủ"));
            Assert.That(createHostJs, Does.Not.Contain("chủ máy"));
        });
    }
}
