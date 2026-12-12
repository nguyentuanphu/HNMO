// <copyright file="DataProtectionKeyBackupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Compression;
using HNMO.Interfaces;

/// <summary>
/// The admin panel's key ring in the save folder (<see cref="DataProtectionKeyFolder"/>): the copy from the old folder
/// beside the server, the backups that hold it, and the restore's install id choice for a backup from another folder.
/// </summary>
[TestFixture]
public class DataProtectionKeyBackupTests
{
    private const string KeyA = "<?xml version=\"1.0\" encoding=\"utf-8\"?><key id=\"a\" version=\"1\"><secret>aaaa</secret></key>";
    private const string KeyB = "<?xml version=\"1.0\" encoding=\"utf-8\"?><key id=\"b\" version=\"1\"><secret>bbbb</secret></key>";
    private const string OldInstallId = "0123456789abcdef0123456789abcdef";
    private const string NewInstallId = "fedcba9876543210fedcba9876543210";

    private string _root = string.Empty;

    /// <summary>Makes a temporary folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-dpkeys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
    }

    /// <summary>Removes the temporary folder.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    /// <summary>The key files of the old folder are copied byte for byte; the old folder stays as it was.</summary>
    [Test]
    public void KeysAreCopiedFromTheOldFolderAndTheOldFolderStays()
    {
        var (old, target) = this.OldFolderWithTwoKeys();

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.True);
        Assert.That(result.FallbackDirectory, Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(target, "key-a.xml")), Is.EqualTo(KeyA));
        Assert.That(File.ReadAllText(Path.Combine(target, "key-b.xml")), Is.EqualTo(KeyB));
        Assert.That(Directory.GetFiles(old).Select(Path.GetFileName), Is.EquivalentTo(new[] { "key-a.xml", "key-b.xml" }), "the old folder is never changed");
        Assert.That(Directory.GetFiles(target, "*.tmp"), Is.Empty);
        Assert.That(target, Is.EqualTo(DataProtectionKeyFolder.PathIn(Path.Combine(this._root, "save"))));
    }

    /// <summary>A second start copies nothing again and changes nothing; a key the old folder got later is taken then.</summary>
    [Test]
    public void TheCopyIsIdempotentAndTakesKeysAddedLater()
    {
        var (old, target) = this.OldFolderWithTwoKeys();
        DataProtectionKeyFolder.Migrate([old], target);
        var written = File.GetLastWriteTimeUtc(Path.Combine(target, "key-a.xml"));

        var again = DataProtectionKeyFolder.Migrate([old], target);
        Assert.That(again.Complete, Is.True);
        Assert.That(again.Log, Is.Empty, "nothing to copy the second time");
        Assert.That(File.GetLastWriteTimeUtc(Path.Combine(target, "key-a.xml")), Is.EqualTo(written));

        // An older version (after a rollback) made a key in the old folder.
        File.WriteAllText(Path.Combine(old, "key-c.xml"), "<key id=\"c\"/>");
        var later = DataProtectionKeyFolder.Migrate([old], target);
        Assert.That(later.Complete, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(target, "key-c.xml")), Is.EqualTo("<key id=\"c\"/>"));
    }

    /// <summary>
    /// A copy stopped half-way (one key copied, one left as a half-written temporary file) is finished by the next start:
    /// the temporary file is dropped, never read as a key, and every key ends up whole.
    /// </summary>
    [Test]
    public void AnInterruptedCopyIsFinishedByTheNextStart()
    {
        var (old, target) = this.OldFolderWithTwoKeys();
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "key-a.xml"), KeyA);
        File.WriteAllText(Path.Combine(target, "key-b.xml.copying.tmp"), KeyB[..10]);

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(target, "key-b.xml")), Is.EqualTo(KeyB));
        Assert.That(Directory.GetFiles(target, "*.tmp"), Is.Empty);
        Assert.That(Directory.GetFiles(old), Has.Length.EqualTo(2));
    }

    /// <summary>
    /// When a key can't be copied, the result says so and names the old folder to use for this run: no key is lost and
    /// the old folder keeps all of them.
    /// </summary>
    [Test]
    public void AFailedCopyFallsBackToTheOldFolder()
    {
        var (old, target) = this.OldFolderWithTwoKeys();

        // A folder in the place of one key file makes its rename fail.
        Directory.CreateDirectory(Path.Combine(target, "key-b.xml"));

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.False);
        Assert.That(result.FallbackDirectory, Is.EqualTo(Path.GetFullPath(old)));
        Assert.That(result.Log, Has.Some.Contains("key-b.xml"));
        Assert.That(File.ReadAllText(Path.Combine(old, "key-b.xml")), Is.EqualTo(KeyB));
        Assert.That(Directory.GetFiles(target, "*.tmp"), Is.Empty);
    }

    /// <summary>A key file of the same name but other bytes in the save folder is kept; nothing is overwritten.</summary>
    [Test]
    public void ADifferentFileOfTheSameNameIsNotOverwritten()
    {
        var (old, target) = this.OldFolderWithTwoKeys();
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "key-a.xml"), "<key id=\"a\">in use</key>");

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(target, "key-a.xml")), Is.EqualTo("<key id=\"a\">in use</key>"));
        Assert.That(result.Log, Has.Some.Contains("Kept"));
    }

    /// <summary>Without an old folder there is nothing to do (a new folder).</summary>
    [Test]
    public void NoOldFolderNothingToDo()
    {
        var target = DataProtectionKeyFolder.PathIn(Path.Combine(this._root, "save"));
        var result = DataProtectionKeyFolder.Migrate([Path.Combine(this._root, "server", "data-protection-keys")], target);
        Assert.That(result.Complete, Is.True);
        Assert.That(result.Log, Is.Empty);
    }

    /// <summary>A backup holds the key ring (not its lock or temporary files), and a restore onto a new folder puts it back.</summary>
    [Test]
    public void TheBackupHoldsTheKeysAndARestorePutsThemBack()
    {
        var save = Path.Combine(this._root, "save");
        var keys = DataProtectionKeyFolder.PathIn(save);
        Directory.CreateDirectory(keys);
        File.WriteAllText(Path.Combine(keys, "key-a.xml"), KeyA);
        File.WriteAllText(Path.Combine(save, "keys", "data-protection-copy.lock"), string.Empty);
        File.WriteAllText(Path.Combine(keys, "key-b.xml.copying.tmp"), "half");

        Assert.That(ControlOperations.IsLeftOutOfBackup(DataProtectionKeyFolder.RelativePath + "/key-a.xml"), Is.False);

        var backup = ControlOperations.CreateBackupZip(save);
        using (var zip = ZipFile.OpenRead(Path.Combine(save, "backups", backup.FileName)))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.That(names, Does.Contain("save/keys/data-protection/key-a.xml"));
            Assert.That(names, Has.None.EndsWith(".lock"));
            Assert.That(names, Has.None.EndsWith(".tmp"));
        }

        var fresh = Path.Combine(this._root, "fresh", "save");
        Directory.CreateDirectory(Path.Combine(fresh, "backups"));
        File.Copy(Path.Combine(save, "backups", backup.FileName), Path.Combine(fresh, "backups", backup.FileName));
        ControlOperations.RestoreBackupZip(fresh, backup.FileName);

        Assert.That(File.ReadAllText(Path.Combine(DataProtectionKeyFolder.PathIn(fresh), "key-a.xml")), Is.EqualTo(KeyA));
    }

    /// <summary>A backup of this same folder asks nothing: restored without a choice, the install id stays.</summary>
    [Test]
    public void ABackupOfThisFolderNeedsNoChoice()
    {
        var save = this.SaveWithInstallId("this", OldInstallId);
        var backup = ControlOperations.CreateBackupZip(save);

        Assert.That(ControlOperations.InspectBackupOrigin(save, backup.FileName).FromOtherFolder, Is.False);
        Assert.That(() => ControlOperations.RestoreBackupZip(save, backup.FileName), Throws.Nothing);
        Assert.That(FolderIdentity.ReadInstallId(save), Is.EqualTo(OldInstallId));
        Assert.That(File.ReadAllText(Path.Combine(save, ControlOperations.RestoreLogRelativePath)), Does.Contain("backup of this folder"));
    }

    /// <summary>A backup from another folder is refused without a choice, before anything is written.</summary>
    [Test]
    public void ABackupFromAnotherFolderNeedsTheHostsChoice()
    {
        var (backupName, target) = this.BackupFromOtherFolder();

        Assert.That(ControlOperations.InspectBackupOrigin(target, backupName).FromOtherFolder, Is.True);
        Assert.That(() => ControlOperations.RestoreBackupZip(target, backupName), Throws.TypeOf<InstallIdChoiceRequiredException>());
        Assert.That(File.Exists(Path.Combine(target, "hnmo-state.json")), Is.False, "nothing restored");
        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(NewInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"));
    }

    /// <summary>The identity files are the install id and the hub's state; nothing else is held back.</summary>
    [Test]
    public void TheIdentityFilesAreTheInstallIdAndTheHubState()
    {
        Assert.That(ControlOperations.IdentityFileNames, Is.EquivalentTo(new[] { "install-id", "developer-hub.json" }));
    }

    /// <summary>"Move the server here": the folder takes the backup's install id; the log says so.</summary>
    [Test]
    public void TakingTheBackupsInstallIdMovesTheServerHere()
    {
        var (backupName, target) = this.BackupFromOtherFolder();

        ControlOperations.RestoreBackupZip(target, backupName, InstallIdChoice.TakeBackup);

        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(OldInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("old server"), "the hub state follows the identity");
        Assert.That(File.ReadAllText(Path.Combine(target, "hnmo-state.json")), Is.EqualTo("{\"old\":true}"));
        Assert.That(File.ReadAllText(Path.Combine(target, ControlOperations.RestoreLogRelativePath)), Does.Contain("take the backup's install id"));
    }

    /// <summary>"Keep this folder's own": only the data comes over; the log says so.</summary>
    [Test]
    public void KeepingThisFoldersInstallIdTakesOnlyTheData()
    {
        var (backupName, target) = this.BackupFromOtherFolder();

        ControlOperations.RestoreBackupZip(target, backupName, InstallIdChoice.KeepThisFolder);

        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(NewInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"), "this folder's hub state stays");
        Assert.That(File.ReadAllText(Path.Combine(target, "hnmo-state.json")), Is.EqualTo("{\"old\":true}"));
        Assert.That(File.ReadAllText(Path.Combine(target, ControlOperations.RestoreLogRelativePath)), Does.Contain("keep this folder's install id"));
    }

    /// <summary>A new folder without an install id yet counts as another folder: the host chooses there too.</summary>
    [Test]
    public void ANewFolderWithoutInstallIdAlsoAsks()
    {
        var old = this.SaveWithInstallId("old", OldInstallId);
        var backup = ControlOperations.CreateBackupZip(old);
        var fresh = Path.Combine(this._root, "fresh", "save");
        Directory.CreateDirectory(Path.Combine(fresh, "backups"));
        File.Copy(Path.Combine(old, "backups", backup.FileName), Path.Combine(fresh, "backups", backup.FileName));

        var origin = ControlOperations.InspectBackupOrigin(fresh, backup.FileName);
        Assert.That(origin.FromOtherFolder, Is.True);
        Assert.That(origin.ThisFolderHasInstallId, Is.False);

        ControlOperations.RestoreBackupZip(fresh, backup.FileName, InstallIdChoice.KeepThisFolder);
        Assert.That(FolderIdentity.ReadInstallId(fresh), Is.Null, "a new id is made at the next start");
    }

    /// <summary>A backup without an install id (an older or never-started folder) asks nothing and keeps this folder's.</summary>
    [Test]
    public void ABackupWithoutInstallIdAsksNothing()
    {
        var old = Path.Combine(this._root, "old", "save");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "hnmo-state.json"), "{}");
        var backup = ControlOperations.CreateBackupZip(old);
        var target = this.SaveWithInstallId("this", NewInstallId);
        File.Copy(Path.Combine(old, "backups", backup.FileName), Path.Combine(target, "backups", backup.FileName));

        Assert.That(ControlOperations.InspectBackupOrigin(target, backup.FileName).FromOtherFolder, Is.False);
        ControlOperations.RestoreBackupZip(target, backup.FileName);
        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(NewInstallId));
    }

    private (string Old, string Target) OldFolderWithTwoKeys()
    {
        var old = Path.Combine(this._root, "server", DataProtectionKeyFolder.OldFolderName);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "key-a.xml"), KeyA);
        File.WriteAllText(Path.Combine(old, "key-b.xml"), KeyB);
        return (old, DataProtectionKeyFolder.PathIn(Path.Combine(this._root, "save")));
    }

    private string SaveWithInstallId(string name, string installId)
    {
        var save = Path.Combine(this._root, name, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, FolderIdentity.InstallIdFileName), installId);
        return save;
    }

    private (string BackupName, string TargetSave) BackupFromOtherFolder()
    {
        var old = this.SaveWithInstallId("old", OldInstallId);
        File.WriteAllText(Path.Combine(old, "hnmo-state.json"), "{\"old\":true}");
        File.WriteAllText(Path.Combine(old, HubFolderLimits.StateFileName), "{\"HostName\":\"old server\"}");
        var backup = ControlOperations.CreateBackupZip(old);
        var target = this.SaveWithInstallId("this", NewInstallId);
        File.WriteAllText(Path.Combine(target, HubFolderLimits.StateFileName), "{\"HostName\":\"this server\"}");
        File.Copy(Path.Combine(old, "backups", backup.FileName), Path.Combine(target, "backups", backup.FileName));
        return (backup.FileName, target);
    }
}
