// <copyright file="DomainTunnelServiceR2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage row 91 (<see cref="DomainTunnelService"/> <c>InvokeR2ActionAsync</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DomainTunnelServiceR2Tests
{
    private string? _savedPort;
    private string? _savedToken;

    [SetUp]
    public void SaveEnv()
    {
        this._savedPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._savedToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
    }

    [TearDown]
    public void RestoreEnv()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._savedPort);
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", this._savedToken);
    }

    /// <summary>
    /// Verifies that <see cref="DomainTunnelService.TestR2Async"/> returns a clear failure when the bridge is unreachable.
    /// </summary>
    [Test]
    public async Task Row91_InvokeR2Action_ReturnsFailureWhenBridgeUnreachableAsync()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", null);

        var service = new DomainTunnelService(Mock.Of<IHostSettingsService>());
        var result = await service.TestR2Async().ConfigureAwait(false);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Message, Is.Not.Empty);
    }

    /// <summary>
    /// Verifies that <see cref="DomainTunnelService.UploadR2AssetsAsync"/> posts with the host token header
    /// and parses all R2 result fields from the bridge JSON response.
    /// </summary>
    [Test]
    public async Task Row91_InvokeR2Action_PostsToBridgeAndParsesSuccessPayloadAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-host-token");

        string? capturedRequest = null;
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            await using var stream = client.GetStream();
            var buf = new byte[4096];
            var read = await stream.ReadAsync(buf).ConfigureAwait(false);
            capturedRequest = Encoding.ASCII.GetString(buf, 0, read);

            const string json = """{"ok":true,"corsConfigured":true,"uploadedCount":4,"skippedCount":2,"uploadedBytes":1024,"probeUrl":"https://cdn.example/probe","messageEn":"Uploaded 4 files."}""";
            var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(json)}\r\nConnection: close\r\n\r\n{json}";
            var bytes = Encoding.UTF8.GetBytes(response);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
        });

        var service = new DomainTunnelService(Mock.Of<IHostSettingsService>());
        var result = await service.UploadR2AssetsAsync().ConfigureAwait(false);
        await serverTask.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(capturedRequest, Does.StartWith("POST /api/control/r2/upload "));
            Assert.That(capturedRequest, Does.Contain("X-HNMO-Host-Token: secret-host-token"));
            Assert.That(result.Ok, Is.True);
            Assert.That(result.CorsConfigured, Is.True);
            Assert.That(result.UploadedCount, Is.EqualTo(4));
            Assert.That(result.SkippedCount, Is.EqualTo(2));
            Assert.That(result.UploadedBytes, Is.EqualTo(1024));
            Assert.That(result.ProbeOrManifestUrl, Is.EqualTo("https://cdn.example/probe"));
            Assert.That(result.Message, Is.EqualTo("Uploaded 4 files."));
        });
    }

    /// <summary>
    /// Verifies that <see cref="DomainTunnelService.TestR2Async"/> handles invalid JSON from the bridge cleanly.
    /// </summary>
    [Test]
    public async Task Row91_InvokeR2Action_HandlesMalformedJsonResponseAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-host-token");

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            await using var stream = client.GetStream();
            var buf = new byte[2048];
            _ = await stream.ReadAsync(buf).ConfigureAwait(false);

            const string body = "not-json";
            var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response)).ConfigureAwait(false);
        });

        var service = new DomainTunnelService(Mock.Of<IHostSettingsService>());
        var result = await service.TestR2Async().ConfigureAwait(false);
        await serverTask.ConfigureAwait(false);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Message, Is.Not.Empty);
    }
}
