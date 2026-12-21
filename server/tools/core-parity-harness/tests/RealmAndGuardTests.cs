// <copyright file="RealmAndGuardTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Tests;

using System.Text;
using HNMO.CoreParityHarness;
using NUnit.Framework;

[TestFixture]
public sealed class RealmAndGuardTests
{
    [Test]
    public void RealmCatalog_MatchesCanonicalFourRealmsAndDatabases()
    {
        var entries = RealmCatalog.All.Select(r => (r.Key, r.DatabaseName, r.PortOffset)).ToArray();
        Assert.That(entries, Is.EqualTo(new[]
        {
            ("s6", "hnmo", 0),
            ("s9", "hnmo_s9", 100),
            ("arena", "hnmo_arena", 200),
            ("classic", "hnmo_classic", 300),
        }));
    }

    [TestCase("s6", RealmId.S6)]
    [TestCase("S9", RealmId.S9)]
    [TestCase(" arena ", RealmId.Arena)]
    [TestCase("Classic", RealmId.Classic)]
    public void ParseSelection_SingleRealm_ReturnsMatchingRealm(string input, RealmId expected)
    {
        Assert.That(RealmCatalog.ParseSelection(input), Is.EqualTo(new[] { expected }));
    }

    [Test]
    public void ParseSelection_All_ReturnsAllFourRealms()
    {
        Assert.That(
            RealmCatalog.ParseSelection("all"),
            Is.EqualTo(new[] { RealmId.S6, RealmId.S9, RealmId.Arena, RealmId.Classic }));
    }

    [TestCase("")]
    [TestCase("s12")]
    [TestCase("none")]
    public void ParseSelection_Invalid_ThrowsFormatException(string input)
    {
        Assert.Throws<FormatException>(() => RealmCatalog.ParseSelection(input));
    }

    [TestCase("off")]
    [TestCase("OFF")]
    [TestCase("  Off  ")]
    public void DeveloperHubGuard_AcceptsExplicitOff(string value)
    {
        Assert.DoesNotThrow(() => DeveloperHubGuard.EnsureOff(_ => value));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("none")]
    [TestCase("on")]
    [TestCase("https://hnmo.au")]
    public void DeveloperHubGuard_RefusesAnythingOtherThanOff(string? value)
    {
        var ex = Assert.Throws<DeveloperHubGuardException>(() => DeveloperHubGuard.EnsureOff(_ => value));
        Assert.That(ex!.Message, Does.Contain("HNMO_DEVELOPER_HUB"));
    }

    [Test]
    public void Cli_RealmsAndNormalization_ReturnZeroWithDocumentedOutput()
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        var exitRealms = Program.Run(["realms"], new StringWriter(stdout), new StringWriter(stderr), _ => "off");
        Assert.That(exitRealms, Is.EqualTo(0));
        Assert.That(stdout.ToString(), Does.Contain("hnmo\t+0"));
        Assert.That(stdout.ToString(), Does.Contain("hnmo_s9\t+100"));
        Assert.That(stdout.ToString(), Does.Contain("hnmo_arena\t+200"));
        Assert.That(stdout.ToString(), Does.Contain("hnmo_classic\t+300"));

        stdout.Clear();
        var exitNorm = Program.Run(["normalization"], new StringWriter(stdout), new StringWriter(stderr), _ => "off");
        Assert.That(exitNorm, Is.EqualTo(0));
        Assert.That(stdout.ToString(), Does.Contain("timestamp"));
        Assert.That(stdout.ToString(), Does.Contain("connectionId"));
        Assert.That(stdout.ToString(), Does.Contain("sessionId"));
        Assert.That(stdout.ToString(), Does.Contain("Dumped from database version"));
        Assert.That(stderr.ToString(), Is.Empty);
    }

    [Test]
    public void Cli_Replay_RefusesWhenHubNotOff()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = Program.Run(
            ["replay", "--old", "a.csv", "--new", "b.csv", "--realm", "all"],
            stdout,
            stderr,
            _ => "https://hnmo.au");

        Assert.That(exitCode, Is.EqualTo(2));
        Assert.That(stderr.ToString(), Does.Contain("HNMO_DEVELOPER_HUB"));
    }

    [Test]
    public void Cli_Vector_And_Replay_And_DbDiff_EndToEndAcrossAllRealms()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-harness-cli-");
        try
        {
            var vectorPath = Path.Combine(tempDir.FullName, "vectors.json");
            File.WriteAllText(
                vectorPath,
                """
                {
                  "handler": "harness.identity",
                  "vectors": [
                    { "id": "id-s6", "realm": "s6", "input": { "x": 1 }, "expected": { "realm": "s6", "database": "hnmo", "portOffset": 0, "echo": { "x": 1 } } },
                    { "id": "id-s9", "realm": "s9", "input": { "x": 2 }, "expected": { "realm": "s9", "database": "hnmo_s9", "portOffset": 100, "echo": { "x": 2 } } },
                    { "id": "id-arena", "realm": "arena", "input": { "x": 3 }, "expected": { "realm": "arena", "database": "hnmo_arena", "portOffset": 200, "echo": { "x": 3 } } },
                    { "id": "id-classic", "realm": "classic", "input": { "x": 4 }, "expected": { "realm": "classic", "database": "hnmo_classic", "portOffset": 300, "echo": { "x": 4 } } }
                  ]
                }
                """);

            var vecOut = new StringWriter();
            var vecErr = new StringWriter();
            Assert.That(Program.Run(["vector", "--vectors", vectorPath, "--realm", "all"], vecOut, vecErr, _ => "off"), Is.EqualTo(0));
            Assert.That(vecOut.ToString(), Does.Contain("Vectors executed: 4, passed: 4, mismatches: 0"));

            var oldCsv = Path.Combine(tempDir.FullName, "old.csv");
            var newCsv = Path.Combine(tempDir.FullName, "new.csv");
            File.WriteAllText(oldCsv, "2026-12-21T00:00:00Z\n10;True;4;C1 04 0E 00\n20;False;4;C1 04 F1 00\n");
            File.WriteAllText(newCsv, "2026-12-21T05:00:00Z\n99;True;4;C1 04 0E 00\n150;False;4;C1 04 F1 00\n");

            var repOut = new StringWriter();
            var repErr = new StringWriter();
            Assert.That(Program.Run(["replay", "--old", oldCsv, "--new", newCsv, "--realm", "all"], repOut, repErr, _ => "off"), Is.EqualTo(0));

            File.WriteAllText(newCsv, "2026-12-21T05:00:00Z\n99;True;4;C1 04 0E 00\n150;False;4;C1 04 F1 01\n");
            repOut = new StringWriter();
            repErr = new StringWriter();
            Assert.That(Program.Run(["replay", "--old", oldCsv, "--new", newCsv, "--realm", "s6"], repOut, repErr, _ => "off"), Is.EqualTo(1));
            Assert.That(repErr.ToString(), Does.Contain("expected 0x00 vs actual 0x01"));

            var oldDbDir = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "old-db")).FullName;
            var newDbDir = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "new-db")).FullName;
            foreach (var realm in RealmCatalog.All)
            {
                File.WriteAllText(Path.Combine(oldDbDir, $"{realm.DatabaseName}.schema.sql"), "-- Started on 2026-12-21\nCREATE TABLE data.item (id integer PRIMARY KEY, name text);\n");
                File.WriteAllText(Path.Combine(newDbDir, $"{realm.DatabaseName}.schema.sql"), "-- Started on 2026-12-22\nCREATE TABLE data.item (id integer PRIMARY KEY, name text);\n");
                File.WriteAllText(Path.Combine(oldDbDir, $"{realm.DatabaseName}.data.sql"), "COPY data.item (id, name) FROM stdin;\n2\tSword\n1\tHelm\n\\.\n");
                File.WriteAllText(Path.Combine(newDbDir, $"{realm.DatabaseName}.data.sql"), "COPY data.item (id, name) FROM stdin;\n1\tHelm\n2\tSword\n\\.\n");
            }

            var dbOut = new StringWriter();
            var dbErr = new StringWriter();
            Assert.That(Program.Run(["db-diff", "--old-dir", oldDbDir, "--new-dir", newDbDir, "--realm", "all", "--mode", "both"], dbOut, dbErr, _ => "off"), Is.EqualTo(0));
            Assert.That(dbErr.ToString(), Is.Empty);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
