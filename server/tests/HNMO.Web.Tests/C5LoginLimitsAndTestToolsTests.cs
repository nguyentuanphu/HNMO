// <copyright file="C5LoginLimitsAndTestToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>
/// C5 tests for Login limits page and Test tools (bulk accounts, GMs, 50 bots, rankings exclusion, delete isolation, test-mode gate).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class C5LoginLimitsAndTestToolsTests
{
    private bool _previousTestTools;

    [SetUp]
    public void SetUp()
    {
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
    }

    [TearDown]
    public void TearDown()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        LoginLimits.SettingsPathForTests = null;
    }

    /// <summary>The page says that copied installations can count as one computer, and what helps, and offers to only mark per IP.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="expected">The expected text.</param>
    /// <param name="expectedMode">The start of the first choice per IP.</param>
    [TestCase("en", "An exception for their address avoids that.", "Only mark")]
    [TestCase("vi", "Thêm ngoại lệ cho địa chỉ của các máy đó", "Chỉ đánh dấu")]
    public void LoginLimitsPageExplainsCopiedComputers(string culture, string expected, string expectedMode)
    {
        var previous = CultureInfo.CurrentUICulture;
        LoginLimits.SettingsPathForTests = () => Path.Combine(Path.GetTempPath(), $"hnmo-c5-limits-{Guid.NewGuid():N}.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            using var context = new BunitContext();
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            Assert.That(page.Markup, Does.Contain(expected));

            // The limit per IP: only marking comes first, and why.
            Assert.That(page.Find("#login-limits-mode option").TextContent, Does.StartWith(expectedMode));
            Assert.That(page.Find("#login-limits-mode-note").TextContent, Is.Not.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Test]
    public void LoginLimitsPageSavesSettingsAndExceptions()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-c5-limits-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            using var context = new BunitContext();
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            Assert.That(page.FindAll("#login-limits-right-now"), Has.Count.EqualTo(1));

            page.Find("#exc-ip").Change("203.0.113.5");
            page.Find("#exc-limit").Change("8");
            page.Find("#exc-note").Change("Cafe");
            page.Find("#exc-add").Click();
            page.Find("#login-limits-save").Click();

            var loaded = LoginLimitsStore.Load(tempFile);
            Assert.That(loaded.Exceptions, Has.Count.EqualTo(1));
            Assert.That(loaded.Exceptions[0].Ip, Is.EqualTo("203.0.113.5"));
            Assert.That(loaded.Exceptions[0].Limit, Is.EqualTo(8));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Saving per-IP or per-PC limits on <c>/login-limits</c> must enable and activate <see cref="HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn"/>
    /// and mirror IP, host-exemption, and log-only flags so enforcement runs immediately (i250).
    /// </summary>
    [Test]
    public async Task LoginLimitsSaveActivatesAndSyncsAntiCheatEnforcementAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i250-limits-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            HNMO.DataModel.Configuration.GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
                var plugin = setup.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
                plugin.TypeId = typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn).GUID;
                plugin.IsActive = false;
                plugin.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(
                    new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration
                    {
                        Enabled = false,
                        MaxConnectionsPerIp = 0,
                        ExemptLoopbackFromIpLimit = true,
                        IpLimitLogOnly = true,
                    });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Moq.Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn>();
            var writes = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Moq.Mock.Of<HNMO.Web.Shared.Components.Toast.IToastService>());
            context.Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.WaitForElement("#login-limits-ip", TimeSpan.FromSeconds(5));

            page.Find("#login-limits-ip").Change("4");
            page.Find("#login-limits-pc").Change("2");
            page.Find("#login-limits-mode").Change("block");
            Assert.That(page.Find("#login-limits-pc-mode").GetAttribute("value"), Is.EqualTo("log"), "blocking per PC is the host's choice");
            page.Find("#login-limits-pc-mode").Change("block");
            page.Find("#login-limits-exempt-host").Change(false);
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(
                () => Assert.That(page.FindAll("#login-limits-saved"), Has.Count.EqualTo(1)),
                TimeSpan.FromSeconds(5));

            var (exists, isActive, acConfig) = await HNMO.Web.AdminPanel.API.PlugInSettings
                .ReadStoredAsync<HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration>(
                    provider,
                    typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn),
                    default)
                .ConfigureAwait(false);
            Assert.That(exists, Is.True);
            Assert.That(isActive, Is.True, "Saving non-zero limits must activate AntiCheatPlugIn.");
            Assert.That(acConfig, Is.Not.Null);
            Assert.That(acConfig!.Enabled, Is.True, "Saving non-zero limits must set AntiCheatConfiguration.Enabled = true.");
            Assert.That(acConfig.MaxConnectionsPerIp, Is.EqualTo(4));
            Assert.That(acConfig.ExemptLoopbackFromIpLimit, Is.False);
            Assert.That(acConfig.IpLimitLogOnly, Is.False);
            Assert.That(HNMO.Interfaces.LoginLimitsStore.Load(tempFile).PcOverLimitMode, Is.EqualTo("block"));

            Assert.That(page.Find("#login-limits-anticheat-status").TextContent, Does.Contain("Active"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// The page shows "only mark" per IP to a host who chose nothing (no file, or a file without the setting), and the first
    /// save keeps that. What the host saved is shown and stays after another field is saved: here, or (without a file of
    /// this page) "block" on the Anti-Cheat page.
    /// </summary>
    /// <param name="savedJson">The saved file of this page, or null for none.</param>
    /// <param name="isBlockOnAntiCheat">Whether the host chose to block on the Anti-Cheat page.</param>
    /// <param name="expected">The expected mode.</param>
    /// <returns>A task.</returns>
    [TestCase(null, false, "log")]
    [TestCase("""{"MaxWindowsPerIp":3,"MaxWindowsPerPc":3}""", false, "log")]
    [TestCase("""{"MaxWindowsPerIp":3,"MaxWindowsPerPc":3,"OverLimitMode":"log"}""", false, "log")]
    [TestCase("""{"MaxWindowsPerIp":3,"MaxWindowsPerPc":3,"OverLimitMode":"block"}""", false, "block")]
    [TestCase(null, true, "block")]
    [TestCase("""{"MaxWindowsPerIp":3,"MaxWin""", true, "block")]
    public async Task LoginLimitsPageShowsAndKeepsTheModePerIpAsync(string? savedJson, bool isBlockOnAntiCheat, string expected)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i224-mode-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var isBlock = expected == "block";
            if (savedJson is not null)
            {
                await File.WriteAllTextAsync(tempFile, savedJson).ConfigureAwait(false);
            }

            var provider = new InMemoryPersistenceContextProvider();
            HNMO.DataModel.Configuration.GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
                var plugin = setup.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
                plugin.TypeId = typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(
                    new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration { Enabled = true, IpLimitLogOnly = !isBlockOnAntiCheat, MaxConnectionsPerIp = 10, ExemptLoopbackFromIpLimit = false });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn>();
            var writes = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Mock.Of<HNMO.Web.Shared.Components.Toast.IToastService>());
            context.Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#login-limits-anticheat-status"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(5));
            Assert.That(page.Find("#login-limits-mode").GetAttribute("value"), Is.EqualTo(expected));

            // Without readable limits of this page, the number and the loopback choice of the Anti-Cheat page are shown and kept too.
            var isFromAntiCheat = LoginLimitsStore.TryLoad(tempFile) is null;
            Assert.That(page.Find("#login-limits-ip").GetAttribute("value"), Is.EqualTo(isFromAntiCheat ? "10" : "3"));
            Assert.That(page.FindAll("#login-limits-warning"), Has.Count.EqualTo(isFromAntiCheat && savedJson is not null ? 1 : 0));

            // The status tells what is in force, not what is chosen in the form.
            page.Find("#login-limits-mode").Change(isBlock ? "log" : "block");
            Assert.That(page.FindAll("#login-limits-only-marks"), Has.Count.EqualTo(isBlock ? 0 : 1));
            page.Find("#login-limits-mode").Change(expected);

            page.Find("#login-limits-ip").Change("5");
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            page.WaitForAssertion(() => Assert.That(page.FindAll("#login-limits-saved"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(5));

            Assert.That(page.Find("#login-limits-mode").GetAttribute("value"), Is.EqualTo(expected));
            var settings = LoginLimitsStore.Load(tempFile);
            Assert.That((settings.MaxWindowsPerIp, settings.OverLimitMode), Is.EqualTo((5, expected)));
            Assert.That(settings.ExemptHostPc, Is.EqualTo(!isFromAntiCheat));
            var (_, _, saved) = await HNMO.Web.AdminPanel.API.PlugInSettings
                .ReadStoredAsync<HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration>(provider, typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn), default)
                .ConfigureAwait(false);
            Assert.That(saved!.IpLimitLogOnly, Is.EqualTo(!isBlock));

            // The status says so too.
            Assert.That(page.FindAll("#login-limits-only-marks"), Has.Count.EqualTo(isBlock ? 0 : 1));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            File.Delete(tempFile);
        }
    }

    /// <summary>
    /// When the Anti-Cheat plugin row does not exist in the season database, saving non-zero limits must NOT show green "Login limits saved."
    /// or call <c>ShowSuccess</c>; it must warn clearly that settings were persisted to <c>login-limits.json</c> only.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LoginLimitsSaveWarnsInsteadOfClaimingSavedWhenAntiCheatRowIsMissingAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i250-missing-row-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            HNMO.DataModel.Configuration.GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn>();
            var writes = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });
            var toasts = new Mock<HNMO.Web.Shared.Components.Toast.IToastService>();

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(toasts.Object);
            context.Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.WaitForElement("#login-limits-ip", TimeSpan.FromSeconds(5));

            page.Find("#login-limits-ip").Change("4");
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(
                () => Assert.That(page.FindAll("#login-limits-warning"), Has.Count.EqualTo(1)),
                TimeSpan.FromSeconds(5));

            Assert.That(page.FindAll("#login-limits-saved"), Is.Empty, "Must not show 'saved' success banner when Anti-Cheat cannot be enabled.");
            Assert.That(page.Find("#login-limits-warning").TextContent, Does.Contain("login-limits.json").And.Contain("Anti-Cheat"));
            toasts.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
            toasts.Verify(t => t.ShowWarning(It.IsAny<string>(), It.IsAny<string?>()), Times.Once);
            Assert.That(LoginLimitsStore.Load(tempFile).MaxWindowsPerIp, Is.EqualTo(4));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// When persistence/plugin write services are unavailable in DI, saving non-zero limits must warn about file-only persistence instead of reporting success.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LoginLimitsSaveWarnsInsteadOfClaimingSavedWhenPluginServicesAreMissingAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i250-no-services-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var toasts = new Mock<HNMO.Web.Shared.Components.Toast.IToastService>();

            using var context = new BunitContext();
            context.Services.AddSingleton(toasts.Object);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.Find("#login-limits-ip").Change("5");
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(
                () => Assert.That(page.FindAll("#login-limits-warning"), Has.Count.EqualTo(1)),
                TimeSpan.FromSeconds(5));
            Assert.That(page.FindAll("#login-limits-saved"), Is.Empty);
            toasts.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
            toasts.Verify(t => t.ShowWarning(It.IsAny<string>(), It.IsAny<string?>()), Times.Once);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// When enabling Anti-Cheat fails during save (for example, plugin not registered in <see cref="HNMO.PlugIns.PlugInManager"/>),
    /// the error must explain that limits were saved to <c>login-limits.json</c> only and must not report success.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LoginLimitsSaveErrorsClearlyWhenAntiCheatActivationFailsAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i250-sync-fail-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            HNMO.DataModel.Configuration.GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
                var plugin = setup.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
                plugin.TypeId = typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn).GUID;
                plugin.IsActive = false;
                plugin.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(
                    new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration { Enabled = false });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            // Empty PlugInManager (null configurations skips assembly discovery): AntiCheatPlugIn cannot be activated.
            var manager = new HNMO.PlugIns.PlugInManager(null, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            var writes = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });
            var toasts = new Mock<HNMO.Web.Shared.Components.Toast.IToastService>();

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(toasts.Object);
            context.Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.WaitForElement("#login-limits-ip", TimeSpan.FromSeconds(5));

            page.Find("#login-limits-ip").Change("4");
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(
                () => Assert.That(page.FindAll("#login-limits-error"), Has.Count.EqualTo(1)),
                TimeSpan.FromSeconds(5));
            Assert.That(page.FindAll("#login-limits-saved"), Is.Empty);
            Assert.That(page.Find("#login-limits-error").TextContent, Does.Contain("login-limits.json").And.Contain("Anti-Cheat"));
            toasts.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
            toasts.Verify(t => t.ShowError(It.IsAny<string>(), It.IsAny<string?>()), Times.Once);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// When the admin explicitly unchecks auto-enable while Anti-Cheat enforcement is OFF and sets non-zero limits,
    /// saving must warn that settings were persisted to <c>login-limits.json</c> only and are not yet enforced.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LoginLimitsSaveWarnsPersistedOnlyWhenAutoEnableUncheckedAndAntiCheatIsOffAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-i250-manual-off-{Guid.NewGuid():N}.json");
        LoginLimits.SettingsPathForTests = () => tempFile;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            HNMO.DataModel.Configuration.GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
                var plugin = setup.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
                plugin.TypeId = typeof(HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn).GUID;
                plugin.IsActive = false;
                plugin.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(
                    new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatConfiguration { Enabled = false });
                config.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
            var manager = new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn>();
            var writes = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });
            var toasts = new Mock<HNMO.Web.Shared.Components.Toast.IToastService>();

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(toasts.Object);
            context.Services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<LoginLimits>();
            page.WaitForElement("#login-limits-ip", TimeSpan.FromSeconds(5));

            page.Find("#login-limits-ip").Change("4");
            page.Find("#login-limits-sync-anticheat").Change(false);
            await page.Find("#login-limits-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForAssertion(
                () => Assert.That(page.FindAll("#login-limits-warning"), Has.Count.EqualTo(1)),
                TimeSpan.FromSeconds(5));
            Assert.That(page.FindAll("#login-limits-saved"), Is.Empty);
            Assert.That(page.Find("#login-limits-warning").TextContent, Does.Contain("login-limits.json").And.Contain("OFF"));
            toasts.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
            toasts.Verify(t => t.ShowWarning(It.IsAny<string>(), It.IsAny<string?>()), Times.Once);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Test]
    public async Task TestToolsCreates20AccountsAnd2GmsRuns50BotsAndDeletesOnlyTestDataAsync()
    {
        var registryFile = Path.Combine(Path.GetTempPath(), $"hnmo-c5-testacc-{Guid.NewGuid():N}.json");
        TestAccountRegistry.RegistryPathForTests = () => registryFile;
        try
        {
            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var gameConfig = new HNMO.DataModel.Configuration.GameConfiguration();
            var persistence = new InMemoryPersistenceContextProvider();
            using (var seedCtx = persistence.CreateNewPlayerContext(gameConfig))
            {
                var real = seedCtx.CreateNew<Account>();
                real.LoginName = "realplayer";
                real.PasswordHash = "hash";
                real.State = AccountState.Normal;
                await seedCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            using var service = new TestToolsService(persistence, gameConfig, registryFile);
            var testAccounts = await service.CreateTestAccountsAsync("qatest", 20, TestAccountPreset.Lv400StarterKit).ConfigureAwait(false);
            var gmAccounts = await service.CreateGmAccountsAsync("qagm", 2, TestGmRights.GameMaster).ConfigureAwait(false);

            Assert.That(testAccounts, Has.Count.EqualTo(20));
            Assert.That(gmAccounts, Has.Count.EqualTo(2));
            Assert.That(testAccounts.All(a => a.Password.Length == 14), Is.True);

            // Hidden from website rankings
            var testAcc = testAccounts[0];
            Assert.That(
                WebsiteDetailsController.IsPublicCandidate(testAcc.CharacterName, testAcc.LoginName, AccountState.Normal, new HashSet<string>(), true),
                Is.False,
                "Test accounts must be hidden from rankings");

            // 50 bots running 10 simulated minutes (600 ticks @ 1/s) with 0 errors
            HNMO.GameLogic.Bots.BotLimit.MaximumForTests = () => 10;
            try
            {
                Assert.Throws<InvalidOperationException>(() => service.StartBots(1, [0], TestBotBehaviour.Wander, startBackgroundTimer: false), "no linked account");
            }
            finally
            {
                HNMO.GameLogic.Bots.BotLimit.MaximumForTests = () => null;
            }

            var started = service.StartBots(50, [0, 3], TestBotBehaviour.Wander, startBackgroundTimer: false);
            Assert.That(started, Is.EqualTo(50));
            service.TickBots(600);
            Assert.That(service.ActiveBotCount, Is.EqualTo(50));
            Assert.That(service.TotalBotTicks, Is.EqualTo(30_000));
            Assert.That(service.BotErrors, Is.EqualTo(0));

            // Delete removes only test data; realplayer remains untouched
            var deleted = await service.DeleteAllTestDataAsync().ConfigureAwait(false);
            Assert.That(deleted, Is.EqualTo(22));
            Assert.That(service.ActiveBotCount, Is.EqualTo(0));

            using var verifyCtx = persistence.CreateNewPlayerContext(gameConfig);
            var remaining = (await verifyCtx.GetAsync<Account>().ConfigureAwait(false)).Select(a => a.LoginName).ToList();
            Assert.That(remaining, Is.EqualTo(new[] { "realplayer" }));
        }
        finally
        {
            TestAccountRegistry.Clear(registryFile);
            TestAccountRegistry.RegistryPathForTests = null;
        }
    }

    /// <summary>With the accounts in a shared database, test accounts are made and deleted there too, and other accounts stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TestAccountsAreInTheSharedAccountListTooAsync()
    {
        var registryFile = Path.Combine(Path.GetTempPath(), $"hnmo-c5-shared-{Guid.NewGuid():N}.json");
        TestAccountRegistry.RegistryPathForTests = () => registryFile;
        try
        {
            AdminPanelEnvironment.AreTestToolsAvailable = true;
            var gameConfig = new HNMO.DataModel.Configuration.GameConfiguration();
            var season = new InMemoryPersistenceContextProvider();
            var accounts = new InMemoryPersistenceContextProvider();
            using (var seed = accounts.CreateNewPlayerContext(gameConfig))
            {
                seed.CreateNew<Account>().LoginName = "qatest1";
                await seed.SaveChangesAsync().ConfigureAwait(false);
            }

            using var service = new TestToolsService(season, gameConfig, registryFile, sharedPersistence: new SharedAccounts(accounts));
            var created = await service.CreateTestAccountsAsync("qatest", 3, TestAccountPreset.Lv1Empty).ConfigureAwait(false);
            created = [.. created, .. await service.CreateGmAccountsAsync("qagm", 1, TestGmRights.GameMaster).ConfigureAwait(false)];

            using (var context = accounts.CreateNewPlayerContext(gameConfig))
            {
                var all = (await context.GetAsync<Account>().ConfigureAwait(false)).ToList();
                Assert.That(all.Select(a => a.LoginName), Is.EquivalentTo(created.Select(a => a.LoginName).Append("qatest1")), "a login of another season is never taken");
                foreach (var account in created)
                {
                    Assert.That(BCrypt.Net.BCrypt.Verify(account.Password, all.Single(a => a.LoginName == account.LoginName).PasswordHash), Is.True);
                }
            }

            Assert.That(await service.DeleteAllTestDataAsync().ConfigureAwait(false), Is.EqualTo(4));
            using var verify = accounts.CreateNewPlayerContext(gameConfig);
            Assert.That((await verify.GetAsync<Account>().ConfigureAwait(false)).Select(a => a.LoginName), Is.EqualTo(new[] { "qatest1" }));
        }
        finally
        {
            TestAccountRegistry.Clear(registryFile);
            TestAccountRegistry.RegistryPathForTests = null;
        }
    }

    [Test]
    public void TestToolsRefusesWhenTestModeIsOff()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        var persistence = new InMemoryPersistenceContextProvider();
        using var service = new TestToolsService(persistence);

        Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateTestAccountsAsync("qatest", 1, TestAccountPreset.Lv1Empty));
        Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateGmAccountsAsync("qagm", 1, TestGmRights.Helper));
        Assert.Throws<InvalidOperationException>(() => service.StartBots(5, [0], TestBotBehaviour.Idle, startBackgroundTimer: false));
        Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteAllTestDataAsync());

        using var context = new BunitContext();
        context.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(persistence);
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");
        var page = context.Render<TestTools>();
        Assert.That(page.FindAll("#test-tools-disabled"), Has.Count.EqualTo(1));
    }

    private sealed class SharedAccounts(InMemoryPersistenceContextProvider inner) : HNMO.Persistence.ISharedPersistenceContextProvider
    {
        public HNMO.Persistence.IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);
    }
}
