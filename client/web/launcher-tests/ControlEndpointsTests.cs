// <copyright file="ControlEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// R2 tests for <c>/control</c> routing plus i251 <c>/api/control/setup</c> GameAddress validation
/// and <c>ResolveInternetPlayUrl</c> resolution.
/// </summary>
[TestFixture]
public class ControlEndpointsTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Test]
    public async Task FirstRunServesControlSetupPageAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: false,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(true));

        Assert.That(decision.RedirectUrl, Is.Null);
        Assert.That(decision.HtmlFile, Is.EqualTo("control.html"));
    }

    [Test]
    public async Task RedirectsToAdminServerControlWhenHostAccountExistsAndAdminIsUpAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: true,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(true));

        Assert.That(decision.RedirectUrl, Is.EqualTo("http://127.0.0.1:8095/server-control"));
        Assert.That(decision.HtmlFile, Is.Null);
    }

    [Test]
    public async Task ServesRescuePageWhenHostAccountExistsAndAdminIsDownAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: true,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(false));

        Assert.That(decision.RedirectUrl, Is.Null);
        Assert.That(decision.HtmlFile, Is.EqualTo("control-recovery.html"));
    }

    [Test]
    public void ResolveInternetPlayUrl_NeverReturnsPlaceholderPublicUrl()
    {
        var emptySnapshots = Array.Empty<JsonElement>();
        var pubSettings = new HostSettings { GameAddress = "public", PublicAddress = "localhost" };
        Assert.That(ControlEndpoints.ResolveInternetPlayUrl(pubSettings, 8080, emptySnapshots), Is.Null);

        var pubDomain = new HostSettings { GameAddress = "public", PublicAddress = "play.example.com" };
        Assert.That(
            ControlEndpoints.ResolveInternetPlayUrl(pubDomain, 8080, emptySnapshots, "https://play.example.com/"),
            Is.EqualTo("https://play.example.com:8080/"));

        using var snapDoc = JsonDocument.Parse("""{"endpoints":[{"role":"GameServer","advertisedHost":"198.51.100.77"}]}""");
        Assert.That(
            ControlEndpoints.ResolveInternetPlayUrl(pubSettings, 8080, [snapDoc.RootElement]),
            Is.EqualTo("http://198.51.100.77:8080/"));

        var explicitGameAddr = new HostSettings { GameAddress = "203.0.113.5", PublicAddress = "localhost" };
        Assert.That(
            ControlEndpoints.ResolveInternetPlayUrl(explicitGameAddr, 8080, emptySnapshots),
            Is.EqualTo("http://203.0.113.5:8080/"));
    }

    [Test]
    public async Task ControlSetupEndpointValidatesAndPersistsGameAddressAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-setup-api-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var api = new HttpClient { BaseAddress = new Uri(baseUrl) };

            using var badAddrReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/setup");
            badAddrReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
            badAddrReq.Content = JsonContent.Create(new ControlSetupRequest(null, "Test", "localhost", 18080, 18095, 44406, 55432, "en", "http://bad.url", 300));
            using var badAddrResp = await api.SendAsync(badAddrReq);
            Assert.That(badAddrResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            using var badRefreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/setup");
            badRefreshReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
            badRefreshReq.Content = JsonContent.Create(new ControlSetupRequest(null, "Test", "localhost", 18080, 18095, 44406, 55432, "en", "public", 10));
            using var badRefreshResp = await api.SendAsync(badRefreshReq);
            Assert.That(badRefreshResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            using var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/setup");
            okReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
            okReq.Content = JsonContent.Create(new ControlSetupRequest(null, "Test", "203.0.113.10", 18080, 18095, 44406, 55432, "en", " public ", 120));
            using var okResp = await api.SendAsync(okReq);
            Assert.That(okResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var saved = HostSettingsStore.TryLoad(Path.Combine(save, "hnmo-settings.json"));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.GameAddress, Is.EqualTo("public"));
            Assert.That(saved.GameAddressRefreshSeconds, Is.EqualTo(120));

            using var outsideReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/host-window/test-outside");
            outsideReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
            using var outsideResp = await api.SendAsync(outsideReq);
            Assert.That(outsideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var outsideJson = await outsideResp.Content.ReadFromJsonAsync<JsonElement>();
            var outsideEn = outsideJson.GetProperty("en").GetString()!;
            var outsideVi = outsideJson.GetProperty("vi").GetString()!;
            Assert.That(outsideEn, Does.Contain("Share").And.Contain("whole tailnet").And.Contain("VPS").And.Contain("no Tailscale"));
            Assert.That(outsideVi, Does.Contain("Share").And.Contain("tailnet").And.Contain("VPS").And.Contain("không cần Tailscale"));
        }
        finally
        {
            await app.StopAsync();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
            }
        }
    }
}
