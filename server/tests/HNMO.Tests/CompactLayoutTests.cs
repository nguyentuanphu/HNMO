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

    /// <summary>SFC-T01/T02: Server and Web Bridge projects enable single-file compression and en;vi satellite locales.</summary>
    [Test]
    public void StartupAndWebProjects_EnableCompressionInSingleFile_AndEnViLocalesOnly()
    {
        var startupCsproj = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Startup", "HNMO.Startup.csproj"));
        var webCsproj = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "bridge", "HNMO.Web.csproj"));

        Assert.That(startupCsproj, Does.Contain("<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>"));
        Assert.That(startupCsproj, Does.Contain("<SatelliteResourceLanguages>en;vi</SatelliteResourceLanguages>"));
        Assert.That(webCsproj, Does.Contain("<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>"));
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

    /// <summary>SFC-T04/T07: pack-client-data.py packs Data/ and Data_S9/ into one content-hash deduplicated HNMOPAK1 file.</summary>
    [Test]
    public void PackClientDataScript_DeduplicatesIdenticalBlobsAcrossDataAndDataS9()
    {
        var packer = File.ReadAllText(Path.Combine(RepoRoot, "client", "web", "tools", "hnmo", "pack-client-data.py"));
        Assert.That(packer, Does.Contain("HNMOPAK1"));
        Assert.That(packer, Does.Contain("(\"Data\", 0, \"data\")"));
        Assert.That(packer, Does.Contain("(\"Data_S9\", 1, \"data\")"));
        Assert.That(packer, Does.Contain("seen_blobs"));
    }
}
