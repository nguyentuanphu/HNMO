// <copyright file="CompactLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using NUnit.Framework;

/// <summary>
/// Verification tests for SFC-HVR-01 compact packaging settings, locale/XML/PDB stripping,
/// and slimmed PostgreSQL 16 CLI tool retention.
/// </summary>
[TestFixture]
public sealed class CompactLayoutTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION")))
            {
                dir = dir.Parent;
            }

            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    /// <summary>SFC-T01/T02: Server and Web Bridge projects enable en;vi satellite locales.</summary>
    [Test]
    public void StartupAndWebProjects_EnableEnViLocalesOnly()
    {
        var startupCsproj = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Startup", "HNMO.Startup.csproj"));
        var webCsproj = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "bridge", "HNMO.Web.csproj"));

        Assert.That(startupCsproj, Does.Contain("<SatelliteResourceLanguages>en;vi</SatelliteResourceLanguages>"));
        Assert.That(webCsproj, Does.Contain("<SatelliteResourceLanguages>en;vi</SatelliteResourceLanguages>"));
    }

    /// <summary>SFC-T02: Packaging script trims unused PG16 CLI tools and non-en/vi satellite resource DLLs.</summary>
    [Test]
    public void PackageScript_TrimsUnusedPgTools_AndStripsNonEnViLocales()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "tools", "package-hnmo.sh"));
        Assert.That(script, Does.Contain("pgbench"));
        Assert.That(script, Does.Contain("pg_upgrade"));
        Assert.That(script, Does.Contain("*.resources.dll"));
        Assert.That(script, Does.Contain("en|vi|en-*|vi-*"));
    }

    /// <summary>The clean-up must keep server/ConnectionSettings.xml: the script edits it afterwards and the server reads it.</summary>
    [Test]
    public void PackageScript_KeepsConnectionSettingsXml()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "tools", "package-hnmo.sh"));
        Assert.That(script, Does.Contain("$OUT/server/ConnectionSettings.xml"));
        Assert.That(script, Does.Contain("-name \"HNMO.*.xml\""));
        Assert.That(script, Does.Not.Contain("-name \"*.xml\""));
    }

    /// <summary>SFC-T04/T07: pack-client-data.py packs Data/ and Data_S9/ into HNMOPAK1 files, each content-hash deduplicated.</summary>
    [Test]
    public void PackClientDataScript_DeduplicatesIdenticalBlobsAcrossDataAndDataS9()
    {
        var packer = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "tools", "hnmo", "pack-client-data.py"));
        Assert.That(packer, Does.Contain("HNMOPAK1"));
        Assert.That(packer, Does.Contain("(\"Data\", 0, \"data\")"));
        Assert.That(packer, Does.Contain("(\"Data_S9\", 1, \"data\")"));
        Assert.That(packer, Does.Contain("seen_blobs"));
    }

    /// <summary>Runs the clean-up functions from package-hnmo.sh on a small folder and verifies what stays.</summary>
    [Test]
    public void PackageScript_CleanupOnSmallFolder_KeepsRequiredFilesAndRemovesTrimmedOnes()
    {
        var bashPath = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe")
            : "bash";
        if (OperatingSystem.IsWindows() && !File.Exists(bashPath))
        {
            bashPath = "bash";
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-compact-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var serverDir = Path.Combine(tempDir, "server");
            var pgBinDir = Path.Combine(tempDir, "postgres", "bin");
            Directory.CreateDirectory(Path.Combine(serverDir, "en"));
            Directory.CreateDirectory(Path.Combine(serverDir, "vi"));
            Directory.CreateDirectory(Path.Combine(serverDir, "fr"));
            Directory.CreateDirectory(pgBinDir);

            File.WriteAllText(Path.Combine(serverDir, "ConnectionSettings.xml"), "<cfg/>");
            File.WriteAllText(Path.Combine(serverDir, "HNMO.GameLogic.xml"), "<doc/>");
            File.WriteAllText(Path.Combine(serverDir, "HNMO.Startup.pdb"), "pdb");
            File.WriteAllText(Path.Combine(serverDir, "en", "App.resources.dll"), "en");
            File.WriteAllText(Path.Combine(serverDir, "vi", "App.resources.dll"), "vi");
            File.WriteAllText(Path.Combine(serverDir, "fr", "App.resources.dll"), "fr");
            File.WriteAllText(Path.Combine(pgBinDir, "postgres.exe"), "pg");
            File.WriteAllText(Path.Combine(pgBinDir, "pgbench.exe"), "bench");
            File.WriteAllText(Path.Combine(pgBinDir, "pg_upgrade.exe"), "upg");

            var scriptPath = Path.Combine(RepoRoot, "client", "web", "tools", "package-hnmo.sh").Replace('\\', '/');
            var tempPosix = tempDir.Replace('\\', '/');
            var bashScript = $"set -euo pipefail; eval \"$(sed -n '/^strip_debug_artifacts()/,/^strip_debug_artifacts /p' '{scriptPath}' | sed '$d')\"; eval \"$(sed -n '/^trim_postgres_dir()/,/^}}/p' '{scriptPath}')\"; strip_debug_artifacts '{tempPosix}/server'; trim_postgres_dir '{tempPosix}/postgres'";

            var psi = new System.Diagnostics.ProcessStartInfo(bashPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(bashScript);

            using var proc = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("Failed to start bash");
            proc.WaitForExit(15000);
            var stderr = proc.StandardError.ReadToEnd();
            Assert.That(proc.ExitCode, Is.EqualTo(0), $"bash failed: {stderr}");

            Assert.That(File.Exists(Path.Combine(serverDir, "ConnectionSettings.xml")), Is.True);
            Assert.That(File.Exists(Path.Combine(serverDir, "en", "App.resources.dll")), Is.True);
            Assert.That(File.Exists(Path.Combine(serverDir, "vi", "App.resources.dll")), Is.True);
            Assert.That(File.Exists(Path.Combine(pgBinDir, "postgres.exe")), Is.True);

            Assert.That(File.Exists(Path.Combine(serverDir, "HNMO.GameLogic.xml")), Is.False);
            Assert.That(File.Exists(Path.Combine(serverDir, "HNMO.Startup.pdb")), Is.False);
            Assert.That(File.Exists(Path.Combine(serverDir, "fr", "App.resources.dll")), Is.False);
            Assert.That(File.Exists(Path.Combine(pgBinDir, "pgbench.exe")), Is.False);
            Assert.That(File.Exists(Path.Combine(pgBinDir, "pg_upgrade.exe")), Is.False);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
