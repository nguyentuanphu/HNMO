// <copyright file="C4LauncherDesktopParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using NUnit.Framework;

/// <summary>
/// Unit tests for launcher PID/AppData log sanitization, pak startup repair, host name environment forwarding, and footer layout.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class C4LauncherDesktopParityTests
{
    [Test]
    public void ProblemReporter_IncludesPidSuffixedAndFallbackLogs_AndSanitizesSecrets()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_logs_{Guid.NewGuid():N}");
        var clientDir = Path.Combine(tmpDir, "client");
        var fakeLocalAppData = Path.Combine(tmpDir, "localappdata");
        var fallbackLogsDir = Path.Combine(fakeLocalAppData, "HNMO", "logs");
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(fallbackLogsDir);

        var prevLocalAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", fakeLocalAppData);

            // Multi-client PID-suffixed log + rotated variant in clientDir (no primary HNMO-error.log)
            File.WriteAllText(
                Path.Combine(clientDir, "HNMO-error.4242.log"),
                "pid line ok\nticket=FAKE-PID-TICKET\n");
            File.WriteAllText(
                Path.Combine(clientDir, "HNMO-error.4242.1.log"),
                "rotated pid line ok\n");

            // Fallback AppData logs when clientDir was unwritable in an earlier launch
            File.WriteAllText(
                Path.Combine(fallbackLogsDir, "HNMO-error.log"),
                "fallback primary line\nPassword=topsecret\n");
            File.WriteAllText(
                Path.Combine(fallbackLogsDir, "HNMO-error.9876.log"),
                "fallback pid line\n");

            var zipPath = Path.Combine(tmpDir, "report.zip");
            var result = ProblemReporter.CreateReport(clientDir, zipPath);

            Assert.That(result.IncludedEntries, Has.Some.Contains("HNMO-error.4242.log"));
            Assert.That(result.IncludedEntries, Has.Some.Contains("HNMO-error.4242.1.log"));
            Assert.That(result.IncludedEntries, Has.Some.Contains("HNMO-error.log"));
            Assert.That(result.IncludedEntries, Has.Some.Contains("HNMO-error.9876.log"));

            using var archive = ZipFile.OpenRead(zipPath);
            var pidEntry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith("HNMO-error.4242.log", StringComparison.OrdinalIgnoreCase));
            Assert.That(pidEntry, Is.Not.Null);
            using (var sr = new StreamReader(pidEntry!.Open(), Encoding.UTF8))
            {
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("pid line ok"));
                Assert.That(text, Does.Not.Contain("FAKE-PID-TICKET"));
            }

            var fallbackEntry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Contains("fallback", StringComparison.OrdinalIgnoreCase) &&
                e.FullName.EndsWith("HNMO-error.log", StringComparison.OrdinalIgnoreCase));
            Assert.That(fallbackEntry, Is.Not.Null);
            using (var sr = new StreamReader(fallbackEntry!.Open(), Encoding.UTF8))
            {
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("fallback primary line"));
                Assert.That(text, Does.Not.Contain("topsecret"));
            }
        }
        finally
        {
            ProblemReporter.ResetRateLimits();
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocalAppData);
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    [Test]
    public void MainForm_BlocksLooseFileInstallWithoutPak_AndTriggersRepairInsteadOfLaunching()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_loose_install_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tmpDir, "game"));
        Directory.CreateDirectory(Path.Combine(tmpDir, "Data", "Local"));
        try
        {
            // Old loose-file install: game executable + stale Data/Local, but NO Data/hnmo.pak.
            var exePath = Path.Combine(tmpDir, GameExeLocator.DefaultFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(exePath)!);
            File.WriteAllText(exePath, "exe");
            File.WriteAllText(Path.Combine(tmpDir, "Data", "Local", "Item.bmd"), "stale");

            var launched = false;
            var prompted = false;
            var repaired = false;

            var canLaunch = MainForm.TryPrepareClientLaunch(
                tmpDir,
                resolveExe: () => GameExeLocator.Resolve(null, tmpDir),
                launchAction: () => launched = true,
                showMissingExe: () => Assert.Fail("Exe exists; Repair should be prompted instead."),
                verifyLocalFiles: PakRepairAndUpdater.VerifyLocalFiles,
                promptRunRepair: result =>
                {
                    prompted = true;
                    Assert.That(result.IsValid, Is.False);
                    Assert.That(result.MissingOrCorruptFiles, Does.Contain(Path.Combine("Data", "hnmo.pak")));
                    return true;
                },
                runRepair: () => repaired = true);

            Assert.That(canLaunch, Is.False);
            Assert.That(launched, Is.False);
            Assert.That(prompted, Is.True);
            Assert.That(repaired, Is.True);

            // Once valid Data/hnmo.pak + manifest are restored, launch is permitted.
            var payload = Encoding.UTF8.GetBytes("s6-sword-payload");
            var indexBytes = Encoding.UTF8.GetBytes("INDEX-RECORD-BYTES");
            const long indexOffset = 24 + 16;
            var pakBytes = new byte[indexOffset + indexBytes.Length];
            Encoding.ASCII.GetBytes("HNMOPAK1").CopyTo(pakBytes, 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(8, 4), 1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(12, 4), 1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(pakBytes.AsSpan(16, 8), (ulong)indexOffset);
            payload.CopyTo(pakBytes, 24);
            indexBytes.CopyTo(pakBytes, (int)indexOffset);
            File.WriteAllBytes(Path.Combine(tmpDir, "Data", "hnmo.pak"), pakBytes);
            var indexSha = Convert.ToHexString(SHA256.HashData(indexBytes)).ToLowerInvariant();
            File.WriteAllText(
                Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"),
                $"{{\"schemaVersion\":1,\"format\":\"HNMOPAK1\",\"entryCount\":1,\"indexOffset\":{indexOffset},\"indexSha256\":\"{indexSha}\",\"pakSize\":{pakBytes.Length}}}");

            launched = false;
            prompted = false;
            repaired = false;
            var validLaunch = MainForm.TryPrepareClientLaunch(
                tmpDir,
                resolveExe: () => GameExeLocator.Resolve(null, tmpDir),
                launchAction: () => launched = true,
                showMissingExe: () => Assert.Fail("Exe should be found."),
                verifyLocalFiles: PakRepairAndUpdater.VerifyLocalFiles,
                promptRunRepair: _ =>
                {
                    prompted = true;
                    return false;
                },
                runRepair: () => repaired = true);

            Assert.That(validLaunch, Is.True);
            Assert.That(launched, Is.True);
            Assert.That(prompted, Is.False);
            Assert.That(repaired, Is.False);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                Directory.Delete(tmpDir, recursive: true);
            }
        }
    }

    [Test]
    public void LauncherStartInfo_PassesHostNameInEnvironment_AndOmitsWhenBlank()
    {
        var gameExePath = GetSyntheticGameExePath();
        var withHost = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: "  Valhalla MU\r\n");

        Assert.That(withHost.UseShellExecute, Is.False);
        Assert.That(withHost.Environment["HNMO_HOST_NAME"], Is.EqualTo("Valhalla MU"));
        Assert.That(string.Join(" ", withHost.ArgumentList), Does.Not.Contain("Valhalla MU"));

        var blankHost = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: " \r\n\t ");

        Assert.That(blankHost.UseShellExecute, Is.True);
        Assert.That(blankHost.Environment.ContainsKey("HNMO_HOST_NAME"), Is.False);
    }

    /// <summary>
    /// Ensures <see cref="Launcher.CreateStartInfo"/> strips bidi formatting characters and truncates without splitting UTF-16 surrogate pairs.
    /// </summary>
    [Test]
    public void LauncherStartInfo_NormalizesBidiFormatChars_AndTruncatesWithoutSplittingSurrogatePairs()
    {
        var gameExePath = GetSyntheticGameExePath();

        // Astral emoji (2 UTF-16 code units) straddling the 128-char cap at index 127 must drop cleanly before high surrogate.
        var straddlingHost = new string('A', 127) + "\U0001F3F0" + "Z";
        var truncated = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: straddlingHost);
        var actualTruncated = truncated.Environment["HNMO_HOST_NAME"];
        Assert.That(actualTruncated, Is.EqualTo(new string('A', 127)));
        Assert.That(char.IsSurrogate(actualTruncated![^1]), Is.False);
        Assert.That(actualTruncated.EnumerateRunes().Count(), Is.EqualTo(127));

        // Exact-fit astral emoji at indices 126..127 must remain intact.
        var exactFitHost = new string('A', 126) + "\U0001F3F0" + "Z";
        var exactFit = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: exactFitHost);
        Assert.That(exactFit.Environment["HNMO_HOST_NAME"], Is.EqualTo(new string('A', 126) + "\U0001F3F0"));
        Assert.That(exactFit.Environment["HNMO_HOST_NAME"]!.Length, Is.EqualTo(128));

        // Strip bidi embeddings/overrides/isolates (U+202A..U+202E and U+2066..U+2069).
        var bidiHost = "\u202A\u202B\u202C\u202D\u202E" + "Val\u2066halla\u2067 \u2068MU\u2069";
        var stripped = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: bidiHost);
        Assert.That(stripped.Environment["HNMO_HOST_NAME"], Is.EqualTo("Valhalla MU"));

        var bidiOnly = Launcher.CreateStartInfo(
            gameExePath,
            "play.hnmo.au",
            44406,
            hostName: "\u202E\r\n   \u2066");
        Assert.That(bidiOnly.Environment.ContainsKey("HNMO_HOST_NAME"), Is.False);
    }

    /// <summary>
    /// Ensures <see cref="MainForm"/> displays the EN/VI developer credit in its footer without clipping or sibling overlap.
    /// </summary>
    [Test]
    public void MainForm_DisplaysDeveloperCreditFooter_InEnglishAndVietnamese_WithoutClipping()
    {
        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

        Assert.That(LauncherLocalization.Get("DeveloperCredit", "en"), Is.EqualTo(expectedEn));
        Assert.That(LauncherLocalization.Get("DeveloperCredit", "vi"), Is.EqualTo(expectedVi));
        Assert.That(expectedEn, Does.Not.Contain("made by HenryN"));
        Assert.That(expectedVi, Does.Not.Contain("made by HenryN"));

        using var form = new MainForm();
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-2000, -2000);
        form.SetServersForTest(Array.Empty<SavedServerEntry>());
        form.Show();
        try
        {
            form.PerformLayout();

            var creditLabel = FindLabels(form).FirstOrDefault(l => l.Text == expectedEn);
            Assert.That(creditLabel, Is.Not.Null, "Launcher footer must display EN developer credit by default");
            Assert.That(creditLabel!.UseMnemonic, Is.False);
            Assert.That(creditLabel.Visible, Is.True);
            Assert.That(form.DeveloperCreditText, Is.EqualTo(expectedEn));

            var enMeasured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
            Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(enMeasured.Width));
            Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(enMeasured.Height));
            Assert.That(creditLabel.Bottom, Is.LessThanOrEqualTo(creditLabel.Parent!.ClientSize.Height));

            form.SetLanguage("vi");
            form.PerformLayout();
            Assert.That(creditLabel.Text, Is.EqualTo(expectedVi));
            Assert.That(form.DeveloperCreditText, Is.EqualTo(expectedVi));

            var viMeasured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
            Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(viMeasured.Width));
            Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(viMeasured.Height));
            Assert.That(creditLabel.Bottom, Is.LessThanOrEqualTo(creditLabel.Parent!.ClientSize.Height));

            foreach (Control sibling in creditLabel.Parent.Controls)
            {
                if (ReferenceEquals(sibling, creditLabel) || !sibling.Visible)
                {
                    continue;
                }

                Assert.That(
                    creditLabel.Bounds.IntersectsWith(sibling.Bounds),
                    Is.False,
                    $"Developer credit footer collides with '{sibling.Text}' ({sibling.Bounds} vs {creditLabel.Bounds})");
            }

            form.SetLanguage("en");
            Assert.That(creditLabel.Text, Is.EqualTo(expectedEn));
        }
        finally
        {
            form.Close();
        }
    }

    private static string GetSyntheticGameExePath() =>
        Path.Combine(Path.GetTempPath(), "HNMO", "game", "HNMO-game.exe");

    private static IEnumerable<Label> FindLabels(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Label lbl)
            {
                yield return lbl;
            }

            foreach (var nested in FindLabels(child))
            {
                yield return nested;
            }
        }
    }
}
