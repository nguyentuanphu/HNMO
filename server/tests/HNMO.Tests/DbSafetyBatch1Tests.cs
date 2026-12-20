// <copyright file="DbSafetyBatch1Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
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

    /// <summary>Creates an isolated temp directory and clears static key overrides.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-dbsafety-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousEnvOverride = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "external", "backup-key");
        BackupCrypto.EnvKeyOverrideForTests = string.Empty;
    }

    /// <summary>Restores static overrides and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.EnvKeyOverrideForTests = this._previousEnvOverride;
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

        BackupCrypto.EnvKeyOverrideForTests = "not-valid-base64!!!";
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>());

        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(new byte[16]);
        Assert.That(BackupCrypto.TryResolveKey, Throws.TypeOf<InvalidOperationException>());

        var envKey = RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes);
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(envKey);
        Assert.That(BackupCrypto.TryResolveKey(), Is.EqualTo(envKey));

        BackupCrypto.EnvKeyOverrideForTests = string.Empty;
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

        var backup = ControlOperations.CreateBackupZip(saveDir, sqlPath, utcNow: new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero), encrypt: true);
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

    /// <summary>Verifies DatabasePassword and DB credential fields are redacted from backups and live password is preserved on restore.</summary>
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
              "DatabasePassword": "synthetic-live-password",
              "Nested": {
                "ConnectionString": "Host=localhost;Password=inner-secret"
              }
            }
            """);

        Assert.That(ControlOperations.IsRedactedInBackup(HostSettingsStore.FileName), Is.True);
        var backup = ControlOperations.CreateBackupZip(saveDir);
        var zipPath = Path.Combine(saveDir, "backups", backup.FileName);

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var entry = zip.GetEntry($"save/{HostSettingsStore.FileName}");
            Assert.That(entry, Is.Not.Null);
            using var reader = new StreamReader(entry!.Open());
            var archivedJson = reader.ReadToEnd();
            Assert.That(archivedJson, Does.Not.Contain("synthetic-live-password"));
            Assert.That(archivedJson, Does.Not.Contain("inner-secret"));
            using var doc = JsonDocument.Parse(archivedJson);
            Assert.That(doc.RootElement.GetProperty("DatabasePassword").GetString(), Is.Empty);
            Assert.That(doc.RootElement.GetProperty("WebPort").GetInt32(), Is.EqualTo(8080));
            Assert.That(doc.RootElement.GetProperty("Nested").GetProperty("ConnectionString").GetString(), Is.Empty);
        }

        // Restoring over a live install preserves the live DB password.
        File.WriteAllText(
            settingsPath,
            """
            {
              "WebPort": 9090,
              "DatabasePassword": "live-current-password",
              "Nested": {
                "ConnectionString": "Host=localhost;Password=live-inner"
              }
            }
            """);
        ControlOperations.RestoreBackupZip(saveDir, backup.FileName);
        using (var doc = JsonDocument.Parse(File.ReadAllText(settingsPath)))
        {
            Assert.That(doc.RootElement.GetProperty("WebPort").GetInt32(), Is.EqualTo(8080));
            Assert.That(doc.RootElement.GetProperty("DatabasePassword").GetString(), Is.EqualTo("live-current-password"));
            Assert.That(doc.RootElement.GetProperty("Nested").GetProperty("ConnectionString").GetString(), Is.EqualTo("Host=localhost;Password=live-inner"));
        }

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

    /// <summary>Verifies format v2 SHA-256 checksums reject tampered entries before touching save/ and format v1 remains readable.</summary>
    [Test]
    public void BackupRejectsTamperedSha256BeforeMutatingAndReadsLegacyFormat1()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(saveDir);
        File.WriteAllText(Path.Combine(saveDir, "hnmo-state.json"), "{\"v\":1}");
        var sqlPath = Path.Combine(this._tempDir, "dump.sql");
        File.WriteAllText(sqlPath, "SELECT 1;");

        var backup = ControlOperations.CreateBackupZip(saveDir, sqlPath);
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

        // Legacy format 1 backup remains readable and flagged IsLegacyFormat=true.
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

        ControlOperations.RestoreBackupZip(saveDir, legacyName);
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
                "terminate:hnmo__restore_run01",
                "terminate:hnmo",
                "rename:hnmo->hnmo__prev_run01",
                "rename:hnmo__restore_run01->hnmo",
                "terminate:hnmo__prev_run01",
                "drop:hnmo__prev_run01",
                "lock:exit",
            }));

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
            "terminate:hnmo__restore_run03",
            "terminate:hnmo",
            "rename:hnmo->hnmo__prev_run03",
            "terminate:hnmo__prev_run03",
            "rename:hnmo__prev_run03->hnmo",
            "terminate:hnmo__restore_run03",
            "drop:hnmo__restore_run03",
        }));

        // First install where live DB does not exist yet.
        var fresh = new FakeSwapExecutor(liveExists: false);
        await DatabaseSnapshotSwapPlan.ExecuteSwapAsync(fresh, "hnmo", "run04", (_, _) => Task.CompletedTask).ConfigureAwait(false);
        Assert.That(fresh.Steps, Is.EqualTo(new[]
        {
            "create:hnmo__restore_run04",
            "exists:hnmo",
            "terminate:hnmo__restore_run04",
            "rename:hnmo__restore_run04->hnmo",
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
    }

    /// <summary>Verifies WebhookSecretProtection accepts legacy plaintext and fails closed on protected payloads when no protector is active.</summary>
    [Test]
    public void WebhookSecretProtectionFailsClosedWithoutProtector()
    {
        var previous = WebhookSecretProtection.Current;
        try
        {
            WebhookSecretProtection.Configure(null);
            Assert.That(WebhookSecretProtection.TryUnprotect("legacy-plain-secret", out var plain), Is.True);
            Assert.That(plain, Is.EqualTo("legacy-plain-secret"));

            Assert.That(WebhookSecretProtection.TryUnprotect("dp:v1:opaque-ciphertext", out var rejected), Is.False);
            Assert.That(rejected, Is.Empty);
        }
        finally
        {
            WebhookSecretProtection.Configure(previous);
        }
    }

    private sealed class FakeSwapExecutor(bool liveExists) : ISnapshotSwapExecutor
    {
        public System.Collections.Generic.List<string> Steps { get; } = [];

        public string? FailOnRenameFrom { get; init; }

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

        public Task TerminateConnectionsAsync(string databaseName, CancellationToken cancellationToken)
        {
            this.Steps.Add($"terminate:{databaseName}");
            return Task.CompletedTask;
        }

        public Task RenameDatabaseAsync(string fromDatabase, string toDatabase, CancellationToken cancellationToken)
        {
            if (string.Equals(fromDatabase, this.FailOnRenameFrom, StringComparison.Ordinal))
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
