// <copyright file="HostUpdateRollbackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class HostUpdateRollbackTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-update-rb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void WatermarkAndDataParity_EnforceAntiRollbackAndRowPreservation()
    {
        string updatesDir = Path.Combine(this._tempDir, "data", "updates");
        var t1 = DateTimeOffset.Parse("2026-12-30T05:00:00Z");
        var t0 = DateTimeOffset.Parse("2026-12-29T05:00:00Z");
        HostUpdateJournal.UpdateWatermark(updatesDir, t1);

        Assert.That(HostUpdateJournal.CheckAntiRollbackWatermark(updatesDir, t1), Is.True);
        Assert.That(HostUpdateJournal.CheckAntiRollbackWatermark(updatesDir, t0), Is.False);

        var before = new HostDataParitySnapshot(AccountCount: 10, CharacterCount: 15, ItemCount: 200);
        Assert.That(HostUpdateJournal.CheckDataParity(before, new HostDataParitySnapshot(10, 15, 200)), Is.True);
        Assert.That(HostUpdateJournal.CheckDataParity(before, new HostDataParitySnapshot(9, 15, 200)), Is.False);
    }

    [Test]
    public async Task ApplyAndVerifyAsync_PositiveSwap_PreservesData_And_NegativePathsRollbackSafely()
    {
        string rootDir = Path.Combine(this._tempDir, "root");
        string appDir = Path.Combine(rootDir, "app");
        string dataDir = Path.Combine(rootDir, "data");
        string updatesDir = Path.Combine(dataDir, "updates");
        string appNext = Path.Combine(this._tempDir, "app.next");

        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(appNext);
        File.WriteAllText(Path.Combine(appDir, "ver.txt"), "1.1.0");
        File.WriteAllText(Path.Combine(dataDir, "player-save.txt"), "keep-me");
        File.WriteAllText(Path.Combine(appNext, "ver.txt"), "1.1.1");

        // Missing backup aborts before swap.
        var missingBackup = await HostUpdateJournal.ApplyAndVerifyAsync(
            rootDir,
            updatesDir,
            appNext,
            "1.1.0",
            "1.1.1",
            Path.Combine(this._tempDir, "missing.hnmo"),
            _ => Task.FromResult(true));
        Assert.That(missingBackup.Succeeded, Is.False);
        Assert.That(missingBackup.Phase, Is.EqualTo(HostUpdateJournalPhases.FailedPreSwap));
        Assert.That(File.ReadAllText(Path.Combine(appDir, "ver.txt")), Is.EqualTo("1.1.0"));

        // Create valid pre-update backup, then fail readiness -> auto-rollback restores app.prev/ and calls DB restore.
        string backupPath = Path.Combine(dataDir, "backups", "pre-update-1.1.0-to-1.1.1.hnmo");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        File.WriteAllText(backupPath, "valid-backup-bytes");

        bool dbRestored = false;
        var rolledBack = await HostUpdateJournal.ApplyAndVerifyAsync(
            rootDir,
            updatesDir,
            appNext,
            "1.1.0",
            "1.1.1",
            backupPath,
            _ => Task.FromResult(false),
            _ =>
            {
                dbRestored = true;
                return Task.FromResult(true);
            },
            dbMigrationStarted: true);

        Assert.That(rolledBack.Succeeded, Is.False);
        Assert.That(rolledBack.RolledBack, Is.True);
        Assert.That(rolledBack.Phase, Is.EqualTo(HostUpdateJournalPhases.RolledBack));
        Assert.That(dbRestored, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(appDir, "ver.txt")), Is.EqualTo("1.1.0"));
        Assert.That(File.ReadAllText(Path.Combine(dataDir, "player-save.txt")), Is.EqualTo("keep-me"));

        // Positive path: new appNext succeeds and commits.
        string appNext2 = Path.Combine(this._tempDir, "app.next2");
        Directory.CreateDirectory(appNext2);
        File.WriteAllText(Path.Combine(appNext2, "ver.txt"), "1.1.1");

        var committed = await HostUpdateJournal.ApplyAndVerifyAsync(
            rootDir,
            updatesDir,
            appNext2,
            "1.1.0",
            "1.1.1",
            backupPath,
            _ => Task.FromResult(true));

        Assert.That(committed.Succeeded, Is.True);
        Assert.That(committed.RolledBack, Is.False);
        Assert.That(committed.Phase, Is.EqualTo(HostUpdateJournalPhases.Committed));
        Assert.That(File.ReadAllText(Path.Combine(appDir, "ver.txt")), Is.EqualTo("1.1.1"));
        Assert.That(File.ReadAllText(Path.Combine(dataDir, "player-save.txt")), Is.EqualTo("keep-me"));
    }
}
