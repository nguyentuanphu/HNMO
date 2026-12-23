// <copyright file="ControlServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Interfaces;

/// <summary>
/// Unit tests for <see cref="ControlOperations"/>.
/// </summary>
[TestFixture]
public class ControlServiceTests
{
    private string _tempDir = string.Empty;
    private string? _previousKeyFileOverride;
    private bool _previousIgnoreEnv;

    /// <summary>
    /// Creates a temporary save directory for each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-control-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;
    }

    /// <summary>
    /// Cleans up the temporary save directory after each test.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.IgnoreEnvForTests = this._previousIgnoreEnv;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that backups include save files + SQL dump, exclude logs/backups/database,
    /// use Sydney time in the filename, and restore cleanly.
    /// </summary>
    [Test]
    public void BackupAndRestoreRoundTrip()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(Path.Combine(saveDir, "logs"));
        Directory.CreateDirectory(Path.Combine(saveDir, "database"));
        File.WriteAllText(Path.Combine(saveDir, "hnmo-settings.json"), """{"WebPort":8080}""");
        File.WriteAllText(Path.Combine(saveDir, "logs", "server.log"), "ignored-log");
        File.WriteAllText(Path.Combine(saveDir, "database", "PG_VERSION"), "16");

        var sqlDump = Path.Combine(this._tempDir, "dump.sql");
        File.WriteAllText(sqlDump, "-- sql dump");

        // 2026-11-16T00:00:00Z = 2026-11-16 11:00:00 AEDT (Sydney)
        var utc = new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        var backup = ControlOperations.CreateBackupZip(saveDir, sqlDump, utc);

        Assert.That(backup.FileName, Is.EqualTo("hnmo-backup-20261116-110000.zip"));
        Assert.That(backup.CreatedSydney, Is.EqualTo("2026-11-16 11:00:00"));

        var list = ControlOperations.ListBackups(saveDir);
        Assert.That(list, Has.Count.EqualTo(1));

        File.WriteAllText(Path.Combine(saveDir, "hnmo-settings.json"), """{"WebPort":9999}""");
        var restoredSql = ControlOperations.RestoreBackupZip(saveDir, backup.FileName);

        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-settings.json")), Does.Contain("8080"));
        Assert.That(restoredSql, Is.Not.Null);
        Assert.That(File.ReadAllText(restoredSql!), Is.EqualTo("-- sql dump"));
    }

    /// <summary>
    /// Verifies that <c>bundle-extract/</c> is excluded from backup creation, restore extraction,
    /// pre-restore snapshots, and snapshot rollback (case-insensitive, forward and back slashes).
    /// </summary>
    [Test]
    public void BundleExtractIsExcludedFromBackupRestoreSnapshotAndRollback()
    {
        Assert.That(ControlOperations.IsLeftOutOfBackup("bundle-extract/HNMO.Startup/lib.dll"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup(@"bundle-extract\HNMO.Startup\lib.dll"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup("BUNDLE-EXTRACT/nested/native.so"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup(@"Bundle-Extract\nested\native.dll"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup("bundle-extract/"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup("bundle-extract"), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup("bundle-extract-notes.txt"), Is.False);

        var saveDir = Path.Combine(this._tempDir, "save");
        var extractSubDir = Path.Combine(saveDir, "bundle-extract", "HNMO.Startup");
        Directory.CreateDirectory(extractSubDir);
        var liveExtractedPath = Path.Combine(extractSubDir, "extracted.dll");
        File.WriteAllText(liveExtractedPath, "live-extracted-v1");
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
        File.WriteAllText(settingsPath, """{"WebPort":8080}""");

        // 1. Backup creation skips save/bundle-extract/**
        var backup = ControlOperations.CreateBackupZip(saveDir, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
        var backupZipPath = Path.Combine(saveDir, "backups", backup.FileName);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(backupZipPath))
        {
            var entryNames = zip.Entries.Select(e => e.FullName).ToList();
            Assert.That(entryNames, Does.Contain("save/hnmo-settings.json"));
            Assert.That(entryNames.Any(n => n.StartsWith("save/bundle-extract/", StringComparison.OrdinalIgnoreCase)), Is.False);
        }

        // 2. Restore ignores save/bundle-extract/** entries without touching live files
        using (var zip = System.IO.Compression.ZipFile.Open(backupZipPath, System.IO.Compression.ZipArchiveMode.Update))
        {
            // An older backup without checksums; one with checksums is refused already because of the added entries.
            zip.GetEntry(ControlOperations.BackupContentsEntryName)!.Delete();
            var overwriteEntry = zip.CreateEntry("save/bundle-extract/HNMO.Startup/extracted.dll");
            using (var writer = new StreamWriter(overwriteEntry.Open()))
            {
                writer.Write("malicious-overwrite");
            }

            var upperEntry = zip.CreateEntry("save/BUNDLE-EXTRACT/injected.dll");
            using (var writer = new StreamWriter(upperEntry.Open()))
            {
                writer.Write("injected-upper");
            }

            var backslashEntry = zip.CreateEntry(@"save/bundle-extract\backslash.dll");
            using (var writer = new StreamWriter(backslashEntry.Open()))
            {
                writer.Write("injected-backslash");
            }
        }

        File.WriteAllText(settingsPath, """{"WebPort":9999}""");
        ControlOperations.RestoreBackupZip(saveDir, backup.FileName, InstallIdChoice.NotGiven, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.ReadAllText(settingsPath), Does.Contain("8080"));
        Assert.That(File.ReadAllText(liveExtractedPath), Is.EqualTo("live-extracted-v1"));
        Assert.That(File.Exists(Path.Combine(saveDir, "bundle-extract", "injected.dll")), Is.False);
        Assert.That(File.Exists(Path.Combine(saveDir, "bundle-extract", "backslash.dll")), Is.False);

        // 3. Snapshot creation skips save/bundle-extract/** and rollback neither deletes nor overwrites live files
        var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(saveDir, out _);
        var snapCount = ControlOperations.SnapshotLiveSaveFiles(saveDir, runDir);
        Assert.That(snapCount, Is.EqualTo(1));
        Assert.That(Directory.Exists(Path.Combine(runDir, "save", "bundle-extract")), Is.False);

        // Even if a snapshot contains bundle-extract/** entries, rollback must leave live files untouched.
        var snapExtractDir = Path.Combine(runDir, "save", "bundle-extract", "HNMO.Startup");
        Directory.CreateDirectory(snapExtractDir);
        File.WriteAllText(Path.Combine(snapExtractDir, "extracted.dll"), "stale-snapshot-dll");
        File.WriteAllText(Path.Combine(snapExtractDir, "extra.dll"), "stale-extra-dll");

        var emptyBundleDir = Path.Combine(saveDir, "bundle-extract", "empty-sub");
        Directory.CreateDirectory(emptyBundleDir);
        File.WriteAllText(settingsPath, """{"WebPort":7777}""");

        ControlOperations.RollbackLiveSaveFilesFromSnapshot(saveDir, runDir);
        Assert.That(File.ReadAllText(settingsPath), Does.Contain("8080"));
        Assert.That(File.ReadAllText(liveExtractedPath), Is.EqualTo("live-extracted-v1"));
        Assert.That(File.Exists(Path.Combine(extractSubDir, "extra.dll")), Is.False);
        Assert.That(Directory.Exists(emptyBundleDir), Is.True);
    }

    /// <summary>
    /// A version is newer by its number, not by its date: a release that was tested for days is published long after it
    /// was built, and a tester runs a newer version than the public one.
    /// </summary>
    /// <param name="installed">The version that runs.</param>
    /// <param name="isNewer">Whether 1.0.10 is an update for it.</param>
    [TestCase("1.0.9", true)]
    [TestCase("1.0.10", false)]
    [TestCase("1.0.11", false)]
    public void ParseReleaseComparesVersionNumbers(string installed, bool isNewer)
    {
        const string Json = """{"tag_name":"1.0.10","published_at":"2027-01-10T01:00:00Z"}""";
        Assert.That(ControlOperations.ParseRelease(Json, "HNMO-001-20261230", installed).IsUpdateAvailable, Is.EqualTo(isNewer));
    }

    /// <summary>
    /// Verifies that the hub's release JSON is parsed with Sydney time and compared against local build stamp, and that
    /// no link is made up when the release has none.
    /// </summary>
    [Test]
    public void ParseReleaseDetectsNewerVersion()
    {
        var json = """
            {
              "tag_name": "hnmo-20261120",
              "published_at": "2026-11-20T01:00:00Z",
              "body": "Bug fixes",
              "html_url": "https://downloads.example/HNMO.zip"
            }
            """;

        var result = ControlOperations.ParseRelease(json, "HNMO-001-20261116");
        Assert.That(result.LatestTag, Is.EqualTo("hnmo-20261120"));
        Assert.That(result.IsUpdateAvailable, Is.True);
        Assert.That(result.PublishedAtSydney, Is.EqualTo("2026-11-20 12:00:00"));
        Assert.That(result.DownloadUrl, Is.EqualTo("https://downloads.example/HNMO.zip"));
        Assert.That(ControlOperations.ParseRelease("""{"tag_name":"v1"}""", null).DownloadUrl, Is.Empty, "no link of its own");
    }
}
