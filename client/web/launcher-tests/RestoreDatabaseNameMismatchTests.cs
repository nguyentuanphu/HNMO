// <copyright file="RestoreDatabaseNameMismatchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

public sealed class RestoreDatabaseNameMismatchTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-restore-mismatch-{Guid.NewGuid():N}");

    public RestoreDatabaseNameMismatchTests()
    {
        Directory.CreateDirectory(Path.Combine(this.tempDir, "backups"));
    }

    public void Dispose()
    {
        if (Directory.Exists(this.tempDir))
        {
            Directory.Delete(this.tempDir, recursive: true);
        }
    }

    [Test]
    public async Task CheckBackupDatabaseNameMismatch_RefusesBackupForDifferentDatabaseName_FromContentsEntryAsync()
    {
        var fileName = "hnmo-backup-other.zip";
        var zipPath = Path.Combine(this.tempDir, "backups", fileName);
        WriteTestBackupZip(
            zipPath,
            contentsDatabases: ["hnmo", "hnmo_arena", "hnmo_classic", "hnmo_s9"],
            sqlText: null);

        var mismatch = await DatabaseRestoreCoordinator.CheckBackupDatabaseNameMismatchAsync(
            this.tempDir,
            fileName,
            "mycustom",
            CancellationToken.None);

        Assert.That(mismatch, Is.Not.Null);
        Assert.That(mismatch!.BackupDatabaseName, Is.EqualTo("hnmo"));
        Assert.That(mismatch.ConfiguredDatabaseName, Is.EqualTo("mycustom"));
        Assert.That(mismatch.CombinedMessage, Does.Contain("hnmo"));
        Assert.That(mismatch.CombinedMessage, Does.Contain("mycustom"));
        Assert.That(mismatch.CombinedMessage, Does.Contain("DatabaseName"));
    }

    [Test]
    public async Task CheckBackupDatabaseNameMismatch_RefusesBackupForDifferentDatabaseName_FromSqlMarkersFallbackAsync()
    {
        var fileName = "hnmo-backup-sql-only.zip";
        var zipPath = Path.Combine(this.tempDir, "backups", fileName);
        WriteTestBackupZip(
            zipPath,
            contentsDatabases: null,
            sqlText: "-- HNMO_DB_BEGIN hnmo_s9\nSELECT 1;\n-- HNMO_DB_END hnmo_s9\n");

        var mismatch = await DatabaseRestoreCoordinator.CheckBackupDatabaseNameMismatchAsync(
            this.tempDir,
            fileName,
            "mycustom",
            CancellationToken.None);

        Assert.That(mismatch, Is.Not.Null);
        Assert.That(mismatch!.BackupDatabaseName, Is.EqualTo("hnmo"));
        Assert.That(mismatch.ConfiguredDatabaseName, Is.EqualTo("mycustom"));
    }

    [Test]
    public async Task CheckBackupDatabaseNameMismatch_AllowsMatchingCustomDatabaseNameAsync()
    {
        var fileName = "mycustom-backup.zip";
        var zipPath = Path.Combine(this.tempDir, "backups", fileName);
        WriteTestBackupZip(
            zipPath,
            contentsDatabases: ["mycustom", "mycustom_s6", "mycustom_s9", "mycustom_arena", "mycustom_classic"],
            sqlText: null);

        var mismatch = await DatabaseRestoreCoordinator.CheckBackupDatabaseNameMismatchAsync(
            this.tempDir,
            fileName,
            "mycustom",
            CancellationToken.None);

        Assert.That(mismatch, Is.Null);
    }

    [Test]
    public async Task CheckBackupDatabaseNameMismatch_AllowsSingleDb108PlainSqlBackupOnCustomDatabaseNameAsync()
    {
        var fileName = "hnmo-108-single.zip";
        var zipPath = Path.Combine(this.tempDir, "backups", fileName);
        WriteTestBackupZip(
            zipPath,
            contentsDatabases: ["hnmo"],
            sqlText: "CREATE TABLE IF NOT EXISTS legacy_108 (v text);\n");

        var mismatch = await DatabaseRestoreCoordinator.CheckBackupDatabaseNameMismatchAsync(
            this.tempDir,
            fileName,
            "mycustom",
            CancellationToken.None);

        Assert.That(mismatch, Is.Null);
    }

    [Test]
    public void BuildCrossDatabaseRestoreMap_RemapsDefaultHnmoAndLegacyClassicToCustomBase()
    {
        var sources = new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "classic" };

        Assert.Throws<InvalidDataException>(() =>
            DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(sources, "mycustom", allowRemap: false));

        var map = DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(sources, "mycustom", allowRemap: true);
        Assert.That(map["hnmo"], Is.EqualTo("mycustom"));
        Assert.That(map["hnmo_s6"], Is.EqualTo("mycustom_s6"));
        Assert.That(map["hnmo_s9"], Is.EqualTo("mycustom_s9"));
        Assert.That(map["hnmo_arena"], Is.EqualTo("mycustom_arena"));
        Assert.That(map["classic"], Is.EqualTo("mycustom_classic"));
    }

    [Test]
    public void BuildCrossDatabaseRestoreMap_RemapsCustomBaseToDifferentCustomBaseAndToDefault()
    {
        var alphaSources = new[] { "alpha", "alpha_s6", "alpha_s9", "alpha_arena", "alpha_classic" };

        var toBeta = DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(alphaSources, "beta", allowRemap: true);
        Assert.That(toBeta["alpha"], Is.EqualTo("beta"));
        Assert.That(toBeta["alpha_s6"], Is.EqualTo("beta_s6"));
        Assert.That(toBeta["alpha_s9"], Is.EqualTo("beta_s9"));
        Assert.That(toBeta["alpha_arena"], Is.EqualTo("beta_arena"));
        Assert.That(toBeta["alpha_classic"], Is.EqualTo("beta_classic"));

        var toDefault = DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(alphaSources, null, allowRemap: true);
        Assert.That(toDefault["alpha"], Is.EqualTo("hnmo"));
        Assert.That(toDefault["alpha_s6"], Is.EqualTo("hnmo_s6"));
        Assert.That(toDefault["alpha_s9"], Is.EqualTo("hnmo_s9"));
        Assert.That(toDefault["alpha_arena"], Is.EqualTo("hnmo_arena"));
        Assert.That(toDefault["alpha_classic"], Is.EqualTo("hnmo_classic"));
    }

    [Test]
    public void BuildCrossDatabaseRestoreMap_RefusesMixedBasesCollisionsAndUnsafeIdentifiers()
    {
        Assert.Throws<InvalidDataException>(() =>
            DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(["alpha", "beta_s6"], "gamma", allowRemap: true));

        Assert.Throws<InvalidDataException>(() =>
            DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(["hnmo_classic", "classic"], "mycustom", allowRemap: true));

        Assert.Throws<InvalidDataException>(() =>
            DatabaseRestoreCoordinator.BuildCrossDatabaseRestoreMap(["bad-db!"], "mycustom", allowRemap: true));
    }

    [Test]
    public void CheckRestoreDiskSpace_RefusesWhenInsufficientAndAllowsWhenEnough()
    {
        var fileName = "space-check.zip";
        var zipPath = Path.Combine(this.tempDir, "backups", fileName);
        File.WriteAllBytes(zipPath, new byte[4 * 1024 * 1024]); // 4 MB backup

        var dbDir = Path.Combine(this.tempDir, "database");
        Directory.CreateDirectory(dbDir);
        File.WriteAllBytes(Path.Combine(dbDir, "pg.bin"), new byte[3 * 1024 * 1024]); // 3 MB current DB

        // Non-zip fallback: Required = 3 + (4 * 4) = 19 MB
        var refused = DatabaseRestoreCoordinator.CheckRestoreDiskSpace(
            this.tempDir,
            fileName,
            freeBytesOverride: 5 * 1024 * 1024,
            hasDatabaseSql: true);
        Assert.That(refused.RequiredBytes, Is.EqualTo(19L * 1024L * 1024L));
        Assert.That(refused.ErrorEn, Does.Contain("19 MB").And.Contain("Nothing was changed"));
        Assert.That(refused.ErrorVi, Does.Contain("19 MB").And.Contain("Chưa có gì bị thay đổi"));

        var allowed = DatabaseRestoreCoordinator.CheckRestoreDiskSpace(
            this.tempDir,
            fileName,
            freeBytesOverride: 20 * 1024 * 1024,
            hasDatabaseSql: true);
        Assert.That(allowed.ErrorEn, Is.Null);
        Assert.That(allowed.ErrorVi, Is.Null);

        // Files-only restore skips database size & SQL room.
        var filesOnly = DatabaseRestoreCoordinator.CheckRestoreDiskSpace(
            this.tempDir,
            fileName,
            freeBytesOverride: 5 * 1024 * 1024,
            hasDatabaseSql: false);
        Assert.That(filesOnly.RequiredBytes, Is.EqualTo(4L * 1024L * 1024L));
        Assert.That(filesOnly.ErrorEn, Is.Null);

        // Real zip uses uncompressed database.sql entry size + headroom.
        var zipName = "compressed.zip";
        var compressedZipPath = Path.Combine(this.tempDir, "backups", zipName);
        var sqlBytes = new string('A', 6 * 1024 * 1024); // 6 MB uncompressed, compresses tiny
        WriteTestBackupZip(compressedZipPath, ["hnmo"], sqlBytes);
        var zipSize = new FileInfo(compressedZipPath).Length;
        var zipCheck = DatabaseRestoreCoordinator.CheckRestoreDiskSpace(
            this.tempDir,
            zipName,
            freeBytesOverride: 1 * 1024 * 1024,
            hasDatabaseSql: true);
        Assert.That(zipCheck.RequiredBytes, Is.EqualTo((3L * 1024L * 1024L) + (2L * 6L * 1024L * 1024L) + zipSize));
        Assert.That(zipCheck.ErrorEn, Is.Not.Null);

        // Real DriveInfo measurement (no override) reports a positive, finite free-space count for this folder's mount.
        var realCheck = DatabaseRestoreCoordinator.CheckRestoreDiskSpace(
            this.tempDir,
            zipName,
            freeBytesOverride: null,
            hasDatabaseSql: true);
        Assert.That(realCheck.AvailableBytes, Is.GreaterThan(0L).And.LessThan(long.MaxValue));
    }

    [Test]
    public async Task RestoreBackupFiles_PreserveLiveDatabaseSettings_StripsKeysAbsentOnLiveOrWhenNoLiveFile()
    {
        var backupsDir = Path.Combine(this.tempDir, "backups");
        var zipName = "settings-strip.zip";
        var zipPath = Path.Combine(backupsDir, zipName);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("save/hnmo-settings.json");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("""{"DatabaseName":"beta_target","SharedHostDatabaseName":"beta_target","WebPort":9999,"Theme":"dark"}""");
        }

        // Case 1: no live hnmo-settings.json -> target-local DB/port keys are stripped, non-local keys kept.
        var settingsPath = Path.Combine(this.tempDir, "hnmo-settings.json");
        Assert.That(File.Exists(settingsPath), Is.False);
        await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
            this.tempDir,
            zipName,
            InstallIdChoice.KeepThisFolder,
            onOpenDatabaseSql: null,
            externalSnapshotRunDirectory: null,
            encryptionKey: null,
            allowLegacyUnverified: true,
            preserveLiveDatabaseSettings: true).ConfigureAwait(false);
        var noLiveJson = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.That(noLiveJson.ContainsKey("DatabaseName"), Is.False);
        Assert.That(noLiveJson.ContainsKey("SharedHostDatabaseName"), Is.False);
        Assert.That(noLiveJson.ContainsKey("WebPort"), Is.False);
        Assert.That(noLiveJson["Theme"]!.GetValue<string>(), Is.EqualTo("dark"));

        // Case 2: live file omits DatabaseName (uses default) and sets WebPort=8181 -> DatabaseName removed, WebPort kept.
        File.WriteAllText(settingsPath, """{"WebPort":8181}""");
        await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
            this.tempDir,
            zipName,
            InstallIdChoice.KeepThisFolder,
            onOpenDatabaseSql: null,
            externalSnapshotRunDirectory: null,
            encryptionKey: null,
            allowLegacyUnverified: true,
            preserveLiveDatabaseSettings: true).ConfigureAwait(false);
        var liveJson = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.That(liveJson.ContainsKey("DatabaseName"), Is.False);
        Assert.That(liveJson.ContainsKey("SharedHostDatabaseName"), Is.False);
        Assert.That(liveJson["WebPort"]!.GetValue<int>(), Is.EqualTo(8181));
    }

    private static void WriteTestBackupZip(string zipPath, string[]? contentsDatabases, string? sqlText)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        if (contentsDatabases is not null)
        {
            var entry = zip.CreateEntry(ControlOperations.BackupContentsEntryName);
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(JsonSerializer.Serialize(new { Databases = contentsDatabases }));
        }

        if (sqlText is not null)
        {
            var sqlEntry = zip.CreateEntry("database.sql");
            using var writer = new StreamWriter(sqlEntry.Open(), new UTF8Encoding(false));
            writer.Write(sqlText);
        }
    }
}
