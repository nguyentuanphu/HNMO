// <copyright file="ClientHostUpdaterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using NUnit.Framework;

/// <summary>
/// Regression tests for <see cref="ClientHostUpdater.ReadLocalVersion(string)"/> version resolution,
/// mismatch logging, fail-safe error handling, and clean-install <see cref="MainForm"/> update checks.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class ClientHostUpdaterTests
{
    private string _tempDir = string.Empty;

    /// <summary>
    /// Creates an isolated temporary directory for each test case.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo_ver_{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>
    /// Removes the temporary test directory after each test case.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Clean install with only <c>version.txt</c> falls back to <c>version.txt</c> cleanly.
    /// </summary>
    /// <param name="installedVersion">The installed client version string.</param>
    [TestCase("1.0.6")]
    [TestCase("1.0.7")]
    public void CleanInstall_OnlyVersionTxt_ReadsFallbackVersionWithoutWarnings(string installedVersion)
    {
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.FallbackVersionFileName), $"  {installedVersion}\r\n");

        var sinkWarnings = new List<string>();
        Assert.That(ClientHostUpdater.FallbackVersionFileName, Is.EqualTo("version.txt"));
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, sinkWarnings.Add), Is.EqualTo(installedVersion));
        Assert.That(sinkWarnings, Is.Empty);

        var warnings = new List<string>();
        var actual = ReadVersionCapturingTrace(this._tempDir, warnings);

        Assert.That(actual, Is.EqualTo(installedVersion));
        Assert.That(warnings, Is.Empty);
    }

    /// <summary>
    /// On a clean install with only <c>version.txt</c>, <see cref="MainForm"/> displays <c>Play</c>
    /// instead of an update prompt when the server runs the same version.
    /// </summary>
    /// <param name="installedVersion">The matching installed and server version string.</param>
    [TestCase("1.0.6")]
    [TestCase("1.0.7")]
    [Apartment(ApartmentState.STA)]
    public void MainForm_CleanInstallWithOnlyVersionTxt_ShowsPlayWithoutUpdatePrompt(string installedVersion)
    {
        File.WriteAllText(Path.Combine(this._tempDir, "version.txt"), installedVersion);

        using var form = new MainForm();
        form.SetClientDirectoryForTest(this._tempDir);
        form.SetServersForTest(
            new[]
            {
                new SavedServerEntry
                {
                    ServerId = "s1",
                    Name = "Clean Install Server",
                    Host = "127.0.0.1",
                    Port = 44406,
                    Status = "online",
                    ServerVersion = installedVersion,
                },
            },
            selectedIndex: 0);

        Assert.That(form.IsPlayButtonEnabled, Is.True);
        Assert.That(form.PlayButtonText, Is.EqualTo(LauncherLocalization.Get("PlayCta", "en")));
        Assert.That(form.PlayButtonText, Does.Not.Contain("Update and play"));
        Assert.That(form.PlayButtonText, Does.Not.Contain("This server runs"));

        form.SetLanguage("vi");
        Assert.That(form.PlayButtonText, Is.EqualTo(LauncherLocalization.Get("PlayCta", "vi")));
        Assert.That(form.PlayButtonText, Does.Not.Contain("Cập nhật rồi chơi"));

        form.SetServersForTest(
            new[]
            {
                new SavedServerEntry
                {
                    ServerId = "s1",
                    Name = "Newer Server",
                    Host = "127.0.0.1",
                    Port = 44406,
                    Status = "online",
                    ServerVersion = "1.0.9",
                },
            },
            selectedIndex: 0);

        Assert.That(form.PlayButtonText, Is.EqualTo(LauncherLocalization.Get("UpdateAndPlayCta", "vi")));
        Assert.That(form.HeroBadgeText, Does.Contain("1.0.9"));
    }

    /// <summary>
    /// When only <c>client-version.txt</c> exists, it is read without warnings.
    /// </summary>
    [Test]
    public void OnlyClientVersionTxt_ReadsPrimaryVersion()
    {
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.LegacyClientVersionFileName), "1.0.7\n");

        var warnings = new List<string>();
        var actual = ReadVersionCapturingTrace(this._tempDir, warnings);

        Assert.That(actual, Is.EqualTo("1.0.7"));
        Assert.That(warnings, Is.Empty);
    }

    /// <summary>
    /// When both <c>client-version.txt</c> and <c>version.txt</c> exist and match, the version is returned without logging a warning.
    /// </summary>
    [Test]
    public void BothFilesPresentAndEqual_ReadsVersionWithoutMismatchWarning()
    {
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.VersionFileName), "1.0.7\n");
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.LegacyClientVersionFileName), " 1.0.7 ");

        var sinkWarnings = new List<string>();
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, sinkWarnings.Add), Is.EqualTo("1.0.7"));
        Assert.That(sinkWarnings, Is.Empty);

        var warnings = new List<string>();
        var actual = ReadVersionCapturingTrace(this._tempDir, warnings);

        Assert.That(actual, Is.EqualTo("1.0.7"));
        Assert.That(warnings, Is.Empty);
    }

    /// <summary>
    /// When both files exist and disagree in either direction, the conservative lower version wins and the mismatch is logged.
    /// </summary>
    /// <param name="primaryVersion">The version in <c>version.txt</c>.</param>
    /// <param name="legacyVersion">The version in <c>client-version.txt</c>.</param>
    /// <param name="expectedResolved">The conservative version expected without auto-picking unverified higher markers.</param>
    [TestCase("1.0.6", "1.0.7", "1.0.6")]
    [TestCase("1.0.8", "1.0.7", "1.0.7")]
    public void BothFilesPresentAndDifferent_ResolvesConservativelyAndLogsMismatch(string primaryVersion, string legacyVersion, string expectedResolved)
    {
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.VersionFileName), primaryVersion);
        File.WriteAllText(Path.Combine(this._tempDir, ClientHostUpdater.LegacyClientVersionFileName), legacyVersion);

        var sinkWarnings = new List<string>();
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, sinkWarnings.Add), Is.EqualTo(expectedResolved));
        Assert.That(sinkWarnings, Has.Count.EqualTo(1));
        Assert.That(sinkWarnings[0], Does.Contain(ClientHostUpdater.VersionFileName));
        Assert.That(sinkWarnings[0], Does.Contain(ClientHostUpdater.LegacyClientVersionFileName));
        Assert.That(sinkWarnings[0], Does.Contain(primaryVersion));
        Assert.That(sinkWarnings[0], Does.Contain(legacyVersion));

        var warnings = new List<string>();
        var actual = ReadVersionCapturingTrace(this._tempDir, warnings);

        Assert.That(actual, Is.EqualTo(expectedResolved));
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain(ClientHostUpdater.VersionFileName));
        Assert.That(warnings[0], Does.Contain(ClientHostUpdater.LegacyClientVersionFileName));
        Assert.That(warnings[0], Does.Contain(primaryVersion));
        Assert.That(warnings[0], Does.Contain(legacyVersion));
    }

    /// <summary>
    /// Empty or unreadable version files return <c>"0.0.0"</c> safely without falling back or throwing.
    /// </summary>
    [Test]
    public void EmptyOrUnreadableFiles_ReturnFallbackZeroWithoutThrowing()
    {
        // 1. Both files missing -> "0.0.0".
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir), Is.EqualTo("0.0.0"));

        // 2. 0-byte client-version.txt only -> "0.0.0".
        var legacyPath = Path.Combine(this._tempDir, ClientHostUpdater.LegacyClientVersionFileName);
        File.WriteAllBytes(legacyPath, Array.Empty<byte>());
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir), Is.EqualTo("0.0.0"));

        // 3. Locked/unreadable client-version.txt (version.txt missing) -> "0.0.0" + logged error.
        File.WriteAllText(legacyPath, "1.0.7");
        using (new FileStream(legacyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var lockedLegacyWarnings = new List<string>();
            Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, lockedLegacyWarnings.Add), Is.EqualTo("0.0.0"));
            Assert.That(lockedLegacyWarnings, Has.Count.EqualTo(1));
        }

        // 4. 0-byte version.txt (even with valid client-version.txt) -> "0.0.0" + logged warning (never falls back).
        var primaryPath = Path.Combine(this._tempDir, ClientHostUpdater.VersionFileName);
        File.WriteAllBytes(primaryPath, Array.Empty<byte>());
        var emptyPrimaryWarnings = new List<string>();
        Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, emptyPrimaryWarnings.Add), Is.EqualTo("0.0.0"));
        Assert.That(emptyPrimaryWarnings, Has.Count.EqualTo(1));

        // 5. Locked/unreadable version.txt (even with valid client-version.txt) -> "0.0.0" + logged error (never falls back).
        File.WriteAllText(primaryPath, "1.0.7");
        using (new FileStream(primaryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var lockedPrimaryWarnings = new List<string>();
            Assert.That(ClientHostUpdater.ReadLocalVersion(this._tempDir, lockedPrimaryWarnings.Add), Is.EqualTo("0.0.0"));
            Assert.That(lockedPrimaryWarnings, Has.Count.EqualTo(1));
        }
    }

    private static string ReadVersionCapturingTrace(string clientDir, List<string> warnings)
    {
        using var listener = new CapturingTraceListener(warnings);
        Trace.Listeners.Add(listener);
        try
        {
            return ClientHostUpdater.ReadLocalVersion(clientDir);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    private sealed class CapturingTraceListener(List<string> messages) : TraceListener
    {
        public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                messages.Add(message);
            }
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }
    }
}
