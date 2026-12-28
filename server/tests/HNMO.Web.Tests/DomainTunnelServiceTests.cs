// <copyright file="DomainTunnelServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="DomainTunnelService"/>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class DomainTunnelServiceTests
{
    private string _tempDir = null!;
    private string? _savedPort;
    private string? _savedToken;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-domain-tunnel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._savedPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._savedToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._savedPort);
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", this._savedToken);
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public async Task OfflineBridge_ReturnsUnreachableStatusAndRefusesInvalidToken()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));

        var status = await service.GetStatusAsync(CancellationToken.None);
        Assert.That(status.BridgeReachable, Is.False);
        Assert.That(status.Running, Is.False);

        var badToken = await service.SaveTokenAsync("   ", CancellationToken.None);
        Assert.That(badToken.Ok, Is.False);
        Assert.That(badToken.Error, Is.Not.Null.And.Not.Empty);

        var check = await service.CheckAsync("https://mu.example.com", CancellationToken.None);
        Assert.That(check.AllPassed, Is.False);
        Assert.That(check.Error, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task SaveAndClearToken_WithoutBridge_PersistsAndClearsLocally()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));
        var sampleToken = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"a":"1","t":"tok-domain-test"}"""));

        var saved = await service.SaveTokenAsync(sampleToken, CancellationToken.None);
        Assert.That(saved.Ok, Is.True);

        var cleared = await service.ClearTokenAsync(CancellationToken.None);
        Assert.That(cleared.Ok, Is.True);
    }

    [Test]
    public async Task OnlineBridge_ParsesStatusResponse()
    {
        using var listener = new HttpListener();
        var port = GetFreeTcpPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "bridge-tok");

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var json = """
                       {
                         "installed": true,
                         "binaryPath": "cloudflared.exe",
                         "binaryVerified": true,
                         "running": true,
                         "mode": "named",
                         "publicUrl": "https://mu.example.com",
                         "hasToken": true,
                         "publicDomainUrl": "https://mu.example.com",
                         "autoStart": true,
                         "exposeAdminOptIn": false,
                         "autoTunnelAllowed": true,
                         "recentLines": ["connected"]
                       }
                       """;
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        var service = new DomainTunnelService(CreateSettings(this._tempDir));
        var status = await service.GetStatusAsync(CancellationToken.None);
        await serverTask;

        Assert.That(status.BridgeReachable, Is.True);
        Assert.That(status.Installed, Is.True);
        Assert.That(status.Running, Is.True);
        Assert.That(status.PublicDomainUrl, Is.EqualTo("https://mu.example.com"));
        Assert.That(status.RecentLines, Is.EqualTo(new[] { "connected" }));
    }

    private static int GetFreeTcpPort()
    {
        using var socket = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    private static IHostSettingsService CreateSettings(string saveDir)
    {
        var mock = new Mock<IHostSettingsService>();
        mock.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(saveDir, "host-settings.json"));
        mock.Setup(s => s.Load()).Returns(new HostSettings { PublicDomainUrl = "https://mu.example.com" });
        return mock.Object;
    }
}
