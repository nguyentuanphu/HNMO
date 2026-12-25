// <copyright file="HostSettingsKeptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// The host's settings file is never written over with default settings: only a file that isn't there gets them. A file
/// which is there but can't be read (damaged, empty, held by another program, not allowed) stays as it is.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HostSettingsKeptTests
{
    private string _folder = null!;
    private string _path = null!;

    /// <summary>Makes a save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-settings-kept").FullName;
        this._path = Path.Combine(this._folder, HostSettingsStore.FileName);
    }

    /// <summary>Removes the save folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, true);

    /// <summary>Without a file, the defaults are written, as at the first start.</summary>
    [Test]
    public void MissingFileGetsTheDefaults()
    {
        var settings = HostSettingsStore.LoadOrMigrate(this._path);

        Assert.That(settings.WebPort, Is.EqualTo(new HostSettings().WebPort));
        Assert.That(HostSettingsStore.TryLoad(this._path), Is.Not.Null);
    }

    /// <summary>A damaged file stays as it is, both when it is read and when something saves afterwards.</summary>
    /// <param name="content">What the file holds.</param>
    [TestCase("{ \"WebPort\": 81")]
    [TestCase("")]
    [TestCase("null")]
    [TestCase("\0\0\0\0\0\0\0\0")]
    public void DamagedFileIsKept(string content)
    {
        File.WriteAllText(this._path, content);

        var read = Assert.Catch<IOException>(() => HostSettingsStore.LoadOrMigrate(this._path));
        var save = Assert.Catch<IOException>(() => HostSettingsStore.Save(this._path, new HostSettings()));

        Assert.That(File.ReadAllText(this._path), Is.EqualTo(content));
        Assert.That(Directory.GetFiles(this._folder), Has.Length.EqualTo(1), "nothing else is left behind");
        foreach (var message in new[] { read!.Message, save!.Message })
        {
            Assert.That(message, Does.Contain(HostSettingsStore.FileName).And.Contain("was not changed").And.Contain("không bị thay đổi"));
        }
    }

    /// <summary>A file which another program holds for a moment is read once it is free.</summary>
    [Test]
    public void FileBusyForAMomentIsRead()
    {
        this.WriteSettings(8123);
        var hold = new FileStream(this._path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var free = Task.Run(() =>
        {
            Thread.Sleep(1500);
            hold.Dispose();
        });

        var settings = HostSettingsStore.LoadOrMigrate(this._path, busyWait: TimeSpan.FromSeconds(20));

        free.GetAwaiter().GetResult();
        Assert.That(settings.WebPort, Is.EqualTo(8123));
    }

    /// <summary>A file which stays held is handled like a damaged one: kept, and said.</summary>
    [Test]
    public void FileHeldOpenIsKept()
    {
        this.WriteSettings(8123);
        using (new FileStream(this._path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Catch<IOException>(() => HostSettingsStore.LoadOrMigrate(this._path));
            Assert.Catch<IOException>(() => HostSettingsStore.Save(this._path, new HostSettings()));
        }

        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8123));
    }

    /// <summary>A file the program isn't allowed to read is kept.</summary>
    [Test]
    [Platform(Exclude = "Win")]
    public void FileWithoutTheRightToReadIsKept()
    {
        if (Environment.UserName == "root")
        {
            Assert.Ignore("root may read everything");
        }

        this.WriteSettings(8123);
        File.SetUnixFileMode(this._path, UnixFileMode.None);

        Assert.Catch<IOException>(() => HostSettingsStore.LoadOrMigrate(this._path));
        Assert.Catch<IOException>(() => HostSettingsStore.Save(this._path, new HostSettings()));

        File.SetUnixFileMode(this._path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8123));
    }

    /// <summary>A good file is still saved over, and a repaired one works again at once.</summary>
    [Test]
    public void RepairedFileWorksAgain()
    {
        File.WriteAllText(this._path, "{");
        Assert.Catch<IOException>(() => HostSettingsStore.LoadOrMigrate(this._path));

        this.WriteSettings(8123, repair: true);
        var settings = HostSettingsStore.LoadOrMigrate(this._path);
        settings.WebPort = 8124;
        HostSettingsStore.Save(this._path, settings);

        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8124));
    }

    /// <summary>
    /// When the file becomes unreadable while HNMO runs, the programs go on with the settings they last read: limits and
    /// seasons don't jump to the defaults. The file still isn't written over.
    /// </summary>
    [Test]
    public void RunningProgramKeepsTheSettingsItLastRead()
    {
        this.WriteSettings(8123);
        Assert.That(HostSettingsStore.LoadOrMigrate(this._path).WebPort, Is.EqualTo(8123));
        File.WriteAllText(this._path, "{ \"WebPort\": 81");

        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8123));
        Assert.That(HostSettingsStore.IsUnreadable(this._path), Is.True);
        Assert.Catch<IOException>(() => HostSettingsStore.Save(this._path, HostSettingsStore.TryLoad(this._path)!));
        Assert.That(File.ReadAllText(this._path), Is.EqualTo("{ \"WebPort\": 81"));
    }

    /// <summary>The admin panel's pages open and show the settings last read; saving says why it doesn't work.</summary>
    [Test]
    public void PanelShowsTheSettingsLastReadAndRefusesToSave()
    {
        var before = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._path);
        try
        {
            this.WriteSettings(8123);
            var service = new HNMO.Web.AdminPanel.Services.HostSettingsService(this._folder);
            Assert.That(service.Load().WebPort, Is.EqualTo(8123));
            File.WriteAllText(this._path, "{");

            var shown = service.Load();
            var refused = Assert.CatchAsync<IOException>(() => service.SaveAsync(shown, null));

            Assert.That(shown.WebPort, Is.EqualTo(8123));
            Assert.That(refused!.Message, Is.EqualTo(HostSettingsUnreadableException.Both));
            Assert.That(File.ReadAllText(this._path), Is.EqualTo("{"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, before);
        }
    }

    /// <summary>
    /// Settings which a page got while the file couldn't be read may be old: they are never saved, even when the file is
    /// good again by then. The database password isn't changed either.
    /// </summary>
    [Test]
    public async Task OldCopyIsNeverSavedAsync()
    {
        var before = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._path);
        try
        {
            var passwords = new Moq.Mock<IDatabasePasswordUpdater>();
            var service = new HNMO.Web.AdminPanel.Services.HostSettingsService(this._folder, passwordUpdater: passwords.Object);
            this.WriteSettings(8123);
            service.Load();
            File.WriteAllText(this._path, "{");
            var old = service.Load();
            this.WriteSettings(8124, repair: true);

            Assert.CatchAsync<IOException>(() => service.SaveAsync(old, "new password"));
            Assert.Catch<IOException>(() => HostSettingsStore.Save(this._path, old));

            Assert.That(passwords.Invocations, Is.Empty);
            Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8124));
            var fresh = service.Load();
            fresh.WebPort = 8125;
            await service.SaveAsync(fresh, null).ConfigureAwait(false);
            Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8125));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, before);
        }
    }

    /// <summary>What was saved last counts as last read.</summary>
    [Test]
    public void SavedSettingsAreTheOnesLastRead()
    {
        this.WriteSettings(8123);
        File.WriteAllText(this._path, "{");

        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8123));
    }

    /// <summary>A file which becomes free between two looks is read; it is never answered with defaults.</summary>
    [Test]
    public void FileWhichBecomesFreeIsNeverAnsweredWithDefaults()
    {
        this.WriteSettings(8123);
        for (var hold = 60; hold <= 180; hold += 10)
        {
            var held = new FileStream(this._path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var free = Task.Run(() =>
            {
                Thread.Sleep(hold);
                held.Dispose();
            });
            try
            {
                Assert.That(HostSettingsStore.LoadOrCreateStrict(this._path).WebPort, Is.EqualTo(8123));
            }
            catch (HostSettingsUnreadableException)
            {
                // Still held: said, not guessed.
            }

            free.GetAwaiter().GetResult();
        }
    }

    /// <summary>Defaults are only written where no file is: one the host puts back meanwhile stays.</summary>
    [Test]
    public void DefaultsNeverReplaceAFilePutBackMeanwhile()
    {
        var before = HostSettingsStore.DefaultsWhenMissing;
        HostSettingsStore.DefaultsWhenMissing = () =>
        {
            File.WriteAllText(this._path, "{ \"WebPort\": 8123 }"); // the host's copy lands after the look
            return new HostSettings();
        };
        try
        {
            Assert.That(HostSettingsStore.LoadOrMigrate(this._path).WebPort, Is.EqualTo(8123));
        }
        finally
        {
            HostSettingsStore.DefaultsWhenMissing = before;
        }

        Assert.That(HostSettingsStore.TryLoad(this._path)!.WebPort, Is.EqualTo(8123));
        Assert.That(Directory.GetFiles(this._folder), Has.Length.EqualTo(1), "nothing else is left behind");
    }

    /// <summary>
    /// The host restores a backup while HNMO runs and the file is damaged: the settings come from the backup, the database
    /// password, which a backup leaves out, from what HNMO last read.
    /// </summary>
    /// <param name="damaged">What the damaged file holds.</param>
    [TestCase("{ \"WebPort\": 81")]
    [TestCase("")]
    [TestCase("null")]
    [TestCase("{ \"DatabasePassword\": 12345 }")]
    [TestCase("{ \"AdminPort\": \"81x\" }")]
    public void RestoringABackupRepairsADamagedFile(string damaged)
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine", SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true });
        var backup = ControlOperations.CreateBackupZip(this._folder);
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8124, DatabasePassword = "newer" });
        File.WriteAllText(this._path, damaged);

        ControlOperations.RestoreBackupZip(this._folder, backup.FileName);

        var restored = HostSettingsStore.LoadOrMigrate(this._path);
        Assert.That((restored.WebPort, restored.DatabasePassword, restored.IsOldCopy), Is.EqualTo((8123, "newer", false)));
        Assert.That((restored.SeasonSixEnabled, restored.SeasonNineEnabled, restored.ArenaEnabled, restored.ClassicEnabled), Is.EqualTo((true, true, true, true)));
    }

    /// <summary>
    /// The host takes the file away while HNMO runs: HNMO goes on with what it last read and doesn't put default settings
    /// there. Saving writes all settings again.
    /// </summary>
    [Test]
    public void AFileTakenAwayWhileHnmoRunsDoesNotBecomeDefaults()
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine", SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true });
        File.Delete(this._path);

        var settings = HostSettingsStore.LoadOrMigrate(this._path);

        Assert.That((settings.WebPort, settings.DatabasePassword), Is.EqualTo((8123, "mine")));
        Assert.That((settings.SeasonSixEnabled, settings.SeasonNineEnabled, settings.ArenaEnabled, settings.ClassicEnabled), Is.EqualTo((true, true, true, true)));
        Assert.That(File.Exists(this._path), Is.False, "reading writes nothing");
        settings.WebPort = 8124;
        HostSettingsStore.Save(this._path, settings);
        var saved = HostSettingsStore.LoadOrMigrate(this._path);
        Assert.That((saved.WebPort, saved.DatabasePassword), Is.EqualTo((8124, "mine")));
    }

    /// <summary>Every way to load the settings knows the file which was taken away, and saving them writes them all.</summary>
    /// <param name="strict">Which way is used.</param>
    [Test]
    public void AFileTakenAwayIsKnownToEveryLoad([Values] bool strict)
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine", SeasonNineEnabled = true });
        File.Delete(this._path);

        var settings = strict ? HostSettingsStore.LoadOrCreateStrict(this._path) : HostSettingsStore.TryLoad(this._path);

        Assert.That(settings, Is.Not.Null);
        settings!.WebPort = 8124;
        HostSettingsStore.Save(this._path, settings);
        settings.AdminPort = 8096;
        HostSettingsStore.Save(this._path, settings);
        var saved = HostSettingsStore.LoadOrMigrate(this._path);
        Assert.That((saved.WebPort, saved.AdminPort, saved.DatabasePassword, saved.SeasonNineEnabled), Is.EqualTo((8124, 8096, "mine", true)));
    }

    /// <summary>The host put a corrected file back while a page was open: the page's older settings don't replace it.</summary>
    [Test]
    public void AFilePutBackIsNotReplacedByOlderSettings()
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine" });
        File.Delete(this._path);
        var page = HostSettingsStore.LoadOrMigrate(this._path);
        const string Corrected = "{ \"WebPort\": 9000, \"DatabasePassword\": \"newer\" }";
        File.WriteAllText(this._path, Corrected);

        Assert.Catch<HostSettingsUnreadableException>(() => HostSettingsStore.Save(this._path, page));

        Assert.That(File.ReadAllText(this._path), Is.EqualTo(Corrected));
    }

    /// <summary>A realm which starts while the file is away finds the host's settings, not an empty place.</summary>
    [Test]
    public void AFileTakenAwayIsPutBackForANewProgram()
    {
        Assert.That(HostSettingsStore.PutBackIfMissing(this._path), Is.False, "a first start knows nothing to put back");
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine" });
        var content = File.ReadAllText(this._path);
        Assert.That(HostSettingsStore.PutBackIfMissing(this._path), Is.False);
        File.Delete(this._path);

        Assert.That(HostSettingsStore.PutBackIfMissing(this._path), Is.True);

        Assert.That(File.ReadAllText(this._path), Is.EqualTo(content));
    }

    /// <summary>Damaged settings of a backup aren't restored into an empty place either: HNMO couldn't start with them.</summary>
    [Test]
    public void DamagedSettingsAreNotRestoredIntoAnEmptyPlace()
    {
        File.WriteAllText(this._path, "{ \"AdminPort\": \"81x\" }");
        var backup = ControlOperations.CreateBackupZip(this._folder);
        File.Delete(this._path);

        Assert.Catch<InvalidDataException>(() => ControlOperations.RestoreBackupZip(this._folder, backup.FileName));

        Assert.That(File.Exists(this._path), Is.False);
    }

    /// <summary>The host took the damaged file away while HNMO runs: the password still comes from what HNMO last read.</summary>
    [Test]
    public void RestoringABackupWithoutAFileKeepsThePassword()
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123, DatabasePassword = "mine" });
        var backup = ControlOperations.CreateBackupZip(this._folder);
        File.Delete(this._path);

        ControlOperations.RestoreBackupZip(this._folder, backup.FileName);

        var restored = HostSettingsStore.LoadOrMigrate(this._path);
        Assert.That((restored.WebPort, restored.DatabasePassword), Is.EqualTo((8123, "mine")));
    }

    /// <summary>A backup made while the file was damaged isn't restored over a good one.</summary>
    [Test]
    public void DamagedSettingsOfABackupAreNotRestored()
    {
        File.WriteAllText(this._path, "{ \"AdminPort\": \"81x\" }");
        var backup = ControlOperations.CreateBackupZip(this._folder);
        File.Delete(this._path);
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8124, DatabasePassword = "mine" });

        Assert.Catch<InvalidDataException>(() => ControlOperations.RestoreBackupZip(this._folder, backup.FileName));

        var kept = HostSettingsStore.LoadOrMigrate(this._path);
        Assert.That((kept.WebPort, kept.DatabasePassword), Is.EqualTo((8124, "mine")));
    }

    /// <summary>When HNMO never read the file, a restore is refused: the password in it would be lost without a word.</summary>
    [Test]
    public void RestoringOverAFileNeverReadIsRefused([Values("{", "{ \"DatabasePassword\": 12345 }")] string content)
    {
        HostSettingsStore.Save(this._path, new HostSettings { WebPort = 8123 });
        var backup = ControlOperations.CreateBackupZip(this._folder);
        var other = Directory.CreateDirectory(Path.Combine(this._folder, "other")).FullName;
        Directory.CreateDirectory(Path.Combine(other, "backups"));
        File.Copy(Path.Combine(this._folder, "backups", backup.FileName), Path.Combine(other, "backups", backup.FileName));
        foreach (var key in Directory.GetFiles(this._folder, "*", SearchOption.TopDirectoryOnly).Where(f => Path.GetFileName(f) != HostSettingsStore.FileName))
        {
            File.Copy(key, Path.Combine(other, Path.GetFileName(key)));
        }

        var damaged = Path.Combine(other, HostSettingsStore.FileName);
        File.WriteAllText(damaged, content);

        Assert.Catch<InvalidDataException>(() => ControlOperations.RestoreBackupZip(other, backup.FileName, InstallIdChoice.KeepThisFolder));

        Assert.That(File.ReadAllText(damaged), Is.EqualTo(content));
    }

    /// <summary>The way out which the message names works: a file with only the database password starts HNMO.</summary>
    [Test]
    public void NewFileWithOnlyThePasswordIsEnough()
    {
        File.WriteAllText(this._path, "{ \"DatabasePassword\": \"mine\" }");

        Assert.That(HostSettingsStore.LoadOrMigrate(this._path).DatabasePassword, Is.EqualTo("mine"));
        Assert.That(HostSettingsUnreadableException.En, Does.Contain("{ \"DatabasePassword\": \"your password\" }"));
        Assert.That(HostSettingsUnreadableException.Vi, Does.Contain("{ \"DatabasePassword\": \"mật khẩu của bạn\" }"));
    }

    /// <summary>The server refuses to start before it does anything else, with its own exit code.</summary>
    [Test]
    public async Task ServerRefusesToStartAsync()
    {
        var before = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._path);
        try
        {
            File.WriteAllText(this._path, "{");
            await using var program = new HNMO.Startup.Program();

            var refused = Assert.CatchAsync(() => program.InitializeAsync([])) as HNMO.Startup.StartupCancelledException;

            Assert.That(refused, Is.Not.Null);
            Assert.That(refused!.ExitCode, Is.EqualTo(HostSettingsStore.UnreadableSettingsExitCode));
            Assert.That(refused.Message, Is.EqualTo(HostSettingsUnreadableException.Both));
            Assert.That(File.ReadAllText(this._path), Is.EqualTo("{"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, before);
        }
    }

    private void WriteSettings(int webPort, bool repair = false)
    {
        if (repair)
        {
            File.Delete(this._path);
        }

        HostSettingsStore.Save(this._path, new HostSettings { WebPort = webPort });
    }
}
