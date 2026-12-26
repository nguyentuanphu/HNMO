// What an update leaves behind in save/updates (bridge/UpdateLeftovers.cs): the downloaded files and the installer go once
// the update is confirmed, the version from before it a week later; nothing goes while an update may still go back or on.
using System.Text.Json;
using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class UpdateLeftoversTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);

    private string _root = string.Empty;
    private string _updates = string.Empty;

    [SetUp]
    public void SetUp()
    {
        UpdateLeftovers.ResetForTest(); // another test class may have "started" an installer
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-leftovers-" + Guid.NewGuid().ToString("N"));
        this._updates = Path.Combine(this._root, "save", "updates");
        Directory.CreateDirectory(this._updates);
        this.SetInstalledVersion("1.0.8");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(this._root, recursive: true);

    [Test]
    public void TheOldLicenceFileGoesOnlyWhenItWasTakenOverAndNoOldVersionNeedsIt()
    {
        Directory.CreateDirectory(Path.Combine(this._root, "server"));
        var file = Path.Combine(this._root, FolderLicenceFiles.OldFileName);
        var state = Path.Combine(this._root, "save", HubFolderLimits.StateFileName);
        File.WriteAllText(file, "the licence");
        Assert.That(UpdateLeftovers.RemoveOldLicenceFiles(this._root), Is.Zero, "nobody took it over");

        File.WriteAllText(state, JsonSerializer.Serialize(new { Licence = "the licence", TakenLicenceFile = FolderLicenceFiles.HashOf(File.ReadAllBytes(file)) }));
        this.MakeUpdate("1.0.9", Now.AddMinutes(-5));
        Assert.That(UpdateLeftovers.RemoveOldLicenceFiles(this._root), Is.Zero, "1.0.8 is still there to go back to");

        Directory.Delete(Path.Combine(this._updates, "1.0.9"), recursive: true);
        Assert.That(UpdateLeftovers.RemoveOldLicenceFiles(this._root), Is.Zero, "the second copy isn't written yet");

        FolderLicenceFiles.RenewCopy(state);
        Assert.That(UpdateLeftovers.RemoveOldLicenceFiles(this._root), Is.EqualTo(1));
        Assert.That(File.Exists(file), Is.False);

        File.WriteAllText(file, "another licence put there by the host");
        Assert.That(UpdateLeftovers.RemoveOldLicenceFiles(this._root), Is.Zero);
        Assert.That(File.Exists(file), Is.True);
    }

    [Test]
    public void AConfirmedUpdateLosesItsDownloadsAndItsInstallerAndKeepsTheOldVersionForAWeek()
    {
        this.MakeUpdate("1.0.7", Now.AddDays(-30), backup: false);
        this.MakeUpdate("1.0.8", Now.AddMinutes(-5));
        this.MakeRunner();
        this.Write("host-update.json");
        this.Write("last.json");
        var backups = Path.Combine(this._root, "save", "backups", "hnmo-backup.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(backups)!);
        File.WriteAllText(backups, "save game");

        var cleaned = UpdateLeftovers.Clean(this._root, runsWell: true, Now);

        Assert.That(cleaned.Bytes, Is.GreaterThan(0));
        Assert.That(this.Has("1.0.7", "files"), Is.False);
        Assert.That(this.Has("1.0.8", "files"), Is.False);
        Assert.That(this.Has("runner"), Is.True, "an old version's installer may still wait for this one, and it holds no lock");
        Assert.That(this.Has("1.0.8", "backup", "server", "app.dll"), Is.True, "the version from before stays for a week");
        Assert.That(this.Has("1.0.8", "plan.json") && this.Has("host-update.json") && this.Has("last.json"), Is.True);
        Assert.That(File.Exists(backups), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(this._root, "save", "logs", "update.log")), Does.Contain("MB"));

        Assert.That(UpdateLeftovers.Clean(this._root, runsWell: true, Now), Is.EqualTo((0, 0L)), "nothing left to do");
        UpdateLeftovers.Clean(this._root, runsWell: false, Now.AddHours(1));
        Assert.That(this.Has("runner"), Is.True, "a version which doesn't answer may still be replaced by the one before");
        UpdateLeftovers.Clean(this._root, runsWell: true, Now.AddHours(1));
        Assert.That(this.Has("runner"), Is.False);
        UpdateLeftovers.Clean(this._root, runsWell: true, Now.AddDays(6));
        Assert.That(this.Has("1.0.8", "backup"), Is.True);
        UpdateLeftovers.Clean(this._root, runsWell: false, Now.AddDays(8));
        Assert.That(this.Has("1.0.8", "backup"), Is.True, "a version which doesn't answer now isn't proven good");
        UpdateLeftovers.Clean(this._root, runsWell: true, Now.AddDays(8));
        Assert.That(this.Has("1.0.8", "backup"), Is.False);
    }

    [Test]
    public void ACleaningWhichStoppedHalfWayIsFinishedByTheNextOne()
    {
        this.MakeUpdate("1.0.8", Now.AddMinutes(-5));
        Directory.Move(Path.Combine(this._updates, "1.0.8", "backup"), Path.Combine(this._updates, "1.0.8", "backup.removing"));
        File.Delete(Path.Combine(this._updates, "1.0.8", "files", "aa"));

        UpdateLeftovers.Clean(this._root, runsWell: false, Now);

        Assert.That(this.Has("1.0.8", "backup.removing"), Is.False);
        Assert.That(this.Has("1.0.8", "files"), Is.False);
    }

    [TestCase("journal.jsonl")]
    [TestCase("verify.json")]
    public void NothingGoesWhileAnUpdateMayStillGoBack(string state)
    {
        this.MakeUpdate("1.0.7", Now.AddDays(-30));
        this.MakeUpdate("1.0.8", Now.AddDays(-30));
        this.MakeRunner();
        File.WriteAllText(Path.Combine(this._updates, "1.0.8", state), "{ damaged");

        Assert.That(UpdateLeftovers.Clean(this._root, runsWell: true, Now), Is.EqualTo((0, 0L)));
        Assert.That(this.Has("1.0.7", "files") && this.Has("1.0.8", "files") && this.Has("1.0.8", "backup") && this.Has("runner"), Is.True);
    }

    [Test]
    public void NothingGoesUnderAnInstallerOrAnotherStart()
    {
        this.MakeUpdate("1.0.8", Now.AddDays(-30));
        this.MakeRunner();
        using (UpdateApplier.HoldRunnerLock(Path.Combine(this._updates, "runner")))
        {
            Assert.That(UpdateLeftovers.Clean(this._root, runsWell: true, Now), Is.EqualTo((0, 0L)));
        }

        using (UpdateApplier.HoldStartLock(this._root, TimeSpan.Zero))
        {
            Assert.That(UpdateLeftovers.Clean(this._root, runsWell: true, Now, TimeSpan.Zero), Is.EqualTo((0, 0L)));
        }

        Assert.That(this.Has("1.0.8", "files") && this.Has("1.0.8", "backup") && this.Has("runner"), Is.True);
        UpdateLeftovers.Clean(this._root, runsWell: true, Now);
        Assert.That(this.Has("1.0.8", "files") || this.Has("1.0.8", "backup") || this.Has("runner"), Is.False);
    }

    [Test]
    public void ANewerVersionsDownloadAndUnknownFoldersStay()
    {
        this.MakeUpdate("1.0.8", Now.AddDays(-1));
        this.MakeUpdate("1.0.9", Now.AddDays(-30));
        this.MakeUpdate("my own", Now.AddDays(-30));

        UpdateLeftovers.Clean(this._root, runsWell: true, Now);

        Assert.That(this.Has("1.0.8", "files"), Is.False);
        Assert.That(this.Has("1.0.9", "files", "aa") && this.Has("1.0.9", "backup"), Is.True, "downloaded for the next quiet time");
        Assert.That(this.Has("my own", "files") && this.Has("my own", "backup"), Is.True);
    }

    [Test]
    public void AFolderWithoutAReadableVersionIsLeftAlone()
    {
        this.MakeUpdate("1.0.8", Now.AddDays(-30));
        File.Delete(Path.Combine(this._root, "version.json"));
        Assert.That(UpdateLeftovers.Clean(this._root, runsWell: true, Now), Is.EqualTo((0, 0L)));
        Assert.That(this.Has("1.0.8", "files"), Is.True);
    }

    [Test]
    public void ALinkIsNeverFollowedOutOfTheUpdates()
    {
        var outside = Path.Combine(this._root, "save", "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "aa"), "the host's own");
        this.MakeUpdate("1.0.8", Now.AddDays(-30));
        var files = Path.Combine(this._updates, "1.0.8", "files");
        Assert.That(DataLayoutMigrationTests.TryCreateDirectoryLink(Path.Combine(files, "inner"), outside), Is.True);
        Assert.That(DataLayoutMigrationTests.TryCreateDirectoryLink(Path.Combine(this._updates, "1.0.7"), outside), Is.True);
        Directory.CreateDirectory(Path.Combine(outside, "files"));

        UpdateLeftovers.Clean(this._root, runsWell: true, Now);

        Assert.That(Directory.Exists(files), Is.False);
        Assert.That(File.Exists(Path.Combine(outside, "aa")) && Directory.Exists(Path.Combine(outside, "files")), Is.True);
    }

    [Test]
    public void TheInstallerOfAnUpdateJustStartedStays()
    {
        this.MakeUpdate("1.0.8", Now.AddDays(-1));
        this.MakeRunner();
        try
        {
            UpdateLeftovers.StartInstaller(() => { });
            UpdateLeftovers.Clean(this._root, runsWell: true, Now);
            Assert.That(this.Has("runner", "HNMO.dll"), Is.True, "it may not hold its lock yet");
        }
        finally
        {
            UpdateLeftovers.ResetForTest();
        }
    }

    [Test]
    public async Task TheRunningVersionCleansOnceItsInstallerEndedAsync()
    {
        this.MakeUpdate("1.0.8", DateTime.UtcNow.AddHours(-2));
        this.MakeRunner();
        var installer = UpdateApplier.HoldRunnerLock(Path.Combine(this._updates, "runner"))!;
        using var stop = new CancellationTokenSource();
        var loop = UpdateLeftovers.KeepCleanAsync(this._root, () => Task.FromResult(true), stop.Token, TimeSpan.FromMilliseconds(100));
        await Task.Delay(500);
        Assert.That(this.Has("1.0.8", "files"), Is.True);
        await installer.DisposeAsync();
        var until = DateTime.UtcNow.AddSeconds(10);
        while ((this.Has("1.0.8", "files") || this.Has("runner")) && DateTime.UtcNow < until)
        {
            await Task.Delay(50);
        }

        await stop.CancelAsync();
        await loop;
        Assert.That(this.Has("1.0.8", "files") || this.Has("runner"), Is.False);
        Assert.That(this.Has("1.0.8", "backup"), Is.True);
    }

    [Test]
    public async Task AFaultInOneLookDoesNotEndTheCleaningAsync()
    {
        this.MakeUpdate("1.0.8", DateTime.UtcNow.AddHours(-2));
        using var stop = new CancellationTokenSource();
        var looks = 0;
        var loop = UpdateLeftovers.KeepCleanAsync(this._root, () => ++looks == 1 ? throw new InvalidOperationException("the look failed") : Task.FromResult(true), stop.Token, TimeSpan.FromMilliseconds(50));
        var until = DateTime.UtcNow.AddSeconds(10);
        while (this.Has("1.0.8", "files") && DateTime.UtcNow < until && !loop.IsFaulted)
        {
            await Task.Delay(50);
        }

        await stop.CancelAsync();
        Assert.That(this.Has("1.0.8", "files"), Is.False);
        await loop;
        Assert.That(File.ReadAllText(Path.Combine(this._root, "save", "logs", "update.log")), Does.Contain("the look failed"));
    }

    private void SetInstalledVersion(string version) => File.WriteAllText(Path.Combine(this._root, "version.json"), JsonSerializer.Serialize(new { version }));

    private bool Has(params string[] path)
    {
        var full = Path.Combine([this._updates, .. path]);
        return File.Exists(full) || Directory.Exists(full);
    }

    private void Write(string name) => File.WriteAllText(Path.Combine(this._updates, name), "{}");

    private void MakeRunner()
    {
        Directory.CreateDirectory(Path.Combine(this._updates, "runner"));
        this.Write(Path.Combine("runner", "HNMO.dll"));
    }

    private void MakeUpdate(string version, DateTime installedUtc, bool backup = true)
    {
        Directory.CreateDirectory(Path.Combine(this._updates, version, "files"));
        this.Write(Path.Combine(version, "files", "aa"));
        this.Write(Path.Combine(version, "files", "bb.part"));
        if (backup)
        {
            Directory.CreateDirectory(Path.Combine(this._updates, version, "backup", "server"));
            this.Write(Path.Combine(version, "backup", "server", "app.dll"));
        }

        this.Write(Path.Combine(version, "plan.json"));
        File.SetLastWriteTimeUtc(Path.Combine(this._updates, version, "plan.json"), installedUtc);
    }
}
