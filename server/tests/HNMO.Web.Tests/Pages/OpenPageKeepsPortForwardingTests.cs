// <copyright file="OpenPageKeepsPortForwardingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The host switches the port forwarding on its own card. A page which was open meanwhile saves its own settings only: the
/// choice in the file stays.
/// </summary>
[TestFixture]
[NonParallelizable]
public class OpenPageKeepsPortForwardingTests
{
    private HostSettings _file = null!;
    private HostSettings? _saved;
    private string? _previousHub;
    private BunitContext _context = null!;

    /// <summary>Sets up the host's computer with a settings file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._file = new HostSettings();
        this._saved = null;
        var service = new Mock<IHostSettingsService>();
        service.Setup(s => s.Load()).Returns(() => this._file);
        service.Setup(s => s.LoadToSave()).Returns(() => this._file);
        service.Setup(s => s.SettingsFilePath).Returns("save/hnmo-settings.json");
        service.Setup(s => s.IsHubAccountLinked()).Returns(true);
        service.Setup(s => s.Validate(It.IsAny<HostSettings>(), It.IsAny<IReadOnlySet<int>?>())).Returns([]);
        service.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "No license", "1234567890abcdef", "license.hnmo", false));
        service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((HostSettings settings, string? _, CancellationToken _) => this._saved = settings)
            .Returns(Task.CompletedTask);

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddLogging();
        this._context.Services.AddToasts();
        this._context.Services.AddSingleton(service.Object);
        this._context.Services.AddSingleton(Mock.Of<IServerRestartService>());
        this._context.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        this._context.Services.AddSingleton<NavigationHistory>();
        this._context.AddAdministratorAuthorization();
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
    }

    /// <summary>The page with the host settings.</summary>
    [Test]
    public void HostSettingsPageKeepsIt() => this.SaveAfterAChangeElsewhere<HostSettingsPage>("#web-port", "8088", "#save-host-settings-btn", s => s.WebPort == 8088);

    /// <summary>The page with the seasons.</summary>
    [Test]
    public void SeasonsPageKeepsIt() => this.SaveAfterAChangeElsewhere<SeasonsPage>("#classic-enabled", true, "#save-seasons-btn", s => s.ClassicEnabled);

    private void SaveAfterAChangeElsewhere<TPage>(string input, object value, string button, Func<HostSettings, bool> hasOwnChange)
        where TPage : IComponent
    {
        var page = this._context.Render<TPage>();
        this._file = new HostSettings { UpnpEnabled = true, UpnpIncludeWebPort = true, UpnpIncludeGamePorts = false, UpnpLeaseDurationSeconds = 7200, WelcomeCoins = 25, ShowTailscaleToPlayers = true, WindowTheme = "violet" };
        this._file.HostGameAccounts = ["account"];
        this._file.GiftDelegates = [new GiftDelegateRule { LoginName = "delegate" }];
        (this._file.GiftBoundByDefault, this._file.GiftAutoUnbindDays, this._file.GmItemChatCommandEnabled) = (false, 9, true);

        page.Find(input).Change(value);
        page.Find(button).Click();
        page.WaitForState(() => this._saved is not null);

        Assert.Multiple(() =>
        {
            Assert.That(hasOwnChange(this._saved!), Is.True, "what the host changed on this page");
            Assert.That(
                (this._saved!.UpnpEnabled, this._saved.UpnpIncludeWebPort, this._saved.UpnpIncludeGamePorts, this._saved.UpnpLeaseDurationSeconds),
                Is.EqualTo((true, true, false, 7200)));
            Assert.That(this._saved.WelcomeCoins, Is.EqualTo(25));
            Assert.That(this._saved.ShowTailscaleToPlayers, Is.True);
            Assert.That(this._saved.WindowTheme, Is.EqualTo("violet"));
            Assert.That(this._saved.HostGameAccounts, Is.EqualTo(new[] { "account" }));
            Assert.That(this._saved.GiftDelegates.Select(rule => rule.LoginName), Is.EqualTo(new[] { "delegate" }));
            Assert.That((this._saved.GiftBoundByDefault, this._saved.GiftAutoUnbindDays, this._saved.GmItemChatCommandEnabled), Is.EqualTo((false, 9, true)));
        });
    }
}
