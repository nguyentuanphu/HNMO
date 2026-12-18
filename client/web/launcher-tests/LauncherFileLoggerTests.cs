// <copyright file="LauncherFileLoggerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

[TestFixture]
[NonParallelizable]
public class LauncherFileLoggerTests
{
    [Test]
    public void MissingTzdataStub_DoesNotThrow_UsesBuiltInSydneyFallback_AndLogsOnceEnVi()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-logger-tz-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var warnings = new List<string>();
        static TimeZoneInfo MissingTzdataLookup(string id) => throw new TimeZoneNotFoundException($"Missing tzdata for {id}");

        try
        {
            HnmoTime.ResetFallbackWarningForTests(warnings.Add);

            var first = HnmoTime.ResolveZone(null, MissingTzdataLookup);
            var second = HnmoTime.ResolveZone("Australia/Sydney", MissingTzdataLookup);
            var third = HnmoTime.ResolveZone("AUS Eastern Standard Time", MissingTzdataLookup);

            Assert.That(first.Id, Is.EqualTo("Australia/Sydney"));
            Assert.That(first.StandardName, Is.EqualTo("AEST"));
            Assert.That(first.DaylightName, Is.EqualTo("AEDT"));
            Assert.That(second, Is.SameAs(first));
            Assert.That(third, Is.SameAs(first));
            Assert.That(warnings, Has.Count.EqualTo(1), "Process-wide missing-tzdata warning must emit exactly once.");
            Assert.That(warnings[0], Does.Contain("tzdata").And.Contain("Australia/Sydney").And.Contain("AEST/AEDT"));
            Assert.That(warnings[0], Does.Contain("Thiếu dữ liệu múi giờ hệ thống"));

            using (var provider = new LauncherFileLoggerProvider(tempDir, MissingTzdataLookup))
            {
                var logger = provider.CreateLogger("HNMO.StartupSmoke");
                logger.LogInformation("Bridge booted cleanly without tzdata.");
            }

            Assert.That(warnings, Has.Count.EqualTo(1), "Subsequent resolutions in the same process must not repeat stderr warning.");
            var logPath = Path.Combine(tempDir, "launcher.log");
            Assert.That(File.Exists(logPath), Is.True);
            var logLines = File.ReadAllLines(logPath);
            Assert.That(logLines.Count(l => l.Contains(HnmoTime.MissingTzdataWarning, StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(logLines, Has.Some.Contains("Bridge booted cleanly without tzdata."));
        }
        finally
        {
            HnmoTime.ResetFallbackWarningForTests();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void BackupTimeUtc_NeverThrowsAndParsesSydneyStamp()
    {
        var parsed = UpdateApplier.BackupTimeUtc("hnmo-backup-20261218-145300.zip");
        Assert.That(parsed, Is.EqualTo(new DateTime(2026, 12, 18, 3, 53, 0, DateTimeKind.Utc)));
    }
}
