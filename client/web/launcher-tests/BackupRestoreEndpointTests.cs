using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
    private static readonly string Secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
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

    /// <summary>A failed backup is kept until one works, told once a day while it goes on, and each window tells it once.</summary>
    [Test]
    public void AFailedBackupIsToldOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-alarm-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        try
        {
            Assert.That(BackupAlarm.Read(save), Is.Null);
            var first = new DateTimeOffset(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);
            BackupAlarm.Failed(save, automatic: true, first);
            BackupAlarm.Failed(save, automatic: true, first.AddMinutes(15));
            Assert.That(BackupAlarm.Read(save), Is.EqualTo(new BackupFailure(first, true)), "the same failure on the same day");

            string? told = null;
            string? Alert(string language)
            {
                using var summary = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new { backupFailure = BackupAlarm.Read(save) is { } f ? new { at = f.At, automatic = f.Automatic } : null }));
                return HNMO.Tray.TrayState.NewBackupAlert(root, summary.RootElement, ref told, language);
            }

            Assert.That(Alert("en"), Does.StartWith("The automatic backup failed"));
            Assert.That(Alert("en"), Is.Null);
            told = null;
            Assert.That(Alert("en"), Is.Null, "a window opened later knows it too");
            BackupAlarm.Failed(save, automatic: true, first.AddDays(1));
            Assert.That(Alert("vi"), Does.StartWith("Sao lưu tự động thất bại"), "told again the next day");
            BackupAlarm.Failed(save, automatic: false, first.AddDays(1).AddHours(1));
            Assert.That(Alert("en"), Does.StartWith("The backup failed"));
            BackupAlarm.Worked(save);
            Assert.That(BackupAlarm.Read(save), Is.Null);
            Assert.That(Alert("en"), Is.Null);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>A note which can't be read or written never breaks a backup.</summary>
    /// <param name="content">What is in the note's place; <c>null</c> for a folder.</param>
    [TestCase("not json")]
    [TestCase("[1]")]
    [TestCase("")]
    [TestCase(null)]
    public void ADamagedNoteNeverBreaksABackup(string? content)
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-alarm-" + Guid.NewGuid().ToString("N"));
        var note = Path.Combine(save, "logs", "backup-failure.json");
        try
        {
            Directory.CreateDirectory(content is null ? note : Path.GetDirectoryName(note)!);
            if (content is not null)
            {
                File.WriteAllText(note, content);
            }

            Assert.That(BackupAlarm.Read(save), Is.Null);
            Assert.That(() => BackupAlarm.Failed(save, automatic: true), Throws.Nothing);
            Assert.That(BackupAlarm.Read(save)?.Automatic, Is.EqualTo(content is null ? null : true));
            Assert.That(() => BackupAlarm.Worked(save), Throws.Nothing);
            Assert.That(BackupAlarm.Read(save), Is.Null);
        }
        finally
        {
            Directory.Delete(save, true);
        }
    }

    /// <summary>The daily backup without the players' data counts as failed, though its zip is there.</summary>
    [Test]
    public async Task ADailyBackupWithoutTheDatabaseCountsAsFailedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-daily-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            // No database program in this folder: nothing can save the players' data.
            var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
            var launcher = new GameLauncher(options, root, new NoLifetime(), NullLogger<GameLauncher>.Instance);
            using var maintenance = new ControlMaintenanceService(launcher, options, root, NullLogger<ControlMaintenanceService>.Instance);
            await maintenance.RunMaintenanceCycleAsync(forceBackup: true, forceVacuum: false, CancellationToken.None);
            Assert.That(Directory.GetFiles(Path.Combine(save, "backups"), "*.zip"), Has.Length.EqualTo(1), "the settings are saved");
            Assert.That(BackupAlarm.Read(save)?.Automatic, Is.True);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class NoLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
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

    /// <summary>
    /// A real 1.0.7 format-1 backup (no EntrySha256 manifest) returns 409 legacyBackupUnverified with an EN/VI prompt,
    /// restores cleanly once confirmed (via HTTP and DatabaseRestoreCoordinator), while a forged format-1 archive with
    /// partial EntrySha256 is always rejected with 400 even when allowLegacyUnverified is true.
    /// </summary>
    [Test]
    public async Task ALegacyFormat1BackupNeedsConfirmationAndRestoresAfterConfirmAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-legacy-restore-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var backups = Path.Combine(save, "backups");
        Directory.CreateDirectory(backups);
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"live\":true}");

        const string legacyName = "hnmo-backup-107-legacy.zip";
        using (var zip = ZipFile.Open(Path.Combine(backups, legacyName), ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("save/hnmo-state.json").Open()))
            {
                w.Write("{\"from\":\"1.0.7\"}");
            }

            using (var w = new StreamWriter(zip.CreateEntry("database.sql").Open()))
            {
                w.Write("SET lock_timeout = 0;");
            }

            using (var s = zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                JsonSerializer.Serialize(s, new BackupContents(BackupContents.LegacyFormatVersion, ["hnmo"]));
            }
        }

        const string forgedName = "hnmo-backup-forged-downgrade.zip";
        var benignBytes = "{\"forged\":true}"u8.ToArray();
        using (var zip = ZipFile.Open(Path.Combine(backups, forgedName), ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry("save/hnmo-state.json").Open())
            {
                s.Write(benignBytes);
            }

            using (var s = zip.CreateEntry("database.sql").Open())
            {
                s.Write("DROP TABLE evil;"u8.ToArray());
            }

            using (var s = zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                JsonSerializer.Serialize(
                    s,
                    new BackupContents(
                        BackupContents.LegacyFormatVersion,
                        ["hnmo"],
                        new Dictionary<string, string>
                        {
                            ["save/hnmo-state.json"] = Convert.ToHexStringLower(SHA256.HashData(benignBytes)),
                        }));
            }
        }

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

            // Unconfirmed restore of real 1.0.7 format-1 backup pauses with 409 legacyBackupUnverified (EN/VI).
            var paused = await host.PostAsJsonAsync("/api/control/restore", new { fileName = legacyName });
            Assert.That(paused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var pausedJson = await paused.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(pausedJson.GetProperty("messageKey").GetString(), Is.EqualTo("legacyBackupUnverified"));
            Assert.That(pausedJson.GetProperty("message").GetString(), Does.Contain("older backup, not checksum-verified").And.Contain("bản sao lưu cũ"));
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"live\":true}"));

            // Confirmed restore via API succeeds.
            var confirmed = await host.PostAsJsonAsync("/api/control/restore", new { fileName = legacyName, allowLegacyUnverified = true });
            Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await confirmed.Content.ReadAsStringAsync());
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"from\":\"1.0.7\"}"));

            // Direct DatabaseRestoreCoordinator path honors allowLegacyUnverified as well.
            File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"live\":2}");
            Assert.ThrowsAsync<LegacyBackupUnverifiedException>(() => HNMO.Web.DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                save,
                legacyName,
                InstallIdChoice.NotGiven,
                hasDatabaseSql: false,
                psql: null,
                pgDump: null,
                ensureDatabaseRunningAsync: null,
                databasePort: 5432,
                databasePassword: string.Empty,
                restrictDirectory: null,
                restrictFile: null,
                onActiveRunChanged: null,
                NullLogger.Instance,
                CancellationToken.None,
                allowMissingRealms: false,
                allowLegacyUnverified: false));
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"live\":2}"));

            await HNMO.Web.DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                save,
                legacyName,
                InstallIdChoice.NotGiven,
                hasDatabaseSql: false,
                psql: null,
                pgDump: null,
                ensureDatabaseRunningAsync: null,
                databasePort: 5432,
                databasePassword: string.Empty,
                restrictDirectory: null,
                restrictFile: null,
                onActiveRunChanged: null,
                NullLogger.Instance,
                CancellationToken.None,
                allowMissingRealms: false,
                allowLegacyUnverified: true);
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"from\":\"1.0.7\"}"));

            // Forged format-1 downgrade with partial EntrySha256 is always rejected (400), even with allowLegacyUnverified = true.
            var forged = await host.PostAsJsonAsync("/api/control/restore", new { fileName = forgedName, allowLegacyUnverified = true });
            Assert.That(forged.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var forgedJson = await forged.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(forgedJson.GetProperty("messageKey").GetString(), Is.EqualTo("restoreFailed"));
            Assert.That(File.ReadAllText(Path.Combine(save, "hnmo-state.json")), Is.EqualTo("{\"from\":\"1.0.7\"}"));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    /// <summary>Every way a backup can fail maps to a clear EN/VI message, and the next working backup clears it.</summary>
    [Test]
    public void EveryBackupFailureKindGivesEnAndViMessagesAndWorkedClearsIt()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-alarm-reasons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(save);
        try
        {
            var diskFull = new IOException("There is not enough space on the disk.") { HResult = unchecked((int)0x80070070) };
            Assert.That(BackupAlarm.Classify(diskFull), Is.EqualTo(BackupFailureReason.DiskFull));
            Assert.That(BackupAlarm.Classify(new InvalidOperationException("pg_dump failed: No space left on device")), Is.EqualTo(BackupFailureReason.DiskFull));
            Assert.That(BackupAlarm.Classify(new UnauthorizedAccessException("Access denied")), Is.EqualTo(BackupFailureReason.PermissionDenied));
            Assert.That(BackupAlarm.Classify(new DirectoryNotFoundException("Backup folder missing")), Is.EqualTo(BackupFailureReason.FolderMissing));
            Assert.That(BackupAlarm.Classify(null), Is.EqualTo(BackupFailureReason.DatabaseBusy));
            Assert.That(BackupAlarm.Classify(new InvalidOperationException("pg_dump failed (hnmo): could not obtain lock")), Is.EqualTo(BackupFailureReason.DatabaseBusy));
            Assert.That(BackupAlarm.Classify(new OperationCanceledException()), Is.EqualTo(BackupFailureReason.Cancelled));

            var at = new DateTimeOffset(2026, 12, 28, 1, 0, 0, TimeSpan.Zero);
            var reasons = new[]
            {
                BackupFailureReason.DiskFull,
                BackupFailureReason.PermissionDenied,
                BackupFailureReason.FolderMissing,
                BackupFailureReason.DatabaseBusy,
                BackupFailureReason.Cancelled,
            };

            var seenEn = new HashSet<string>(StringComparer.Ordinal);
            var seenVi = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reason in reasons)
            {
                BackupAlarm.Failed(save, automatic: false, at, reason);
                var recorded = BackupAlarm.Read(save);
                Assert.That(recorded, Is.Not.Null);
                Assert.That(recorded!.Reason, Is.EqualTo(reason));

                var msg = BackupAlarm.Describe(recorded);
                Assert.That(msg.MessageEn, Is.Not.Empty);
                Assert.That(msg.MessageVi, Is.Not.Empty);
                Assert.That(msg.ActionEn, Is.Not.Empty);
                Assert.That(msg.ActionVi, Is.Not.Empty);
                Assert.That(seenEn.Add(msg.MessageEn), Is.True, $"Duplicate EN message for {reason}");
                Assert.That(seenVi.Add(msg.MessageVi), Is.True, $"Duplicate VI message for {reason}");

                var payload = JsonSerializer.Serialize(new
                {
                    backupFailure = new { at = recorded.At.ToString("O"), automatic = recorded.Automatic, messageEn = msg.MessageEn, messageVi = msg.MessageVi },
                });
                using var doc = JsonDocument.Parse(payload);
                string? toldEn = null;
                string? toldVi = null;
                var rootEn = Path.Combine(save, "tray-en-" + reason);
                var rootVi = Path.Combine(save, "tray-vi-" + reason);
                Assert.That(HNMO.Tray.TrayState.NewBackupAlert(rootEn, doc.RootElement, ref toldEn, "en"), Is.EqualTo(msg.MessageEn));
                Assert.That(HNMO.Tray.TrayState.NewBackupAlert(rootVi, doc.RootElement, ref toldVi, "vi"), Is.EqualTo(msg.MessageVi));
            }

            BackupAlarm.Worked(save);
            Assert.That(BackupAlarm.Read(save), Is.Null);
        }
        finally
        {
            Directory.Delete(save, true);
        }
    }

    /// <summary>A cancelled automatic backup records <see cref="BackupFailureReason.Cancelled"/> and clears on the next good backup.</summary>
    [Test]
    public async Task CancelledAutomaticBackupRecordsCancelledReasonAndClearsOnWorkedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-cancel-alarm-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
            var launcher = new GameLauncher(options, root, new NoLifetime(), NullLogger<GameLauncher>.Instance);
            using var maintenance = new ControlMaintenanceService(launcher, options, root, NullLogger<ControlMaintenanceService>.Instance);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await maintenance.RunMaintenanceCycleAsync(forceBackup: true, forceVacuum: false, cts.Token));

            var recorded = BackupAlarm.Read(save);
            Assert.That(recorded, Is.Not.Null);
            Assert.That(recorded!.Reason, Is.EqualTo(BackupFailureReason.Cancelled));
            Assert.That(BackupAlarm.Describe(recorded).MessageEn, Does.Contain("cancelled"));
            Assert.That(BackupAlarm.Describe(recorded).MessageVi, Does.Contain("hủy"));

            BackupAlarm.Worked(save);
            Assert.That(BackupAlarm.Read(save), Is.Null);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
