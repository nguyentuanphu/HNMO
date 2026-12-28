// <copyright file="SaveR2SecretTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="DomainTunnelService.SaveR2SecretAsync"/> (server row 73).</summary>
[TestFixture]
[NonParallelizable]
public sealed class SaveR2SecretTests
{
    private string _tempDir = null!;
    private string? _savedPort;
    private string? _savedToken;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-r2-secret-" + Guid.NewGuid().ToString("N"));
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
    public async Task SaveR2SecretAsync_RejectsInvalidFormat_AndSavesAndClearsLocallyWhenBridgeOffline()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));

        var invalid = await service.SaveR2SecretAsync("   ", CancellationToken.None);
        Assert.That(invalid.Ok, Is.False);
        Assert.That(invalid.Message, Is.Not.Null.And.Not.Empty);

        var sampleInput = "sample-r2-input-" + Guid.NewGuid().ToString("N");
        var saved = await service.SaveR2SecretAsync(sampleInput, CancellationToken.None);
        Assert.That(saved.Ok, Is.True);

        var statusAfterSave = await service.GetR2StatusAsync(CancellationToken.None);
        Assert.That(statusAfterSave.HasSecret, Is.True);

        var cleared = await service.ClearR2SecretAsync(CancellationToken.None);
        Assert.That(cleared.Ok, Is.True);

        var statusAfterClear = await service.GetR2StatusAsync(CancellationToken.None);
        Assert.That(statusAfterClear.HasSecret, Is.False);
    }

    [Test]
    public async Task SaveR2SecretAsync_PostsSecretToBridgeWhenConfigured()
    {
        var hostToken = "test-bridge-token-" + Guid.NewGuid().ToString("N");
        using var listener = new HttpListener();
        var port = GetFreeTcpPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        string? capturedPath = null;
        string? capturedToken = null;
        string? capturedBody = null;
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync().ConfigureAwait(false);
            capturedPath = ctx.Request.Url?.AbsolutePath;
            capturedToken = ctx.Request.Headers["X-HNMO-Host-Token"];
            using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
            capturedBody = await reader.ReadToEndAsync().ConfigureAwait(false);
            ctx.Response.StatusCode = 200;
            ctx.Response.Close();
        });

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", hostToken);
        var service = new DomainTunnelService(CreateSettings(this._tempDir));

        var sampleInput = "sample-r2-input-" + Guid.NewGuid().ToString("N");
        var res = await service.SaveR2SecretAsync(sampleInput, CancellationToken.None);
        await serverTask;

        Assert.That(res.Ok, Is.True);
        Assert.That(capturedPath, Is.EqualTo("/api/control/r2/secret"));
        Assert.That(capturedToken, Is.EqualTo(hostToken));
        Assert.That(capturedBody, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.That(doc.RootElement.GetProperty("secretAccessKey").GetString(), Is.EqualTo(sampleInput));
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
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
