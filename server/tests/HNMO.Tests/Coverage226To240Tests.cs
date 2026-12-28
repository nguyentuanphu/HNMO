// <copyright file="Coverage226To240Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Interfaces;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 234 and 236 in <see cref="HNMO.Tests"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class Coverage226To240Tests
{
    private string? _previousPath;
    private string? _previousEnvironmentKey;
    private bool _previousIgnore;

    /// <summary>Isolates <see cref="BackupCrypto"/> test key.</summary>
    [SetUp]
    public void SetUp()
    {
        (this._previousPath, this._previousEnvironmentKey, this._previousIgnore) =
            (BackupCrypto.KeyFilePathOverrideForTests, BackupCrypto.EnvKeyOverrideForTests, BackupCrypto.IgnoreEnvForTests);
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }

    /// <summary>Restores <see cref="BackupCrypto"/> key overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        (BackupCrypto.KeyFilePathOverrideForTests, BackupCrypto.EnvKeyOverrideForTests, BackupCrypto.IgnoreEnvForTests) =
            (this._previousPath, this._previousEnvironmentKey, this._previousIgnore);
    }

    /// <summary>Row 236: <see cref="MuHelperFeaturePolicy.BuildClientPolicyPayload"/> respects VIP gate, feature modes, and clamped defaults.</summary>
    [Test]
    public void MuHelperFeaturePolicyBuildClientPolicyPayloadRespectsGateAndClampsDefaults()
    {
        var config = new MuHelperConfiguration
        {
            Enabled = true,
            HuntingRangeMode = UltimateFeatureMode.VipOnly,
            DefaultHuntingRange = 99,
            DefaultMaxSecondsAway = -5,
        };

        var deniedGate = new Mock<IHubFeatureGate>();
        deniedGate.Setup(g => g.IsFeatureAllowed("payments-vip:vip")).Returns(false);

        var payloadDenied = JsonSerializer.SerializeToElement(
            MuHelperFeaturePolicy.BuildClientPolicyPayload(config, plugInActive: true, vipLevel: 2, featureGate: deniedGate.Object));
        Assert.That(payloadDenied.GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(payloadDenied.GetProperty("vipLevel").GetInt32(), Is.EqualTo(0));
        Assert.That(payloadDenied.GetProperty("features").GetProperty("huntingRange").GetProperty("allowed").GetBoolean(), Is.False);
        Assert.That(payloadDenied.GetProperty("features").GetProperty("huntingRange").GetProperty("vipRequired").GetBoolean(), Is.True);
        Assert.That(payloadDenied.GetProperty("defaults").GetProperty("huntingRange").GetInt32(), Is.EqualTo(6));
        Assert.That(payloadDenied.GetProperty("defaults").GetProperty("maxSecondsAway").GetInt32(), Is.EqualTo(0));

        var allowedGate = new Mock<IHubFeatureGate>();
        allowedGate.Setup(g => g.IsFeatureAllowed("payments-vip:vip")).Returns(true);

        var payloadAllowed = JsonSerializer.SerializeToElement(
            MuHelperFeaturePolicy.BuildClientPolicyPayload(config, plugInActive: true, vipLevel: 1, featureGate: allowedGate.Object));
        Assert.That(payloadAllowed.GetProperty("vipLevel").GetInt32(), Is.EqualTo(1));
        Assert.That(payloadAllowed.GetProperty("features").GetProperty("huntingRange").GetProperty("allowed").GetBoolean(), Is.True);
    }

    /// <summary>Row 234: <see cref="ControlOperations.ImportEncryptedBackup"/> validates recovery keys and imports encrypted backups into backups/.</summary>
    [Test]
    public void ControlOperationsImportEncryptedBackupValidatesKeyAndImportsArchive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo_enc_imp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var saveDir = Path.Combine(dir, "save");
            Directory.CreateDirectory(saveDir);

            Assert.Throws<ArgumentException>(() =>
                ControlOperations.ImportEncryptedBackup(saveDir, Path.Combine(dir, "missing.hnmo-backup"), "bad-key"));

            var key = RemoteBackup.GetOrCreateKey(dir).RecoveryKey;
            var plainZip = Path.Combine(dir, "plain.zip");
            using (var zip = ZipFile.Open(plainZip, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("save/test.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("hello");
            }

            var encFile = Path.Combine(dir, "sample.hnmo-backup");
            using (var src = File.OpenRead(plainZip))
            using (var dst = File.Create(encFile))
            {
                RemoteBackup.Encrypt(src, dst, key);
            }

            var result = ControlOperations.ImportEncryptedBackup(saveDir, encFile, key, new DateTimeOffset(2026, 12, 28, 5, 0, 0, TimeSpan.Zero));
            Assert.That(result.IsLegacyUnverified, Is.True);
            Assert.That(File.Exists(Path.Combine(saveDir, "backups", result.Backup.FileName)), Is.True);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
