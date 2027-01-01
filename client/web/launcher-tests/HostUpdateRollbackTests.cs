// <copyright file="HostUpdateRollbackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Threading;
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

    /// <summary>The old program is back when the new one can't be put in place.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ApplyAndVerifyAsync_NewVersionCannotBePlaced_BringsTheOldOneBackAsync()
    {
        var (root, updates, backup) = this.PrepareSwap("place");

        var result = await HostUpdateJournal.ApplyAndVerifyAsync(root, updates, Path.Combine(root, "missing"), "1.0.9", "1.1.0", backup, _ => Task.FromResult(true));

        Assert.Multiple(() =>
        {
            Assert.That(result.RolledBack, Is.True);
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "version")), Is.EqualTo("old"));
            Assert.That(HostUpdateJournal.ReadJournal(updates)?.Phase, Is.EqualTo(HostUpdateJournalPhases.RolledBack));
        });
    }

    /// <summary>The host is only told that the data was restored when it was, and a cancelled update is still undone.</summary>
    /// <param name="restore">What the way back of the data does.</param>
    /// <param name="cancel">Whether the update is cancelled while the new version is checked.</param>
    /// <param name="restored">Whether the data is restored.</param>
    /// <returns>The test task.</returns>
    [TestCase("works", false, true)]
    [TestCase("works", true, true)]
    [TestCase("fails", false, false)]
    [TestCase("throws", false, false)]
    public async Task ApplyAndVerifyAsync_RolledBack_SaysWhatHappenedToTheDataAsync(string restore, bool cancel, bool restored)
    {
        var (root, updates, backup) = this.PrepareSwap($"{restore}{cancel}");
        var next = Path.Combine(root, "next");
        Directory.CreateDirectory(next);
        File.WriteAllText(Path.Combine(next, "version"), "new");
        using var cancellation = new CancellationTokenSource();

        var result = await HostUpdateJournal.ApplyAndVerifyAsync(
            root,
            updates,
            next,
            "1.0.9",
            "1.1.0",
            backup,
            _ =>
            {
                if (cancel)
                {
                    cancellation.Cancel();
                }

                return Task.FromResult(false);
            },
            token =>
            {
                token.ThrowIfCancellationRequested();
                return restore == "throws" ? throw new IOException("disk") : Task.FromResult(restore == "works");
            },
            dbMigrationStarted: true,
            cancellationToken: cancellation.Token);

        Assert.Multiple(() =>
        {
            Assert.That(result.RolledBack, Is.True);
            Assert.That(File.ReadAllText(Path.Combine(root, "app", "version")), Is.EqualTo("old"));
            Assert.That(result.MessageEn, restored ? Does.Contain("data was restored") : Does.Contain("NOT be restored"));
            Assert.That(HostUpdateJournal.ReadJournal(updates)?.Phase, Is.EqualTo(HostUpdateJournalPhases.RolledBack));
        });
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

    [Test]
    public async Task ApplyAndVerifyAsync_MovePrevBackFails_RestoresDataWritesResultAndNamesAppPrevAsync()
    {
        var (root1, updates1, backup1) = this.PrepareSwap("pre-swap-move-fail");
        string appDir1 = Path.Combine(root1, "app");
        string appPrev1 = Path.Combine(root1, "app.prev");
        string appNext1 = Path.Combine(root1, "app.next");
        Directory.CreateDirectory(appNext1);

        var preOutcome = await HostUpdateJournal.ApplyAndVerifyInternalAsync(
            root1,
            updates1,
            appNext1,
            "1.0.9",
            "1.1.0",
            backup1,
            _ => Task.FromResult(true),
            moveDirectory: (src, dst) =>
            {
                if (src == appNext1 && dst == appDir1)
                {
                    throw new IOException("locked next");
                }

                if (src == appPrev1 && dst == appDir1)
                {
                    throw new IOException("locked app.prev");
                }

                Directory.Move(src, dst);
            },
            rollbackRetryBudget: TimeSpan.FromMilliseconds(20));

        var preLastJson = File.ReadAllText(Path.Combine(updates1, "last.json"));
        Assert.Multiple(() =>
        {
            Assert.That(preOutcome.RolledBack, Is.True);
            Assert.That(preOutcome.MessageEn, Does.Contain("rename the folder app.prev to app"));
            Assert.That(preOutcome.MessageEn, Does.Contain(appPrev1));
            Assert.That(preOutcome.MessageVi, Does.Contain("app.prev"));
            Assert.That(preLastJson, Does.Contain("rolled_back"));
            Assert.That(preLastJson, Does.Contain("app.prev"));
            Assert.That(HostUpdateJournal.ReadJournal(updates1)?.Phase, Is.EqualTo(HostUpdateJournalPhases.RolledBack));
        });

        var (root2, updates2, backup2) = this.PrepareSwap("post-swap-move-fail");
        string appDir2 = Path.Combine(root2, "app");
        string appPrev2 = Path.Combine(root2, "app.prev");
        string appNext2 = Path.Combine(root2, "app.next");
        Directory.CreateDirectory(appNext2);
        bool restored = false;

        var postOutcome = await HostUpdateJournal.ApplyAndVerifyInternalAsync(
            root2,
            updates2,
            appNext2,
            "1.0.9",
            "1.1.0",
            backup2,
            _ => Task.FromResult(false),
            _ =>
            {
                restored = true;
                return Task.FromResult(true);
            },
            dbMigrationStarted: true,
            moveDirectory: (src, dst) =>
            {
                if (src == appPrev2 && dst == appDir2)
                {
                    throw new IOException("locked app.prev");
                }

                Directory.Move(src, dst);
            },
            rollbackRetryBudget: TimeSpan.FromMilliseconds(20));

        var postLastJson = File.ReadAllText(Path.Combine(updates2, "last.json"));
        Assert.Multiple(() =>
        {
            Assert.That(postOutcome.RolledBack, Is.True);
            Assert.That(restored, Is.True);
            Assert.That(postOutcome.MessageEn, Does.Contain("rename the folder app.prev to app"));
            Assert.That(postOutcome.MessageEn, Does.Contain(appPrev2));
            Assert.That(postOutcome.MessageVi, Does.Contain("app.prev"));
            Assert.That(postLastJson, Does.Contain("rolled_back"));
            Assert.That(postLastJson, Does.Contain("app.prev"));
            Assert.That(HostUpdateJournal.ReadJournal(updates2)?.Phase, Is.EqualTo(HostUpdateJournalPhases.RolledBack));
        });
    }

    private (string Root, string Updates, string Backup) PrepareSwap(string name)
    {
        var root = Path.Combine(this._tempDir, name);
        Directory.CreateDirectory(Path.Combine(root, "app"));
        File.WriteAllText(Path.Combine(root, "app", "version"), "old");
        var backup = Path.Combine(root, "backup.dump");
        File.WriteAllText(backup, "backup");
        return (root, Path.Combine(root, "updates"), backup);
    }
}
