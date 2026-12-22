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
