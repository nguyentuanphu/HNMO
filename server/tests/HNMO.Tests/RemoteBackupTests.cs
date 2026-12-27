// <copyright file="RemoteBackupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.Interfaces;

/// <summary>Backups which are kept on another computer open with the recovery key only.</summary>
[TestFixture]
[NonParallelizable]
public class RemoteBackupTests
{
    private const int PartSize = 1024 * 1024;

    private string? _previousPath;
    private string? _previousEnvironmentKey;
    private bool _previousIgnore;
    private string _folder = string.Empty;

    /// <summary>Uses a key of this test, never the one of the computer.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-remote-backup-").FullName;
        (this._previousPath, this._previousEnvironmentKey, this._previousIgnore) = (BackupCrypto.KeyFilePathOverrideForTests, BackupCrypto.EnvKeyOverrideForTests, BackupCrypto.IgnoreEnvForTests);
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        (BackupCrypto.KeyFilePathOverrideForTests, BackupCrypto.EnvKeyOverrideForTests, BackupCrypto.IgnoreEnvForTests) = (this._previousPath, this._previousEnvironmentKey, this._previousIgnore);
        Directory.Delete(this._folder, true);
    }

    /// <summary>Every size comes back byte for byte, also at the border of a part.</summary>
    /// <param name="size">The size.</param>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(PartSize - 1)]
    [TestCase(PartSize)]
    [TestCase(PartSize + 1)]
    [TestCase((2 * PartSize) + 17)]
    public void ABackupComesBackAsItWas(int size)
    {
        var key = RemoteBackup.GetOrCreateKey(this._folder).RecoveryKey;
        var backup = RandomNumberGenerator.GetBytes(size);
        var file = Encrypt(backup, key);

        Assert.That(file.AsSpan(0, 12).ToArray(), Is.EqualTo("HNMO-ENC-V1\n"u8.ToArray()));
        Assert.That(Decrypt(file, key.ToLowerInvariant().Replace("-", " ")), Is.EqualTo(backup));
    }

    /// <summary>Another key, or a file which was changed, cut, lengthened or put in another order, opens nothing.</summary>
    [Test]
    public void AChangedFileDoesNotOpen()
    {
        var key = RemoteBackup.GetOrCreateKey(this._folder).RecoveryKey;
        var file = Encrypt(RandomNumberGenerator.GetBytes(2 * PartSize), key);
        const int header = 12 + 32;
        const int part = PartSize + 16;
        var changed = (byte[])file.Clone();
        changed[header + 5] ^= 1;
        byte[] swapped = [.. file[..header], .. file[(header + part)..], .. file[header..(header + part)]];
        var otherKey = RemoteBackup.GetOrCreateKey(Directory.CreateDirectory(Path.Combine(this._folder, "other")).FullName).RecoveryKey;

        Assert.Multiple(() =>
        {
            Assert.That(() => Decrypt(file, otherKey), Throws.InstanceOf<CryptographicException>(), "another key");
            Assert.That(() => Decrypt(changed, key), Throws.InstanceOf<CryptographicException>(), "changed");
            Assert.That(() => Decrypt(file[..(header + part)], key), Throws.InstanceOf<CryptographicException>(), "cut after a whole part");
            Assert.That(() => Decrypt(file[..^1], key), Throws.InstanceOf<CryptographicException>(), "cut");
            Assert.That(() => Decrypt(file[..header], key), Throws.InstanceOf<CryptographicException>(), "without parts");
            Assert.That(() => Decrypt([.. file, 0], key), Throws.InstanceOf<CryptographicException>(), "lengthened");
            Assert.That(() => Decrypt(swapped, key), Throws.InstanceOf<CryptographicException>(), "another order");
            Assert.That(() => Decrypt(new byte[200], key), Throws.InstanceOf<InvalidDataException>(), "another file");
        });
    }

    /// <summary>The key stays the same, isn't readable in its file and is confirmed only by who saw this one.</summary>
    [Test]
    public void TheKeyIsKeptAndNotReadableInItsFile()
    {
        var state = RemoteBackup.GetOrCreateKey(this._folder);
        var file = File.ReadAllText(Path.Combine(this._folder, RemoteBackup.KeyFileName), System.Text.Encoding.Latin1);
        Assert.Multiple(() =>
        {
            Assert.That(state.RecoveryKey, Does.Match("^([0-9A-HJKMNP-TV-Z]{4}-){7}[0-9A-HJKMNP-TV-Z]{4}$"));
            Assert.That(file, Does.Not.Contain(state.RecoveryKey[..9]));
            Assert.That(RemoteBackup.ConfirmKeySaved(this._folder, "another"), Is.False);
            Assert.That(RemoteBackup.GetOrCreateKey(this._folder).IsSaved, Is.False);
            Assert.That(RemoteBackup.ConfirmKeySaved(this._folder, RemoteBackup.GetKeyId(state.RecoveryKey)), Is.True);
            Assert.That(RemoteBackup.GetOrCreateKey(this._folder).RecoveryKey, Is.EqualTo(state.RecoveryKey));
            Assert.That(RemoteBackup.GetOrCreateKey(this._folder).IsSaved, Is.True);
            Assert.That(ControlOperations.IsLeftOutOfBackup(RemoteBackup.KeyFileName), Is.True);
        });
    }

    /// <summary>A folder which came from another computer gets an own key, which the host has to write down again.</summary>
    [Test]
    public void AFolderFromAnotherComputerGetsItsOwnKey()
    {
        var state = RemoteBackup.GetOrCreateKey(this._folder);
        RemoteBackup.ConfirmKeySaved(this._folder, RemoteBackup.GetKeyId(state.RecoveryKey));
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var next = RemoteBackup.GetOrCreateKey(this._folder);
        Assert.That(next.RecoveryKey, Is.Not.EqualTo(state.RecoveryKey));
        Assert.That(next.IsSaved, Is.False);
        Assert.That(Directory.GetFiles(this._folder, "*.old"), Has.Length.EqualTo(1), "the unreadable one is kept");
    }

    /// <summary>What can't be a key isn't taken for one.</summary>
    /// <param name="text">The typed text.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("ABCD")]
    [TestCase("UUUU-UUUU-UUUU-UUUU-UUUU-UUUU-UUUU-UUUU")]
    [TestCase("0000-0000-0000-0000-0000-0000-0000-0000-0")]
    public void OtherTextIsNoKey(string? text) => Assert.That(RemoteBackup.ParseKey(text), Is.Null);

    /// <summary>Restoring an encrypted .enc backup handles wrong keys, cut files, and right keys on a fresh folder without mutating live data on failure.</summary>
    [Test]
    public async Task ImportAndRestoreEncryptedBackup_RejectsWrongKeyAndCutFile_AndRestoresWithRightKeyAsync()
    {
        var oldSave = Directory.CreateDirectory(Path.Combine(this._folder, "old-save")).FullName;
        var freshSave = Directory.CreateDirectory(Path.Combine(this._folder, "fresh-save")).FullName;
        File.WriteAllText(Path.Combine(oldSave, HostSettingsStore.FileName), """{"PublicAddress":"play.example.test"}""");
        var oldInstallId = FolderIdentity.ReadOrCreateInstallId(oldSave);
        var backup = ControlOperations.CreateBackupZip(oldSave, isManual: true);
        var sourceZip = Path.Combine(oldSave, "backups", backup.FileName);

        var keyState = RemoteBackup.GetOrCreateKey(oldSave);
        var encPath = Path.Combine(this._folder, "remote-copy.enc");
        using (var src = File.OpenRead(sourceZip))
        using (var dst = File.Create(encPath))
        {
            var innerKey = BackupCrypto.TryResolveKey()!;
            var plainZip = BackupCrypto.Decrypt(File.ReadAllBytes(sourceZip), innerKey, BackupCrypto.BackupZipContext);
            RemoteBackup.Encrypt(new MemoryStream(plainZip), dst, keyState.RecoveryKey);
        }

        // Wrong recovery key leaves freshSave completely untouched.
        var wrongKey = RemoteBackup.GetOrCreateKey(Directory.CreateDirectory(Path.Combine(this._folder, "wrong-owner")).FullName).RecoveryKey;
        Assert.That(
            () => ControlOperations.ImportEncryptedBackup(freshSave, encPath, wrongKey),
            Throws.InstanceOf<CryptographicException>());
        Assert.That(ControlOperations.ListBackups(freshSave), Is.Empty);
        Assert.That(File.Exists(Path.Combine(freshSave, HostSettingsStore.FileName)), Is.False);

        // Cut / truncated .enc file leaves freshSave untouched and leaves no temp file.
        var encBytes = File.ReadAllBytes(encPath);
        var cutPath = Path.Combine(this._folder, "cut.enc");
        File.WriteAllBytes(cutPath, encBytes[..^32]);
        Assert.That(
            () => ControlOperations.ImportEncryptedBackup(freshSave, cutPath, keyState.RecoveryKey),
            Throws.InstanceOf<CryptographicException>());
        Assert.That(ControlOperations.ListBackups(freshSave), Is.Empty);
        Assert.That(Directory.GetFiles(Path.Combine(freshSave, "backups"), "*.tmp"), Is.Empty);

        // Right key decrypts, validates checksums, stages in save/backups, and restores cleanly onto the fresh folder.
        var imported = ControlOperations.ImportEncryptedBackup(freshSave, encPath, keyState.RecoveryKey);
        Assert.Multiple(() =>
        {
            Assert.That(imported.Origin.FromOtherFolder, Is.True);
            Assert.That(imported.Origin.BackupHasInstallId, Is.True);
            Assert.That(imported.Origin.ThisFolderHasInstallId, Is.False);
            Assert.That(imported.Backup.FileName, Does.EndWith(".zip"));
        });

        await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
            freshSave,
            imported.Backup.FileName,
            InstallIdChoice.TakeBackup).ConfigureAwait(false);

        Assert.That(File.ReadAllText(Path.Combine(freshSave, HostSettingsStore.FileName)), Does.Contain("play.example.test"));
        Assert.That(FolderIdentity.ReadInstallId(freshSave), Is.EqualTo(oldInstallId));
    }

    private static byte[] Encrypt(byte[] backup, string key)
    {
        using var output = new MemoryStream();
        RemoteBackup.Encrypt(new MemoryStream(backup), output, key);
        return output.ToArray();
    }

    private static byte[] Decrypt(byte[] file, string key)
    {
        using var output = new MemoryStream();
        RemoteBackup.Decrypt(new MemoryStream(file), output, key);
        return output.ToArray();
    }
}
