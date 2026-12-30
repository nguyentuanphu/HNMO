// <copyright file="UncAndCollisionMatrixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using HNMO.ServerLauncher;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Deterministic UNC / network-share and Server+Client co-location matrix (<c>SO-T05</c> + <c>17:16</c> addendum).
/// </summary>
[TestFixture]
public sealed class UncAndCollisionMatrixTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-unc-matrix-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [TestCase(@"\\Mac\Home\Downloads\HNMO-Server")]
    [TestCase(@"\\server\share\HNMO")]
    [TestCase(@"//server/share/HNMO")]
    [TestCase(@"relative\HNMO-Server")]
    public void Evaluate_RejectsUncAndNonLocalPaths_WithDeterministicExitCodeAndEnViGuidance(string path)
    {
        var outcome = LauncherGuard.Evaluate(path);
        Assert.That(outcome.CanLaunch, Is.False);
        Assert.That(outcome.ExitCode, Is.EqualTo(LauncherExitCode.UncOrNetworkShare));
        Assert.That(outcome.MessageEn, Does.Contain("local drive").And.Contain("macOS"));
        Assert.That(outcome.MessageVi, Does.Contain("ổ đĩa cục bộ").And.Contain("macOS"));
    }

    [TestCase("HNMO Client.exe", false)]
    [TestCase("HNMO.ClientLauncher.exe", false)]
    [TestCase("client", true)]
    public void Evaluate_RejectsServerClientSameFolderCollisionMatrix(string markerName, bool isDirectory)
    {
        Directory.CreateDirectory(Path.Combine(this._tempDir, "app", "web"));
        Directory.CreateDirectory(Path.Combine(this._tempDir, "data", "packs"));
        File.WriteAllText(Path.Combine(this._tempDir, "app", "web", "HNMO.exe"), "stub");

        string markerPath = Path.Combine(this._tempDir, markerName);
        if (isDirectory)
        {
            Directory.CreateDirectory(markerPath);
        }
        else
        {
            File.WriteAllText(markerPath, "client");
        }

        var outcome = LauncherGuard.Evaluate(this._tempDir);
        Assert.That(outcome.CanLaunch, Is.False);
        Assert.That(outcome.ExitCode, Is.EqualTo(LauncherExitCode.ClientCollision));
        Assert.That(outcome.MessageEn, Does.Contain("HNMO-Client"));
        Assert.That(outcome.MessageVi, Does.Contain("HNMO-Client"));
    }
}
