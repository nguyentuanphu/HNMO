// <copyright file="CrashWatchMaintenanceEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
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
/// Verifies that Crash Watch and maintenance endpoints no longer expose or store a Discord webhook URL,
/// while keeping existing saved settings harmless to load.
/// </summary>
[TestFixture]
public class CrashWatchMaintenanceEndpointTests
{
    /// <summary>Verifies maintenance settings POST ignores any incoming crash Discord webhook and omits it from status.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MaintenanceSettingsEndpointIgnoresIncomingCrashDiscordWebhookAndOmitsItFromStatusAsync()
    {
        var token = new string('a', 64);
        var root = Path.Combine(Path.GetTempPath(), "hnmo-maint-api-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        await File.WriteAllTextAsync(
            Path.Combine(save, "host-settings.json"),
            """
            {
              "Maintenance": {
                "AutoRestartOnCrash": true,
                "MaxCrashRestartsPerHour": 5,
                "CrashRestartDelaySeconds": 3,
                "CrashDiscordWebhookUrl": "https://discord.com/api/webhooks/123/legacy"
              }
            }
            """);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { Enabled = false, HostSetupToken = token, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var api = new HttpClient { BaseAddress = new Uri(baseUrl) };

            using var statusReq = new HttpRequestMessage(HttpMethod.Get, "/api/control/status");
            statusReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            using var statusResp = await api.SendAsync(statusReq);
            Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var statusJson = await statusResp.Content.ReadFromJsonAsync<JsonElement>();
            var crashWatch = statusJson.GetProperty("crashWatch");
            Assert.That(crashWatch.TryGetProperty("hasDiscordWebhook", out _), Is.False);
            Assert.That(statusJson.GetProperty("maintenanceSettings").TryGetProperty("crashDiscordWebhookUrl", out _), Is.False);

            using var postReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/maintenance-settings");
            postReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            postReq.Content = new StringContent(
                """{"maxLogDays":21,"maxLogTotalMb":250,"dbLogRetentionDays":60,"lowDiskWarningMb":1024,"backupKeepDaily":7,"backupKeepWeekly":4,"backupKeepMonthly":3,"vacuumIntervalHours":24,"autoRestartOnCrash":true,"maxCrashRestartsPerHour":6,"crashRestartDelaySeconds":4,"autoIncidentReportEnabled":true,"crashDiscordWebhookUrl":"https://discord.com/api/webhooks/456/new"}""",
                Encoding.UTF8,
                "application/json");
            using var postResp = await api.SendAsync(postReq);
            Assert.That(postResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var postJson = await postResp.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(postJson.TryGetProperty("hasDiscordWebhook", out _), Is.False);
            Assert.That(postJson.GetProperty("maxCrashRestartsPerHour").GetInt32(), Is.EqualTo(6));
            Assert.That(postJson.GetProperty("crashRestartDelaySeconds").GetInt32(), Is.EqualTo(4));

            // Only the Crash Watch page turns the error reports on, not a copy of the settings from elsewhere.
            Assert.That(postJson.GetProperty("autoIncidentReportEnabled").GetBoolean(), Is.False);

            var savedJson = await File.ReadAllTextAsync(Path.Combine(save, "host-settings.json"));
            Assert.That(savedJson, Does.Not.Contain("CrashDiscordWebhookUrl"));
            Assert.That(savedJson, Does.Not.Contain("discord.com/api/webhooks"));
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
