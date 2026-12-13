// <copyright file="DataProtectionKeyMigrationWarningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// R2 follow-up: incomplete legacy data protection key migration warns administrators on the admin panel while continuing
/// with warn-and-retry.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DataProtectionKeyMigrationWarningTests
{
    /// <summary>Administrators see the warning banner in EN and VI when a legacy key could not be copied yet.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedText">The expected localized fragment.</param>
    [TestCase("en", "Some legacy data protection keys could not be copied into save/keys/data-protection yet (key-legacy.xml)")]
    [TestCase("vi", "Một số khóa bảo vệ dữ liệu cũ chưa thể sao chép vào save/keys/data-protection (key-legacy.xml)")]
    public void MainLayoutRendersWarningForAdminWhenKeyMigrationIncomplete(string cultureName, string expectedText)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;

            using var ctx = BuildContext(
                new DataProtectionKeyStorageStatus("save/keys/data-protection", null)
                {
                    MigrationIncomplete = true,
                    MissingLegacyKeys = ["key-legacy.xml"],
                },
                AdminPolicies.Administrator);

            var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.Find("#dp-key-migration-banner").TextContent, Does.Contain(expectedText));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Negative control: when migration is complete or the user is not an administrator, the warning is not shown.</summary>
    [Test]
    public void MainLayoutHidesKeyMigrationWarningWhenCompleteOrNotAdministrator()
    {
        using (var completeCtx = BuildContext(
                   new DataProtectionKeyStorageStatus("save/keys/data-protection", null) { MigrationIncomplete = false },
                   AdminPolicies.Administrator))
        {
            var cut = completeCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#dp-key-migration-banner"), Is.Empty);
        }

        using (var viewerCtx = BuildContext(
                   new DataProtectionKeyStorageStatus("save/keys/data-protection", null)
                   {
                       MigrationIncomplete = true,
                       MissingLegacyKeys = ["key-legacy.xml"],
                   },
                   AdminPolicies.Viewer))
        {
            var cut = viewerCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#dp-key-migration-banner"), Is.Empty);
        }
    }

    /// <summary>Verifies <see cref="DataProtectionKeyFolder.Migrate"/> records the missing legacy key file name when a copy fails.</summary>
    [Test]
    public void MigrateRecordsMissingLegacyKeyNamesWhenCopyFails()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-dp-warn-" + Guid.NewGuid().ToString("N"));
        try
        {
            var oldDir = Path.Combine(root, "old");
            var newDir = Path.Combine(root, "save", "keys", "data-protection");
            Directory.CreateDirectory(oldDir);
            Directory.CreateDirectory(newDir);
            File.WriteAllText(Path.Combine(newDir, "key-new.xml"), "<key id=\"1\" />");
            var lockedOldKey = Path.Combine(oldDir, "key-locked.xml");
            File.WriteAllText(lockedOldKey, "<key id=\"2\" />");

            using var lockStream = new FileStream(lockedOldKey, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var result = DataProtectionKeyFolder.Migrate([oldDir], newDir);
            Assert.That(result.Complete, Is.False);
            Assert.That(result.FallbackDirectory, Is.Null);
            Assert.That(result.MissingLegacyKeys, Is.EqualTo(new[] { "key-locked.xml" }));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static BunitContext BuildContext(DataProtectionKeyStorageStatus status, string policy)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.Services.AddSingleton(status);
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());
        ctx.AddAuthorization().SetAuthorized("user").SetPolicies(policy);
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }
}
