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
/// A4 tests for <c>/control</c> and <c>/control/{**rest}</c> redirect/recovery routing
/// plus <c>ResolveInternetPlayUrl</c> resolution.
/// </summary>
[TestFixture]
public class ControlEndpointsTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Test]
    public async Task FirstRunRedirectsToAdminCreateHostAccountWhenAdminIsUpAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            hostAccountReady: false,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(true));

        Assert.That(decision.RedirectUrl, Is.EqualTo("http://127.0.0.1:8095/create-host-account"));
        Assert.That(decision.HtmlFile, Is.Null);
    }

    [Test]
    public async Task FirstRunServesRecoveryPageWhenAdminIsDownAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            hostAccountReady: false,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(false));

        Assert.That(decision.RedirectUrl, Is.Null);
        Assert.That(decision.HtmlFile, Is.EqualTo("control-recovery.html"));
    }

    [Test]
    public async Task RedirectsToAdminServerControlWhenHostAccountExistsAndAdminIsUpAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            hostAccountReady: true,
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
            hostAccountReady: true,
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
    public async Task ControlAndSubpathsRedirectCleanlyWithoutHostTokenAndDeadEndpointsReturnNotFoundAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-setup-api-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        await File.WriteAllTextAsync(Path.Combine(root, "control-recovery.html"), "<!doctype html><title>recovery</title>");

        var adminBuilder = WebApplication.CreateBuilder();
        adminBuilder.Logging.ClearProviders();
        adminBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var admin = adminBuilder.Build();
        admin.MapGet("/", () => Microsoft.AspNetCore.Http.Results.Ok());
        await admin.StartAsync();
        var adminUrl = admin.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, AdminUrl = adminUrl, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(baseUrl) };

            foreach (var path in new[] { "/control", "/control/foo" })
            {
                using var resp = await api.GetAsync(path);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Found), path);
                var location = resp.Headers.Location?.AbsoluteUri ?? string.Empty;
                Assert.That(location, Is.EqualTo($"{adminUrl.TrimEnd('/')}/create-host-account"), path);
                Assert.That(location, Does.Not.Contain("#host=").And.Not.Contain(Secret), path);
                Assert.That(resp.Headers.CacheControl?.NoStore, Is.True, path);
            }

            foreach (var deadPost in new[] { "/api/control/setup", "/api/control/crash-watch/ack", "/api/control/hub-link/complete" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, deadPost);
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
                using var resp = await api.SendAsync(req);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.MethodNotAllowed), deadPost);
            }

            // Restored IPC endpoints stay host-token-protected (403 without token, mapped with token).
            foreach (var ipcGet in new[] { "/api/control/maintenance-settings", "/api/control/client-update", "/api/control/tunnel/status" })
            {
                using var unauthResp = await api.GetAsync(ipcGet);
                Assert.That(unauthResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), ipcGet);

                using var authReq = new HttpRequestMessage(HttpMethod.Get, ipcGet);
                authReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
                using var authResp = await api.SendAsync(authReq);
                Assert.That(authResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), ipcGet);
            }

            foreach (var (ipcPost, body) in new[]
            {
                ("/api/control/maintenance-settings", "{}"),
                ("/api/control/vacuum", "{}"),
                ("/api/control/client-update/publish", "{}"),
                ("/api/control/tunnel/start", "{}"),
                ("/api/control/tunnel/stop", "{}"),
            })
            {
                using var unauthReq = new HttpRequestMessage(HttpMethod.Post, ipcPost)
                {
                    Content = new System.Net.Http.StringContent(body, System.Text.Encoding.UTF8, "application/json"),
                };
                using var unauthResp = await api.SendAsync(unauthReq);
                Assert.That(unauthResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), ipcPost);

                using var authReq = new HttpRequestMessage(HttpMethod.Post, ipcPost)
                {
                    Content = new System.Net.Http.StringContent(body, System.Text.Encoding.UTF8, "application/json"),
                };
                authReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
                using var authResp = await api.SendAsync(authReq);
                Assert.That(authResp.StatusCode, Is.Not.EqualTo(HttpStatusCode.Forbidden).And.Not.EqualTo(HttpStatusCode.NotFound).And.Not.EqualTo(HttpStatusCode.MethodNotAllowed), ipcPost);
            }

            using var outsideReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/host-window/test-outside");
            outsideReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
            using var outsideResp = await api.SendAsync(outsideReq);
            Assert.That(outsideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var outsideJson = await outsideResp.Content.ReadFromJsonAsync<JsonElement>();
            var outsideEn = outsideJson.GetProperty("en").GetString()!;
            var outsideVi = outsideJson.GetProperty("vi").GetString()!;
            Assert.That(outsideEn, Does.Contain("Share").And.Contain("whole tailnet").And.Contain("VPS").And.Contain("no Tailscale"));
            Assert.That(outsideVi, Does.Contain("Share").And.Contain("tailnet").And.Contain("VPS").And.Contain("không cần Tailscale"));

            await admin.StopAsync();

            using var recovery = await api.GetAsync("/control/foo");
            Assert.That(recovery.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await recovery.Content.ReadAsStringAsync(), Does.Contain("recovery"));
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
