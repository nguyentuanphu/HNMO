// <copyright file="DbSafetyBatch1Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Unit tests for 1.0.9 DB Safety Batch 1: encrypted backups and SHA-256 checksums (D1),
/// credential redaction (D1), temp-DB restore swap and rollback (D2), normalized advisory lock keys (D4),
/// constant-time security code comparison (D6), and SCRAM-SHA-256 role password verifiers (D6).
/// </summary>
[TestFixture]
public sealed class DbSafetyBatch1Tests
{
    private string _tempDir = string.Empty;
    private string? _previousKeyFileOverride;
    private string? _previousEnvOverride;
    private bool _previousIgnoreEnv;

    /// <summary>Creates an isolated temp directory and clears static key overrides.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-dbsafety-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousEnvOverride = BackupCrypto.EnvKeyOverrideForTests;
        this._previousIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "external", "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;
        BackupCrypto.EnvKeyOverrideForTests = null;
    }

    /// <summary>Restores static overrides and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.EnvKeyOverrideForTests = this._previousEnvOverride;
        BackupCrypto.IgnoreEnvForTests = this._previousIgnoreEnv;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies AES-256-GCM encryption uses unique nonces and rejects wrong key, tamper, truncation, and wrong context.</summary>
    [Test]
    public void BackupCryptoRoundTripAndRejectsTampering()
    {
        var key = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var otherKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var plaintext = "synthetic-backup-payload-0123456789"u8.ToArray();

        var env1 = BackupCrypto.Encrypt(plaintext, key, BackupCrypto.BackupZipContext);
        var env2 = BackupCrypto.Encrypt(plaintext, key, BackupCrypto.BackupZipContext);

        Assert.That(BackupCrypto.IsEncrypted(env1), Is.True);
        Assert.That(env1, Is.Not.EqualTo(env2), "each encryption must use a fresh CSPRNG nonce");
        Assert.That(BackupCrypto.Decrypt(env1, key, BackupCrypto.BackupZipContext), Is.EqualTo(plaintext));

        Assert.That(() => BackupCrypto.Decrypt(env1, otherKey, BackupCrypto.BackupZipContext), Throws.InstanceOf<CryptographicException>());
        Assert.That(() => BackupCrypto.Decrypt(env1, key, BackupCrypto.DatabaseSnapshotContext), Throws.InstanceOf<CryptographicException>());

        var tamperedCipher = (byte[])env1.Clone();
        tamperedCipher[^1] ^= 0x5A;
        Assert.That(() => BackupCrypto.Decrypt(tamperedCipher, key, BackupCrypto.BackupZipContext), Throws.InstanceOf<CryptographicException>());

        var tamperedVersion = (byte[])env1.Clone();
        tamperedVersion[8] = 99;
        Assert.That(() => BackupCrypto.Decrypt(tamperedVersion, key, BackupCrypto.BackupZipContext), Throws.TypeOf<InvalidDataException>());

        Assert.That(() => BackupCrypto.Decrypt(env1[..12], key, BackupCrypto.BackupZipContext), Throws.TypeOf<InvalidDataException>());
    }

    /// <summary>Verifies external key resolution via env override and machine key file outside save/.</summary>
    [Test]
    public void BackupCryptoResolvesExternalKeySourcesAndFailsClosedOnInvalidEnv()
    {
        Assert.That(BackupCrypto.TryResolveKey(), Is.Null);

        BackupCrypto.EnvKeyOverrideForTests = string.Empty;
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>(), "empty HNMO_BACKUP_KEY must fail closed");

        BackupCrypto.EnvKeyOverrideForTests = "   \t ";
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>(), "whitespace-only HNMO_BACKUP_KEY must fail closed");

        BackupCrypto.EnvKeyOverrideForTests = "not-valid-base64!!!";
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>());

        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(new byte[16]);
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>());

        var envKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(envKey);
        Assert.That(BackupCrypto.TryResolveKey(), Is.EqualTo(envKey));

        BackupCrypto.EnvKeyOverrideForTests = null;
        var generated = BackupCrypto.ResolveOrCreateKey();
        Assert.That(generated, Has.Length.EqualTo(BackupCrypto.KeySizeBytes));
        Assert.That(File.Exists(BackupCrypto.KeyFilePathOverrideForTests!), Is.True);
        Assert.That(BackupCrypto.TryResolveKey(), Is.EqualTo(generated));
    }

    /// <summary>Verifies encrypted backups never store the key inside the zip, list safely without a key, and fail closed on wrong key.</summary>
    [Test]
    public void EncryptedBackupRoundTripAndMissingOrWrongKeyBehavior()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"ok\":true}");
        var sqlPath = Path.Combine(this._tempDir, "dump.sql");
        File.WriteAllText(sqlPath, "-- HNMO_DB_BEGIN hnmo\nSELECT 1;");

        var backup = ControlOperations.CreateBackupZip(saveDir, sqlPath, utcNow: new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero));
        var zipPath = Path.Combine(saveDir, "backups", backup.FileName);

        Assert.That(backup.IsEncrypted, Is.True);
        Assert.That(backup.HasChecksums, Is.True);
        Assert.That(backup.IsLegacyFormat, Is.False);
        Assert.That(BackupCrypto.IsEncryptedFile(zipPath), Is.True);
        Assert.That(() => ZipFile.OpenRead(zipPath), Throws.TypeOf<InvalidDataException>());

        var keyBytes = BackupCrypto.TryResolveKey()!;
        var decryptedZip = BackupCrypto.Decrypt(File.ReadAllBytes(zipPath), keyBytes, BackupCrypto.BackupZipContext);
        using (var decryptedArchive = new ZipArchive(new MemoryStream(decryptedZip), ZipArchiveMode.Read))
        {
            Assert.That(decryptedArchive.Entries.Select(e => e.FullName), Has.None.Contains("backup-key"));
        }

        // Listing without the key reports IsEncrypted=true without throwing.
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "missing", "backup-key");
        var listNoKey = ControlOperations.ListBackups(saveDir);
        Assert.That(listNoKey, Has.Count.EqualTo(1));
        Assert.That(listNoKey[0].IsEncrypted, Is.True);
        Assert.That(listNoKey[0].Databases, Is.Null);
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, backup.FileName), Throws.TypeOf<InvalidOperationException>());

        // Wrong key fails before modifying live state.
        var wrongKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"live\":true}");
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, backup.FileName, InstallIdChoice.NotGiven, wrongKey), Throws.InstanceOf<CryptographicException>());
        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-state.json")), Is.EqualTo("{\"live\":true}"));

        // Correct key restores cleanly.
        var restoredSql = ControlOperations.RestoreBackupZip(saveDir, backup.FileName, InstallIdChoice.NotGiven, keyBytes);
        Assert.That(restoredSql, Is.Not.Null);
        Assert.That(File.ReadAllText(restoredSql!), Does.Contain("SELECT 1;"));
        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-state.json")), Is.EqualTo("{\"ok\":true}"));
    }

    /// <summary>Verifies broadened DB credential redaction, JsonArray restore, inline URI/KV redaction, and malformed JSON fail-closed.</summary>
    [Test]
    public void BackupRedactsDatabaseCredentialsAndRestorePreservesLivePassword()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(saveDir);
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            """
            {
              "WebPort": 8080,
              "DatabaseHost": "localhost",
              "PostgresPath": "../postgres/bin",
              "DatabasePassword": "synthetic-live-password",
              "PostgresPassword": "pg-secret-value",
              "DatabaseUrl": "postgresql://appuser:uri-secret@db.internal.example:5432/hnmo",
              "AdminPassword": "non-db-admin-field",
              "ConnectionStrings": {
                "Primary": "Host=localhost;Password=cs-secret"
              },
              "Nested": {
                "ConnectionString": "Host=localhost;Password=inner-secret"
              },
              "Endpoints": [
                { "GameConnectionString": "Host=localhost;Pwd=arr-secret" },
                "postgres://svc:inline-arr-secret@127.0.0.1:5432/hnmo"
              ],
              "ExtensionNote": "DSN=Host=127.0.0.1;Password=ext-kv-secret;Database=hnmo"
            }
            """);

        Assert.That(ControlOperations.IsRedactedInBackup(HostSettingsStore.FileName), Is.True);
        var backup = ControlOperations.CreateBackupZip(saveDir, databaseDumpSqlPath: null, utcNow: null, encrypt: false);
        var zipPath = Path.Combine(saveDir, "backups", backup.FileName);

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var entry = zip.GetEntry($"save/{HostSettingsStore.FileName}");
            Assert.That(entry, Is.Not.Null);
            using var reader = new StreamReader(entry!.Open());
            var archivedJson = reader.ReadToEnd();
            Assert.That(archivedJson, Does.Not.Contain("synthetic-live-password"));
            Assert.That(archivedJson, Does.Not.Contain("pg-secret-value"));
            Assert.That(archivedJson, Does.Not.Contain("uri-secret"));
            Assert.That(archivedJson, Does.Not.Contain("cs-secret"));
            Assert.That(archivedJson, Does.Not.Contain("inner-secret"));
            Assert.That(archivedJson, Does.Not.Contain("arr-secret"));
            Assert.That(archivedJson, Does.Not.Contain("inline-arr-secret"));
            Assert.That(archivedJson, Does.Not.Contain("ext-kv-secret"));
            using var doc = JsonDocument.Parse(archivedJson);
            Assert.That(doc.RootElement.GetProperty("DatabasePassword").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("PostgresPassword").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("DatabaseUrl").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("PostgresPath").GetString(), Is.EqualTo("../postgres/bin"));
            Assert.That(doc.RootElement.GetProperty("AdminPassword").GetString(), Is.EqualTo("non-db-admin-field"));
            Assert.That(doc.RootElement.GetProperty("ConnectionStrings").GetProperty("Primary").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("WebPort").GetInt32(), Is.EqualTo(8080));
            Assert.That(doc.RootElement.GetProperty("Nested").GetProperty("ConnectionString").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("Endpoints")[0].GetProperty("GameConnectionString").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("Endpoints")[1].GetString(), Is.EqualTo("postgres://svc:@127.0.0.1:5432/hnmo"));
            Assert.That(doc.RootElement.GetProperty("ExtensionNote").GetString(), Is.EqualTo("DSN=Host=127.0.0.1;Password=;Database=hnmo"));
        }

        // Restoring over a live install preserves the live DB passwords, including inside JsonArray and inline strings.
        File.WriteAllText(
            settingsPath,
            """
            {
              "WebPort": 9090,
              "DatabasePassword": "live-current-password",
              "PostgresPassword": "live-pg-password",
              "ConnectionStrings": {
                "Primary": "Host=localhost;Password=live-cs"
              },
              "Nested": {
                "ConnectionString": "Host=localhost;Password=live-inner"
              },
              "Endpoints": [
                { "GameConnectionString": "Host=localhost;Pwd=live-arr" },
                "postgres://svc:live-inline-arr@127.0.0.1:5432/hnmo"
              ],
              "ExtensionNote": "DSN=Host=127.0.0.1;Password=live-ext-kv;Database=hnmo"
            }
            """);
        ControlOperations.RestoreBackupZip(saveDir, backup.FileName);
        using (var doc = JsonDocument.Parse(File.ReadAllText(settingsPath)))
        {
            Assert.That(doc.RootElement.GetProperty("WebPort").GetInt32(), Is.EqualTo(8080));
            Assert.That(doc.RootElement.GetProperty("DatabasePassword").GetString(), Is.EqualTo("live-current-password"));
            Assert.That(doc.RootElement.GetProperty("PostgresPassword").GetString(), Is.EqualTo("live-pg-password"));
            Assert.That(doc.RootElement.GetProperty("ConnectionStrings").GetProperty("Primary").GetString(), Is.EqualTo("Host=localhost;Password=live-cs"));
            Assert.That(doc.RootElement.GetProperty("Nested").GetProperty("ConnectionString").GetString(), Is.EqualTo("Host=localhost;Password=live-inner"));
            Assert.That(doc.RootElement.GetProperty("Endpoints")[0].GetProperty("GameConnectionString").GetString(), Is.EqualTo("Host=localhost;Pwd=live-arr"));
            Assert.That(doc.RootElement.GetProperty("Endpoints")[1].GetString(), Is.EqualTo("postgres://svc:live-inline-arr@127.0.0.1:5432/hnmo"));
            Assert.That(doc.RootElement.GetProperty("ExtensionNote").GetString(), Is.EqualTo("DSN=Host=127.0.0.1;Password=live-ext-kv;Database=hnmo"));
        }

        // Malformed backup hnmo-settings.json must fail closed and leave live settings untouched.
        var badName = "malformed-settings.zip";
        var badBytes = "{not-valid-json"u8.ToArray();
        using (var badZip = ZipFile.Open(Path.Combine(saveDir, "backups", badName), ZipArchiveMode.Create))
        {
            using (var s = badZip.CreateEntry($"save/{HostSettingsStore.FileName}").Open())
            {
                s.Write(badBytes);
            }

            using (var s = badZip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                JsonSerializer.Serialize(
                    s,
                    new BackupContents(
                        BackupContents.CurrentFormatVersion,
                        [],
                        new Dictionary<string, string>
                        {
                            [$"save/{HostSettingsStore.FileName}"] = Convert.ToHexStringLower(SHA256.HashData(badBytes)),
                        }));
            }
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, badName), Throws.TypeOf<InvalidDataException>());
        Assert.That(File.ReadAllText(settingsPath), Does.Contain("live-current-password"));

        // Restoring onto a fresh folder succeeds with empty DatabasePassword.
        var freshSave = Path.Combine(this._tempDir, "fresh", "save");
        Directory.CreateDirectory(Path.Combine(freshSave, "backups"));
        File.Copy(zipPath, Path.Combine(freshSave, "backups", backup.FileName));
        ControlOperations.RestoreBackupZip(freshSave, backup.FileName);
        using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(freshSave, HostSettingsStore.FileName))))
        {
            Assert.That(doc.RootElement.GetProperty("DatabasePassword").GetString(), Is.Empty);
        }
    }

    /// <summary>Verifies format v2 SHA-256 checks reject tampered, missing-manifest, oversized-manifest, duplicate, and unverified legacy archives by default.</summary>
    [Test]
    public void BackupRejectsTamperedSha256BeforeMutatingAndReadsLegacyFormat1()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"v\":1}");
        var sqlPath = Path.Combine(this._tempDir, "dump.sql");
        File.WriteAllText(sqlPath, "SELECT 1;");

        var backup = ControlOperations.CreateBackupZip(saveDir, sqlPath, utcNow: null, encrypt: false);
        var zipPath = Path.Combine(saveDir, "backups", backup.FileName);

        // Tamper database.sql inside the zip.
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
        {
            zip.GetEntry("database.sql")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("database.sql").Open());
            writer.Write("DROP TABLE evil;");
        }

        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"untouched\":true}");
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, backup.FileName), Throws.TypeOf<InvalidDataException>().With.Message.Contain("database.sql"));
        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-state.json")), Is.EqualTo("{\"untouched\":true}"));

        // Deleting backup-contents.json must fail closed by default.
        var noManifestName = "no-manifest.zip";
        using (var noManifest = ZipFile.Open(Path.Combine(saveDir, "backups", noManifestName), ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(noManifest.CreateEntry("save/hnmo-state.json").Open());
            w.Write("{\"evil\":true}");
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, noManifestName), Throws.TypeOf<LegacyBackupUnverifiedException>().With.Message.Contain("backup-contents.json"));

        // Oversized backup-contents.json (> 4 MiB) must throw InvalidDataException instead of skipping verification.
        var oversizedName = "oversized-manifest.zip";
        using (var oversized = ZipFile.Open(Path.Combine(saveDir, "backups", oversizedName), ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(oversized.CreateEntry("save/hnmo-state.json").Open()))
            {
                w.Write("{\"oversized\":true}");
            }

            using (var s = oversized.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                s.Write(new byte[(4 * 1024 * 1024) + 16]);
            }
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, oversizedName, InstallIdChoice.NotGiven, null, allowLegacyUnverified: true), Throws.TypeOf<InvalidDataException>());

        // Case-insensitive duplicate entry must be rejected.
        var dupName = "dup-case.zip";
        var dupBytes = "{}"u8.ToArray();
        using (var dup = ZipFile.Open(Path.Combine(saveDir, "backups", dupName), ZipArchiveMode.Create))
        {
            using (var s = dup.CreateEntry("save/a.json").Open())
            {
                s.Write(dupBytes);
            }

            using (var s = dup.CreateEntry("SAVE/a.json").Open())
            {
                s.Write(dupBytes);
            }

            using (var s = dup.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                JsonSerializer.Serialize(
                    s,
                    new BackupContents(
                        BackupContents.CurrentFormatVersion,
                        [],
                        new Dictionary<string, string>
                        {
                            ["save/a.json"] = Convert.ToHexStringLower(SHA256.HashData(dupBytes)),
                        }));
            }
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, dupName), Throws.TypeOf<InvalidDataException>().With.Message.Contain("duplicate"));

        // Legacy format 1 backup is rejected by default and accepted only with explicit allowLegacyUnverified: true.
        var legacyName = "legacy-v1.zip";
        using (var legacy = ZipFile.Open(Path.Combine(saveDir, "backups", legacyName), ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(legacy.CreateEntry("save/hnmo-state.json").Open()))
            {
                w.Write("{\"legacy\":true}");
            }

            using (var w = new StreamWriter(legacy.CreateEntry(ControlOperations.BackupContentsEntryName).Open()))
            {
                JsonSerializer.Serialize(w.BaseStream, new BackupContents(1, ["hnmo"]));
            }
        }

        var legacyInfo = ControlOperations.ListBackups(saveDir).Single(b => b.FileName == legacyName);
        Assert.That(legacyInfo.IsLegacyFormat, Is.True);
        Assert.That(legacyInfo.HasChecksums, Is.False);
        Assert.That(legacyInfo.IsEncrypted, Is.False);

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, legacyName), Throws.TypeOf<LegacyBackupUnverifiedException>().With.Message.Contain("older backup, not checksum-verified"));
        ControlOperations.RestoreBackupZip(saveDir, legacyName, InstallIdChoice.NotGiven, null, allowLegacyUnverified: true);
        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-state.json")), Is.EqualTo("{\"legacy\":true}"));
    }

    /// <summary>Verifies DatabaseSnapshotService rejects missing/wrong encryption key and tampered SHA-256 checksums without requiring PostgreSQL.</summary>
    [Test]
    public async Task SnapshotServiceRejectsEncryptedWithoutKeyAndTamperedChecksumsAsync()
    {
        var service = new DatabaseSnapshotService();
        var key = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var wrongKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);

        using var plainZipStream = new MemoryStream();
        using (var zip = new ZipArchive(plainZipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var tableBytes = "table-binary-bytes"u8.ToArray();
            using (var s = zip.CreateEntry("data.Sample.bin").Open())
            {
                s.Write(tableBytes);
            }

            var manifest = new
            {
                FormatVersion = 3,
                CreatedAt = DateTime.UtcNow,
                Migrations = Array.Empty<string>(),
                AdminPanelMigrations = Array.Empty<string>(),
                Tables = new[] { "data.Sample" },
                TableSha256 = new Dictionary<string, string>
                {
                    ["data.Sample.bin"] = Convert.ToHexStringLower(SHA256.HashData(tableBytes)),
                },
            };
            using (var s = zip.CreateEntry("manifest.json").Open())
            {
                JsonSerializer.Serialize(s, manifest);
            }
        }

        var encrypted = BackupCrypto.Encrypt(plainZipStream.ToArray(), key, BackupCrypto.DatabaseSnapshotContext);
        using var encryptedStream = new MemoryStream(encrypted);
        Assert.That(await service.GetRestoreBlockingReasonAsync(encryptedStream).ConfigureAwait(false), Does.Contain("encrypted"));
        Assert.That(encryptedStream.Position, Is.Zero);
        Assert.That(await service.GetRestoreBlockingReasonAsync(encryptedStream, wrongKey).ConfigureAwait(false), Does.Contain("decrypted"));
        Assert.That(encryptedStream.Position, Is.Zero);

        // Tamper table entry and verify format 3 checksum rejection.
        using var tamperedZipStream = new MemoryStream();
        tamperedZipStream.Write(plainZipStream.ToArray());
        tamperedZipStream.Position = 0;
        using (var zip = new ZipArchive(tamperedZipStream, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("data.Sample.bin")!.Delete();
            using var s = zip.CreateEntry("data.Sample.bin").Open();
            s.Write("tampered-bytes"u8.ToArray());
        }

        tamperedZipStream.Position = 0;
        var reason = await service.GetRestoreBlockingReasonAsync(tamperedZipStream).ConfigureAwait(false);
        Assert.That(reason, Does.Contain("SHA-256 mismatch"));
        Assert.That(tamperedZipStream.Position, Is.Zero);

        // Unhashed extra .bin entry must be rejected.
        using var unhashedZipStream = new MemoryStream();
        unhashedZipStream.Write(plainZipStream.ToArray());
        unhashedZipStream.Position = 0;
        using (var zip = new ZipArchive(unhashedZipStream, ZipArchiveMode.Update, leaveOpen: true))
        {
            using var s = zip.CreateEntry("data.Injected.bin").Open();
            s.Write("extra"u8.ToArray());
        }

        unhashedZipStream.Position = 0;
        var unhashedReason = await service.GetRestoreBlockingReasonAsync(unhashedZipStream).ConfigureAwait(false);
        Assert.That(unhashedReason, Does.Contain("unhashed table entry"));

        // Non-seekable stream must be rejected explicitly.
        using var nonSeekable = new NonSeekableReadStream(plainZipStream.ToArray());
        Assert.ThrowsAsync<ArgumentException>(async () => await service.GetRestoreBlockingReasonAsync(nonSeekable).ConfigureAwait(false));

        // Legacy format 2 without SHA-256 checksums is rejected by default and accepted only with allowLegacyUnverified: true.
        using var legacyZip = new MemoryStream();
        using (var zip = new ZipArchive(legacyZip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var s = zip.CreateEntry("data.Sample.bin").Open())
            {
                s.Write("old"u8.ToArray());
            }

            using (var s = zip.CreateEntry("manifest.json").Open())
            {
                JsonSerializer.Serialize(
                    s,
                    new
                    {
                        FormatVersion = 2,
                        CreatedAt = DateTime.UtcNow,
                        Migrations = Array.Empty<string>(),
                        AdminPanelMigrations = Array.Empty<string>(),
                        Tables = new[] { "data.Sample" },
                    });
            }
        }

        legacyZip.Position = 0;
        Assert.That(await service.GetRestoreBlockingReasonAsync(legacyZip).ConfigureAwait(false), Does.Contain("legacy unverified"));
        legacyZip.Position = 0;
        Assert.That(await service.GetRestoreBlockingReasonAsync(legacyZip, encryptionKey: null, allowLegacyUnverified: true).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Verifies identifier validation, quoting, bounded temp names, and live-drop guard in DatabaseSnapshotSwapPlan.</summary>
    [Test]
    public void SnapshotSwapPlanValidatesIdentifiersAndGuardsLiveDrop()
    {
        Assert.That(DatabaseSnapshotSwapPlan.ValidateDatabaseName("hnmo_s9"), Is.EqualTo("hnmo_s9"));
        Assert.That(() => DatabaseSnapshotSwapPlan.ValidateDatabaseName(string.Empty), Throws.TypeOf<ArgumentException>());
        Assert.That(() => DatabaseSnapshotSwapPlan.ValidateDatabaseName("1bad"), Throws.TypeOf<ArgumentException>());
        Assert.That(() => DatabaseSnapshotSwapPlan.ValidateDatabaseName("hnmo;DROP"), Throws.TypeOf<ArgumentException>());
        Assert.That(DatabaseSnapshotSwapPlan.QuoteIdentifier("a\"b"), Is.EqualTo("\"a\"\"b\""));
        Assert.That(() => DatabaseSnapshotSwapPlan.QuoteIdentifier("a\0b"), Throws.TypeOf<ArgumentException>());

        var longName = new string('a', 63);
        var (restoreDb, prevDb) = DatabaseSnapshotSwapPlan.BuildTempDatabaseNames(longName, "abcdef123456");
        Assert.That(restoreDb.Length, Is.LessThanOrEqualTo(63));
        Assert.That(prevDb.Length, Is.LessThanOrEqualTo(63));
        Assert.That(restoreDb, Is.Not.EqualTo(prevDb));
        Assert.That(restoreDb, Is.Not.EqualTo(longName));
        Assert.That(prevDb, Is.Not.EqualTo(longName));

        Assert.That(() => DatabaseSnapshotSwapPlan.BuildDropTempDatabaseSql("hnmo", "hnmo"), Throws.TypeOf<InvalidOperationException>());
        Assert.That(DatabaseSnapshotSwapPlan.BuildDropTempDatabaseSql("hnmo__prev_1", "hnmo"), Is.EqualTo("DROP DATABASE IF EXISTS \"hnmo__prev_1\";"));
    }

    /// <summary>Verifies swap order, failure-before-swap cleanup, and rollback on post-rename-live failure.</summary>
    [Test]
    public async Task SnapshotSwapPlanOrdersStepsAndRollsBackCleanlyAsync()
    {
        var happy = new FakeSwapExecutor(liveExists: true);
        await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(
            happy,
            "hnmo",
            "run01",
            (tempDb, _) =>
            {
                happy.Steps.Add($"populate:{tempDb}");
                return Task.CompletedTask;
            },
            async (swap, _) =>
            {
                happy.Steps.Add("lock:enter");
                await swap().ConfigureAwait(false);
                happy.Steps.Add("lock:exit");
            }).ConfigureAwait(false);

        Assert.That(
            happy.Steps,
            Is.EqualTo(new[]
            {
                "create:hnmo__restore_run01",
                "populate:hnmo__restore_run01",
                "lock:enter",
                "exists:hnmo",
                "allow-conn:hnmo__restore_run01=false",
                "terminate:hnmo__restore_run01",
                "allow-conn:hnmo=false",
                "terminate:hnmo",
                "rename:hnmo->hnmo__prev_run01",
                "rename:hnmo__restore_run01->hnmo",
                "allow-conn:hnmo=true",
                "terminate:hnmo__prev_run01",
                "drop:hnmo__prev_run01",
                "lock:exit",
            }));

        // Maintenance database "postgres" must never be targeted for swap.
        var maint = new FakeSwapExecutor(liveExists: true);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(maint, "postgres", "runm", (_, _) => Task.CompletedTask).ConfigureAwait(false));
        Assert.That(maint.Steps, Is.Empty);

        // Failure before swap drops restoreDb and never touches live.
        var failPopulate = new FakeSwapExecutor(liveExists: true);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(
                failPopulate,
                "hnmo",
                "run02",
                (_, _) => throw new InvalidOperationException("bad dump")).ConfigureAwait(false));
        Assert.That(failPopulate.Steps, Is.EqualTo(new[]
        {
            "create:hnmo__restore_run02",
            "terminate:hnmo__restore_run02",
            "drop:hnmo__restore_run02",
        }));

        // Failure promoting restoreDb after renaming live rolls back prevDb -> live and drops restoreDb.
        var failPromote = new FakeSwapExecutor(liveExists: true) { FailOnRenameFrom = "hnmo__restore_run03" };
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(
                failPromote,
                "hnmo",
                "run03",
                (tempDb, _) =>
                {
                    failPromote.Steps.Add($"populate:{tempDb}");
                    return Task.CompletedTask;
                }).ConfigureAwait(false));
        Assert.That(failPromote.Steps, Is.EqualTo(new[]
        {
            "create:hnmo__restore_run03",
            "populate:hnmo__restore_run03",
            "exists:hnmo",
            "allow-conn:hnmo__restore_run03=false",
            "terminate:hnmo__restore_run03",
            "allow-conn:hnmo=false",
            "terminate:hnmo",
            "rename:hnmo->hnmo__prev_run03",
            "terminate:hnmo__prev_run03",
            "rename:hnmo__prev_run03->hnmo",
            "allow-conn:hnmo=true",
            "terminate:hnmo__restore_run03",
            "drop:hnmo__restore_run03",
        }));

        // Double failure (promote + rollback rename) must name prevDb clearly.
        var failBoth = new FakeSwapExecutor(liveExists: true) { FailOnRenameFrom = "hnmo__restore_run05", FailOnRollbackFrom = "hnmo__prev_run05" };
        var doubleEx = Assert.ThrowsAsync<AggregateException>(async () =>
            await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(failBoth, "hnmo", "run05", (_, _) => Task.CompletedTask).ConfigureAwait(false));
        Assert.That(doubleEx!.Message, Does.Contain("hnmo__prev_run05"));

        // First install where live DB does not exist yet.
        var fresh = new FakeSwapExecutor(liveExists: false);
        await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(fresh, "hnmo", "run04", (_, _) => Task.CompletedTask).ConfigureAwait(false);
        Assert.That(fresh.Steps, Is.EqualTo(new[]
        {
            "create:hnmo__restore_run04",
            "exists:hnmo",
            "allow-conn:hnmo__restore_run04=false",
            "terminate:hnmo__restore_run04",
            "rename:hnmo__restore_run04->hnmo",
            "allow-conn:hnmo=true",
        }));
    }

    /// <summary>Verifies advisory lock keys normalize all loopback aliases, default port, and database casing identically.</summary>
    [Test]
    public void DatabaseMigrationLockKeyNormalizesLoopbackAliases()
    {
        var hosts = new[]
        {
            "Host=localhost;Port=5432;Database=HNMO",
            "Host=LOCALHOST.;Port=5432;Database=hnmo",
            "Host=127.0.0.1;Port=5432;Database=hnmo",
            "Host=127.0.0.42;Database=hnmo",
            "Host=::1;Port=5432;Database=hnmo",
            "Host=[::1];Port=5432;Database=hnmo",
            "Host=0:0:0:0:0:0:0:1;Port=5432;Database=hnmo",
            "Host=::ffff:127.0.0.1;Port=5432;Database=hnmo",
            "Database=hnmo",
        };

        var baseline = DatabaseMigrationLockKey.Compute(hosts[0]);
        foreach (var conn in hosts)
        {
            Assert.That(DatabaseMigrationLockKey.Compute(conn), Is.EqualTo(baseline), $"mismatch for {conn}");
        }

        Assert.That(DatabaseMigrationLockKey.Compute("Host=127.0.0.1;Port=55432;Database=hnmo"), Is.Not.EqualTo(baseline));
        Assert.That(DatabaseMigrationLockKey.Compute("Host=127.0.0.1;Port=5432;Database=hnmo_s9"), Is.Not.EqualTo(baseline));
        Assert.That(DatabaseMigrationLockKey.Compute("Host=db.internal.example;Port=5432;Database=hnmo"), Is.Not.EqualTo(baseline));
        Assert.That(DatabaseMigrationLockKey.Compute(hosts[0], "other-purpose"), Is.Not.EqualTo(baseline));

        // Multi-host order independence and per-host port parsing.
        Assert.That(
            DatabaseMigrationLockKey.Compute("Host=b.internal.example:5433,a.internal.example:5432;Database=hnmo"),
            Is.EqualTo(DatabaseMigrationLockKey.Compute("Host=a.internal.example:5432,b.internal.example:5433;Database=hnmo")));

        // Unix socket path trailing slash trimmed while preserving case sensitivity.
        Assert.That(
            DatabaseMigrationLockKey.Compute("Host=/var/run/postgresql/;Port=5432;Database=hnmo"),
            Is.EqualTo(DatabaseMigrationLockKey.Compute("Host=/var/run/postgresql;Port=5432;Database=hnmo")));
        Assert.That(
            DatabaseMigrationLockKey.Compute("Host=/var/run/PostgreSQL;Port=5432;Database=hnmo"),
            Is.Not.EqualTo(DatabaseMigrationLockKey.Compute("Host=/var/run/postgresql;Port=5432;Database=hnmo")));

        // Empty Database falls back to Username.
        Assert.That(
            DatabaseMigrationLockKey.Compute("Host=127.0.0.1;Port=5432;Username=hnmo_app"),
            Is.EqualTo(DatabaseMigrationLockKey.Compute("Host=127.0.0.1;Port=5432;Database=hnmo_app")));

        // Purpose must not contain ':'.
        Assert.That(() => DatabaseMigrationLockKey.Compute(hosts[0], "bad:purpose"), Throws.TypeOf<ArgumentException>());
    }

    /// <summary>Verifies PostgresBootstrap, PersistenceContextProvider, PostgresSharedAccountStore, AdminUserRepository, and DatabaseSnapshotService share one advisory lock key.</summary>
    [Test]
    public void AdvisoryLockKeyMatchesAcrossBootstrapAndMigrationCallers()
    {
        var equivalents = new[]
        {
            "Host=localhost;Port=5432;Database=HNMO;Username=postgres;Password=admin",
            "Host=LOCALHOST ;Port=5432;Database= hnmo ;Username=other;Password=secret",
            "Host=127.0.0.1;Database=hnmo",
            "Host=[::1];Port=5432;Database=hnmo",
        };

        var expected = DatabaseMigrationLockKey.Compute(equivalents[0], DatabaseMigrationLockKey.MigrationPurpose);
        foreach (var conn in equivalents)
        {
            Assert.That(PostgresBootstrap.ComputeAdvisoryLockKey(conn), Is.EqualTo(expected), $"bootstrap default mismatch for {conn}");
            Assert.That(PostgresBootstrap.ComputeAdvisoryLockKey(conn, DatabaseMigrationLockKey.MigrationPurpose), Is.EqualTo(expected), $"bootstrap migration mismatch for {conn}");
            Assert.That(DatabaseMigrationLockKey.Compute(conn), Is.EqualTo(expected), $"migration mismatch for {conn}");
        }

        Assert.That(PostgresBootstrap.ComputeAdvisoryLockKey("Host=127.0.0.1;Port=55432;Database=hnmo"), Is.Not.EqualTo(expected));
        Assert.That(PostgresBootstrap.ComputeAdvisoryLockKey("Host=127.0.0.1;Port=5432;Database=hnmo_s9"), Is.Not.EqualTo(expected));
    }

    /// <summary>Verifies format-1 archives with partial SHA-256 checksums and unhashed database.sql are rejected and flagged as legacy without checksums.</summary>
    [Test]
    public void FormatDowngradeWithPartialChecksumsIsRejectedAndInspectionReportsNoChecksums()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(Path.Combine(saveDir, "backups"));
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"live\":true}");

        const string downgradeName = "downgrade-v1-partial.zip";
        var zipPath = Path.Combine(saveDir, "backups", downgradeName);
        var benignBytes = "{\"ok\":true}"u8.ToArray();
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry("save/hnmo-state.json").Open())
            {
                s.Write(benignBytes);
            }

            using (var s = zip.CreateEntry("database.sql").Open())
            {
                s.Write("DROP TABLE evil;"u8.ToArray());
            }

            using (var s = zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open())
            {
                JsonSerializer.Serialize(
                    s,
                    new BackupContents(
                        BackupContents.LegacyFormatVersion,
                        ["hnmo"],
                        new Dictionary<string, string>
                        {
                            ["save/hnmo-state.json"] = Convert.ToHexStringLower(SHA256.HashData(benignBytes)),
                        }));
            }
        }

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            Assert.That(() => ControlOperations.VerifyBackupChecksums(zip, allowLegacyUnverified: false), Throws.TypeOf<InvalidDataException>());
            Assert.That(() => ControlOperations.VerifyBackupChecksums(zip, allowLegacyUnverified: true), Throws.TypeOf<InvalidDataException>());
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, downgradeName), Throws.TypeOf<InvalidDataException>());
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, downgradeName, InstallIdChoice.NotGiven, null, allowLegacyUnverified: true), Throws.TypeOf<InvalidDataException>());
        Assert.That(File.ReadAllText(Path.Combine(saveDir, "hnmo-state.json")), Is.EqualTo("{\"live\":true}"));

        var info = ControlOperations.ListBackups(saveDir).Single(b => b.FileName == downgradeName);
        Assert.That(info.HasChecksums, Is.False);
        Assert.That(info.IsLegacyFormat, Is.False, "downgraded format-1 archive with partial EntrySha256 is not a genuine legacy backup");
    }

    /// <summary>Verifies BuildMaintenanceLockConnectionString scopes advisory locks to postgres while preserving target-DB key separation.</summary>
    [Test]
    public void DatabaseMigrationLockKeyDefaultsToMaintenanceDatabaseScope()
    {
        const string targetCs = "Host=127.0.0.1;Port=55432;Database=hnmo_s9;Username=hnmo_app;Password=synth-pw";
        var lockBuilder = new Npgsql.NpgsqlConnectionStringBuilder(DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(targetCs));
        Assert.That(lockBuilder.Database, Is.EqualTo(DatabaseMigrationLockKey.MaintenanceDatabase));
        Assert.That(lockBuilder.Pooling, Is.False);
        Assert.That(lockBuilder.Host, Is.EqualTo("127.0.0.1"));
        Assert.That(lockBuilder.Port, Is.EqualTo(55432));
        Assert.That(lockBuilder.Username, Is.EqualTo("hnmo_app"));
        Assert.That(lockBuilder.Password, Is.EqualTo("synth-pw"));
        Assert.That(DatabaseMigrationLockKey.Compute(targetCs), Is.Not.EqualTo(DatabaseMigrationLockKey.Compute("Host=127.0.0.1;Port=55432;Database=hnmo;Username=hnmo_app;Password=synth-pw")));
    }

    /// <summary>Verifies duplicate case-colliding manifests, Format 0/3, null checksums, snapshot extra files, and key-scoped BackupDumpCache.</summary>
    [Test]
    public async Task ManifestValidationRejectsDuplicatesUnsupportedFormatsAndNullChecksumsAsync()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        var backupsDir = Path.Combine(saveDir, "backups");
        Directory.CreateDirectory(backupsDir);

        // Duplicate case-colliding backup manifest entries.
        const string dupManifestName = "dup-manifest.zip";
        using (var zip = ZipFile.Open(Path.Combine(backupsDir, dupManifestName), ZipArchiveMode.Create))
        {
            using (var s = new StreamWriter(zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open()))
            {
                s.Write("""{"Format":2,"Databases":[],"EntrySha256":{}}""");
            }

            using (var s = new StreamWriter(zip.CreateEntry("BACKUP-CONTENTS.JSON").Open()))
            {
                s.Write("""{"Format":1,"Databases":[]}""");
            }
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, dupManifestName, InstallIdChoice.NotGiven, null, allowLegacyUnverified: true), Throws.TypeOf<InvalidDataException>().With.Message.Contain("duplicate manifest"));

        // Unsupported Format == 0 and Format == 3 rejected even with allowLegacyUnverified: true, and not flagged as legacy.
        foreach (var badFormat in new[] { 0, 3 })
        {
            var badName = $"format-{badFormat}.zip";
            using (var zip = ZipFile.Open(Path.Combine(backupsDir, badName), ZipArchiveMode.Create))
            {
                using (var s = new StreamWriter(zip.CreateEntry("save/a.json").Open()))
                {
                    s.Write("{}");
                }

                using (var s = new StreamWriter(zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open()))
                {
                    s.Write($$"""{"Format":{{badFormat}},"Databases":[]}""");
                }
            }

            Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, badName, InstallIdChoice.NotGiven, null, allowLegacyUnverified: true), Throws.TypeOf<InvalidDataException>().With.Message.Contain("unsupported"));
            var badInfo = ControlOperations.ListBackups(saveDir).Single(b => b.FileName == badName);
            Assert.That(badInfo.IsLegacyFormat, Is.False);
            Assert.That(badInfo.HasChecksums, Is.False);
        }

        // Null checksum value throws InvalidDataException instead of NullReferenceException.
        const string nullChecksumName = "null-checksum.zip";
        using (var zip = ZipFile.Open(Path.Combine(backupsDir, nullChecksumName), ZipArchiveMode.Create))
        {
            using (var s = new StreamWriter(zip.CreateEntry("save/a.json").Open()))
            {
                s.Write("{}");
            }

            using (var s = new StreamWriter(zip.CreateEntry(ControlOperations.BackupContentsEntryName).Open()))
            {
                s.Write("""{"Format":2,"Databases":[],"EntrySha256":{"save/a.json":null}}""");
            }
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, nullChecksumName), Throws.TypeOf<InvalidDataException>().With.Message.Contain("missing checksum"));

        // Snapshot service rejects duplicate case-colliding manifest.json and unexpected non-.bin entries.
        var service = new DatabaseSnapshotService();
        using (var dupSnap = new MemoryStream())
        {
            using (var zip = new ZipArchive(dupSnap, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var s = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                {
                    s.Write("{}");
                }

                using (var s = new StreamWriter(zip.CreateEntry("MANIFEST.JSON").Open()))
                {
                    s.Write("{}");
                }
            }

            dupSnap.Position = 0;
            Assert.That(await service.GetRestoreBlockingReasonAsync(dupSnap).ConfigureAwait(false), Does.Contain("duplicate manifest"));
        }

        using (var extraSnap = new MemoryStream())
        {
            var tableBytes = "tbl"u8.ToArray();
            using (var zip = new ZipArchive(extraSnap, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var s = zip.CreateEntry("data.Sample.bin").Open())
                {
                    s.Write(tableBytes);
                }

                using (var s = new StreamWriter(zip.CreateEntry("evil.txt").Open()))
                {
                    s.Write("payload");
                }

                using (var s = zip.CreateEntry("manifest.json").Open())
                {
                    JsonSerializer.Serialize(
                        s,
                        new
                        {
                            FormatVersion = 3,
                            CreatedAt = DateTime.UtcNow,
                            Migrations = Array.Empty<string>(),
                            AdminPanelMigrations = Array.Empty<string>(),
                            Tables = new[] { "data.Sample" },
                            TableSha256 = new Dictionary<string, string>
                            {
                                ["data.Sample.bin"] = Convert.ToHexStringLower(SHA256.HashData(tableBytes)),
                            },
                        });
                }
            }

            extraSnap.Position = 0;
            Assert.That(await service.GetRestoreBlockingReasonAsync(extraSnap).ConfigureAwait(false), Does.Contain("evil.txt"));
        }

        // BackupDumpCache is scoped by key fingerprint: wrong key must never hit the valid-key cache entry.
        var cacheSave = Path.Combine(this._tempDir, "cache-save");
        Directory.CreateDirectory(cacheSave);
        File.WriteAllText(Path.Combine(cacheSave, "hnmo-state.json"), "{\"ok\":true}");
        var rightKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var wrongKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var created = ControlOperations.CreateBackupZip(cacheSave, databaseDumpSqlPath: null, utcNow: null, encrypt: true, encryptionKey: rightKey);
        var rightList = ControlOperations.ListBackups(cacheSave, rightKey).Single(b => b.FileName == created.FileName);
        Assert.That(rightList.HasChecksums, Is.True);
        var wrongList = ControlOperations.ListBackups(cacheSave, wrongKey).Single(b => b.FileName == created.FileName);
        Assert.That(wrongList.HasChecksums, Is.False);
        Assert.That(wrongList.Databases, Is.Null);
    }

    /// <summary>Verifies BackupPath rejects drive-relative paths, ADS colons, rooted names, and dangling symlinks.</summary>
    [Test]
    public void BackupPathRejectsDriveRelativeAdsAndDanglingSymlinks()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        var backupsDir = Path.Combine(saveDir, "backups");
        Directory.CreateDirectory(backupsDir);

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, "C:evil.zip"), Throws.TypeOf<ArgumentException>());
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, "foo:stream"), Throws.TypeOf<ArgumentException>());
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, Path.Combine(backupsDir, "abs.zip")), Throws.TypeOf<ArgumentException>());
        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, "."), Throws.TypeOf<ArgumentException>());

        var missingTarget = Path.Combine(this._tempDir, "does-not-exist.zip");
        var danglingBackupLink = Path.Combine(backupsDir, "dangling.zip");
        try
        {
            File.CreateSymbolicLink(danglingBackupLink, missingTarget);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Assert.Ignore($"Symbolic link creation is not permitted in this environment: {ex.Message}");
        }

        Assert.That(() => ControlOperations.RestoreBackupZip(saveDir, "dangling.zip"), Throws.TypeOf<InvalidDataException>().With.Message.Contain("symlink"));
        Assert.That(() => ControlOperations.EnsureNoReparsePointAlongPath(saveDir, danglingBackupLink), Throws.TypeOf<InvalidDataException>().With.Message.Contain("symlink"));
    }

    /// <summary>Verifies newly created Windows backup keys have no broad ACEs and ReadKeyFile rejects BUILTIN\Users read access.</summary>
    [Test]
    public void WindowsBackupKeyAclRejectsBroadUsersReadAccess()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Windows ACL enforcement test.");
        }

        var key = BackupCrypto.ResolveOrCreateKey();
        var keyPath = BackupCrypto.KeyFilePathOverrideForTests!;
        Assert.That(BackupCrypto.TryResolveKey(), Is.EqualTo(key));

        var fileInfo = new FileInfo(keyPath);
        var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var everyoneSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var authUsersSid = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var initialSecurity = fileInfo.GetAccessControl(AccessControlSections.Access);
        foreach (AuthorizationRule rule in initialSecurity.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            if (rule is FileSystemAccessRule fsRule && fsRule.AccessControlType == AccessControlType.Allow)
            {
                Assert.That(fsRule.IdentityReference, Is.Not.EqualTo(usersSid));
                Assert.That(fsRule.IdentityReference, Is.Not.EqualTo(everyoneSid));
                Assert.That(fsRule.IdentityReference, Is.Not.EqualTo(authUsersSid));
            }
        }

        // Grant BUILTIN\Users Read and verify TryResolveKey fails closed before DPAPI Unprotect.
        initialSecurity.AddAccessRule(new FileSystemAccessRule(usersSid, FileSystemRights.Read, AccessControlType.Allow));
        fileInfo.SetAccessControl(initialSecurity);

        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>().With.Message.Contain("ACL"));
    }

    /// <summary>Verifies Unix temp root filtering includes macOS /private/tmp, /private/var/tmp, and /var/folders paths.</summary>
    [Test]
    public void UnixTempRootsIncludeMacOsPrivateAndVarFolders()
    {
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/tmp"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/tmp/state"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/var/tmp"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/var/tmp/state"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/private/tmp"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/private/tmp/state"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/private/var/tmp"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/private/var/tmp/state"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/var/folders"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/var/folders/ab/cdef/T"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/private/var/folders/ab/cdef/T"), Is.True);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/var/lib/hnmo"), Is.False);
        Assert.That(BackupCrypto.IsDisallowedTempRoot("/srv/hnmo/state"), Is.False);
    }

    /// <summary>Verifies DatabaseSnapshotSwapPlan retries re-enabling connections after restore promotion and surfaces recovery SQL on double failure.</summary>
    [Test]
    public async Task SnapshotSwapPlanRetriesReEnableConnectionsAfterPromoteAsync()
    {
        var transient = new FakeSwapExecutor(liveExists: true) { RemainingReenableFailures = 1 };
        await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(transient, "hnmo", "run06", (_, _) => Task.CompletedTask).ConfigureAwait(false);
        Assert.That(transient.Steps, Does.Contain("allow-conn:hnmo=true"));
        Assert.That(transient.Steps, Does.Contain("drop:hnmo__prev_run06"));
        Assert.That(transient.Steps.Count(s => s == "allow-conn:hnmo=true"), Is.EqualTo(1));

        var persistent = new FakeSwapExecutor(liveExists: true) { RemainingReenableFailures = 5 };
        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(persistent, "hnmo", "run07", (_, _) => Task.CompletedTask).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain("ALLOW_CONNECTIONS true"));
        Assert.That(persistent.Steps, Does.Not.Contain("drop:hnmo__restore_run07"));
    }

    /// <summary>Verifies constant-time security code comparison handles equality, mismatch, case, length, and null/empty.</summary>
    [Test]
    public void SecurityCodeComparerMatchesExactNonEmptyValuesOnly()
    {
        Assert.That(SecurityCodeComparer.FixedTimeEquals("1234567", "1234567"), Is.True);
        Assert.That(SecurityCodeComparer.FixedTimeEquals("1234567", "1234568"), Is.False);
        Assert.That(SecurityCodeComparer.FixedTimeEquals("123456", "1234567"), Is.False);
        Assert.That(SecurityCodeComparer.FixedTimeEquals("Abc", "abc"), Is.False);
        Assert.That(SecurityCodeComparer.FixedTimeEquals(string.Empty, string.Empty), Is.False);
        Assert.That(SecurityCodeComparer.FixedTimeEquals(null, "1234567"), Is.False);
        Assert.That(SecurityCodeComparer.FixedTimeEquals("1234567", null), Is.False);
    }

    /// <summary>Verifies SCRAM-SHA-256 verifier matches exact RFC 5802 / PostgreSQL derivation and uses unique CSPRNG salts.</summary>
    [Test]
    public void ScramSha256VerifierMatchesKnownVectorAndOmitsPlaintext()
    {
        // RFC 7677 section 3 known vector: password = "pencil", salt = "QSXCR+Q6sek8bf92" (base64), iterations = 4096.
        var salt = Convert.FromBase64String("QSXCR+Q6sek8bf92");
        var actual = ScramSha256Verifier.CreateVerifier("pencil", salt, 4096);

        var saltedPassword = Rfc2898DeriveBytes.Pbkdf2("pencil"u8, salt, 4096, HashAlgorithmName.SHA256, 32);
        var expectedStored = Convert.ToBase64String(SHA256.HashData(HMACSHA256.HashData(saltedPassword, "Client Key"u8)));
        var expectedServer = Convert.ToBase64String(HMACSHA256.HashData(saltedPassword, "Server Key"u8));
        Assert.That(actual, Is.EqualTo($"SCRAM-SHA-256$4096:QSXCR+Q6sek8bf92${expectedStored}:{expectedServer}"));

        var v1 = ScramSha256Verifier.CreateVerifier("synthetic-role-pw");
        var v2 = ScramSha256Verifier.CreateVerifier("synthetic-role-pw");
        Assert.That(v1, Does.StartWith("SCRAM-SHA-256$4096:"));
        Assert.That(v1, Does.Not.Contain("synthetic-role-pw"));
        Assert.That(v1, Does.Not.Contain("'"));
        Assert.That(v1, Is.Not.EqualTo(v2), "each generated verifier must use a fresh random salt");

        // RFC 4013 SASLprep: fullwidth 'A' (\uFF21) + NBSP (\u00A0) + soft hyphen (\u00AD) + 'B' normalizes to "A B".
        var unicodeVerifier = ScramSha256Verifier.CreateVerifier("\uFF21\u00A0\u00ADB", salt, 4096);
        var asciiVerifier = ScramSha256Verifier.CreateVerifier("A B", salt, 4096);
        Assert.That(unicodeVerifier, Is.EqualTo(asciiVerifier));
    }

    /// <summary>Verifies WebhookSecretProtection accepts legacy plaintext, rejects protected payloads, and fails closed when protecting without a protector.</summary>
    [Test]
    public void WebhookSecretProtectionFailsClosedWithoutProtector()
    {
        var previous = WebhookSecretProtection.Current;
        try
        {
            WebhookSecretProtection.Configure(null);
            Assert.That(WebhookSecretProtection.TryUnprotect("legacy-plain-secret", WebhookSecretProtection.DiscordWebhookContext, out var plain), Is.True);
            Assert.That(plain, Is.EqualTo("legacy-plain-secret"));

            Assert.That(WebhookSecretProtection.TryUnprotect("dp:v1:opaque-ciphertext", WebhookSecretProtection.DiscordWebhookContext, out var rejected), Is.False);
            Assert.That(rejected, Is.Empty);

            Assert.That(() => WebhookSecretProtection.Protect("new-secret", WebhookSecretProtection.DiscordWebhookContext), Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => WebhookSecretProtection.Protect("dp:v1:untrusted-input", WebhookSecretProtection.DiscordWebhookContext), Throws.TypeOf<InvalidOperationException>());
            Assert.That(() => WebhookSecretProtection.ProtectIfLegacyOrKeepStored("legacy-plain-secret", WebhookSecretProtection.DiscordWebhookContext), Throws.TypeOf<InvalidOperationException>());
            Assert.That(WebhookSecretProtection.ProtectIfLegacyOrKeepStored("dp:v1:existing-cipher", WebhookSecretProtection.DiscordWebhookContext), Is.EqualTo("dp:v1:existing-cipher"));
        }
        finally
        {
            WebhookSecretProtection.Configure(previous);
        }
    }

    private sealed class NonSeekableReadStream(byte[] data) : MemoryStream(data, writable: false)
    {
        public override bool CanSeek => false;
    }

    /// <summary>Verifies CreateBackupZip caches encrypted backups under the real key fingerprint rather than zeroed key bytes.</summary>
    [Test]
    public void EncryptedBackupCacheUsesRealKeyFingerprintAndMissesZeroKey()
    {
        var saveDir = Path.Combine(this._tempDir, "save-cache-fp");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"ok\":true}");

        var realKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        var zeroKey = new byte[BackupCrypto.KeySizeBytes];

        var created = ControlOperations.CreateBackupZip(
            saveDir,
            databaseDumpSqlPath: null,
            utcNow: new DateTimeOffset(2026, 12, 21, 8, 30, 0, TimeSpan.Zero),
            encrypt: true,
            encryptionKey: realKey);
        Assert.That(created.IsEncrypted, Is.True);

        // Passing the real key hits cache (same metadata) without throwing.
        BackupCrypto.IgnoreEnvForTests = true;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(realKey);
        var withReal = ControlOperations.ListBackups(saveDir).Single(b => b.FileName == created.FileName);
        Assert.That(withReal.IsEncrypted, Is.True);
        Assert.That(withReal.HasChecksums, Is.True);
        Assert.That(ControlOperations.BackupHasDatabaseDump(Path.Combine(saveDir, "backups", created.FileName)), Is.False);

        // Passing 32 zero bytes must NOT hit the cache entry written by CreateBackupZip.
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(zeroKey);
        var withZero = ControlOperations.ListBackups(saveDir).Single(b => b.FileName == created.FileName);
        Assert.That(withZero.IsEncrypted, Is.True);
        Assert.That(withZero.HasChecksums, Is.False);
    }

    private sealed class FakeSwapExecutor(bool liveExists) : ISnapshotSwapExecutor
    {
        public System.Collections.Generic.List<string> Steps { get; } = [];

        public string? FailOnRenameFrom { get; init; }

        public string? FailOnRollbackFrom { get; init; }

        public int RemainingReenableFailures { get; set; }

        public Task<bool> DatabaseExistsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.Steps.Add($"exists:{databaseName}");
            return Task.FromResult(liveExists);
        }

        public Task CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.Steps.Add($"create:{databaseName}");
            return Task.CompletedTask;
        }

        public Task SetAllowConnectionsAsync(string databaseName, bool allowConnections, CancellationToken cancellationToken)
        {
            if (allowConnections && this.RemainingReenableFailures > 0)
            {
                this.RemainingReenableFailures--;
                throw new InvalidOperationException($"simulated ALLOW_CONNECTIONS failure on {databaseName}");
            }

            this.Steps.Add($"allow-conn:{databaseName}={(allowConnections ? "true" : "false")}");
            return Task.CompletedTask;
        }

        public Task TerminateConnectionsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.Steps.Add($"terminate:{databaseName}");
            return Task.CompletedTask;
        }

        public Task RenameDatabaseAsync(string fromDatabase, string toDatabase, CancellationToken cancellationToken)
        {
            if (string.Equals(fromDatabase, this.FailOnRenameFrom, StringComparison.Ordinal)
                || string.Equals(fromDatabase, this.FailOnRollbackFrom, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"simulated rename failure from {fromDatabase}");
            }

            this.Steps.Add($"rename:{fromDatabase}->{toDatabase}");
            return Task.CompletedTask;
        }

        public Task DropTempDatabaseIfExistsAsync(string tempDatabase, string liveDatabase, CancellationToken cancellationToken)
        {
            Assert.That(tempDatabase, Is.Not.EqualTo(liveDatabase), "must never drop live database");
            this.Steps.Add($"drop:{tempDatabase}");
            return Task.CompletedTask;
        }
    }
}
