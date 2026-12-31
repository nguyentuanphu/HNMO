// <copyright file="CrashWatchAutoIncidentReportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// End-to-end test for R31: Crash Watch switch persists <c>AutoIncidentReportEnabled</c>
/// across <see cref="MaintenanceSettings.Load"/> and controls <see cref="ServerIncidentTelemetry"/>.
/// </summary>
[TestFixture]
public sealed class CrashWatchAutoIncidentReportTests
{
    [Test]
    public async Task CrashWatchSwitch_PersistsAndControlsServerIncidentTelemetryAsync()
    {
        var saveDir = Path.Combine(Path.GetTempPath(), "hnmo-cw-r31-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(saveDir);
        try
        {
            using var ctx = new Bunit.BunitContext();
            ctx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService(Path.Combine(saveDir, "hnmo-settings.json")));
            ctx.Services.AddSingleton<IToastService>(Moq.Mock.Of<IToastService>());
            ctx.Services.AddScoped<AdminPolicyGuard>();

            var cut = ctx.Render<CrashWatch>();
            var checkbox = cut.Find("#cwAutoIncidentReport");
            Assert.That(checkbox.HasAttribute("checked"), Is.False);

            // 1. Switch ON in page and save.
            checkbox.Change(true);
            cut.Find("button.btn-primary").Click();
            Assert.That(MaintenanceSettings.Load(saveDir).AutoIncidentReportEnabled, Is.True);

            var sent = new ConcurrentQueue<string>();
            using var handler = new CaptureHandler(sent);
            using var http = new HttpClient(handler) { Timeout = ServerIncidentTelemetry.DefaultHttpTimeout };
            using var reporter = new ServerIncidentTelemetry(
                configuration: null,
                httpClient: http,
                hubUrlProvider: () => "https://hub.example.invalid",
                fingerprintCooldown: TimeSpan.Zero,
                autoReportSettingProvider: () => MaintenanceSettings.Load(saveDir).AutoIncidentReportEnabled);

            Assert.That(reporter.IsEnabled, Is.True);
            Assert.That(reporter.ReportCrash(new InvalidOperationException("test"), "TEST_CRASH"), Is.True);
            await reporter.FlushAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(sent.Count, Is.EqualTo(1));

            // 2. Switch OFF in page, save, reload -> no report sent.
            cut.Find("#cwAutoIncidentReport").Change(false);
            cut.Find("button.btn-primary").Click();
            Assert.That(MaintenanceSettings.Load(saveDir).AutoIncidentReportEnabled, Is.False);
            Assert.That(reporter.IsEnabled, Is.False);
            Assert.That(reporter.ReportCrash(new InvalidOperationException("test2"), "TEST_CRASH_2"), Is.False);
            Assert.That(sent.Count, Is.EqualTo(1));
        }
        finally
        {
            if (Directory.Exists(saveDir))
            {
                Directory.Delete(saveDir, recursive: true);
            }
        }
    }

    private sealed class FakeHostSettingsService(string settingsFilePath) : IHostSettingsService
    {
        public string SettingsFilePath { get; } = settingsFilePath;
        public HostSettings Load() => new();
        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];
        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsHubAccountLinked() => false;
        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);
        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CaptureHandler(ConcurrentQueue<string> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            sent.Enqueue(body);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
