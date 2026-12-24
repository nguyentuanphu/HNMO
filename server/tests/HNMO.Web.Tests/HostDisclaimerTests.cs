// <copyright file="HostDisclaimerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Tests the F2 developer disclaimer across the admin footer, guide page, and host setup endpoint.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostDisclaimerTests
{
    /// <summary>Verifies that <see cref="MainLayout"/> renders the localized footer credit and disclaimer in EN and VI.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedCredit">The expected developer credit fragment.</param>
    /// <param name="expectedText">The expected disclaimer fragment.</param>
    [TestCase("en", "Powered by HNMO, developed by HenryN", "HNMO Developments only develops the software; this server is run by its host.")]
    [TestCase("vi", "Vận hành bởi HNMO, phát triển bởi HenryN", "HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.")]
    public void MainLayoutFooterRendersDisclaimer(string cultureName, string expectedCredit, string expectedText)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;

            using var ctx = BuildBunitContext();
            var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#licence-grace-banner"), Is.Empty);
            Assert.That(cut.Find("#admin-footer").TextContent, Does.Contain(expectedText));
            Assert.That(HNMO.Web.AdminPanel.Properties.Resources.PoweredByHnmoDevelopedBy, Is.EqualTo(expectedCredit));
            var credit = cut.Find("#admin-footer #hnmo-dev-credit");
            Assert.That(credit.TextContent, Is.EqualTo(expectedCredit));
            Assert.That(credit.GetAttribute("style"), Does.Contain("visibility:visible").And.Contain("opacity:1"));

            var login = ctx.Render<LoginLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            var loginCredit = login.Find("#hnmo-dev-credit");
            Assert.That(loginCredit.TextContent, Is.EqualTo(expectedCredit));
            Assert.That(loginCredit.GetAttribute("style"), Does.Contain("visibility:visible").And.Contain("opacity:1"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Verifies that <see cref="MainLayout"/> and <see cref="LoginLayout"/> scoped CSS protect <c>#hnmo-dev-credit</c>.</summary>
    [Test]
    public void AdminLayoutsScopedCssProtectDeveloperCredit()
    {
        var dir = AppContext.BaseDirectory;
        var root = dir;
        while (root is not null && !File.Exists(Path.Combine(root, "server", "src", "Web", "AdminPanel", "Components", "Layout", "MainLayout.razor.css")))
        {
            root = Directory.GetParent(root)?.FullName;
        }

        Assert.That(root, Is.Not.Null, "Could not locate AdminPanel layout CSS files.");
        var mainCss = File.ReadAllText(Path.Combine(root!, "server", "src", "Web", "AdminPanel", "Components", "Layout", "MainLayout.razor.css"));
        var loginCss = File.ReadAllText(Path.Combine(root!, "server", "src", "Web", "AdminPanel", "Components", "Layout", "LoginLayout.razor.css"));

        foreach (var css in new[] { mainCss, loginCss })
        {
            Assert.That(css, Does.Contain("#hnmo-dev-credit"));
            Assert.That(css, Does.Contain("!important"));
            Assert.That(css, Does.Contain("opacity: 1 !important"));
            Assert.That(css, Does.Contain("visibility: visible !important"));
        }
    }

    /// <summary>Verifies that <see cref="AdminGuide"/> displays the whole host agreement in EN and VI.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void AdminGuideRendersFullDisclaimer(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;

            using var ctx = BuildBunitContext();
            var cut = ctx.Render<AdminGuide>();
            var agreement = HNMO.Interfaces.HostAgreement.Text(cultureName);
            Assert.That(cut.Find("#admin-host-disclaimer .host-agreement__heading").TextContent, Is.EqualTo(agreement.Heading));
            Assert.That(cut.FindAll("#admin-host-disclaimer li").Select(li => li.TextContent), Is.EqualTo(agreement.Points));
            Assert.That(cut.Find("#admin-host-disclaimer details").HasAttribute("open"), Is.False, "Folded up until the host opens it.");
            Assert.That(cut.FindAll("#admin-host-agreement-accepted"), Is.Empty, "Nothing was accepted yet.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>The guide tells when, by whom and in which version the agreement was accepted.</summary>
    /// <param name="cultureName">The UI culture.</param>
    /// <param name="expectedText">The line.</param>
    [TestCase("en", "Accepted on 2026-12-24 09:30 (UTC")]
    [TestCase("vi", "Đã đồng ý lúc 2026-12-24 09:30 (UTC")]
    public void AdminGuideTellsWhenTheAgreementWasAccepted(string cultureName, string expectedText)
    {
        var previous = CultureInfo.CurrentUICulture;
        var save = Directory.CreateTempSubdirectory("hnmo-agreement-guide-").FullName;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            HNMO.Interfaces.HostAgreementLog.Append(save, HNMO.Interfaces.HostAgreementAcceptance.OfCurrentText("en", HNMO.Interfaces.HostAgreementVia.Offline, "owner", new DateTimeOffset(2026, 12, 24, 9, 30, 0, TimeSpan.Zero)));
            using var ctx = BuildBunitContext(save);
            var line = ctx.Render<AdminGuide>().Find("#admin-host-agreement-accepted").TextContent;
            Assert.That(line, Does.Contain(expectedText).And.Contain("owner").And.Contain(HNMO.Interfaces.HostAgreement.Version));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            Directory.Delete(save, recursive: true);
        }
    }

    /// <summary>Verifies that <c>POST /api/host-setup/first-account</c> refuses creation without disclaimer acceptance.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FirstAccountEndpointRefusesWithoutDisclaimerAcceptanceAsync()
    {
        var previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var httpContext = new DefaultHttpContext
            {
                RequestServices = services.BuildServiceProvider(),
            };
            httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpContext.Request.Host = new HostString("127.0.0.1:8095");
            httpContext.Response.Body = new MemoryStream();

            var result = await HostSetupEndpoints.HandleFirstAccountAsync(
                httpContext,
                new HostSetupEndpoints.FirstAccountRequest("admin", "host@example.com", "very-strong-host-pass", "very-strong-host-pass", DisclaimerAccepted: false),
                null!);
            await result.ExecuteAsync(httpContext);

            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            httpContext.Response.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(httpContext.Response.Body);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("DisclaimerRequired"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, previousToken);
        }
    }

    /// <summary>Verifies that <c>POST /api/host-setup/first-account</c> rejects invalid optional <c>GameAddress</c> inputs.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FirstAccountEndpointRejectsInvalidGameAddressAsync()
    {
        var previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var httpContext = new DefaultHttpContext
            {
                RequestServices = services.BuildServiceProvider(),
            };
            httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpContext.Request.Host = new HostString("127.0.0.1:8095");
            httpContext.Response.Body = new MemoryStream();

            var result = await HostSetupEndpoints.HandleFirstAccountAsync(
                httpContext,
                new HostSetupEndpoints.FirstAccountRequest(
                    "admin",
                    "host@example.com",
                    "very-strong-host-pass",
                    "very-strong-host-pass",
                    DisclaimerAccepted: true,
                    DisclaimerVersion: HNMO.Interfaces.HostAgreement.Version,
                    Language: "en",
                    GameAddress: "http://evil.example"),
                null!);
            await result.ExecuteAsync(httpContext);

            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            httpContext.Response.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(httpContext.Response.Body);
            Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("InvalidGameAddress"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, previousToken);
        }
    }

    private static BunitContext BuildBunitContext(string? saveFolder = null)
    {
        var ctx = new BunitContext();
        if (saveFolder is not null)
        {
            var settings = new HNMO.Interfaces.HostSettings { TimeZoneId = "Etc/UTC" };
            ctx.Services.AddSingleton(Mock.Of<IHostSettingsService>(s =>
                s.SettingsFilePath == Path.Combine(saveFolder, HNMO.Interfaces.HostSettingsStore.FileName) && s.Load() == settings));
            ctx.Services.AddSingleton<HostAgreementService>();
        }

        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        var persistence = new InMemoryPersistenceContextProvider();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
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

        var authState = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "test"))));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(p => p.GetAuthenticationStateAsync()).Returns(authState);
        var authService = new Mock<IAuthorizationService>();
        authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>())).ReturnsAsync(AuthorizationResult.Success());
        ctx.Services.AddSingleton(authProvider.Object);
        ctx.Services.AddSingleton(authService.Object);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, authService.Object));
        ctx.Services.AddAuthorization();
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }
}
