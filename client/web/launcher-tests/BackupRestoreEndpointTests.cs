using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// The control page's restore of a backup from another HNMO folder: the API tells the page where a backup comes from and
/// refuses such a restore until the host chose which install id the folder keeps; a backup of this folder asks nothing.
/// </summary>
[TestFixture]
public class BackupRestoreEndpointTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string OldInstallId = "0123456789abcdef0123456789abcdef";
    private const string ThisInstallId = "fedcba9876543210fedcba9876543210";

    [Test]
    public async Task ARestoreFromAnotherFolderNeedsTheChoiceAndRecordsItAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-restore-api-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, FolderIdentity.InstallIdFileName), ThisInstallId);

        // A backup made in another folder, copied into this one's backups.
        var other = Path.Combine(root, "other", "save");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, FolderIdentity.InstallIdFileName), OldInstallId);
        File.WriteAllText(Path.Combine(other, "hnmo-state.json"), "{\"from\":\"other\"}");
        var foreign = ControlOperations.CreateBackupZip(other, utcNow: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        File.Copy(Path.Combine(other, "backups", foreign.FileName), Path.Combine(save, "backups", foreign.FileName));

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            using (var anonymous = new HttpClient { BaseAddress = new Uri(address) })
            {
                Assert.That((await anonymous.GetAsync($"/api/control/backup-origin?file={foreign.FileName}")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            var origin = await host.GetFromJsonAsync<JsonElement>($"/api/control/backup-origin?file={foreign.FileName}");
            Assert.That(origin.GetProperty("fromOtherFolder").GetBoolean(), Is.True);

            // No choice: refused, nothing written.
            var refused = await host.PostAsJsonAsync("/api/control/restore", new { fileName = foreign.FileName });
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That((await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("messageKey").GetString(), Is.EqualTo("installIdChoiceRequired"));
            Assert.That(File.Exists(Path.Combine(save, "hnmo-state.json")), Is.False);

            // An unknown choice is refused too, with its own message.
            var unknown = await host.PostAsJsonAsync("/api/control/restore", new { fileName = foreign.FileName, installId = "whatever" });
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("messageKey").GetString(), Is.EqualTo("installIdChoiceInvalid"));

            // Keep this folder's own install id: the data comes, the id stays.
            var kept = await host.PostAsJsonAsync("/api/control/restore", new { fileName = foreign.FileName, installId = "keepThisFolder" });
            Assert.That(kept.StatusCode, Is.EqualTo(HttpStatusCode.OK), await kept.Content.ReadAsStringAsync());
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"from\":\"other\"}"));
            Assert.That(FolderIdentity.ReadInstallId(save), Is.EqualTo(ThisInstallId));

            // Take the backup's: the server moved here.
            var taken = await host.PostAsJsonAsync("/api/control/restore", new { fileName = foreign.FileName, installId = "takeBackup" });
            Assert.That(taken.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(FolderIdentity.ReadInstallId(save), Is.EqualTo(OldInstallId));

            // Now the folder has the backup's id: the same backup counts as this folder's and asks nothing.
            var own = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
            var ownOrigin = await host.GetFromJsonAsync<JsonElement>($"/api/control/backup-origin?file={own.FileName}");
            Assert.That(ownOrigin.GetProperty("fromOtherFolder").GetBoolean(), Is.False);
            var ownRestore = await host.PostAsJsonAsync("/api/control/restore", new { fileName = own.FileName });
            Assert.That(ownRestore.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var log = File.ReadAllLines(Path.Combine(save, ControlOperations.RestoreLogRelativePath));
            Assert.That(log, Has.Length.EqualTo(3));
            Assert.That(log[0], Does.Contain("keep this folder's install id"));
            Assert.That(log[1], Does.Contain("take the backup's install id"));
            Assert.That(log[2], Does.Contain("backup of this folder"));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// The updater's rollback restores its own pre-update backup even when the update lost the folder's install id (the
    /// backup then looks like another folder's): it sends "takeBackup", so the folder gets its own id back.
    /// </summary>
    [Test]
    public async Task TheUpdatersRollbackRestoresWithTheInstallIdMissingAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-rollback-api-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, FolderIdentity.InstallIdFileName), ThisInstallId);
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"before\":\"update\"}");
        var backup = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero));
        File.Delete(Path.Combine(save, FolderIdentity.InstallIdFileName));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"after\":\"update\"}");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port;
            using var host = new HttpClient();
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            // SF1: this backup holds no database dump (no database here), so the endpoint answers dbRestored false: the files
            // and the install id come back, but it is no way back for the updater.
            Assert.That(await UpdateApplier.PostRollbackRestoreAsync(host, port, backup.FileName), Is.False);
            Assert.That(FolderIdentity.ReadInstallId(save), Is.EqualTo(ThisInstallId), "the folder's own id is back");
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"before\":\"update\"}"));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// SF1 (review): pg_dump creates its file before it ends. A run that fails after writing, or an old file from a crash with the
    /// database down, must not count as a dump.
    /// </summary>
    [Test]
    public async Task AFailedOrMissingDumpIsNoDatabaseDumpAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-dump-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dump = Path.Combine(dir, "backup-db.sql.tmp");
        try
        {
            Assert.That(await ControlEndpoints.DumpDatabaseAsync(dump, async () => { await File.WriteAllTextAsync(dump, "partial"); throw new InvalidOperationException("pg_dump failed: exit 1"); }, NullLogger.Instance), Is.False);
            Assert.That(File.Exists(dump), Is.False, "the partial file is deleted");

            File.WriteAllText(dump, "old dump from a crash");
            Assert.That(await ControlEndpoints.DumpDatabaseAsync(dump, () => throw new InvalidOperationException("the database is down"), NullLogger.Instance), Is.False);
            Assert.That(File.Exists(dump), Is.False, "the stale file is gone");

            File.WriteAllText(dump, "old dump from a crash");
            Assert.That(await ControlEndpoints.DumpDatabaseAsync(dump, () => Task.CompletedTask, NullLogger.Instance), Is.False, "a run that wrote nothing: the old file is not its dump");

            Assert.That(await ControlEndpoints.DumpDatabaseAsync(dump, () => File.WriteAllTextAsync(dump, "complete"), NullLogger.Instance), Is.True);
            Assert.That(File.ReadAllText(dump), Is.EqualTo("complete"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    /// <summary>A restore that needs the choice only once the game is stopped answers 409, as the check before does.</summary>
    [Test]
    public void AChoiceNeededAfterTheStopIsAConflict()
    {
        var conflict = ControlEndpoints.RestoreFailure(new InstallIdChoiceRequiredException(), NullLogger.Instance);
        Assert.That(((IStatusCodeHttpResult)conflict).StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
        Assert.That(((IStatusCodeHttpResult)ControlEndpoints.RestoreFailure(new IOException("disk"), NullLogger.Instance)).StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
    }
}
