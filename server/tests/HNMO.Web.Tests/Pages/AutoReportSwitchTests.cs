// <copyright file="AutoReportSwitchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The switch for automatic error reports on the Crash Watch page, together with the reporter of the server that reads it
/// from the same save folder.
/// </summary>
[TestFixture]
public sealed class AutoReportSwitchTests
{
    private const string SwitchId = "#cwAutoIncidentReport";
    private string _saveDir = string.Empty;
    private Bunit.BunitContext _context = null!;

    /// <summary>Creates the save folder and the services of the page.</summary>
    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-auto-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
        this._context = new Bunit.BunitContext();
        this._context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(Mock.Of<IHostSettingsService>(s => s.SettingsFilePath == Path.Combine(this._saveDir, "hnmo-settings.json")));
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddScoped<AdminPolicyGuard>();
    }

    /// <summary>Removes them.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        Directory.Delete(this._saveDir, recursive: true);
    }

    /// <summary>Off at first; on sends and off stops, both in the running server.</summary>
    [Test]
    public async Task TheSwitchActsInTheRunningServerAsync()
    {
        var sent = new ConcurrentQueue<string>();
        using var client = new HttpClient(new CaptureHandler(sent));
        using var reporter = new ServerIncidentTelemetry(
            httpClient: client,
            hubUrlProvider: () => "https://hub.invalid",
            fingerprintCooldown: TimeSpan.Zero,
            autoReportSettingProvider: ServerIncidentTelemetry.HostSwitch(this._saveDir));
        var page = this._context.Render<CrashWatch>();

        Assert.That(page.Find(SwitchId).HasAttribute("checked"), Is.True);
        Assert.That(reporter.ReportGameplayBug("ON", "on"), Is.True);
        await reporter.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(sent, Has.Count.EqualTo(1));

        page.Find(SwitchId).Change(false);
        page.WaitForState(() => !page.Find(SwitchId).HasAttribute("checked"));
        Assert.That(reporter.ReportGameplayBug("OFF", "off"), Is.False);
        await reporter.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(sent, Has.Count.EqualTo(1));

        page.Find(SwitchId).Change(true);
        page.WaitForState(() => page.Find(SwitchId).HasAttribute("checked"));
        Assert.That(reporter.ReportGameplayBug("ON2", "on2"), Is.True);
        await reporter.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(sent, Has.Count.EqualTo(2));
    }

    /// <summary>A switch that was read long ago is read again once the page changed it.</summary>
    [Test]
    public void AKnownSwitchIsReadAgainAfterAChange()
    {
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings { AutoIncidentReportEnabled = true });
        File.SetLastWriteTimeUtc(Path.Combine(this._saveDir, "host-settings.json"), DateTime.UtcNow.AddHours(-1));
        var isOn = ServerIncidentTelemetry.HostSwitch(this._saveDir);
        Assert.That(isOn(), Is.True);
        Assert.That(isOn(), Is.True);

        var page = this._context.Render<CrashWatch>();
        page.Find(SwitchId).Change(false);
        page.WaitForState(() => !page.Find(SwitchId).HasAttribute("checked"));

        Assert.That(isOn(), Is.False);
    }

    /// <summary>Saving the restart rules on a page that was open all the time doesn't turn the reports on again.</summary>
    [Test]
    public void SavingTheRestartRulesKeepsTheSwitch()
    {
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings { AutoIncidentReportEnabled = true });
        var page = this._context.Render<CrashWatch>();
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings { MaxLogDays = 33, AutoIncidentReportEnabled = false });

        page.Find("#cwMaxHour").Change("9");
        page.Find("button.btn-primary").Click();

        page.WaitForState(() => MaintenanceSettings.Load(this._saveDir).MaxCrashRestartsPerHour == 9);
        var saved = MaintenanceSettings.Load(this._saveDir);
        Assert.Multiple(() =>
        {
            Assert.That(saved.AutoIncidentReportEnabled, Is.False);
            Assert.That(saved.MaxLogDays, Is.EqualTo(33));
        });
    }

    private sealed class CaptureHandler(ConcurrentQueue<string> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
