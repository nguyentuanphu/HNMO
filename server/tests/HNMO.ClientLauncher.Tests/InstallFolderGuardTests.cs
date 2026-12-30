// <copyright file="InstallFolderGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.IO;
using HNMO.ClientLauncher.Core;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="InstallFolderGuard"/> (<c>SO-CL-01..02</c>).
/// </summary>
[TestFixture]
public sealed class InstallFolderGuardTests
{
    [Test]
    public void DefaultClientInstallDirectoryEndsWithHnmoClient()
    {
        var recommended = InstallFolderGuard.DefaultClientInstallDirectory();
        Assert.That(Path.GetFileName(recommended), Is.EqualTo("HNMO-Client"));
    }

    [Test]
    public void DetectServerInstallConflictRejectsServerExeAndAppServerFolder()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo_guard_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var cleanDir = Path.Combine(tempRoot, "HNMO-Client");
            Directory.CreateDirectory(cleanDir);
            Assert.That(InstallFolderGuard.DetectServerInstallConflict(cleanDir, "en").IsConflict, Is.False);

            var serverDir = Path.Combine(tempRoot, "HNMO-Server");
            Directory.CreateDirectory(Path.Combine(serverDir, "app", "server"));
            File.WriteAllText(Path.Combine(serverDir, "HNMO Server.exe"), string.Empty);

            var en = InstallFolderGuard.DetectServerInstallConflict(serverDir, "en");
            Assert.That(en.IsConflict, Is.True);
            Assert.That(en.DetectedMarkers, Does.Contain("HNMO Server.exe"));
            Assert.That(en.DetectedMarkers, Does.Contain("app/server"));
            Assert.That(en.Message, Does.Contain("HNMO-Client"));

            var vi = InstallFolderGuard.DetectServerInstallConflict(serverDir, "vi");
            Assert.That(vi.IsConflict, Is.True);
            Assert.That(vi.Message, Does.Contain("thư mục riêng"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Test]
    public void DetectClientInstallConflictRejectsClientBinariesInServerFolder()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo_guard_bidir_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            File.WriteAllText(Path.Combine(tempRoot, "MuClient.exe"), string.Empty);
            Directory.CreateDirectory(Path.Combine(tempRoot, "Data", "Local"));

            var en = InstallFolderGuard.DetectClientInstallConflict(tempRoot, "en");
            Assert.That(en.IsConflict, Is.True);
            Assert.That(en.DetectedMarkers, Does.Contain("MuClient.exe"));
            Assert.That(en.DetectedMarkers, Does.Contain("Data/Local"));

            var vi = InstallFolderGuard.DetectClientInstallConflict(tempRoot, "vi");
            Assert.That(vi.IsConflict, Is.True);
            Assert.That(vi.Message, Does.Contain("HNMO-Client"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
