// <copyright file="ServerCoverageRow81Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="DomainTunnelService"/> control action invocation (server row 81).</summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerCoverageRow81Tests
{
    private string _tempDir = null!;
    private string? _savedPort;
    private string? _savedToken;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-tunnel-ctrl-" + Guid.NewGuid().ToString("N"));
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
    public async Task InvokeControlActionAsync_ReturnsFailureWhenBridgeUnavailableAsync()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));

        var result = await InvokeAsync(service, "/api/control/tunnel/start").ConfigureAwait(false);
        Assert.That(result.Ok, Is.False);
        Assert.That(result.Error, Is.Not.Null.And.Not.Empty);
        Assert.That(result.Status, Is.Null);
    }

    [Test]
    public async Task InvokeControlActionAsync_ParsesSuccessAndErrorBridgeResponsesAsync()
    {
        var token = "test-bridge-token-" + Guid.NewGuid().ToString("N");
        var port = GetFreeTcpPort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", token);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));

        // 1. 200 OK with status snapshot
        var okServer = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync().ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes("""{"installed":true,"running":true,"mode":"named","publicUrl":"https://mu.example.com","recentLines":["started"]}""");
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        });

        var okResult = await InvokeAsync(service, "/api/control/tunnel/start").ConfigureAwait(false);
        await okServer.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(okResult.Ok, Is.True);
        Assert.That(okResult.Error, Is.Null);
        Assert.That(okResult.Status, Is.Not.Null);
        Assert.That(okResult.Status!.Installed, Is.True);
        Assert.That(okResult.Status.Running, Is.True);
        Assert.That(okResult.Status.BridgeReachable, Is.True);
        Assert.That(okResult.Status.RecentLines, Is.EqualTo(new[] { "started" }));

        // 2. 500 error with nested status + error message
        var errServer = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync().ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes("""{"error":"cloudflared missing","status":{"installed":false,"running":false,"autoTunnelAllowed":false}}""");
            ctx.Response.StatusCode = 500;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        });

        var errResult = await InvokeAsync(service, "/api/control/tunnel/start").ConfigureAwait(false);
        await errServer.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(errResult.Ok, Is.False);
        Assert.That(errResult.Error, Is.EqualTo("cloudflared missing"));
        Assert.That(errResult.Status, Is.Not.Null);
        Assert.That(errResult.Status!.Installed, Is.False);
        Assert.That(errResult.Status.AutoTunnelAllowed, Is.False);
    }

    private static async Task<DomainTunnelActionResult> InvokeAsync(DomainTunnelService service, string relativeUrl)
    {
        var method = typeof(DomainTunnelService).GetMethod("InvokeControlActionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return await ((Task<DomainTunnelActionResult>)method.Invoke(service, [relativeUrl, CancellationToken.None])!).ConfigureAwait(false);
    }

    private static IHostSettingsService CreateSettings(string saveDir)
    {
        var mock = new Mock<IHostSettingsService>();
        mock.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(saveDir, "host-settings.json"));
        mock.Setup(s => s.Load()).Returns(new HostSettings { PublicDomainUrl = "https://mu.example.com" });
        return mock.Object;
    }

    private static int GetFreeTcpPort()
    {
        using var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }
}
