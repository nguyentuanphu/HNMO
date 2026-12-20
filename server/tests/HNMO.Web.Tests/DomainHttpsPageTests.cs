// <copyright file="DomainHttpsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Unit and bUnit tests for <see cref="DomainHttpsPage"/>, <see cref="HostOverviewPanel"/> domain banner,
/// HTTPS-aware <see cref="HostAddresses"/>, and <see cref="AdminNavCatalog"/> <c>/domain-https</c> entry.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DomainHttpsPageTests
{
    private CultureInfo _previousCulture = null!;

    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    [Test]
    public void AdminNavCatalog_RegistersDomainHttpsAsShared()
    {
        var entry = AdminNavCatalog.FindByRoute("domain-https");
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.Scope, Is.EqualTo(AdminNavScope.Shared));
        Assert.That(entry.TitleEn, Is.EqualTo("Domain & HTTPS"));
        Assert.That(entry.TitleVi, Is.EqualTo("Tên miền & HTTPS"));
    }

    [Test]
    public void DomainHttpsPage_WriteOnlyToken_Check_And_ConfirmedLinkUpdates()
    {
        var sampleVal = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"a":"1","t":"tok-domain-109"}"""));
        var settings = new HostSettings
        {
            WebPort = 8080,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            PublicDomainUrl = "https://mu.example.com",
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        var fakeSettings = new FakeHostSettingsService(settings);
        var fakeTunnel = new FakeDomainTunnelService
        {
            Status = new DomainTunnelStatusSnapshot(
                Installed: true,
                BinaryPath: "cloudflared.exe",
                BinaryVerified: true,
                BinarySha256: new string('b', 64),
                BinaryVerificationError: null,
                Running: true,
                Mode: "named",
                PublicUrl: "https://mu.example.com",
                Error: null,
                StartedAtUtc: DateTimeOffset.UtcNow,
                HasToken: false,
                PublicDomainUrl: "https://mu.example.com",
                AutoStart: false,
                ExposeAdminOptIn: false,
                ConfiguredBinaryPath: string.Empty,
                ExpectedSha256: string.Empty,
                AutoTunnelAllowed: true,
                BridgeReachable: true,
                RecentLines: []),
            CheckReport = new DomainTunnelCheckReportSnapshot(
                AllPassed: true,
                PublicDomainUrl: "https://mu.example.com",
                CheckedAtUtc: DateTimeOffset.UtcNow,
                Checks:
                [
                    new("tunnel", "Cloudflare Tunnel", "Kết nối Cloudflare Tunnel", "pass", null, "Connected", "Đã kết nối", null, null),
                    new("httpsRoot", "HTTPS Website (/)", "Website HTTPS (/)", "pass", 200, "OK", "OK", null, null),
                    new("seasonsJson", "Realm list (/data/seasons.json)", "Danh sách cụm (/data/seasons.json)", "pass", 200, "200 JSON", "200 JSON", null, null),
                    new("wssRelay", "WebSocket Relay", "Kết nối WebSocket", "pass", 101, "WSS OK", "WSS OK", null, null),
                    new("realm_s6", "Season 6.3 (/)", "Season 6.3 (/)", "pass", 200, "OK", "OK", null, null),
                    new("realm_s9", "Season 9 (/s9/)", "Season 9 (/s9/)", "pass", 200, "OK", "OK", null, null),
                    new("realm_arena", "Arena (/arena/)", "Đấu trường (/arena/)", "pass", 200, "OK", "OK", null, null),
                    new("realm_classic", "Classic 0.97d (/classic/)", "Classic 0.97d (/classic/)", "pass", 200, "OK", "OK", null, null),
                ]),
        };

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton<IHostSettingsService>(fakeSettings);
        bunit.Services.AddSingleton<IDomainTunnelService>(fakeTunnel);
        bunit.Services.AddSingleton<IHttpContextAccessor>(LoopbackAccessor());
        bunit.Services.AddSingleton<IToastService>(new Mock<IToastService>().Object);
        bunit.Services.AddScoped<HNMO.Web.Shared.Services.NavigationHistory>();

        var page = bunit.Render<DomainHttpsPage>();

        // Renders all 5 steps + local origin + TCP notice
        Assert.That(page.FindAll("#step-1-domain, #step-2-cloudflare-clicks, #step-3-token, #step-4-hostname, #step-5-check"), Has.Count.EqualTo(5));
        Assert.That(page.Find("#local-origin-code").TextContent, Is.EqualTo("http://localhost:8080"));
        Assert.That(page.Find("#domain-tcp-ports-notice").TextContent, Does.Contain("44405"));

        // Write-only token save: never rendered back in HTML/value
        page.Find("#inp-tunnel-token").Change(sampleVal);
        page.Find("#btn-save-token").Click();
        Assert.That(fakeTunnel.LastSavedToken, Is.EqualTo(sampleVal));
        Assert.That(page.Find("#token-saved-badge").TextContent, Is.EqualTo("Saved"));
        Assert.That(page.FindAll("#btn-change-token"), Has.Count.EqualTo(1));
        Assert.That(page.Markup, Does.Not.Contain(sampleVal));

        // Run live Check -> renders all checks including all 4 realms
        page.Find("#btn-domain-check").Click();
        Assert.That(page.FindAll("#domain-check-list li"), Has.Count.EqualTo(8));
        Assert.That(page.FindAll("#domain-apply-actions"), Has.Count.EqualTo(1));

        // Confirmed update buttons update settings individually
        page.Find("#btn-apply-browser").Click();
        page.Find("#btn-confirm-apply-browser").Click();
        Assert.That(fakeSettings.Current.OpenBrowserUrl, Is.EqualTo("https://mu.example.com/"));

        page.Find("#inp-confirm-game-ip").Change("203.0.113.50");
        page.Find("#btn-apply-download").Click();
        page.Find("#btn-confirm-apply-download").Click();
        Assert.That(fakeSettings.Current.PublicAddress, Is.EqualTo("mu.example.com"));
        Assert.That(fakeSettings.Current.GameAddress, Is.EqualTo("203.0.113.50"));

        page.Find("#btn-apply-website").Click();
        page.Find("#btn-confirm-apply-website").Click();
        Assert.That(fakeSettings.Current.Brand.WebsiteLink, Is.EqualTo("https://mu.example.com/"));
    }

    [Test]
    public void DomainHttpsPage_RemoteBrowserIsBlockedFromEditing()
    {
        var fakeSettings = new FakeHostSettingsService(new HostSettings());
        var fakeTunnel = new FakeDomainTunnelService();
        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton<IHostSettingsService>(fakeSettings);
        bunit.Services.AddSingleton<IDomainTunnelService>(fakeTunnel);
        bunit.Services.AddSingleton<IHttpContextAccessor>(RemoteAccessor());
        bunit.Services.AddSingleton<IToastService>(new Mock<IToastService>().Object);
        bunit.Services.AddScoped<HNMO.Web.Shared.Services.NavigationHistory>();

        var page = bunit.Render<DomainHttpsPage>();
        Assert.That(page.FindAll("#domain-https-host-only"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#btn-save-token").HasAttribute("disabled"), Is.True);
        Assert.That(page.Find("#btn-tunnel-start").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void HostOverview_FormatsHttpsAddressesAndShowsVietnameseAndEnglishBanner()
    {
        var settings = new HostSettings
        {
            WebPort = 8080,
            AdminPort = 8095,
            PublicAddress = "localhost",
            PublicDomainUrl = "https://mu.example.com",
            CloudflaredExposeAdminOptIn = false,
        };
        var addresses = HostAddresses.From(settings, "/admin-abc/");
        Assert.That(addresses.PlayUrl, Is.EqualTo("https://mu.example.com/"));
        Assert.That(addresses.AdminPathUrl, Is.EqualTo("https://mu.example.com/admin-abc/"));
        Assert.That(addresses.AdminPathIsLocalOnly, Is.False);

        var fakeSettings = new FakeHostSettingsService(settings);
        var fakeTunnel = new FakeDomainTunnelService
        {
            Status = new DomainTunnelStatusSnapshot(
                true, "cloudflared.exe", true, null, null, true, "named", "https://mu.example.com", null, DateTimeOffset.UtcNow,
                true, "https://mu.example.com", true, false, string.Empty, string.Empty, true, true, []),
        };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new System.Net.Http.HttpClient());
        var overviewService = new HostOverviewService(fakeSettings, httpFactory.Object, domainTunnel: fakeTunnel);

        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            _ = setup.CreateNew<GameConfiguration>();
            setup.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        using var bunit = new BunitContext();
        bunit.Services.AddSingleton<IHostSettingsService>(fakeSettings);
        bunit.Services.AddSingleton(overviewService);
        bunit.Services.AddSingleton(serverProvider.Object);
        bunit.Services.AddSingleton<IPersistenceContextProvider>(provider);

        var panel = bunit.Render<HostOverviewPanel>();
        panel.WaitForElement("#host-domain-status-banner", TimeSpan.FromSeconds(10));
        Assert.That(panel.Find("#host-domain-status-banner").TextContent, Does.Contain("Tên miền: đang chạy"));
        Assert.That(panel.Find("#host-play-url").TextContent, Is.EqualTo("https://mu.example.com/"));
        Assert.That(panel.FindAll("#host-admin-tunnel-blocked"), Has.Count.EqualTo(1));
    }

    private static IHttpContextAccessor LoopbackAccessor()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
        ctx.Request.Host = new HostString("127.0.0.1", 8095);
        var mock = new Mock<IHttpContextAccessor>();
        mock.Setup(a => a.HttpContext).Returns(ctx);
        return mock.Object;
    }

    private static IHttpContextAccessor RemoteAccessor()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.20");
        ctx.Request.Host = new HostString("mu.example.com");
        ctx.Request.Headers["CF-Connecting-IP"] = "198.51.100.20";
        var mock = new Mock<IHttpContextAccessor>();
        mock.Setup(a => a.HttpContext).Returns(ctx);
        return mock.Object;
    }

    private sealed class FakeHostSettingsService(HostSettings initial) : IHostSettingsService
    {
        public HostSettings Current { get; private set; } = initial;

        public string SettingsFilePath => Path.Combine(Path.GetTempPath(), "hnmo-fake-settings.json");

        public HostSettings Load() => this.Current;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null)
            => HostSettingsValidator.Validate(settings, checkPortAvailability: false, currentlyBoundPorts, isHubLinked: true);

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.Current = settings;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath)
            => new(10, "Default", "M", "license.hnmo", false);

        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default)
            => Task.FromResult("license.hnmo");
    }

    private sealed class FakeDomainTunnelService : IDomainTunnelService
    {
        public string? LastSavedToken { get; private set; }

        public DomainTunnelStatusSnapshot Status { get; set; } = new(
            false, null, false, null, null, false, "named", null, null, null, false, string.Empty, false, false, string.Empty, string.Empty, true, true, []);

        public DomainTunnelCheckReportSnapshot CheckReport { get; set; } = new(false, null, DateTimeOffset.UtcNow, []);

        public Task<DomainTunnelStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(this.Status);

        public Task<DomainTunnelActionResult> SaveTokenAsync(string token, CancellationToken cancellationToken = default)
        {
            this.LastSavedToken = token;
            this.Status = this.Status with { HasToken = true };
            return Task.FromResult(new DomainTunnelActionResult(true, null, this.Status));
        }

        public Task<DomainTunnelActionResult> ClearTokenAsync(CancellationToken cancellationToken = default)
        {
            this.LastSavedToken = null;
            this.Status = this.Status with { HasToken = false };
            return Task.FromResult(new DomainTunnelActionResult(true, null, this.Status));
        }

        public Task<DomainTunnelActionResult> StartAsync(CancellationToken cancellationToken = default)
        {
            this.Status = this.Status with { Running = true };
            return Task.FromResult(new DomainTunnelActionResult(true, null, this.Status));
        }

        public Task<DomainTunnelActionResult> StopAsync(CancellationToken cancellationToken = default)
        {
            this.Status = this.Status with { Running = false };
            return Task.FromResult(new DomainTunnelActionResult(true, null, this.Status));
        }

        public Task<DomainTunnelCheckReportSnapshot> CheckAsync(string? publicDomainUrl = null, CancellationToken cancellationToken = default)
            => Task.FromResult(this.CheckReport);
    }
}
