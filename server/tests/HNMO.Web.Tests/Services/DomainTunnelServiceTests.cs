// <copyright file="DomainTunnelServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Moq;
using NUnit.Framework;

/// <summary>Tests for <see cref="DomainTunnelService"/> localized error handling.</summary>
[TestFixture]
[NonParallelizable]
public sealed class DomainTunnelServiceTests
{
    private string? _previousPort;
    private string? _previousToken;
    private CultureInfo _previousCulture = null!;
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Saves environment and culture state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
    }

    /// <summary>Restores environment and culture state.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._previousPort);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        CultureInfo.CurrentCulture = this._previousCulture;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Verifies unreachable bridge errors are returned in EN/VI rather than raw exception messages.</summary>
    /// <param name="cultureName">The UI culture name (<c>en-US</c> or <c>vi-VN</c>).</param>
    /// <param name="expectedPrefix">Expected localized prefix.</param>
    /// <returns>A task.</returns>
    [TestCase("en-US", "Could not reach the launcher bridge")]
    [TestCase("vi-VN", "Không thể kết nối tới trình khởi chạy")]
    public async Task BridgeUnreachableErrorsAreLocalizedAsync(string cultureName, string expectedPrefix)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var unusedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, unusedPort.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-host-token");
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.SettingsFilePath).Returns(Path.Combine(Path.GetTempPath(), "hnmo-domain-test", "hostsettings.json"));
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        var service = new DomainTunnelService(settings.Object);

        var saveToken = await service.SaveTokenAsync("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.validtoken123").ConfigureAwait(false);
        var clearToken = await service.ClearTokenAsync().ConfigureAwait(false);
        var check = await service.CheckAsync("https://example.invalid").ConfigureAwait(false);
        var saveR2 = await service.SaveR2SecretAsync("secret-key-value").ConfigureAwait(false);
        var clearR2 = await service.ClearR2SecretAsync().ConfigureAwait(false);
        var testR2 = await service.TestR2Async().ConfigureAwait(false);
        var start = await service.StartAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saveToken.Ok, Is.False);
            Assert.That(saveToken.Error, Does.StartWith(expectedPrefix));
            Assert.That(clearToken.Ok, Is.False);
            Assert.That(clearToken.Error, Does.StartWith(expectedPrefix));
            Assert.That(check.AllPassed, Is.False);
            Assert.That(check.Error, Does.StartWith(expectedPrefix));
            Assert.That(saveR2.Ok, Is.False);
            Assert.That(saveR2.Message, Does.StartWith(expectedPrefix));
            Assert.That(clearR2.Ok, Is.False);
            Assert.That(clearR2.Message, Does.StartWith(expectedPrefix));
            Assert.That(testR2.Ok, Is.False);
            Assert.That(testR2.Message, Does.StartWith(expectedPrefix));
            Assert.That(start.Ok, Is.False);
            Assert.That(start.Error, Does.StartWith(expectedPrefix));
        });
    }
}
