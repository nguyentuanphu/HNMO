// <copyright file="PackageBuildInfoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// The build line of the launcher and the admin panel (<see cref="PackageBuildInfo"/>): a package with build metadata,
/// a legacy package, a folder without version.json and a broken file, none of which may throw.
/// </summary>
[TestFixture]
public class PackageBuildInfoTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private const string Clean = """
        {"version": "1.0.3", "build": "HNMO-x-20261205", "buildMetadata": {"schemaVersion": 1, "buildId": "20261205T010203Z-0123456789ab-1a2b3c4d", "commitSha": "0123456789abcdef0123456789abcdef01234567", "shortSha": "0123456789ab", "builtAtUtc": "2026-12-05T01:02:03Z", "dirty": false, "revisionState": "clean", "source": "ci", "packageTarget": "portable", "platform": "portable", "architecture": "multi", "ciRunId": "47379931107", "ciRunAttempt": "1", "ciEventSha": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}
        """;

    /// <summary>A package with build metadata shows its commit, when and where it was built.</summary>
    [Test]
    public void APackageWithMetadataShowsItsRevision()
    {
        var build = PackageBuildInfo.Parse(Clean);
        Assert.That(build.Kind, Is.EqualTo("metadata"));
        Assert.That(build.Version, Is.EqualTo("1.0.3"));
        Assert.That(build.CommitSha, Is.EqualTo(Sha));
        Assert.That(build.BuildLine, Is.EqualTo("Build revision: 0123456789ab · built 2026-12-05T01:02:03Z · ci"));
        var copy = build.CopyText("Installed");
        Assert.That(copy, Does.StartWith("Installed: HNMO 1.0.3\n  Build revision: 0123456789ab"));
        Assert.That(copy, Does.Contain("Commit: " + Sha));
        Assert.That(copy, Does.Contain("Build id: 20261205T010203Z-0123456789ab-1a2b3c4d"));
        Assert.That(copy, Does.Contain("(run 47379931107, attempt 1)"));
        Assert.That(copy, Does.Contain("CI event commit: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));
    }

    /// <summary>A dirty and an unverified build say so.</summary>
    [Test]
    public void ADirtyAndAnUnverifiedBuildSaySo()
    {
        var dirty = PackageBuildInfo.Parse(Clean.Replace("\"dirty\": false", "\"dirty\": true", StringComparison.Ordinal).Replace("\"clean\"", "\"dirty\"", StringComparison.Ordinal));
        Assert.That(dirty.BuildLine, Does.StartWith("Build revision: 0123456789ab (DIRTY) · built"));
        var unverified = PackageBuildInfo.Parse("""
            {"version": "1.0.3", "build": "s", "buildMetadata": {"schemaVersion": 1, "buildId": "20261205T010203Z-nogit-1a2b3c4d", "commitSha": null, "shortSha": null, "builtAtUtc": "2026-12-05T01:02:03Z", "dirty": null, "revisionState": "unverified", "source": "local", "packageTarget": "win-x64", "platform": "windows", "architecture": "x64", "ciRunId": null, "ciRunAttempt": null}}
            """);
        Assert.That(unverified.BuildLine, Is.EqualTo("Build revision: UNVERIFIED (built without git) · built 2026-12-05T01:02:03Z · local"));
        Assert.That(unverified.CopyText("Running"), Does.Contain("Commit: none (built without git)"));
    }

    /// <summary>A package made before build metadata shows "Unknown (legacy package)".</summary>
    [TestCase("""{"version": "1.0.2", "build": "HNMO-x-20261204"}""")]
    [TestCase("""{"version": "1.0.2", "build": "HNMO-x-20261204", "buildMetadata": null}""")]
    public void ALegacyPackageShowsUnknown(string json)
    {
        var build = PackageBuildInfo.Parse(json);
        Assert.That(build.Kind, Is.EqualTo("legacy"));
        Assert.That(build.Version, Is.EqualTo("1.0.2"));
        Assert.That(build.BuildLine, Is.EqualTo("Build revision: Unknown (legacy package)"));
        Assert.That(build.CopyText("Installed"), Is.EqualTo("Installed: HNMO 1.0.2\n  Build revision: Unknown (legacy package)\n"));
    }

    /// <summary>Broken files and broken metadata never throw.</summary>
    [TestCase("")]
    [TestCase("not json")]
    [TestCase("[1,2]")]
    [TestCase("""{"version": "1.0.3", "buildMetadata": "x"}""")]
    [TestCase("""{"version": "1.0.3", "buildMetadata": {"schemaVersion": 1, "revisionState": "clean", "commitSha": "abc", "shortSha": "abc", "dirty": false, "builtAtUtc": "2026-12-05T01:02:03Z", "source": "ci"}}""")]
    [TestCase("""{"version": "1.0.3", "buildMetadata": {"schemaVersion": 1, "revisionState": "clean", "commitSha": "0123456789abcdef0123456789abcdef01234567", "shortSha": "0123456789ab", "dirty": true, "builtAtUtc": "2026-12-05T01:02:03Z", "source": "ci"}}""")]
    [TestCase("""{"version": "1.0.3", "buildMetadata": {"schemaVersion": "1"}}""")]
    public void BrokenInputIsUnreadableNotACrash(string json)
    {
        var build = PackageBuildInfo.Parse(json);
        Assert.That(build.Kind, Is.EqualTo("unreadable"));
        Assert.That(build.BuildLine, Is.EqualTo("Build revision: Unknown (version.json can't be read)"));
    }

    /// <summary>A folder is read from its version.json; without one it is not a package.</summary>
    [Test]
    public void AFolderIsReadFromItsVersionJson()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-build-info-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.That(PackageBuildInfo.Read(folder).BuildLine, Is.EqualTo("Build revision: Unknown (no version.json: not a packaged build)"));
            File.WriteAllText(Path.Combine(folder, "version.json"), Clean);
            Assert.That(PackageBuildInfo.Read(folder).ShortSha, Is.EqualTo("0123456789ab"));
            Assert.That(PackageBuildInfo.Read(Path.Combine(folder, "missing\0name")).Kind, Is.Not.Null, "a bad path doesn't throw either");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
