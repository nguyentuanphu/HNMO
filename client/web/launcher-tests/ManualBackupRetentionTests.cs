// <copyright file="ManualBackupRetentionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Http.Json;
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
/// Verifies manual backups triggered via <c>POST /api/control/backup</c> are tagged as manual and never pruned by
/// same-day automatic retention.
/// </summary>
[TestFixture]
public class ManualBackupRetentionTests
{
    /// <summary>POST /api/control/backup marks its archive as manual and preserves earlier same-day manual backups.</summary>
    [Test]
    public async Task ManualBackupEndpointPreservesSameDayManualBackupsAsync()
    {
        var token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var root = Path.Combine(Path.GetTempPath(), "hnmo-manual-backup-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"v\":1}");

        var earlierToday = DateTimeOffset.UtcNow.AddMinutes(-10);
        var earlierManual = ControlOperations.CreateBackupZip(save, utcNow: earlierToday, isManual: true);
        var earlierPath = Path.Combine(save, "backups", earlierManual.FileName);
        File.SetLastWriteTimeUtc(earlierPath, earlierToday.UtcDateTime);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = token, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, token);

            var resp = await host.PostAsync("/api/control/backup", null);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resp.Content.ReadAsStringAsync());

            var payload = await resp.Content.ReadFromJsonAsync<JsonElement>();
            var createdName = payload.GetProperty("backup").GetProperty("fileName").GetString()!;
            var createdPath = Path.Combine(save, "backups", createdName);

            Assert.That(File.Exists(earlierPath), Is.True);
            Assert.That(File.Exists(createdPath), Is.True);
            Assert.That(ControlOperations.IsManualBackup(earlierPath), Is.True);
            Assert.That(ControlOperations.IsManualBackup(createdPath), Is.True);
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
