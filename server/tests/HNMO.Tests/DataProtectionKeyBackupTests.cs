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
    private const string DamagedHubState = HubFolderLimits.StateFileName + ".damaged";
    private const string NewInstallId = "fedcba9876543210fedcba9876543210";

    private string _root = string.Empty;
    private string? _previousKeyFileOverride;
    private bool _previousIgnoreEnv;

    /// <summary>Makes a temporary folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-dpkeys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._root, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;
    }

    /// <summary>Removes the temporary folder.</summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.IgnoreEnvForTests = this._previousIgnoreEnv;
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
    /// When no key can be copied and the save folder has none, the result names the old folder to use for this run: no
    /// key is lost and the old folder keeps all of them.
    /// </summary>
    [Test]
    public void AFailedCopyIntoAnEmptyKeyFolderFallsBackToTheOldFolder()
    {
        var (old, target) = this.OldFolderWithTwoKeys();

        // Folders in the place of the key files make their renames fail.
        Directory.CreateDirectory(Path.Combine(target, "key-a.xml"));
        Directory.CreateDirectory(Path.Combine(target, "key-b.xml"));

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.False);
        Assert.That(result.FallbackDirectory, Is.EqualTo(Path.GetFullPath(old)));
        Assert.That(result.Log, Has.Some.Contains("key-b.xml"));
        Assert.That(File.ReadAllText(Path.Combine(old, "key-b.xml")), Is.EqualTo(KeyB));
        Assert.That(Directory.GetFiles(target, "*.tmp"), Is.Empty);
    }

    /// <summary>
    /// When the save folder already has keys and one old key can't be copied, the run still uses the save folder (the
    /// keys made there since stay in use) and logs the old key that is missing; the next start tries again.
    /// </summary>
    [Test]
    public void AFailedCopyIntoAKeyFolderWithKeysKeepsTheKeyFolder()
    {
        var (old, target) = this.OldFolderWithTwoKeys();
        Directory.CreateDirectory(Path.Combine(target, "key-b.xml"));

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.False);
        Assert.That(result.FallbackDirectory, Is.Null, "the save folder has key-a: it stays the key ring");
        Assert.That(File.ReadAllText(Path.Combine(target, "key-a.xml")), Is.EqualTo(KeyA));
        Assert.That(result.Log, Has.Some.Contains("missing").And.Contains("key-b.xml"));
    }

    /// <summary>A key file in the save folder that is empty or cut short (a power loss) is replaced from the old folder.</summary>
    /// <param name="damaged">The damaged file's text.</param>
    [TestCase("")]
    [TestCase("<?xml version=\"1.0\" encoding=\"utf-8\"?><key id=\"a\" vers")]
    public void ADamagedKeyFileIsRepairedFromTheOldFolder(string damaged)
    {
        var (old, target) = this.OldFolderWithTwoKeys();
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "key-a.xml"), damaged);

        var result = DataProtectionKeyFolder.Migrate([old], target);

        Assert.That(result.Complete, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(target, "key-a.xml")), Is.EqualTo(KeyA));
        Assert.That(result.Log, Has.Some.Contains("Replaced the damaged key file"));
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

        var backup = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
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
        var backup = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);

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

    /// <summary>The copy a server keeps of its damaged hub state is in no backup.</summary>
    [Test]
    public void ADamagedHubStateCopyIsInNoBackup()
    {
        var save = this.SaveWithInstallId("old", OldInstallId);
        File.WriteAllText(Path.Combine(save, DamagedHubState), "old server");
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{}");
        var backup = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
        using var zip = ZipFile.OpenRead(Path.Combine(save, "backups", backup.FileName));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.That(names, Has.Some.EndsWith("hnmo-state.json"));
        Assert.That(names, Has.None.EndsWith(".damaged"));
    }

    /// <summary>A restore that keeps this folder's identity never writes the other server's damaged hub state, which an older backup can hold.</summary>
    [Test]
    public void KeepingThisFoldersInstallIdBringsNoDamagedHubState()
    {
        var target = this.SaveWithInstallId("this", NewInstallId);
        var backup = CraftBackup(target, ("save/install-id", OldInstallId), ("save/" + DamagedHubState, "old server"), ("save/hnmo-state.json", "{\"old\":true}"));
        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.KeepThisFolder, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.Exists(Path.Combine(target, DamagedHubState)), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(target, "hnmo-state.json")), Is.EqualTo("{\"old\":true}"), "the data comes");

        File.WriteAllText(Path.Combine(target, DamagedHubState), "this server");
        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.KeepThisFolder, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.ReadAllText(Path.Combine(target, DamagedHubState)), Is.EqualTo("this server"));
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

    /// <summary>
    /// Another spelling of <c>save/install-id</c> in the archive resolves to the same file, so it is found by the origin
    /// check (the question can't be bypassed) and held back by "keep this folder's own" (the id can't slip in).
    /// </summary>
    /// <param name="installIdEntry">The entry's name.</param>
    /// <param name="hubStateEntry">The hub state's entry name in the same spelling.</param>
    [TestCase("SAVE/install-id", "SAVE/developer-hub.json")]
    [TestCase("save/./install-id", "save/./developer-hub.json")]
    [TestCase("save/Install-Id", "save/Developer-Hub.json")]
    public void AnotherSpellingOfTheIdentityFilesCannotBypassTheChoice(string installIdEntry, string hubStateEntry)
    {
        if (!OperatingSystem.IsWindows() && installIdEntry.Contains("Install-Id", StringComparison.Ordinal))
        {
            Assert.Ignore("Names differ by case only on a case-insensitive file system (Windows).");
        }

        var target = this.SaveWithInstallId("this", NewInstallId);
        File.WriteAllText(Path.Combine(target, HubFolderLimits.StateFileName), "{\"HostName\":\"this server\"}");
        var backup = CraftBackup(target, (installIdEntry, OldInstallId), (hubStateEntry, "{\"HostName\":\"old server\"}"), ("save/hnmo-state.json", "{\"old\":true}"));

        Assert.That(ControlOperations.InspectBackupOrigin(target, backup).FromOtherFolder, Is.True, "the question is asked");
        Assert.That(() => ControlOperations.RestoreBackupZip(target, backup), Throws.InstanceOf<InstallIdChoiceRequiredException>());

        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.KeepThisFolder, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.ReadAllText(Path.Combine(target, FolderIdentity.InstallIdFileName)), Is.EqualTo(NewInstallId), "keep holds the id back");
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"), "and the hub state");
        Assert.That(File.ReadAllText(Path.Combine(target, "hnmo-state.json")), Is.EqualTo("{\"old\":true}"), "the data comes");

        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.TakeBackup, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(OldInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("old server"));
        Assert.That(Directory.GetFiles(target, "*.tmp"), Is.Empty);
    }

    /// <summary>
    /// The identity pair is written last: when the restore stops half-way (here a data file can't be written), the folder
    /// keeps its own install id and hub state, so it never holds one server's id with the other's state.
    /// </summary>
    [Test]
    public void TheIdentityFilesAreWrittenLast()
    {
        var target = this.SaveWithInstallId("this", NewInstallId);
        File.WriteAllText(Path.Combine(target, HubFolderLimits.StateFileName), "{\"HostName\":\"this server\"}");
        Directory.CreateDirectory(Path.Combine(target, "blocked.json"));
        var backup = CraftBackup(
            target,
            ("save/install-id", OldInstallId),
            ("save/developer-hub.json", "{\"HostName\":\"old server\"}"),
            ("save/blocked.json", "{}"));

        Assert.That(() => ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.TakeBackup, encryptionKey: null, allowLegacyUnverified: true), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(FolderIdentity.ReadInstallId(target), Is.EqualTo(NewInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"));
    }

    /// <summary>
    /// An empty or invalid install id in a backup is never written (the folder keeps its own, or makes one at the next
    /// start), and a backup without a valid install id brings no hub state either.
    /// </summary>
    /// <param name="badId">The backup's install-id text.</param>
    [TestCase("")]
    [TestCase("not-an-id")]
    public void AnInvalidInstallIdAndItsHubStateAreNotWritten(string badId)
    {
        var target = this.SaveWithInstallId("this", NewInstallId);
        File.WriteAllText(Path.Combine(target, HubFolderLimits.StateFileName), "{\"HostName\":\"this server\"}");
        var backup = CraftBackup(target, ("save/install-id", badId), ("save/developer-hub.json", "{\"HostName\":\"old server\"}"), ("save/hnmo-state.json", "{}"));

        Assert.That(ControlOperations.InspectBackupOrigin(target, backup).FromOtherFolder, Is.False);
        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.NotGiven, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.ReadAllText(Path.Combine(target, FolderIdentity.InstallIdFileName)), Is.EqualTo(NewInstallId));
        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"));
        Assert.That(File.Exists(Path.Combine(target, "hnmo-state.json")), Is.True, "the data comes");

        var fresh = Path.Combine(this._root, "fresh", "save");
        Directory.CreateDirectory(Path.Combine(fresh, "backups"));
        File.Copy(Path.Combine(target, "backups", backup), Path.Combine(fresh, "backups", backup));
        ControlOperations.RestoreBackupZip(fresh, backup, InstallIdChoice.NotGiven, encryptionKey: null, allowLegacyUnverified: true);
        Assert.That(File.Exists(Path.Combine(fresh, FolderIdentity.InstallIdFileName)), Is.False, "no empty or invalid id file");
        Assert.That(File.Exists(Path.Combine(fresh, HubFolderLimits.StateFileName)), Is.False);
    }

    /// <summary>A backup without an install id brings no hub state (it would belong to no known server).</summary>
    [Test]
    public void ABackupWithoutInstallIdBringsNoHubState()
    {
        var target = this.SaveWithInstallId("this", NewInstallId);
        File.WriteAllText(Path.Combine(target, HubFolderLimits.StateFileName), "{\"HostName\":\"this server\"}");
        var backup = CraftBackup(target, ("save/developer-hub.json", "{\"HostName\":\"old server\"}"));

        ControlOperations.RestoreBackupZip(target, backup, InstallIdChoice.NotGiven, encryptionKey: null, allowLegacyUnverified: true);

        Assert.That(File.ReadAllText(Path.Combine(target, HubFolderLimits.StateFileName)), Does.Contain("this server"));
    }

    private static string CraftBackup(string saveDirectory, params (string Name, string Text)[] entries)
    {
        var name = $"crafted-{Guid.NewGuid():N}.zip";
        var checksums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.Open(Path.Combine(saveDirectory, "backups", name), ZipArchiveMode.Create);
        foreach (var (entryName, text) in entries)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            using var stream = zip.CreateEntry(entryName).Open();
            stream.Write(bytes);
            checksums[entryName] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        }

        using (var manifestStream = zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
        {
            System.Text.Json.JsonSerializer.Serialize(
                manifestStream,
                new BackupContents(BackupContents.CurrentFormatVersion, [], checksums));
        }

        return name;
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
