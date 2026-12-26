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
using HNMO.Integrity;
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
        Assert.That(entry.TitleEn, Is.EqualTo("Domain & connection"));
        Assert.That(entry.TitleVi, Is.EqualTo("Tên miền & kết nối"));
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
            CheckReport = new DomainTunnelCheckReportSnapshot(true, "https://mu.example.com", DateTimeOffset.UtcNow, []),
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
        bunit.Services.AddSingleton<IDomainTunnelService>(fakeTunnel);
        bunit.Services.AddSingleton(overviewService);
        bunit.Services.AddSingleton(serverProvider.Object);
        bunit.Services.AddSingleton<IPersistenceContextProvider>(provider);

        var panel = bunit.Render<HostOverviewPanel>();
        panel.WaitForElement("#host-domain-status-banner", TimeSpan.FromSeconds(10));
        Assert.That(panel.Find("#host-domain-status-banner").TextContent, Does.Contain("Tên miền: đang chạy"));
        Assert.That(panel.Find("#host-play-url").TextContent, Is.EqualTo("https://mu.example.com/"));
        Assert.That(panel.FindAll("#host-admin-tunnel-blocked"), Has.Count.EqualTo(1));

        panel.Find("#btn-host-domain-check").Click();
        panel.WaitForElement("#host-domain-check-summary", TimeSpan.FromSeconds(5));
        Assert.That(panel.Find("#host-domain-check-summary").TextContent, Does.Contain("đạt"));
    }

    [Test]
    public void AdminNavCatalog_DomainAndConnection_PlacementAndKeywords()
    {
        var profile = AdminNavCatalog.Groups.Single(g => g.Id == "profile").Entries.ToList();
        var seasonsIdx = profile.FindIndex(e => e.Route == "seasons");
        var domainIdx = profile.FindIndex(e => e.Route == "domain-https");
        Assert.That(domainIdx, Is.EqualTo(seasonsIdx + 1), "domain-https sits directly after seasons");

        var entry = profile[domainIdx];
        Assert.That(entry.TitleEn, Is.EqualTo("Domain & connection"));
        Assert.That(entry.TitleVi, Is.EqualTo("Tên miền & kết nối"));
        foreach (var kw in new[] { "tên miền", "domain", "cloudflare", "https", "cổng", "port", "upnp" })
        {
            Assert.That((entry.SearchKeywords ?? string.Empty).ToLowerInvariant(), Does.Contain(kw));
        }
    }

    [Test]
    public async Task DomainHttpsPage_R2_InternetCheck_Upnp_And_404Fallback_WorkAsync()
    {
        var settings = new HostSettings
        {
            WebPort = 8080,
            ConnectServerPort = 44406,
            PublicDomainUrl = "https://mu.example.com",
            R2Enabled = true,
            R2AccountId = "acct1234",
            R2BucketName = "hnmo-assets",
            R2AccessKeyId = "akid1234",
            R2PublicBaseUrl = "https://assets.example.com",
        };
        var fakeSettings = new FakeHostSettingsService(settings);
        var fakeTunnel = new FakeDomainTunnelService
        {
            InternetReport = new InternetReachabilityReportSnapshot(
                AllPassed: true,
                HubReachable: true,
                ObservedIp: "198.51.100.44",
                PublicDomainUrl: "https://mu.example.com",
                CheckedAtUtc: DateTimeOffset.UtcNow,
                SummaryEn: "All 2/2 Internet checks passed.",
                SummaryVi: "Cả 2/2 kiểm tra từ Internet đạt.",
                Checks:
                [
                    new("httpsRoot", "HTTPS Website", "Website HTTPS", "pass", null, "200 OK", "200 OK", null, null),
                    new("s6_connect", "Season 6.3 Connect", "Kết nối Season 6.3", "pass", 44406, "Open", "Đang mở", null, null),
                ]),
        };

        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "test-host-token");
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "8080");
        try
        {
            var upnpMissing = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
            var notFoundRes = await upnpMissing.GetStatusAsync().ConfigureAwait(false);
            Assert.That(notFoundRes.Ok, Is.False);
            Assert.That(notFoundRes.NotAvailable, Is.True);
            Assert.That(notFoundRes.StatusCode, Is.EqualTo(404));

            string? postedApplyJson = null;
            var statusGetCount = 0;
            var refreshPostCount = 0;
            var upnpLive = new UpnpRouterService(() => new StubMessageHandler(req =>
            {
                if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/control/upnp/status")
                {
                    statusGetCount++;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"enabled":false,"state":"Disabled","activeProtocol":"None","gatewayAddress":"192.0.2.1","externalIpAddress":null,"isCgnatOrDoubleNat":false,"lastSyncUtc":"2026-12-20T12:00:00Z","errorCode":null,"messageEn":"UPnP disabled.","messageVi":"UPnP đang tắt.","mappings":[]}""", Encoding.UTF8, "application/json"),
                    };
                }

                if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/control/upnp/apply")
                {
                    postedApplyJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"enabled":true,"state":"Partial","activeProtocol":"UpnpIgdV2","gatewayAddress":"192.0.2.1","externalIpAddress":"198.51.100.44","isCgnatOrDoubleNat":true,"lastSyncUtc":"2026-12-20T12:01:00Z","errorCode":null,"messageEn":"Some mappings failed.","messageVi":"Một số cổng mở thất bại.","mappings":[{"internalPort":44406,"externalPort":44406,"protocol":"TCP","role":"connect","realmKey":"s6","mapped":true,"leaseDurationSeconds":3600,"expiresAtUtc":"2026-12-20T13:01:00Z","errorCode":null,"errorDetail":null},{"internalPort":45901,"externalPort":45901,"protocol":"TCP","role":"game","realmKey":"s6","mapped":false,"leaseDurationSeconds":3600,"expiresAtUtc":null,"errorCode":"conflict","errorDetail":"Port in use"},{"internalPort":45980,"externalPort":45980,"protocol":"TCP","role":"chat","realmKey":"s6","mapped":false,"leaseDurationSeconds":3600,"expiresAtUtc":null,"errorCode":null,"errorDetail":null}]}""", Encoding.UTF8, "application/json"),
                    };
                }

                if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/control/upnp/refresh")
                {
                    refreshPostCount++;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"enabled":true,"state":2,"activeProtocol":2,"gatewayAddress":"192.0.2.1","externalIpAddress":"198.51.100.44","isCgnatOrDoubleNat":false,"lastSyncUtc":"2026-12-20T12:02:00Z","errorCode":null,"messageEn":"Refreshed.","messageVi":"Đã làm mới.","mappings":[{"internalPort":44406,"externalPort":44406,"protocol":"TCP","role":"connect","realmKey":"s6","mapped":true,"leaseDurationSeconds":3600,"expiresAtUtc":"2026-12-20T13:02:00Z","errorCode":null,"errorDetail":null}]}""", Encoding.UTF8, "application/json"),
                    };
                }

                throw new InvalidOperationException($"Unexpected UPnP request: {req.Method} {req.RequestUri}");
            }));

            using var bunit = new BunitContext();
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.Services.AddSingleton<IHostSettingsService>(fakeSettings);
            bunit.Services.AddSingleton<IDomainTunnelService>(fakeTunnel);
            bunit.Services.AddSingleton<IUpnpRouterService>(upnpLive);
            bunit.Services.AddSingleton<IHttpContextAccessor>(LoopbackAccessor());
            bunit.Services.AddSingleton<IToastService>(new Mock<IToastService>().Object);
            bunit.Services.AddScoped<HNMO.Web.Shared.Services.NavigationHistory>();

            var page = bunit.Render<DomainHttpsPage>();
            var markup = page.Markup;
            Assert.That(statusGetCount, Is.EqualTo(1));
            Assert.That(refreshPostCount, Is.EqualTo(0));
            Assert.That(markup.IndexOf("id=\"section-connect-domain\"", StringComparison.Ordinal),
                Is.LessThan(markup.IndexOf("id=\"section-check-internet\"", StringComparison.Ordinal)));
            Assert.That(markup.IndexOf("id=\"section-check-internet\"", StringComparison.Ordinal),
                Is.LessThan(markup.IndexOf("id=\"section-upnp-ports\"", StringComparison.Ordinal)));
            Assert.That(page.Find("#domain-upnp-section").HasAttribute("open"), Is.False);
            Assert.That(page.Find("#domain-upnp-warning").TextContent, Does.Contain("DDoS"));

            // Updated port documentation (no stale legacy 55901/55980)
            var manualText = page.Find("#domain-upnp-manual").TextContent;
            var tcpNoticeText = page.Find("#domain-tcp-ports-notice").TextContent;
            Assert.That(manualText, Does.Contain("45901–45906").And.Contain("45980").And.Contain("+100/+200/+300"));
            Assert.That(manualText, Does.Not.Contain("55901").And.Not.Contain("55980"));
            Assert.That(tcpNoticeText, Does.Contain("45901–45906").And.Contain("45980").And.Contain("+100/+200/+300"));
            Assert.That(tcpNoticeText, Does.Not.Contain("55901").And.Not.Contain("55980"));

            // Write-only R2 value never appears in markup
            var r2Input = "r2-test-" + Guid.NewGuid().ToString("N");
            page.Find("#inp-r2-secret").Change(r2Input);
            page.Find("#btn-save-r2-secret").Click();
            Assert.That(fakeTunnel.LastSavedR2Secret, Is.EqualTo(r2Input));
            Assert.That(page.Markup, Does.Not.Contain(r2Input));
            Assert.That(page.Find("#r2-secret-badge").TextContent, Is.EqualTo("Secret saved"));

            // Internet check renders observed IP + items
            page.Find("#btn-internet-check").Click();
            Assert.That(page.Find("#internet-observed-ip").TextContent, Is.EqualTo("198.51.100.44"));
            Assert.That(page.FindAll("#internet-check-list li"), Has.Count.EqualTo(2));

            // UPnP Apply blocked while IP exposure not acknowledged, succeeds after checkbox and includes leaseDurationSeconds
            page.Find("#chk-upnp-web").Change(false);
            page.Find("#chk-upnp-game").Change(true);
            page.Find("#chk-upnp-enabled").Change(true);
            Assert.That(page.Find("#btn-upnp-apply").HasAttribute("disabled"), Is.True);
            page.Find("#chk-upnp-ack").Change(true);
            page.Find("#btn-upnp-apply").Click();
            Assert.That(postedApplyJson, Does.Contain("\"acknowledgeIpExposure\":true"));
            Assert.That(postedApplyJson, Does.Contain("\"includeWebPort\":false"));
            Assert.That(postedApplyJson, Does.Contain("\"leaseDurationSeconds\":3600"));
            Assert.That(page.Find("#domain-upnp-state-badge").TextContent, Is.EqualTo("Partial"));
            Assert.That(page.Find("#domain-upnp-protocol-badge").TextContent, Is.EqualTo("UpnpIgdV2"));
            Assert.That(page.FindAll("#domain-upnp-cgnat-badge"), Has.Count.EqualTo(1));
            var rows = page.FindAll("#domain-upnp-table tbody tr");
            Assert.That(rows, Has.Count.EqualTo(3));
            Assert.That(rows[0].TextContent, Does.Contain("Mapped").And.Contain("connect"));
            Assert.That(rows[1].TextContent, Does.Contain("Error").And.Contain("Port in use"));
            Assert.That(rows[2].TextContent, Does.Contain("Pending"));

            // Refresh button calls POST /api/control/upnp/refresh (not GET /status) and preserves local UI checkboxes
            page.Find("#btn-upnp-refresh").Click();
            Assert.That(statusGetCount, Is.EqualTo(1));
            Assert.That(refreshPostCount, Is.EqualTo(1));
            Assert.That(page.Find("#domain-upnp-state-badge").TextContent, Is.EqualTo("Active"));
            Assert.That(page.Find("#chk-upnp-web").HasAttribute("checked"), Is.False);
            Assert.That(page.Find("#chk-upnp-game").HasAttribute("checked"), Is.True);
            Assert.That(page.Find("#chk-upnp-ack").HasAttribute("checked"), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", null);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        }
    }

    [Test]
    public async Task UpnpRouterService_ParsesC2Contract_StringAndIntEnums_PortsArray_Refresh_And_404Async()
    {
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "test-host-token");
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "8080");
        try
        {
            // 1) GET /api/control/upnp/status with string enums
            var stringStatusSvc = new UpnpRouterService(() => new StubMessageHandler(req =>
            {
                Assert.That(req.Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/control/upnp/status"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {
                          "enabled": true,
                          "state": "Active",
                          "activeProtocol": "UpnpIgdV1",
                          "gatewayAddress": "192.0.2.1",
                          "externalIpAddress": "198.51.100.10",
                          "isCgnatOrDoubleNat": true,
                          "lastSyncUtc": "2026-12-20T10:15:30Z",
                          "errorCode": null,
                          "messageEn": "All ports mapped.",
                          "messageVi": "Đã mở tất cả cổng.",
                          "mappings": [
                            {
                              "internalPort": 8080,
                              "externalPort": 8080,
                              "protocol": "TCP",
                              "role": "web",
                              "realmKey": "shared",
                              "mapped": true,
                              "leaseDurationSeconds": 3600,
                              "expiresAtUtc": "2026-12-20T11:15:30Z",
                              "errorCode": null,
                              "errorDetail": null
                            }
                          ]
                        }
                        """, Encoding.UTF8, "application/json"),
                };
            }));
            var strRes = await stringStatusSvc.GetStatusAsync().ConfigureAwait(false);
            Assert.That(strRes.Ok, Is.True);
            Assert.That(strRes.Status, Is.Not.Null);
            Assert.That(strRes.Status!.Enabled, Is.True);
            Assert.That(strRes.Status.State, Is.EqualTo("Active"));
            Assert.That(strRes.Status.ActiveProtocol, Is.EqualTo("UpnpIgdV1"));
            Assert.That(strRes.Status.GatewayAddress, Is.EqualTo("192.0.2.1"));
            Assert.That(strRes.Status.ExternalIpAddress, Is.EqualTo("198.51.100.10"));
            Assert.That(strRes.Status.IsCgnatOrDoubleNat, Is.True);
            Assert.That(strRes.Status.MessageEn, Is.EqualTo("All ports mapped."));
            Assert.That(strRes.Status.MessageVi, Is.EqualTo("Đã mở tất cả cổng."));
            Assert.That(strRes.Status.Mappings, Has.Count.EqualTo(1));
            Assert.That(strRes.Status.Mappings[0].RealmKey, Is.EqualTo("shared"));
            Assert.That(strRes.Status.Mappings[0].Role, Is.EqualTo("web"));
            Assert.That(strRes.Status.Mappings[0].Mapped, Is.True);
            Assert.That(strRes.Status.Mappings[0].LeaseDurationSeconds, Is.EqualTo(3600));

            // 2) Int enum values across states and protocols
            foreach (var (stateInt, expectedState, protoInt, expectedProto) in new[]
            {
                (0, "Disabled", 0, "None"),
                (1, "Discovering", 1, "UpnpIgdV1"),
                (2, "Active", 2, "UpnpIgdV2"),
                (3, "Partial", 3, "NatPmp"),
                (4, "Unavailable", 4, "Pcp"),
                (5, "Error", 0, "None"),
            })
            {
                var intSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"enabled":{{(stateInt is 2 or 3 ? "true" : "false")}},"state":{{stateInt}},"activeProtocol":{{protoInt}},"mappings":[]}""", Encoding.UTF8, "application/json"),
                }));
                var intRes = await intSvc.GetStatusAsync().ConfigureAwait(false);
                Assert.That(intRes.Ok, Is.True);
                Assert.That(intRes.Status!.State, Is.EqualTo(expectedState));
                Assert.That(intRes.Status.ActiveProtocol, Is.EqualTo(expectedProto));
            }

            // 3) GET /api/control/upnp/ports returning a JSON array (both populated and empty)
            var portsSvc = new UpnpRouterService(() => new StubMessageHandler(req =>
            {
                Assert.That(req.Method, Is.EqualTo(HttpMethod.Get));
                Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/control/upnp/ports"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""[{"internalPort":44406,"externalPort":44406,"protocol":"TCP","role":"connect","realmKey":"s6","leaseDurationSeconds":3600},{"internalPort":45901,"externalPort":45901,"protocol":"TCP","role":"game","realmKey":"s6","leaseDurationSeconds":3600}]""", Encoding.UTF8, "application/json"),
                };
            }));
            var portsRes = await portsSvc.GetPortsAsync().ConfigureAwait(false);
            Assert.That(portsRes.Ok, Is.True);
            Assert.That(portsRes.Status, Is.Not.Null);
            Assert.That(portsRes.Status!.Mappings, Has.Count.EqualTo(2));
            Assert.That(portsRes.Status.Mappings[0].InternalPort, Is.EqualTo(44406));
            Assert.That(portsRes.Status.Mappings[1].Role, Is.EqualTo("game"));

            var emptyPortsSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            }));
            var emptyPortsRes = await emptyPortsSvc.GetPortsAsync().ConfigureAwait(false);
            Assert.That(emptyPortsRes.Ok, Is.True);
            Assert.That(emptyPortsRes.Status!.Mappings, Is.Empty);

            // 4) POST /api/control/upnp/refresh
            var refreshSvc = new UpnpRouterService(() => new StubMessageHandler(req =>
            {
                Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/control/upnp/refresh"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"enabled":true,"state":"Active","activeProtocol":"Pcp","gatewayAddress":"192.0.2.1","externalIpAddress":"198.51.100.11","isCgnatOrDoubleNat":false,"mappings":[]}""", Encoding.UTF8, "application/json"),
                };
            }));
            var refreshRes = await refreshSvc.RefreshAsync().ConfigureAwait(false);
            Assert.That(refreshRes.Ok, Is.True);
            Assert.That(refreshRes.Status!.ActiveProtocol, Is.EqualTo("Pcp"));

            // 5) 404 graceful fallback + empty body + non-object JSON error / primitive body
            var notFoundPortsSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
            var nfRes = await notFoundPortsSvc.GetPortsAsync().ConfigureAwait(false);
            Assert.That(nfRes.Ok, Is.False);
            Assert.That(nfRes.NotAvailable, Is.True);
            Assert.That(nfRes.StatusCode, Is.EqualTo(404));

            var emptyOkSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Empty) }));
            var emptyOkRes = await emptyOkSvc.GetPortsAsync().ConfigureAwait(false);
            Assert.That(emptyOkRes.Ok, Is.True);
            Assert.That(emptyOkRes.Status, Is.Null);

            var badPrimitiveSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("\"unexpected\"", Encoding.UTF8, "application/json") }));
            var badPrimRes = await badPrimitiveSvc.GetStatusAsync().ConfigureAwait(false);
            Assert.That(badPrimRes.Ok, Is.False);
            Assert.That(badPrimRes.NotAvailable, Is.False);

            var errArraySvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""["err"]""", Encoding.UTF8, "application/json") }));
            var errArrRes = await errArraySvc.ApplyAsync(new UpnpRouterApplyOptions(true, true, true, true)).ConfigureAwait(false);
            Assert.That(errArrRes.Ok, Is.False);
            Assert.That(errArrRes.StatusCode, Is.EqualTo(400));

            var errLocalizedSvc = new UpnpRouterService(() => new StubMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"errorCode":"ack_required","messageEn":"Acknowledge IP exposure first.","messageVi":"Hãy xác nhận lộ IP trước."}""", Encoding.UTF8, "application/json") }));
            var errLocRes = await errLocalizedSvc.ApplyAsync(new UpnpRouterApplyOptions(true, true, true, false)).ConfigureAwait(false);
            Assert.That(errLocRes.Ok, Is.False);
            Assert.That(errLocRes.Error, Is.EqualTo("Acknowledge IP exposure first."));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", null);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        }
    }

    private sealed class StubMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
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

        public int SaveCount { get; private set; }

        public string SettingsFilePath => Path.Combine(Path.GetTempPath(), "hnmo-fake-settings.json");

        public HostSettings Load() => this.Current;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null)
            => HostSettingsValidator.Validate(settings, checkPortAvailability: false, currentlyBoundPorts, isHubLinked: true);

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.SaveCount++;
            this.Current = settings;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath)
            => new(10, "Default", "M", "license.hnmo", false);

        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    [Test]
    public void DomainHttpsPage_ShowsLockOnOwnDomainSectionWhenHostRulesDisallowOwnDomain()
    {
        var settings = new HostSettings
        {
            WebPort = 8080,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            PublicDomainUrl = "https://mu.example.com",
        };
        var fakeSettings = new FakeHostSettingsService(settings);
        var fakeTunnel = new FakeDomainTunnelService
        {
            InternetReport = new InternetReachabilityReportSnapshot(
                AllPassed: true,
                HubReachable: true,
                ObservedIp: "198.51.100.44",
                PublicDomainUrl: null,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                SummaryEn: "All checks passed.",
                SummaryVi: "Kiểm tra đạt.",
                Checks: []),
        };
        var upnpApplied = false;
        var fakeUpnp = new UpnpRouterService(() => new StubMessageHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/control/upnp/status")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"enabled":false,"state":"Disabled","activeProtocol":"None","mappings":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/control/upnp/apply")
            {
                upnpApplied = true;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"enabled":true,"state":"Active","activeProtocol":"UpnpIgdV2","mappings":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            throw new InvalidOperationException($"Unexpected UPnP request: {req.Method} {req.RequestUri}");
        }));

        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "test-host-token");
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "8080");
        var prevCulture = CultureInfo.CurrentUICulture;
        try
        {
            HostFeatureSource.Use(now => new HostFeatureRules(isLinked: false, noticeEndsUtc: now.AddDays(-1), now));
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var bunitVi = new BunitContext();
            bunitVi.Services.AddSingleton<IHostSettingsService>(fakeSettings);
            bunitVi.Services.AddSingleton<IDomainTunnelService>(fakeTunnel);
            bunitVi.Services.AddSingleton<IUpnpRouterService>(fakeUpnp);
            bunitVi.Services.AddSingleton(LoopbackAccessor());
            bunitVi.Services.AddSingleton(Mock.Of<IToastService>());
            bunitVi.Services.AddScoped<HNMO.Web.Shared.Services.NavigationHistory>();
            bunitVi.JSInterop.Mode = JSRuntimeMode.Loose;

            var unlinkedCut = bunitVi.Render<DomainHttpsPage>();
            var lockBanner = unlinkedCut.Find("#domain-own-domain-lock");
            Assert.Multiple(() =>
            {
                Assert.That(lockBanner.TextContent, Does.Contain("Đăng nhập Google để dùng trang này"));
                Assert.That(unlinkedCut.Find("#inp-public-domain").GetAttribute("value"), Is.EqualTo("https://mu.example.com"));
                Assert.That(unlinkedCut.Find("#inp-public-domain").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-save-domain-settings").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-save-step1").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-save-token").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-domain-check").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-save-r2").HasAttribute("disabled"), Is.True);
                Assert.That(unlinkedCut.Find("#btn-save-r2-secret").HasAttribute("disabled"), Is.True);
            });

            // Saving own-domain settings stays refused while Section 2 (Internet check) and Section 3 (UPnP) keep working.
            unlinkedCut.Find("#btn-save-domain-settings").Click();
            unlinkedCut.Find("#btn-internet-check").Click();
            unlinkedCut.Find("#chk-upnp-enabled").Change(true);
            unlinkedCut.Find("#chk-upnp-ack").Change(true);
            unlinkedCut.Find("#btn-upnp-apply").Click();
            Assert.Multiple(() =>
            {
                Assert.That(fakeSettings.SaveCount, Is.EqualTo(0));
                Assert.That(unlinkedCut.Find("#internet-observed-ip").TextContent, Is.EqualTo("198.51.100.44"));
                Assert.That(upnpApplied, Is.True);
                Assert.That(unlinkedCut.Find("#domain-upnp-state-badge").TextContent, Is.EqualTo("Đang hoạt động"));
            });

            var switchesOff = new HostFeatureSwitches(
                new Dictionary<string, bool>(StringComparer.Ordinal) { [HostFeatureKeys.OwnDomain] = false });
            HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: DateTimeOffset.MaxValue, now, hostSwitches: switchesOff));
            var linkedOffCut = bunitVi.Render<DomainHttpsPage>();
            Assert.That(linkedOffCut.Find("#domain-own-domain-lock").TextContent, Does.Contain("Chức năng này đang tắt cho server của bạn"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var linkedOffEnCut = bunitVi.Render<DomainHttpsPage>();
            Assert.That(linkedOffEnCut.Find("#domain-own-domain-lock").TextContent, Does.Contain("This function is off for your server"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            HostFeatureSource.Use(null);
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", null);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        }
    }

    private sealed class FakeDomainTunnelService : IDomainTunnelService
    {
        public string? LastSavedToken { get; private set; }

        public string? LastSavedR2Secret { get; private set; }

        public bool HasR2Secret { get; set; }

        public DomainTunnelStatusSnapshot Status { get; set; } = new(
            false, null, false, null, null, false, "named", null, null, null, false, string.Empty, false, false, string.Empty, string.Empty, true, true, []);

        public DomainTunnelCheckReportSnapshot CheckReport { get; set; } = new(false, null, DateTimeOffset.UtcNow, []);

        public InternetReachabilityReportSnapshot InternetReport { get; set; } = new(false, false, null, null, DateTimeOffset.UtcNow, string.Empty, string.Empty, []);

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

        public Task<R2StatusSnapshot> GetR2StatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new R2StatusSnapshot(true, "acct1234", "hnmo-assets", "https://acct1234.r2.cloudflarestorage.com", "akid1234", "https://assets.example.com", this.HasR2Secret, true));

        public Task<R2ActionResult> SaveR2SecretAsync(string secretAccessKey, CancellationToken cancellationToken = default)
        {
            this.LastSavedR2Secret = secretAccessKey;
            this.HasR2Secret = true;
            return Task.FromResult(new R2ActionResult(true, false, 0, 0, 0, null, "R2 secret saved."));
        }

        public Task<R2ActionResult> ClearR2SecretAsync(CancellationToken cancellationToken = default)
        {
            this.LastSavedR2Secret = null;
            this.HasR2Secret = false;
            return Task.FromResult(new R2ActionResult(true, false, 0, 0, 0, null, "R2 secret cleared."));
        }

        public Task<InternetReachabilityReportSnapshot> CheckInternetAsync(
            string? publicDomainUrl = null,
            string? publicAddress = null,
            string? gameAddress = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(this.InternetReport);
    }
}
