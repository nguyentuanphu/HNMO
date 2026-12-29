// <copyright file="PackLayoutIntegrityVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.IO;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="PackLayoutIntegrityVerifier"/> (<c>HVR-110-LICENSE-NOTICE-CHECK</c>).
/// </summary>
[TestFixture]
public sealed class PackLayoutIntegrityVerifierTests
{
    /// <summary>Verifies clean pack pass, leaked .env/.key failure, and missing notice failure.</summary>
    [Test]
    public void VerifyDirectory_HandlesCleanPackLeakedSecretsAndMissingNotice()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "hnmo_pack_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempDir, "locales"));

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "HNMO.exe"), "MZ");
            File.WriteAllText(Path.Combine(tempDir, "THIRD-PARTY-LICENSES.txt"), "MIT / Apache-2.0 notices");
            File.WriteAllText(Path.Combine(tempDir, "VERSION"), "1.1.0");
            File.WriteAllText(Path.Combine(tempDir, "locales", "en.json"), "{}");
            File.WriteAllText(Path.Combine(tempDir, "locales", "vi.json"), "{}");

            // 1. Clean pack passes
            var clean = PackLayoutIntegrityVerifier.VerifyDirectory(tempDir, new[] { "HNMO.exe" });
            Assert.That(clean.IsValid, Is.True);
            Assert.That(clean.ViolationsEn, Is.Empty);

            // 2. Leaked .env / .key fails
            File.WriteAllText(Path.Combine(tempDir, ".env"), "SECRET=123");
            File.WriteAllText(Path.Combine(tempDir, "server.key"), "PRIVATE KEY");
            var leaked = PackLayoutIntegrityVerifier.VerifyDirectory(tempDir, new[] { "HNMO.exe" });
            Assert.That(leaked.IsValid, Is.False);
            Assert.That(leaked.SummaryEn, Does.Contain(".env").And.Contain("server.key"));

            // 3. Missing notice fails
            File.Delete(Path.Combine(tempDir, ".env"));
            File.Delete(Path.Combine(tempDir, "server.key"));
            File.Delete(Path.Combine(tempDir, "THIRD-PARTY-LICENSES.txt"));
            var missingNotice = PackLayoutIntegrityVerifier.VerifyDirectory(tempDir, new[] { "HNMO.exe" });
            Assert.That(missingNotice.IsValid, Is.False);
            Assert.That(missingNotice.SummaryEn, Does.Contain("THIRD-PARTY-LICENSES.txt"));
            Assert.That(missingNotice.SummaryVi, Does.Contain("THIRD-PARTY-LICENSES.txt"));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }
}
