// <copyright file="LogAndBackupRetentionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Tests rolling gzipped server/database logs, day and MB caps, GFS backup retention (7 daily / 4 weekly / 3 monthly),
/// disk usage alerts, and export-before-delete database log cleanup.
/// </summary>
[TestFixture]
public sealed class LogAndBackupRetentionTests
{
    // Both have the same length.
    private const string AutomaticManifest = "{\"Format\":2,\"Databases\":[],\"Manual\":false}";
    private const string ManualManifest = "{\"Format\":2,\"Databases\":[],\"Manual\":true }";

    private static readonly DateTimeOffset Day = new(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(11));

    private string _tempDir = null!;
    private string _saveDir = null!;
    private string _logDir = null!;
    private string? _previousKeyFileOverride;
    private bool _previousIgnoreEnv;
    private string? _previousEnvKey;

    /// <summary>What can be wrong with a backup.</summary>
    public enum Damage
    {
        /// <summary>The (encrypted) content is damaged.</summary>
        Ciphertext,

        /// <summary>The authentication tag is damaged.</summary>
        Tag,

        /// <summary>The version of the encrypted file is unknown.</summary>
        EnvelopeVersion,

        /// <summary>There is no manifest.</summary>
        MissingManifest,

        /// <summary>The manifest is no valid JSON.</summary>
        MalformedManifest,

        /// <summary>The format of the manifest is unknown.</summary>
        UnknownFormat,

        /// <summary>The manifest says nothing.</summary>
        NoFormat,
    }

    /// <summary>Creates an isolated temporary save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-p1b-{Guid.NewGuid():N}");
        this._saveDir = Path.Combine(this._tempDir, "save");
        this._logDir = Path.Combine(this._saveDir, "logs");
        Directory.CreateDirectory(this._logDir);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        this._previousEnvKey = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = null;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;
    }

    /// <summary>Cleans up temporary test folders.</summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.IgnoreEnvForTests = this._previousIgnoreEnv;
        BackupCrypto.EnvKeyOverrideForTests = this._previousEnvKey;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies <see cref="RollingLogWriter"/> rolls by size and Sydney date into <c>.log.gz</c>,
    /// searches across rotated and active files, and enforces both age and total MB caps.
    /// </summary>
    [Test]
    public void RollsServerAndDatabaseLogsGzipAndEnforcesRetention()
    {
        var clock = new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
        using (var writer = new RollingLogWriter(
            this._logDir,
            "server.log",
            maxFileBytes: 300,
            maxDays: 7,
            maxTotalBytes: 4096,
            utcNow: () => clock))
        {
            for (var i = 0; i < 12; i++)
            {
                writer.WriteLine($"line-{i:D2}: player entered Lorencia with extra padding payload 0123456789ABCDEF");
            }

            // Advance one Sydney day to force daily roll.
            clock = clock.AddDays(1);
            writer.WriteLine("next-day-entry");
        }

        var gzFiles = Directory.GetFiles(this._logDir, "server.*.log.gz");
        Assert.That(gzFiles.Length, Is.GreaterThanOrEqualTo(2));

        var matches = RollingLogWriter.SearchLines(this._logDir, "all", "next-day-entry");
        Assert.That(matches.Any(l => l.Contains("next-day-entry", StringComparison.Ordinal)), Is.True);

        var rolledMatches = RollingLogWriter.SearchLines(this._logDir, "all", "line-00:");
        Assert.That(rolledMatches.Count, Is.EqualTo(1));

        // External database.log rotation test.
        var dbLog = Path.Combine(this._logDir, "database.log");
        File.WriteAllText(dbLog, new string('X', 500));
        var rotated = RollingLogWriter.RotateExternalLogIfNeeded(dbLog, maxFileBytes: 300, maxDays: 7, maxTotalBytes: 8192, utcNow: clock);
        Assert.That(rotated, Is.True);
        Assert.That(new FileInfo(dbLog).Length, Is.EqualTo(0));
        Assert.That(Directory.GetFiles(this._logDir, "database.*.log.gz").Length, Is.EqualTo(1));

        // Make one archive older than 7 days and verify cleanup removes it.
        var oldArchive = gzFiles[0];
        File.SetLastWriteTimeUtc(oldArchive, clock.UtcDateTime.AddDays(-10));
        var removed = RollingLogWriter.EnforceRetention(this._logDir, maxDays: 7, maxTotalBytes: 1024 * 1024, utcNow: clock);
        Assert.That(removed, Is.GreaterThanOrEqualTo(1));
        Assert.That(File.Exists(oldArchive), Is.False);
    }

    /// <summary>
    /// Verifies GFS backup retention keeps 7 daily + 4 weekly + 3 monthly backups and deletes older redundant backups.
    /// </summary>
    [Test]
    public void AppliesDailyWeeklyMonthlyBackupRetentionAndCalculatesTotalSize()
    {
        var backupsDir = Path.Combine(this._saveDir, "backups");
        Directory.CreateDirectory(backupsDir);
        var anchor = new DateTimeOffset(2026, 11, 16, 4, 0, 0, TimeSpan.FromHours(11));

        // Create 2 archives on day 0 plus 1 per day across 150 days back (~5 months).
        for (var d = 0; d < 120; d += 3)
        {
            var stamp = anchor.AddDays(-d);
            this.WriteArchive($"hnmo-backup-{stamp:yyyyMMdd-HHmmss}.zip", stamp, AutomaticManifest);
        }

        // Extra same-day backup should be pruned first beyond daily quota.
        var dupPath = this.WriteArchive("hnmo-backup-dup.zip", anchor.AddHours(-1), AutomaticManifest);
        var size = new FileInfo(dupPath).Length;

        var summary = ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);

        Assert.That(summary.RemovedCount, Is.GreaterThan(0));
        Assert.That(summary.TotalKept, Is.LessThanOrEqualTo(14));
        Assert.That(summary.TotalBytes, Is.EqualTo(summary.TotalKept * size));
        Assert.That(File.Exists(dupPath), Is.False);
    }

    /// <summary>
    /// Backups without the players' data (the database could not be saved) never push out one which holds it, neither a later
    /// one of the same day nor many days of them.
    /// </summary>
    [Test]
    public void BackupsWithoutPlayerDataNeverPushOutOneWithIt()
    {
        const string withData = "{\"Format\":2,\"Databases\":[\"hnmo\"],\"EntrySha256\":{\"database.sql\":\"00\"},\"Manual\":false}";
        var good = Enumerable.Range(0, 7).Select(d => this.WriteArchive($"hnmo-backup-good{d}.zip", Day.AddDays(-100 - d), withData)).ToList();
        for (var d = 0; d < 100; d++)
        {
            this.WriteArchive($"hnmo-backup-settings{d}.zip", Day.AddDays(-d), AutomaticManifest);
        }

        this.WriteArchive("hnmo-backup-settings-same-day.zip", Day.AddDays(-100).AddHours(2), AutomaticManifest);

        var summary = ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);

        Assert.That(good.Where(File.Exists), Is.EqualTo(good), "the newest seven days with players' data");
        Assert.That(summary.TotalKept, Is.LessThanOrEqualTo(7 + 14), "the ones with settings only are still tidied up");
    }

    /// <summary>
    /// A folder of 1.0.8 already holds both kinds, and only one complete backup is left. It stays whatever its age, while the
    /// automatic backups go on failing after the change of version; only a newer complete one may take its place.
    /// </summary>
    /// <param name="encrypt">Whether the backups are encrypted, as a host's are.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void TheNewestCompleteBackupOfAnOlderVersionStaysWhateverItsAge(bool encrypt)
    {
        BackupCrypto.EnvKeyOverrideForTests = NewKey();
        const string withData = "{\"Format\":2,\"Databases\":[\"hnmo\",\"hnmo_s9\"],\"EntrySha256\":{\"database.sql\":\"00\"},\"Manual\":false}";
        var complete = this.WriteArchive("hnmo-backup-20250101-040000.zip", Day.AddDays(-720), withData, encrypt);
        for (var d = 1; d <= 30; d++)
        {
            this.WriteArchive($"hnmo-backup-old{d}.zip", Day.AddDays(-d), AutomaticManifest, encrypt);
        }

        for (var d = 0; d < 40; d++)
        {
            this.WriteArchive($"hnmo-backup-new{d}.zip", Day.AddDays(d), AutomaticManifest, encrypt);
            ControlOperations.ApplyBackupRetention(this._saveDir);
            Assert.That(File.Exists(complete), Is.True, $"{d} days after the change of version");
        }

        for (var d = 40; d < 160; d++)
        {
            this.WriteArchive($"hnmo-backup-good{d}.zip", Day.AddDays(d), withData, encrypt);
        }

        ControlOperations.ApplyBackupRetention(this._saveDir);
        Assert.That(File.Exists(complete), Is.False, "newer complete ones took its place");
        Assert.That(File.Exists(Path.Combine(this._saveDir, "backups", "hnmo-backup-good159.zip")), Is.True);
    }

    /// <summary>Verifies backup zip + restore round-trip and disk usage reporting.</summary>
    [Test]
    public void CreatesBackupRestoresSaveAndReportsDiskUsage()
    {
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings { MaxLogDays = 21, DbLogRetentionDays = 90, LowDiskWarningMb = 1024 });
        var reloaded = MaintenanceSettings.Load(this._saveDir);
        Assert.That(reloaded.MaxLogDays, Is.EqualTo(21));

        var statePath = Path.Combine(this._saveDir, "hnmo-state.json");
        File.WriteAllText(statePath, "{\"v\":1,\"sections\":{\"missions\":\"ok\"}}");
        var sqlSource = Path.Combine(this._tempDir, "dump.sql");
        File.WriteAllText(sqlSource, "-- SQL DUMP");

        var backup = ControlOperations.CreateBackupZip(this._saveDir, sqlSource);
        Assert.That(backup.FileName, Does.EndWith(".zip"));

        File.WriteAllText(statePath, "{\"corrupted\":true}");
        var extractedSql = ControlOperations.RestoreBackupZip(this._saveDir, backup.FileName);
        Assert.That(extractedSql, Is.Not.Null);
        Assert.That(File.ReadAllText(extractedSql!), Is.EqualTo("-- SQL DUMP"));
        Assert.That(File.ReadAllText(statePath), Does.Contain("\"missions\":\"ok\""));

        var disk = ControlOperations.GetDiskUsage(this._saveDir, lowDiskWarningMb: 1024);
        Assert.That(disk.SaveBytes, Is.Not.Null.And.GreaterThan(0));
        Assert.That(disk.BackupsBytes, Is.Not.Null.And.GreaterThan(0));
    }

    /// <summary>
    /// Verifies old chat/audit logs are exported into a readable <c>.json.gz</c> archive BEFORE the delete callback runs.
    /// </summary>
    [Test]
    public void ExportsCompressedArchiveBeforeDeletingOldDbLogs()
    {
        var archiveDir = Path.Combine(this._saveDir, "archives");
        var cutoff = new DateTime(2026, 8, 18, 0, 0, 0, DateTimeKind.Utc);
        var deleted = false;
        var chats = new[] { new { Sender = "Alice", Text = "old message", TimeUtc = cutoff.AddDays(-5) } };
        var audits = new[] { new { Username = "admin", Action = "Save", StartedAtUtc = cutoff.AddDays(-2) } };

        var res = PostgresDbLogRetentionStore.ExportBeforeDelete(
            archiveDir,
            cutoff,
            chats,
            audits,
            () => deleted = true);

        Assert.That(deleted, Is.True);
        Assert.That(res.DeletedChatRows, Is.EqualTo(1));
        Assert.That(res.DeletedAuditRows, Is.EqualTo(1));
        Assert.That(res.ExportArchivePath, Is.Not.Null.And.Exist);

        using var fs = File.OpenRead(res.ExportArchivePath!);
        using var gzip = new GZipStream(fs, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gzip);
        Assert.That(doc.RootElement.GetProperty("chatLogs").GetArrayLength(), Is.EqualTo(1));
        Assert.That(doc.RootElement.GetProperty("auditEntries").GetArrayLength(), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies two manual backups on the same Sydney day (covering S6.3, S9, Arena, Classic) are BOTH preserved by
    /// <see cref="ControlOperations.ApplyBackupRetention"/>, while older same-day automatic backups are still pruned.
    /// </summary>
    [Test]
    public void PreservesSameDayManualBackupsWhileApplyingAutomaticRetention()
    {
        var dumpPath = Path.Combine(this._tempDir, "multi-realm.sql");
        File.WriteAllText(
            dumpPath,
            "-- HNMO_DB_BEGIN hnmo\nSELECT 1;\n-- HNMO_DB_END hnmo\n"
            + "-- HNMO_DB_BEGIN hnmo_s9\nSELECT 1;\n-- HNMO_DB_END hnmo_s9\n"
            + "-- HNMO_DB_BEGIN hnmo_arena\nSELECT 1;\n-- HNMO_DB_END hnmo_arena\n"
            + "-- HNMO_DB_BEGIN hnmo_classic\nSELECT 1;\n-- HNMO_DB_END hnmo_classic\n");

        var dayBase = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(11));
        var manual1 = ControlOperations.CreateBackupZip(this._saveDir, dumpPath, dayBase, isManual: true);
        var manual2 = ControlOperations.CreateBackupZip(this._saveDir, dumpPath, dayBase.AddHours(2), isManual: true);
        var autoOld = ControlOperations.CreateBackupZip(this._saveDir, dumpPath, dayBase.AddHours(1), isManual: false);
        var autoNew = ControlOperations.CreateBackupZip(this._saveDir, dumpPath, dayBase.AddHours(3), isManual: false);

        var backupsDir = Path.Combine(this._saveDir, "backups");
        File.SetLastWriteTimeUtc(Path.Combine(backupsDir, manual1.FileName), dayBase.UtcDateTime);
        File.SetLastWriteTimeUtc(Path.Combine(backupsDir, autoOld.FileName), dayBase.AddHours(1).UtcDateTime);
        File.SetLastWriteTimeUtc(Path.Combine(backupsDir, manual2.FileName), dayBase.AddHours(2).UtcDateTime);
        File.SetLastWriteTimeUtc(Path.Combine(backupsDir, autoNew.FileName), dayBase.AddHours(3).UtcDateTime);

        var summary = ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);

        Assert.That(File.Exists(Path.Combine(backupsDir, manual1.FileName)), Is.True);
        Assert.That(File.Exists(Path.Combine(backupsDir, manual2.FileName)), Is.True);
        Assert.That(File.Exists(Path.Combine(backupsDir, autoNew.FileName)), Is.True);
        Assert.That(File.Exists(Path.Combine(backupsDir, autoOld.FileName)), Is.False);
        Assert.That(summary.RemovedCount, Is.EqualTo(1));
        Assert.That(summary.TotalKept, Is.EqualTo(3));

        Assert.That(ControlOperations.IsManualBackup(Path.Combine(backupsDir, manual1.FileName)), Is.True);
        Assert.That(ControlOperations.IsManualBackup(Path.Combine(backupsDir, manual2.FileName)), Is.True);
        Assert.That(ControlOperations.IsManualBackup(Path.Combine(backupsDir, autoNew.FileName)), Is.False);

        var expectedRealms = new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" };
        Assert.That(ControlOperations.ReadBackupDatabases(Path.Combine(backupsDir, manual1.FileName)), Is.EqualTo(expectedRealms));
        Assert.That(ControlOperations.ReadBackupDatabases(Path.Combine(backupsDir, manual2.FileName)), Is.EqualTo(expectedRealms));
    }

    /// <summary>
    /// Verifies that retention never deletes an encrypted manual backup: neither when it can be read, nor when its key
    /// isn't available. An encrypted automatic backup of the same day is still pruned when it can be read.
    /// </summary>
    /// <param name="keyAvailable">Whether the key of the older backups is available during the retention.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void EncryptedManualBackupSurvivesRetention(bool keyAvailable)
    {
        var backupsDir = Path.Combine(this._saveDir, "backups");
        var dayBase = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(11));
        var otherKey = RandomNumberGenerator.GetBytes(32);

        string Create(int hour, bool isManual, byte[]? key)
        {
            var stamp = dayBase.AddHours(hour);
            var info = ControlOperations.CreateBackupZip(this._saveDir, databaseDumpSqlPath: null, stamp, encrypt: true, encryptionKey: key, isManual: isManual);
            var path = Path.Combine(backupsDir, info.FileName);
            Assert.That(BackupCrypto.IsEncryptedFile(path), Is.True);
            File.SetLastWriteTimeUtc(path, stamp.UtcDateTime);
            return path;
        }

        var manual = Create(0, isManual: true, keyAvailable ? null : otherKey);
        var autoOld = Create(1, isManual: false, null);
        var autoNew = Create(2, isManual: false, null);

        // The second run has to come to the same result as the first one.
        for (var run = 0; run < 2; run++)
        {
            ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 1, keepWeekly: 0, keepMonthly: 0);
            Assert.That(File.Exists(manual), Is.True);
            Assert.That(File.Exists(autoOld), Is.False);
            Assert.That(File.Exists(autoNew), Is.True);
        }

        Assert.That(ControlOperations.IsManualBackup(manual), Is.EqualTo(keyAvailable));
        Assert.That(ControlOperations.ReadBackupContents(manual, keyAvailable ? null : otherKey)!.Manual, Is.True);
    }

    /// <summary>Two encrypted manual backups of the same day stay, however often retention runs.</summary>
    [Test]
    public void EncryptedManualBackupsOfTheSameDaySurviveRepeatedRetention()
    {
        var first = this.CreateBackup(Day, isManual: true);
        var second = this.CreateBackup(Day.AddHours(1), isManual: true);
        for (var run = 0; run < 4; run++)
        {
            var automatic = this.CreateBackup(Day.AddHours(2 + run), isManual: false);
            this.KeepOnlyNewestDay();
            Assert.That(this.RemainingBackups(), Is.EquivalentTo(new[] { first, second, automatic }), $"Run {run}");
        }
    }

    /// <summary>Encrypted automatic backups are pruned like plain ones.</summary>
    /// <param name="encrypt">Whether the backups are encrypted.</param>
    [Test]
    public void AutomaticBackupsArePruned([Values] bool encrypt)
    {
        this.CreateBackup(Day.AddDays(-1), isManual: false, encrypt);
        this.CreateBackup(Day, isManual: false, encrypt);
        var newest = this.CreateBackup(Day.AddHours(1), isManual: false, encrypt);

        this.KeepOnlyNewestDay();

        Assert.That(this.RemainingBackups(), Is.EqualTo(new[] { newest }));
    }

    /// <summary>
    /// Backups whose key isn't here are kept, also when they were classified before with their own key. When the key is
    /// back, they are classified and restored correctly. Retention never creates a key.
    /// </summary>
    /// <param name="hasOtherKey">Whether there is another key meanwhile, or none.</param>
    [Test]
    public void BackupsOfAnotherKeyAreKeptUntilTheirKeyIsBack([Values] bool hasOtherKey)
    {
        var firstKey = NewKey();
        BackupCrypto.EnvKeyOverrideForTests = firstKey;
        var state = Path.Combine(this._saveDir, "hnmo-state.json");
        File.WriteAllText(state, "{\"v\":1}");
        var manual = this.CreateBackup(Day.AddDays(-2), isManual: true);
        var older = this.CreateBackup(Day.AddDays(-1), isManual: false);
        var newest = this.CreateBackup(Day, isManual: false);
        var all = new[] { manual, older, newest };
        ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);
        Assert.That(this.RemainingBackups(), Is.EquivalentTo(all));

        BackupCrypto.EnvKeyOverrideForTests = hasOtherKey ? NewKey() : null;
        this.KeepOnlyNewestDay();
        this.KeepOnlyNewestDay();
        Assert.That(this.RemainingBackups(), Is.EquivalentTo(all));
        Assert.That(File.Exists(BackupCrypto.KeyFilePathOverrideForTests), Is.False);

        BackupCrypto.EnvKeyOverrideForTests = firstKey;
        this.KeepOnlyNewestDay();
        Assert.That(this.RemainingBackups(), Is.EquivalentTo(new[] { manual, newest }));

        File.WriteAllText(state, "{\"v\":2}");
        ControlOperations.RestoreBackupZip(this._saveDir, Path.GetFileName(manual));
        Assert.That(File.ReadAllText(state), Is.EqualTo("{\"v\":1}"));
    }

    /// <summary>A file which took the place of a classified one is looked at again, even with the same size and time.</summary>
    [Test]
    public void ReplacedBackupIsClassifiedAgain()
    {
        BackupCrypto.EnvKeyOverrideForTests = NewKey();
        var replaced = this.WriteArchive("a.zip", Day.AddDays(-1), AutomaticManifest, encrypt: true);
        var newest = this.WriteArchive("b.zip", Day, AutomaticManifest, encrypt: true);
        ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);
        var before = new FileInfo(replaced);
        var (size, time) = (before.Length, before.LastWriteTimeUtc);

        this.WriteArchive("a.zip", Day.AddDays(-1), ManualManifest, encrypt: true);

        var after = new FileInfo(replaced);
        Assert.That((after.Length, after.LastWriteTimeUtc), Is.EqualTo((size, time)));
        this.KeepOnlyNewestDay();
        Assert.That(this.RemainingBackups(), Is.EquivalentTo(new[] { replaced, newest }));
    }

    /// <summary>A backup which can't be read is never deleted, and it doesn't take the place of an automatic one.</summary>
    /// <param name="damage">What is wrong with it.</param>
    /// <param name="encrypt">Whether it's encrypted.</param>
    [TestCase(Damage.Ciphertext, true)]
    [TestCase(Damage.Tag, true)]
    [TestCase(Damage.EnvelopeVersion, true)]
    [TestCase(Damage.MissingManifest, true)]
    [TestCase(Damage.MalformedManifest, true)]
    [TestCase(Damage.UnknownFormat, true)]
    [TestCase(Damage.NoFormat, true)]
    [TestCase(Damage.Ciphertext, false)]
    [TestCase(Damage.MissingManifest, false)]
    [TestCase(Damage.MalformedManifest, false)]
    [TestCase(Damage.UnknownFormat, false)]
    [TestCase(Damage.NoFormat, false)]
    public void UnreadableBackupIsNeverDeleted(Damage damage, bool encrypt)
    {
        BackupCrypto.EnvKeyOverrideForTests = NewKey();
        var manifest = damage switch
        {
            Damage.MissingManifest => null,
            Damage.MalformedManifest => "{\"Format\":2,",
            Damage.UnknownFormat => "{\"Format\":99,\"Databases\":[],\"Manual\":false}",
            Damage.NoFormat => "{}",
            _ => AutomaticManifest,
        };
        var old = this.WriteArchive("old.zip", Day.AddDays(-400), manifest, encrypt);
        var sameDay = this.WriteArchive("same-day.zip", Day.AddHours(2), manifest, encrypt);
        foreach (var path in new[] { old, sameDay })
        {
            DamageFile(path, damage);
        }

        this.WriteArchive("automatic-older.zip", Day, AutomaticManifest, encrypt);
        var automatic = this.WriteArchive("automatic.zip", Day.AddHours(1), AutomaticManifest, encrypt);
        for (var run = 0; run < 3; run++)
        {
            this.KeepOnlyNewestDay();
            Assert.That(this.RemainingBackups(), Is.EquivalentTo(new[] { old, sameDay, automatic }), $"Run {run}");
        }
    }

    /// <summary>Manual and unreadable backups don't use up the daily, weekly or monthly places of the automatic ones.</summary>
    [Test]
    public void KeptBackupsDoNotUsePlacesOfAutomaticBackups()
    {
        BackupCrypto.EnvKeyOverrideForTests = NewKey();
        for (var day = 0; day < 120; day++)
        {
            this.WriteArchive($"automatic-{day:D3}.zip", Day.AddDays(-day), AutomaticManifest, encrypt: true);
        }

        var backupsDir = Path.Combine(this._saveDir, "backups");
        var copyDir = Path.Combine(this._tempDir, "with-kept", "backups");
        Directory.CreateDirectory(copyDir);
        foreach (var file in new DirectoryInfo(backupsDir).GetFiles())
        {
            File.SetLastWriteTimeUtc(file.CopyTo(Path.Combine(copyDir, file.Name)).FullName, file.LastWriteTimeUtc);
        }

        ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);
        var expected = this.RemainingBackups().Select(Path.GetFileName).ToList();
        Assert.That(expected, Has.Count.InRange(7, 14));

        // The same automatic backups again, with newer ones of the same days which are kept anyway.
        this._saveDir = Path.GetDirectoryName(copyDir)!;
        for (var day = 0; day < 120; day += 2)
        {
            this.WriteArchive($"kept-manual-{day:D3}.zip", Day.AddDays(-day).AddHours(1), ManualManifest, encrypt: true);
            DamageFile(this.WriteArchive($"kept-damaged-{day:D3}.zip", Day.AddDays(-day).AddHours(2), AutomaticManifest, encrypt: true), Damage.Ciphertext);
        }

        ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 7, keepWeekly: 4, keepMonthly: 3);
        var remaining = this.RemainingBackups().Select(path => Path.GetFileName(path)!).ToList();
        Assert.That(remaining.Where(name => name.StartsWith("automatic", StringComparison.Ordinal)), Is.EquivalentTo(expected));
        Assert.That(remaining.Count(name => name.StartsWith("kept", StringComparison.Ordinal)), Is.EqualTo(120));
    }

    /// <summary>The manual flag is written into the manifest of format 2 and read again.</summary>
    /// <param name="isManual">The flag.</param>
    /// <param name="encrypt">Whether the backup is encrypted.</param>
    [Test]
    public void ManualFlagSurvivesFormatTwo([Values] bool isManual, [Values] bool encrypt)
    {
        var path = this.CreateBackup(Day, isManual, encrypt);

        var contents = ControlOperations.ReadBackupContents(path)!;
        Assert.That(contents.Format, Is.EqualTo(2));
        Assert.That(contents.Manual, Is.EqualTo(isManual));
        Assert.That(ControlOperations.IsManualBackup(path), Is.EqualTo(isManual));
    }

    /// <summary>A readable manifest from before the manual flag is the one of an automatic backup.</summary>
    /// <param name="encrypt">Whether the backups are encrypted.</param>
    [Test]
    public void OldManifestWithoutManualFlagIsAutomatic([Values] bool encrypt)
    {
        BackupCrypto.EnvKeyOverrideForTests = NewKey();
        const string OldManifest = "{\"Format\":1,\"Databases\":[\"hnmo\"]}";
        this.WriteArchive("a.zip", Day, OldManifest, encrypt);
        var newest = this.WriteArchive("b.zip", Day.AddHours(1), OldManifest, encrypt);

        this.KeepOnlyNewestDay();

        Assert.That(this.RemainingBackups(), Is.EqualTo(new[] { newest }));
    }

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes));

    private static void DamageFile(string path, Damage damage)
    {
        var time = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);
        switch (damage)
        {
            case Damage.Ciphertext when BackupCrypto.IsEncrypted(bytes):
                bytes[^1] ^= 1;
                break;
            case Damage.Ciphertext:
                bytes = bytes[..(bytes.Length / 2)];
                break;
            case Damage.EnvelopeVersion:
                bytes[8] = 99;
                break;
            case Damage.Tag:
                bytes[8 + 1 + 12] ^= 1;
                break;
        }

        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, time);
    }

    private string CreateBackup(DateTimeOffset time, bool isManual, bool encrypt = true)
    {
        var info = ControlOperations.CreateBackupZip(this._saveDir, databaseDumpSqlPath: null, time, encrypt, isManual: isManual);
        var path = Path.Combine(this._saveDir, "backups", info.FileName);
        Assert.That(BackupCrypto.IsEncryptedFile(path), Is.EqualTo(encrypt));
        File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        return path;
    }

    private string WriteArchive(string name, DateTimeOffset time, string? manifest, bool encrypt = false)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var save = new StreamWriter(zip.CreateEntry("save/hnmo-state.json", CompressionLevel.NoCompression).Open()))
            {
                save.Write("{\"v\":1}");
            }

            if (manifest is not null)
            {
                using var contents = new StreamWriter(zip.CreateEntry(ControlOperations.BackupContentsEntryName, CompressionLevel.NoCompression).Open());
                contents.Write(manifest);
            }
        }

        var bytes = memory.ToArray();
        var path = Path.Combine(this._saveDir, "backups", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, encrypt ? BackupCrypto.Encrypt(bytes, BackupCrypto.TryResolveKey()!, BackupCrypto.BackupZipContext) : bytes);
        File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        return path;
    }

    private void KeepOnlyNewestDay() => ControlOperations.ApplyBackupRetention(this._saveDir, keepDaily: 1, keepWeekly: 0, keepMonthly: 0);

    private string[] RemainingBackups() => Directory.GetFiles(Path.Combine(this._saveDir, "backups"));

    /// <summary>
    /// Verifies <see cref="ControlOperations.GetDiskUsage"/> marks folders with denied permissions as unknown
    /// (<see langword="null"/>) instead of reporting <c>0</c> or throwing <see cref="UnauthorizedAccessException"/> on <c>/api/control/status</c>.
    /// </summary>
    [Test]
    public void GetDiskUsageMarksInaccessibleFoldersUnknownWithoutThrowing()
    {
        var settingsPath = Path.Combine(this._saveDir, "hnmo-settings.json");
        var backupsDir = Path.Combine(this._saveDir, "backups");
        var backupFilePath = Path.Combine(backupsDir, "backup.zip");
        var s6Dir = Path.Combine(this._saveDir, "s6");
        var lockedStatePath = Path.Combine(s6Dir, "hnmo-state.json");
        var lockedLogPath = Path.Combine(this._logDir, "server.log");
        Directory.CreateDirectory(backupsDir);
        Directory.CreateDirectory(s6Dir);
        File.WriteAllBytes(settingsPath, new byte[256]);
        File.WriteAllBytes(backupFilePath, new byte[128]);
        File.WriteAllBytes(lockedStatePath, new byte[512]);
        File.WriteAllBytes(lockedLogPath, new byte[64]);

        if (OperatingSystem.IsWindows())
        {
            var identity = WindowsIdentity.GetCurrent().User!;
            var s6Deny = DenyDirectoryAccessWindows(s6Dir, identity);
            var logsDeny = DenyDirectoryAccessWindows(this._logDir, identity);
            try
            {
                var disk = ControlOperations.GetDiskUsage(this._saveDir, lowDiskWarningMb: 1024);
                Assert.That(disk.SaveBytes, Is.Null);
                Assert.That(disk.LogsBytes, Is.Null);
                Assert.That(disk.BackupsBytes, Is.EqualTo(128L));
                Assert.That(disk.DatabaseBytes, Is.EqualTo(0L));
            }
            finally
            {
                RestoreDirectoryAccessWindows(this._logDir, logsDeny);
                RestoreDirectoryAccessWindows(s6Dir, s6Deny);
            }
        }
        else
        {
            File.SetUnixFileMode(s6Dir, UnixFileMode.None);
            File.SetUnixFileMode(this._logDir, UnixFileMode.None);
            try
            {
                var disk = ControlOperations.GetDiskUsage(this._saveDir, lowDiskWarningMb: 1024);
                Assert.That(disk.SaveBytes, Is.Null);
                Assert.That(disk.LogsBytes, Is.Null);
                Assert.That(disk.BackupsBytes, Is.EqualTo(128L));
                Assert.That(disk.DatabaseBytes, Is.EqualTo(0L));
            }
            finally
            {
                File.SetUnixFileMode(this._logDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.SetUnixFileMode(s6Dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileSystemAccessRule DenyDirectoryAccessWindows(string directoryPath, IdentityReference identity)
    {
        var rule = new FileSystemAccessRule(
            identity,
            FileSystemRights.ListDirectory | FileSystemRights.ReadData | FileSystemRights.WriteData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Synchronize,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Deny);
        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);
        return rule;
    }

    [SupportedOSPlatform("windows")]
    private static void RestoreDirectoryAccessWindows(string directoryPath, FileSystemAccessRule rule)
    {
        var info = new DirectoryInfo(directoryPath);
        var security = info.GetAccessControl();
        security.RemoveAccessRule(rule);
        info.SetAccessControl(security);
    }
}
