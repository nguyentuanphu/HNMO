// <copyright file="BackupArchiveIntegrityVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BackupArchiveIntegrityVerifier"/> (<c>HVR-110-BACKUP-VERIFIER</c>).
/// </summary>
[TestFixture]
public sealed class BackupArchiveIntegrityVerifierTests
{
    /// <summary>Verifies valid archives, checksum mismatch, 0-byte/truncated files, and incompatible schema versions.</summary>
    [Test]
    public void Verify_HandlesValidMismatchTruncatedAndIncompatibleVersion()
    {
        byte[] validDump = Encoding.ASCII.GetBytes("PGDMP\x01\x0e\x00\x04\x08\x01\x01\x00\x00\x00\x00--payload");
        string validSha = Convert.ToHexStringLower(SHA256.HashData(validDump));

        // 1. Valid .dump archive passes
        var ok = BackupArchiveIntegrityVerifier.VerifyBytes("pg16.dump", validDump, validSha, 110, 100, 120);
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.ComputedSha256, Is.EqualTo(validSha));
        Assert.That(ok.MessageEn, Does.Contain("verified"));
        Assert.That(ok.MessageVi, Does.Contain("xác minh"));

        // 2. Checksum mismatch fails closed
        var badSha = BackupArchiveIntegrityVerifier.VerifyBytes("pg16.dump", validDump, new string('0', 64), 110, 100, 120);
        Assert.That(badSha.IsValid, Is.False);
        Assert.That(badSha.MessageEn, Does.Contain("SHA-256"));
        Assert.That(badSha.MessageVi, Does.Contain("SHA-256"));

        // 3. 0-byte / truncated file fails closed
        var empty = BackupArchiveIntegrityVerifier.VerifyBytes("pg16.hnmo", Array.Empty<byte>(), validSha, 110, 100, 120);
        Assert.That(empty.IsValid, Is.False);
        Assert.That(empty.MessageEn, Does.Contain("0 bytes"));

        var truncated = BackupArchiveIntegrityVerifier.VerifyBytes("pg16.hnmo", Encoding.ASCII.GetBytes("HNMO_SHORT"), validSha, 110, 100, 120);
        Assert.That(truncated.IsValid, Is.False);
        Assert.That(truncated.MessageEn, Does.Contain("truncated"));

        // 4. Incompatible schema version fails closed
        var oldSchema = BackupArchiveIntegrityVerifier.VerifyBytes("pg16.dump", validDump, validSha, 90, 100, 120);
        Assert.That(oldSchema.IsValid, Is.False);
        Assert.That(oldSchema.MessageEn, Does.Contain("Incompatible schema"));
        Assert.That(oldSchema.MessageVi, Does.Contain("không tương thích"));

        // 5. Disk file + sidecar verification roundtrip
        string tempDir = Path.Combine(Path.GetTempPath(), "hnmo_bkp_verify_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string sqlPath = Path.Combine(tempDir, "realm.sql");
            byte[] sqlBytes = Encoding.UTF8.GetBytes("-- HNMO PG16 backup\nBEGIN;\nSELECT 1;\nCOMMIT;\n");
            File.WriteAllBytes(sqlPath, sqlBytes);
            File.WriteAllText(sqlPath + ".sha256", Convert.ToHexStringLower(SHA256.HashData(sqlBytes)) + "  realm.sql\n");

            var fileOk = BackupArchiveIntegrityVerifier.VerifyFile(sqlPath, null, 110, 100, 120);
            Assert.That(fileOk.IsValid, Is.True);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }
}
