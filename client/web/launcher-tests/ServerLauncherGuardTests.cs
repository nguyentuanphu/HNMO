// <copyright file="ServerLauncherGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using HNMO.ServerLauncher;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class ServerLauncherGuardTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-guard-{Guid.NewGuid():N}");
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

    [Test]
    public void Evaluate_RejectsUncAndNetworkSharePaths_WithClearEnViGuidance()
    {
        var unc = LauncherGuard.Evaluate(@"\\Mac\Home\Downloads\HNMO-Server");
        Assert.That(unc.CanLaunch, Is.False);
        Assert.That(unc.ExitCode, Is.EqualTo(LauncherExitCode.UncOrNetworkShare));
        Assert.That(unc.MessageEn, Does.Contain("local drive").And.Contain("macOS"));
        Assert.That(unc.MessageVi, Does.Contain("ổ đĩa cục bộ").And.Contain("macOS"));

        var mappedNet = LauncherGuard.Evaluate(Path.Combine(this._tempDir, "HNMO-Server"), isNetworkDrive: _ => true);
        Assert.That(mappedNet.ExitCode, Is.EqualTo(LauncherExitCode.UncOrNetworkShare));
    }

    [Test]
    public void Evaluate_DetectsUnextractedZipTempPath()
    {
        var outcome = LauncherGuard.Evaluate(Path.Combine(Path.GetTempPath(), "Temp1_HNMO.zip", "HNMO"));
        Assert.That(outcome.ExitCode, Is.EqualTo(LauncherExitCode.UnextractedZip));
    }

    [Test]
    public void Evaluate_DetectsUpdateLock_ClientCollision_MissingFiles_And_HealthyRoot()
    {
        Directory.CreateDirectory(Path.Combine(this._tempDir, "app", "web"));
        Directory.CreateDirectory(Path.Combine(this._tempDir, "data", "packs"));
        Directory.CreateDirectory(Path.Combine(this._tempDir, "save", "updates"));

        // Missing app/web/HNMO.exe -> 11
        var missingExe = LauncherGuard.Evaluate(this._tempDir);
        Assert.That(missingExe.ExitCode, Is.EqualTo(LauncherExitCode.MissingAppRuntime));

        File.WriteAllText(Path.Combine(this._tempDir, "app", "web", "HNMO.exe"), "stub");

        // Update lock -> 16
        string lockPath = Path.Combine(this._tempDir, "save", "updates", "update.lock");
        File.WriteAllText(lockPath, "1.1.0->1.1.1");
        Assert.That(LauncherGuard.Evaluate(this._tempDir).ExitCode, Is.EqualTo(LauncherExitCode.UpdateLocked));
        File.Delete(lockPath);

        // Client collision -> 14
        string clientExe = Path.Combine(this._tempDir, "HNMO Client.exe");
        File.WriteAllText(clientExe, "client");
        Assert.That(LauncherGuard.Evaluate(this._tempDir).ExitCode, Is.EqualTo(LauncherExitCode.ClientCollision));
        File.Delete(clientExe);

        // Non-writable -> 13
        Assert.That(
            LauncherGuard.Evaluate(this._tempDir, isDirWritable: _ => false).ExitCode,
            Is.EqualTo(LauncherExitCode.NotWritable));

        // Healthy -> 0
        var ok = LauncherGuard.Evaluate(this._tempDir);
        Assert.That(ok.CanLaunch, Is.True);
        Assert.That(ok.ExitCode, Is.EqualTo(LauncherExitCode.Ok));
        Assert.That(ok.TargetBinaryPath, Is.EqualTo(Path.Combine(this._tempDir, "app", "web", "HNMO.exe")));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Evaluate_PrefersLauncherWindowWhenPresentAndFallsBackWhenHeadless(bool tidyLayout)
    {
        string appDir = tidyLayout ? Path.Combine(this._tempDir, "app") : this._tempDir;
        string launcherDir = Path.Combine(appDir, "launcher");
        string webDir = Path.Combine(appDir, "web");
        string packsDir = Path.Combine(appDir, "Data", "packs");
        Directory.CreateDirectory(launcherDir);
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(Path.Combine(this._tempDir, "save"));

        string trayExe = Path.Combine(launcherDir, "Start HNMO.exe");
        string webExe = Path.Combine(webDir, "HNMO.exe");
        File.WriteAllText(trayExe, "tray");
        File.WriteAllText(webExe, "web");
        File.WriteAllText(Path.Combine(packsDir, "core.hpk"), "pack");

        var gui = LauncherGuard.Evaluate(this._tempDir, isDirWritable: _ => true, preferHeadless: false);
        Assert.That(gui.CanLaunch, Is.True);
        Assert.That(gui.TargetBinaryPath, Is.EqualTo(trayExe));
        Assert.That(gui.TargetDotnetPath, Is.Null);

        var headless = LauncherGuard.Evaluate(this._tempDir, isDirWritable: _ => true, preferHeadless: true);
        Assert.That(headless.CanLaunch, Is.True);
        Assert.That(headless.TargetBinaryPath, Is.EqualTo(webExe));
    }

    [Test]
    public void ShouldWaitForChild_ReturnsFalseForGuiLauncherAndTrueForHeadlessOrConsole()
    {
        string trayExe = Path.Combine(this._tempDir, "app", "launcher", "Start HNMO.exe");
        string webExe = Path.Combine(this._tempDir, "app", "web", "HNMO.exe");

        Assert.That(LauncherGuard.ShouldWaitForChild(trayExe, wantsConsole: false, headless: false), Is.False);
        Assert.That(LauncherGuard.ShouldWaitForChild(trayExe, wantsConsole: true, headless: false), Is.True);
        Assert.That(LauncherGuard.ShouldWaitForChild(trayExe, wantsConsole: false, headless: true), Is.True);
        Assert.That(LauncherGuard.ShouldWaitForChild(webExe, wantsConsole: false, headless: false), Is.True);
        Assert.That(LauncherGuard.ShouldWaitForChild(webExe, wantsConsole: false, headless: true), Is.True);
    }
}
