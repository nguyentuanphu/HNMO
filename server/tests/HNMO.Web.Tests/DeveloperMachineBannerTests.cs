// <copyright file="DeveloperMachineBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// UI banner and plan-limit indicators for the Hub-signed developer-machine folder-limit exemption.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DeveloperMachineBannerTests
{
    private DirectoryInfo _dir = null!;
    private string? _oldHub;
    private string? _oldState;
    private string _oldMachineId = string.Empty;
    private CultureInfo _oldCulture = null!;
    private Ed25519PrivateKeyParameters _privateKey = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>Prepares an isolated Hub state, Ed25519 test keypair, and clean FolderSeat status.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-folder-banner-");
        this._oldHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._oldState = DeveloperHub.StateFile;
        this._oldMachineId = DeveloperHub.MachineId;
        this._oldCulture = CultureInfo.CurrentUICulture;

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = "devmach00112233";
        FolderSeat.Reset();

        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        this._privateKey = (Ed25519PrivateKeyParameters)pair.Private;
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(pair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(this._publicKeyPem);
    }

    /// <summary>Restores global Hub, FolderSeat, and culture state.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = this._oldMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._oldHub);
        CultureInfo.CurrentUICulture = this._oldCulture;
        CultureInfo.CurrentCulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>Exempt developer machine renders <c>#developer-machine-banner</c> in EN and VI and hides <c>#folder-seat-banner</c>.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedText">Expected localized banner copy.</param>
    [TestCase("en", "Developer machine: no folder limit")]
    [TestCase("vi", "Máy phát triển: không giới hạn thư mục")]
    public void MainLayoutShowsDeveloperMachineBannerWhenExempt(string cultureName, string expectedText)
    {
        var now = DateTime.UtcNow;
        var nowOffset = new DateTimeOffset(now, TimeSpan.Zero);
        this.PersistSignedPolicy("devmach00112233", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));
        FolderSeat.Configure(new FolderSeats(Path.Combine(this._dir.FullName, "seats"), "devmach00112233", "aaaaaaaaaaaaaaaa", "/srv/dev"), null);
        Assert.That(FolderSeat.Evaluate(now).IsBlocked, Is.False);

        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        using var ctx = BuildLayoutContext();
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));

        var banner = cut.Find("#developer-machine-banner");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(banner.TextContent.Trim(), Is.EqualTo(expectedText));
            Assert.That(cut.FindAll("#folder-seat-banner"), Is.Empty);
        });
    }

    /// <summary>Non-exempt, expired, wrong-machine, and env-var-only states never render <c>#developer-machine-banner</c>.</summary>
    [Test]
    public void MainLayoutHidesDeveloperMachineBannerWhenNotExemptOrExpired()
    {
        // Normal machine with no signed policy.
        using (var normalCtx = BuildLayoutContext())
        {
            var cut = normalCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#developer-machine-banner"), Is.Empty);
        }

        // Expired developer-machine policy (>14d).
        var nowOffset = DateTimeOffset.UtcNow;
        this.PersistSignedPolicy("devmach00112233", folderLimitEnforced: false, developerMachine: true, nowOffset.AddDays(-15), nowOffset.AddDays(-1), revision: 2);
        using (var expiredCtx = BuildLayoutContext())
        {
            var cut = expiredCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#developer-machine-banner"), Is.Empty);
        }

        // Valid policy copied from another machine id.
        this.PersistSignedPolicy("other-machine", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 3);
        using (var wrongMachineCtx = BuildLayoutContext())
        {
            var cut = wrongMachineCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#developer-machine-banner"), Is.Empty);
        }

        // Env vars alone never render the banner.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(this._publicKeyPem);
        var oldTestHost = Environment.GetEnvironmentVariable("HNMO_TEST_HOST");
        var oldSkipSeat = Environment.GetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_HOST", "1");
            Environment.SetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT", "1");
            using var envCtx = BuildLayoutContext();
            var cut = envCtx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
            Assert.That(cut.FindAll("#developer-machine-banner"), Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_HOST", oldTestHost);
            Environment.SetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT", oldSkipSeat);
        }
    }

    /// <summary>Server plan page and Host overview panel show the EN/VI developer-machine line when exempt.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedText">Expected localized copy.</param>
    [TestCase("en", "Developer machine: no folder limit")]
    [TestCase("vi", "Máy phát triển: không giới hạn thư mục")]
    public void LicencePageAndHostOverviewShowDeveloperMachineLineWhenExempt(string cultureName, string expectedText)
    {
        var now = DateTime.UtcNow;
        var nowOffset = new DateTimeOffset(now, TimeSpan.Zero);
        this.PersistSignedPolicy("devmach00112233", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:9");
        DeveloperHub.ChangeState(s =>
        {
            s.PackagesJson = """{"packages":[],"providers":{"stripe":false,"payos":false,"bank":false}}""";
            s.PackagesFetchedUtc = now;
        });

        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        var settingsMock = new Mock<IHostSettingsService>();
        var settingsPath = Path.Combine(this._dir.FullName, HostSettingsStore.FileName);
        settingsMock.Setup(s => s.SettingsFilePath).Returns(settingsPath);
        settingsMock.Setup(s => s.Load()).Returns(new HostSettings
        {
            DatabaseHost = "127.0.0.1",
            DatabasePort = 1,
            ConnectServerPort = 1,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });
        settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "Free.", "devmach00112233", "license.hnmo", false));

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settingsMock.Object);
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IServerProvider>(s => s.Servers == new List<IManageableServer>()));
        ctx.Services.AddSingleton(new HostOverviewService(settingsMock.Object, CreateFailingHttpFactory(), () => now));
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var licenceCut = ctx.Render<Licence>();
        Assert.That(licenceCut.Find("#server-plan-developer-machine").TextContent.Trim(), Is.EqualTo(expectedText));

        var overviewCut = ctx.Render<HostOverviewPanel>();
        overviewCut.WaitForAssertion(
            () => Assert.That(overviewCut.Find("#host-folders").TextContent.Trim(), Is.EqualTo(expectedText)),
            TimeSpan.FromSeconds(10));
    }

    /// <summary>Paid-plan Server plan page shows <c>#server-plan-developer-machine</c> in EN and VI when exempt and hides it otherwise.</summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedPlan">Expected plan heading text.</param>
    /// <param name="expectedText">Expected localized developer-machine line.</param>
    [TestCase("en", "Current plan: Paid", "Developer machine: no folder limit")]
    [TestCase("vi", "Gói hiện tại: Trả phí", "Máy phát triển: không giới hạn thư mục")]
    public void PaidPlanLicencePageShowsDeveloperMachineLineOnlyWhenExempt(string cultureName, string expectedPlan, string expectedText)
    {
        var now = DateTime.UtcNow;
        var nowOffset = new DateTimeOffset(now, TimeSpan.Zero);
        this.PersistSignedPolicy("devmach00112233", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:9");
        DeveloperHub.ChangeState(s =>
        {
            s.PackagesJson = """{"packages":[],"providers":{"stripe":false,"payos":false,"bank":false}}""";
            s.PackagesFetchedUtc = now;
        });

        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        var settingsMock = new Mock<IHostSettingsService>();
        settingsMock.Setup(s => s.SettingsFilePath).Returns(Path.Combine(this._dir.FullName, HostSettingsStore.FileName));
        settingsMock.Setup(s => s.Load()).Returns(new HostSettings());
        settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(200, "Licensed.", "devmach00112233", "license.hnmo", true, true, "Friends", new DateOnly(2027, 5, 1), ["s6", "s9"]));

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settingsMock.Object);
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var exemptCut = ctx.Render<Licence>();
        Assert.Multiple(() =>
        {
            Assert.That(exemptCut.Find("#server-plan-name").TextContent.Trim(), Is.EqualTo(expectedPlan));
            Assert.That(exemptCut.Find("#server-plan-developer-machine").TextContent.Trim(), Is.EqualTo(expectedText));
        });

        // Expired policy hides the developer-machine line on the Paid plan view.
        this.PersistSignedPolicy("devmach00112233", folderLimitEnforced: false, developerMachine: true, nowOffset.AddDays(-15), nowOffset.AddDays(-1), revision: 2);
        var expiredCut = ctx.Render<Licence>();
        Assert.Multiple(() =>
        {
            Assert.That(expiredCut.Find("#server-plan-name").TextContent.Trim(), Is.EqualTo(expectedPlan));
            Assert.That(expiredCut.FindAll("#server-plan-developer-machine"), Is.Empty);
        });
    }

    private void PersistSignedPolicy(
        string machineId,
        bool? folderLimitEnforced,
        bool? developerMachine,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        long revision = 1)
    {
        var claims = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = machineId,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = revision,
            ["issuedAt"] = issuedAt.ToString("O"),
            ["expiresAt"] = expiresAt.ToString("O"),
        };
        if (folderLimitEnforced.HasValue)
        {
            claims["folderLimitEnforced"] = folderLimitEnforced.Value;
        }

        if (developerMachine.HasValue)
        {
            claims["developerMachine"] = developerMachine.Value;
        }

        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        byte[] signingInput = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes];
        var signer = new Ed25519Signer();
        signer.Init(true, this._privateKey);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        claims["payload"] = Convert.ToBase64String(payloadBytes);
        claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());

        DeveloperHub.ChangeState(s =>
        {
            s.FeaturePolicy = claims;
            s.FeaturePolicyRevision = revision;
            s.FeaturePolicyIssuedAtUtc = issuedAt.ToString("O");
        });
    }

    private static BunitContext BuildLayoutContext()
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
        ctx.AddAuthorization().SetAuthorized("user").SetPolicies(AdminPolicies.Administrator);
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    private static IHttpClientFactory CreateFailingHttpFactory()
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new ImmediateStatusHandler()));
        return factory.Object;
    }

    private sealed class ImmediateStatusHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}
