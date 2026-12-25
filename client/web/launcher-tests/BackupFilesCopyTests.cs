// <copyright file="BackupFilesCopyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>The files of a backup are as old as its databases, and their temporary copy never stays.</summary>
[TestFixture]
public sealed class BackupFilesCopyTests
{
    private string _save = string.Empty;

    /// <summary>Creates a save folder with a state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._save = Path.Combine(Path.GetTempPath(), $"hnmo-backup-files-{Guid.NewGuid():N}", "save");
        Directory.CreateDirectory(Path.Combine(this._save, "s9"));
        Directory.CreateDirectory(Path.Combine(this._save, "logs"));
        File.WriteAllText(Path.Combine(this._save, "hnmo-state.json"), "before");
        File.WriteAllText(Path.Combine(this._save, "s9", "hnmo-state.json"), "before s9");
        File.WriteAllText(Path.Combine(this._save, "logs", "server.log"), "log");
    }

    /// <summary>Deletes the folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(this._save)!, recursive: true);

    /// <summary>What changes while the databases are written doesn't get into the backup; the copy goes afterwards.</summary>
    [Test]
    public void TheBackupHoldsTheFilesOfTheMomentOfTheDatabases()
    {
        string name;
        using (var files = new BackupFilesCopy(this._save, NullLogger.Instance))
        {
            files.Take();
            File.WriteAllText(Path.Combine(this._save, "hnmo-state.json"), "after");
            File.WriteAllText(Path.Combine(this._save, "new.json"), "after");
            name = ControlOperations.CreateBackupZip(this._save, null, null, encrypt: false, filesDirectory: files.GetDirectory()).FileName;
        }

        using var zip = ZipFile.OpenRead(Path.Combine(this._save, "backups", name));
        Assert.That(zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("save/", StringComparison.Ordinal)), Is.EquivalentTo(new[] { "save/hnmo-state.json", "save/s9/hnmo-state.json" }));
        using var reader = new StreamReader(zip.GetEntry("save/hnmo-state.json")!.Open());
        Assert.That(reader.ReadToEnd(), Is.EqualTo("before"));
        Assert.That(this.Copies(), Is.Empty);
    }

    /// <summary>Without a database the backup takes the files of now, as before; a copy in use is never part of it.</summary>
    [Test]
    public void WithoutADatabaseTheFilesOfNowAreTaken()
    {
        using var files = new BackupFilesCopy(this._save, NullLogger.Instance);
        Assert.That(files.GetDirectory(), Is.Null);

        using var other = new BackupFilesCopy(this._save, NullLogger.Instance);
        other.Take();
        var name = ControlOperations.CreateBackupZip(this._save, null, null, encrypt: false, filesDirectory: files.GetDirectory()).FileName;
        using var zip = ZipFile.OpenRead(Path.Combine(this._save, "backups", name));
        Assert.That(zip.Entries.Count(e => e.FullName.EndsWith("hnmo-state.json", StringComparison.Ordinal)), Is.EqualTo(2));
    }

    /// <summary>A file which can't be copied doesn't end the dump, but the backup fails and nothing stays.</summary>
    [Test]
    public void AFileWhichCantBeCopiedFailsTheBackup()
    {
        using (var held = new FileStream(Path.Combine(this._save, "hnmo-state.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var files = new BackupFilesCopy(this._save, NullLogger.Instance))
        {
            Assert.DoesNotThrow(files.Take);
            Assert.Throws<IOException>(() => files.GetDirectory());
        }

        Assert.That(this.Copies(), Is.Empty);
    }

    /// <summary>The copy which a crash left goes with the next backup; the copy of another running backup stays.</summary>
    [Test]
    public void LeftoversOfACrashAreDeleted()
    {
        var leftover = Path.Combine(this._save, $"{ControlOperations.BackupFilesCopyPrefix}crashed.tmp");
        Directory.CreateDirectory(leftover);
        File.WriteAllText(Path.Combine(leftover, "hnmo-state.json"), "old");
        using var first = new BackupFilesCopy(this._save, NullLogger.Instance);
        first.Take();
        using var second = new BackupFilesCopy(this._save, NullLogger.Instance);
        second.Take();

        Assert.That(this.Copies(), Is.EquivalentTo(new[] { first.GetDirectory(), second.GetDirectory() }));
    }

    /// <summary>Only the user of the server can open the copy.</summary>
    [Test]
    public void TheCopyIsReadableOnlyForTheUserOfTheServer()
    {
        using var files = new BackupFilesCopy(this._save, NullLogger.Instance);
        files.Take();
        var directory = new DirectoryInfo(files.GetDirectory()!);
        if (OperatingSystem.IsWindows())
        {
            var rules = FileSystemAclExtensions.GetAccessControl(directory).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
            var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var system = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
            var allowed = rules.Cast<System.Security.AccessControl.FileSystemAccessRule>().Select(r => r.IdentityReference).Distinct().ToList();
            Assert.That(allowed, Does.Contain(user));
            Assert.That(allowed, Is.SubsetOf(new[] { user, system }), "besides the user only Windows itself");
        }
        else
        {
            Assert.That(directory.UnixFileMode, Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        }
    }

    /// <summary>Every backup with a database takes the files of the same moment: by hand, scheduled and by remote control.</summary>
    [Test]
    public void EveryBackupOfTheLauncherUsesTheCopy()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "client", "web", "bridge", "BackupFilesCopy.cs")))
        {
            folder = folder.Parent;
        }

        Assert.That(folder, Is.Not.Null);
        var lines = Directory.GetFiles(Path.Combine(folder!.FullName, "client", "web", "bridge"), "*.cs").SelectMany(File.ReadLines).ToList();
        var backups = lines.Where(l => l.Contains("CreateBackupZip(", StringComparison.Ordinal)).ToList();
        var dumps = lines.Where(l => l.Contains("RunPgDumpAsync(", StringComparison.Ordinal) && l.Contains("PostgresToolPath", StringComparison.Ordinal)).ToList();
        Assert.That(backups, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(backups, Has.All.Contains("filesDirectory: files.GetDirectory()"));
        Assert.That(dumps, Has.Count.EqualTo(backups.Count));
        Assert.That(dumps, Has.All.Contains("stateFixed: files.Take"));
    }

    private string[] Copies() => Directory.GetDirectories(this._save, $"{ControlOperations.BackupFilesCopyPrefix}*");
}
