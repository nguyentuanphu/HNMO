// <copyright file="BridgeDiagnosticsAndThrottleTests.cs" company="HNMO">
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
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for restore flow messaging, <c>test-outside</c> home-network detection, and dynamic <c>/api/control/ports</c> mapping.
/// </summary>
[TestFixture]
public class BridgeDiagnosticsAndThrottleTests
{
    private const string HostToken = "test-host-token";

    [TestCase("10.0.0.1", true)]
    [TestCase("172.16.0.1", true)]
    [TestCase("172.31.255.254", true)]
    [TestCase("172." + "32.0.1", false)]
    [TestCase("192.168.1.50", true)]
    [TestCase("100.64.0.1", true)]
    [TestCase("100.127.255.254", true)]
    [TestCase("100." + "128.0.1", false)]
    [TestCase("127.0.0.1", true)]
    [TestCase("169.254.1.1", true)]
    [TestCase("::1", true)]
    [TestCase("fc00::1", true)]
    [TestCase("fd12:3456:789a::1", true)]
    [TestCase("fe80::1", true)]
    [TestCase("203.0.113.10", false)]
    [TestCase("198.51.100.1", false)]
    [TestCase("2001:4860:4860::8888", false)]
    [TestCase("localhost", true)]
    public void IsNonPublicAddress_DetectsPrivateCgnatLoopbackAndLinkLocal(string address, bool expectedNonPublic)
    {
        Assert.That(ControlEndpoints.IsNonPublicAddress(address), Is.EqualTo(expectedNonPublic));
    }

    [Test]
    public async Task TestOutside_ReportsHomeNetworkOnlyForPrivateAndCgnatAddressesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-outside-lan-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var web = Path.Combine(root, "web");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(web);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings { GameAddress = "100.64.10.5", WebPort = 18080, ConnectServerPort = 44406 });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var options = new LauncherOptions
        {
            Enabled = false,
            HostSetupToken = HostToken,
            SavePath = save,
            SettingsFilePath = settingsPath,
            WebPort = 18080,
            ConnectServerPort = 44406,
        };
        using var http = new HttpClient();
        ControlEndpoints.Map(app, null, null, options, web, web, http, NullLogger.Instance);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", HostToken);
            using var resp = await client.PostAsync("/api/control/host-window/test-outside", null);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.GetProperty("reachable").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("lanOnly").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("en").GetString(), Does.Contain("home network only"));
            Assert.That(doc.RootElement.GetProperty("vi").GetString(), Does.Contain("mạng nhà"));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task PortsEndpoint_MapsConfiguredRealmPortsDynamicallyWithoutHardcoded44405Async()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-ports-dyn-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var web = Path.Combine(root, "web");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(web);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            ConnectServerPort = 44420,
        });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var options = new LauncherOptions
        {
            Enabled = false,
            HostSetupToken = HostToken,
            SavePath = save,
            SettingsFilePath = settingsPath,
            WebPort = 18080,
            ConnectServerPort = 44420,
        };
        using var http = new HttpClient();
        ControlEndpoints.Map(app, null, null, options, web, web, http, NullLogger.Instance);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", HostToken);
            var json = await client.GetStringAsync("/api/control/ports");
            using var doc = JsonDocument.Parse(json);
            var entries = doc.RootElement.EnumerateArray()
                .Select(e => (Service: e.GetProperty("service").GetString()!, Port: e.GetProperty("port").GetInt32()))
                .ToList();

            Assert.That(entries.Any(e => e.Port == 44405), Is.False, "44405 must not be hardcoded as classic.");
            Assert.That(entries, Does.Contain(("game", 44420)));
            Assert.That(entries, Does.Contain(("s9", 44520)));
            Assert.That(entries, Does.Contain(("arena", 44620)));
            Assert.That(entries, Does.Contain(("classic", 44720)));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task RestoreWithoutServerBinary_NeverTellsHostToClickDisabledStartAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-restore-msg-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var web = Path.Combine(root, "web");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(web);
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"v\":1}");
        var backup = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var options = new LauncherOptions
        {
            Enabled = false,
            HostSetupToken = HostToken,
            SavePath = save,
            SettingsFilePath = Path.Combine(save, HostSettingsStore.FileName),
        };
        using var http = new HttpClient();
        ControlEndpoints.Map(app, null, null, options, web, web, http, NullLogger.Instance);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add("X-HNMO-Host-Token", HostToken);
            using var resp = await host.PostAsJsonAsync("/api/control/restore", new { fileName = backup.FileName });
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var msg = doc.RootElement.GetProperty("message").GetString()!;
            Assert.That(doc.RootElement.GetProperty("restarted").GetBoolean(), Is.False);
            Assert.That(msg, Does.Contain("Restart HNMO").And.Not.Contain("Start HNMO"));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task TestOutside_ResolvesHostnameToPrivateOrTailscaleIp_AndFormatsIpv6EndpointsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-outside-dns-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var web = Path.Combine(root, "web");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(web);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings { GameAddress = "my-pc.tailnet-abc.ts.net", WebPort = 18080, ConnectServerPort = 44406 });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var options = new LauncherOptions
        {
            Enabled = false,
            HostSetupToken = HostToken,
            SavePath = save,
            SettingsFilePath = settingsPath,
            WebPort = 18080,
            ConnectServerPort = 44406,
        };
        using var http = new HttpClient();
        ControlEndpoints.Map(app, null, null, options, web, web, http, NullLogger.Instance);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("X-HNMO-Host-Token", HostToken);

            // 1) Hostname resolving to Tailscale CGNAT IP -> home network only.
            ControlEndpoints.ResolveDnsForTests = (host, _) =>
                Task.FromResult<IPAddress[]>(host == "my-pc.tailnet-abc.ts.net" ? [IPAddress.Parse("100.88.12.34")] : []);
            using var tsResp = await client.PostAsync("/api/control/host-window/test-outside", null);
            Assert.That(tsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var tsDoc = JsonDocument.Parse(await tsResp.Content.ReadAsStringAsync());
            Assert.That(tsDoc.RootElement.GetProperty("reachable").GetBoolean(), Is.False);
            Assert.That(tsDoc.RootElement.GetProperty("lanOnly").GetBoolean(), Is.True);
            Assert.That(tsDoc.RootElement.GetProperty("en").GetString(), Does.Contain("home network only"));
            Assert.That(tsDoc.RootElement.GetProperty("vi").GetString(), Does.Contain("mạng nhà"));

            // 2) Public IPv6 literal formats as [addr]:port.
            HostSettingsStore.Save(settingsPath, new HostSettings { GameAddress = "2001:4860:4860::8888", WebPort = 18080, ConnectServerPort = 44406 });
            ControlEndpoints.ProbeTcpForTests = (_, _, _) => Task.FromResult(true);
            using var v6Resp = await client.PostAsync("/api/control/host-window/test-outside", null);
            Assert.That(v6Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var v6Doc = JsonDocument.Parse(await v6Resp.Content.ReadAsStringAsync());
            Assert.That(v6Doc.RootElement.GetProperty("reachable").GetBoolean(), Is.True);
            Assert.That(v6Doc.RootElement.GetProperty("en").GetString(), Does.Contain("[2001:4860:4860::8888]:18080"));
            Assert.That(v6Doc.RootElement.GetProperty("vi").GetString(), Does.Contain("[2001:4860:4860::8888]:18080"));
        }
        finally
        {
            ControlEndpoints.ResolveDnsForTests = null;
            ControlEndpoints.ProbeTcpForTests = null;
            await app.StopAsync();
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
