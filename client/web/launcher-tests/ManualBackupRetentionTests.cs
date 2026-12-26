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
    public enum UpdateStep
    {
        /// <summary>The plan is written, the installer hasn't started yet.</summary>
        Planned,

        /// <summary>The installer works.</summary>
        Installing,

        /// <summary>The new version was started, but isn't confirmed yet.</summary>
        Started,

        /// <summary>The old version is back, and waits for its save game.</summary>
        WaitingForSave,

        /// <summary>The plan of an unsettled update can't be read.</summary>
        PlanUnreadable,

        /// <summary>The new version runs.</summary>
        Confirmed,
    }

    /// <summary>POST /api/control/backup marks its archive as manual and preserves earlier same-day manual backups.</summary>
    [Test]
    public async Task ManualBackupEndpointPreservesSameDayManualBackupsAsync()
    {
        var token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var root = Path.Combine(Path.GetTempPath(), "hnmo-manual-backup-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"v\":1}");

        var earlierToday = DateTimeOffset.UtcNow.AddSeconds(-3);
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

            var resp = await host.PostAsJsonAsync("/api/control/backup", new { manual = true });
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

    /// <summary>The backup made before an update stays until the update is settled, however many newer ones there are.</summary>
    [Test]
    public void BackupBeforeAnUpdateStaysUntilTheUpdateIsSettled([Values] UpdateStep step)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-update-backup-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var updateFolder = Path.Combine(save, "updates", "9.9.9");
        Directory.CreateDirectory(updateFolder);
        try
        {
            var now = DateTimeOffset.UtcNow;
            string Create(DateTimeOffset time)
            {
                var path = Path.Combine(save, "backups", ControlOperations.CreateBackupZip(save, null, time, encrypt: false).FileName);
                File.SetLastWriteTimeUtc(path, time.UtcDateTime);
                return path;
            }

            var other = Create(now.AddDays(-3));
            var beforeUpdate = Create(now.AddDays(-2));
            var newest = Create(now);
            var plan = new UpdatePlan(root, "9.9.8", "9.9.9", Path.Combine(updateFolder, "files"), Path.Combine(updateFolder, "backup"), [], [], Path.GetFileName(beforeUpdate), 8080, 8081);
            var planFile = Path.Combine(updateFolder, "plan.json");
            File.WriteAllText(planFile, step == UpdateStep.PlanUnreadable ? "{" : JsonSerializer.Serialize(plan));
            if (step != UpdateStep.Planned)
            {
                File.SetLastWriteTimeUtc(planFile, now.UtcDateTime.AddDays(-2));
                UpdateApplier.WriteVerifyMarker(
                    updateFolder,
                    UpdateApplier.VerifyMarker.For(plan, started: step != UpdateStep.Installing) with { FilesBack = step == UpdateStep.WaitingForSave });
            }

            if (step == UpdateStep.Confirmed)
            {
                UpdateApplier.Confirm(plan);
            }

            for (var run = 0; run < 2; run++)
            {
                ControlOperations.ApplyBackupRetention(save, keepDaily: 1, keepWeekly: 0, keepMonthly: 0);
            }

            var expected = step switch
            {
                UpdateStep.Confirmed => new[] { newest },
                UpdateStep.PlanUnreadable => [other, beforeUpdate, newest], // it can't be told which one is needed
                _ => [beforeUpdate, newest],
            };
            Assert.That(Directory.GetFiles(Path.Combine(save, "backups")), Is.EquivalentTo(expected));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Pre-update / non-manual POST /api/control/backup (no manual flag, as sent by Updater) is not marked manual
    /// and is pruned by same-day retention while same-day host manual backups are preserved.
    /// </summary>
    [Test]
    public async Task NonManualBackupEndpointPrunesEarlierNonManualAndPreservesManualAsync()
    {
        var token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var root = Path.Combine(Path.GetTempPath(), "hnmo-nonmanual-backup-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"v\":1}");

        var now = DateTimeOffset.UtcNow;
        var earlierManualTime = now.AddSeconds(-6); // Seconds: minutes would be another day just after midnight in Sydney.
        var earlierManual = ControlOperations.CreateBackupZip(save, utcNow: earlierManualTime, isManual: true);
        var earlierManualPath = Path.Combine(save, "backups", earlierManual.FileName);
        File.SetLastWriteTimeUtc(earlierManualPath, earlierManualTime.UtcDateTime);

        var earlierNonManualTime = now.AddSeconds(-3);
        var earlierNonManual = ControlOperations.CreateBackupZip(save, utcNow: earlierNonManualTime, isManual: false);
        var earlierNonManualPath = Path.Combine(save, "backups", earlierNonManual.FileName);
        File.SetLastWriteTimeUtc(earlierNonManualPath, earlierNonManualTime.UtcDateTime);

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

            // Updater.BackupAsync posts to /api/control/backup with no body and no manual=true query flag.
            var resp = await host.PostAsync("/api/control/backup", null);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resp.Content.ReadAsStringAsync());

            var payload = await resp.Content.ReadFromJsonAsync<JsonElement>();
            var createdName = payload.GetProperty("backup").GetProperty("fileName").GetString()!;
            var createdPath = Path.Combine(save, "backups", createdName);

            Assert.That(File.Exists(earlierManualPath), Is.True, "Same-day host manual backup must be preserved.");
            Assert.That(File.Exists(earlierNonManualPath), Is.False, "Earlier same-day non-manual backup must be pruned.");
            Assert.That(File.Exists(createdPath), Is.True, "Newest non-manual backup must be kept.");
            Assert.That(ControlOperations.IsManualBackup(createdPath), Is.False, "Updater/non-manual backup must not be marked manual.");
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
