// <copyright file="DbSnapshotDiffRunnerTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Tests;

using HNMO.CoreParityHarness.DbDiff;
using NUnit.Framework;

[TestFixture]
public sealed class DbSnapshotDiffRunnerTests
{
    private static readonly RealmId[] AllRealms = [RealmId.S6, RealmId.S9, RealmId.Arena, RealmId.Classic];

    [Test]
    public void CompareSchema_AllFourRealms_IgnoresOnlyAllowlistedMetadataAndSortsStatements()
    {
        const string oldDump = """
            -- PostgreSQL database dump
            -- Dumped from database version 16.3
            -- Dumped by pg_dump version 16.3
            -- Started on 2026-12-20 10:00:00 UTC
            \restrict abcdef
            CREATE TABLE data.character (id integer PRIMARY KEY, name text NOT NULL);
            CREATE FUNCTION data.ping() RETURNS integer LANGUAGE sql AS $$ SELECT 1; $$;
            CREATE TABLE data.account (id integer PRIMARY KEY, login text NOT NULL);
            \unrestrict abcdef
            -- Completed on 2026-12-20 10:00:01 UTC
            -- PostgreSQL database dump complete
            """;

        const string newDump = """
            -- PostgreSQL database dump
            -- Dumped from database version 16.8
            -- Dumped by pg_dump version 16.8
            -- Started on 2026-12-21 15:00:00 UTC
            \restrict zyxwv
            CREATE TABLE data.account (id integer PRIMARY KEY, login text NOT NULL);
            CREATE TABLE data.character (id integer PRIMARY KEY, name text NOT NULL);
            CREATE FUNCTION data.ping() RETURNS integer LANGUAGE sql AS $$ SELECT 1; $$;
            \unrestrict zyxwv
            -- Completed on 2026-12-21 15:00:02 UTC
            -- PostgreSQL database dump complete
            """;

        var runner = new DbSnapshotDiffRunner();
        foreach (var realm in AllRealms)
        {
            var report = runner.CompareSchema(realm, oldDump, newDump);
            Assert.That(report.Success, Is.True, $"Schema diff should match for {report.DatabaseName}");
            Assert.That(report.OldEntryCount, Is.EqualTo(3));
        }
    }

    [TestCase(RealmId.S6, "hnmo")]
    [TestCase(RealmId.S9, "hnmo_s9")]
    [TestCase(RealmId.Arena, "hnmo_arena")]
    [TestCase(RealmId.Classic, "hnmo_classic")]
    public void CompareSchema_SingleColumnChange_ReportsExactDatabaseAndSqlDiff(RealmId realm, string dbName)
    {
        const string oldDump = "CREATE TABLE data.account (id integer PRIMARY KEY, state integer NOT NULL);";
        const string newDump = "CREATE TABLE data.account (id integer PRIMARY KEY, state bigint NOT NULL);";

        var report = new DbSnapshotDiffRunner().CompareSchema(realm, oldDump, newDump);
        Assert.That(report.Success, Is.False);
        Assert.That(report.Mismatches, Has.Count.EqualTo(1));
        Assert.That(report.Mismatches[0].ToString(), Is.EqualTo($"{dbName} / schema-only / CREATE TABLE data.account -> expected {oldDump} vs actual {newDump}"));
    }

    [Test]
    public void CompareData_CopyAndInsertRows_SortedByTableAndPrimaryKey()
    {
        const string oldCopy = """
            -- Started on 2026-12-20 10:00:00 UTC
            COPY "data"."item" ("realm", "slot", "code") FROM stdin;
            s6	2	102
            s6	1	101
            \.
            COPY data.account (id, login) FROM stdin;
            20	beta
            10	alpha
            \.
            """;

        const string newCopy = """
            -- Started on 2026-12-21 12:00:00 UTC
            COPY data.account (id, login) FROM stdin;
            10	alpha
            20	beta
            \.
            COPY "data"."item" ("realm", "slot", "code") FROM stdin;
            s6	1	101
            s6	2	102
            \.
            """;

        var pkMap = new Dictionary<string, string[]>
        {
            ["data.item"] = ["realm", "slot"],
        };

        var runner = new DbSnapshotDiffRunner();
        foreach (var realm in AllRealms)
        {
            var report = runner.CompareData(realm, oldCopy, newCopy, pkMap);
            Assert.That(report.Success, Is.True);
            Assert.That(report.OldEntryCount, Is.EqualTo(4));
        }

        const string oldInserts = "INSERT INTO data.account (id, login) VALUES (2, 'b'); INSERT INTO data.account (id, login) VALUES (1, 'a');";
        const string newInserts = "INSERT INTO data.account (id, login) VALUES (1, 'a'); INSERT INTO data.account (id, login) VALUES (2, 'b');";
        Assert.That(runner.CompareData(RealmId.Classic, oldInserts, newInserts).Success, Is.True);
    }

    [TestCase(RealmId.S6, "hnmo")]
    [TestCase(RealmId.S9, "hnmo_s9")]
    [TestCase(RealmId.Arena, "hnmo_arena")]
    [TestCase(RealmId.Classic, "hnmo_classic")]
    public void CompareData_SingleRowMismatchAndMissingRow_ReportsExactDbTablePk(RealmId realm, string dbName)
    {
        const string oldData = """
            COPY data.account (id, login, coins) FROM stdin;
            1	alpha	100
            2	beta	200
            \.
            """;
        const string newData = """
            COPY data.account (id, login, coins) FROM stdin;
            1	alpha	101
            3	gamma	300
            \.
            """;

        var report = new DbSnapshotDiffRunner().CompareData(realm, oldData, newData);
        Assert.That(report.Success, Is.False);
        Assert.That(report.Mismatches, Has.Count.EqualTo(3));

        var lines = report.Mismatches.Select(m => m.ToString()).ToArray();
        Assert.That(lines, Does.Contain($"{dbName} / data-only / data.account [pk=id=1] -> expected id=1, login=alpha, coins=100 vs actual id=1, login=alpha, coins=101"));
        Assert.That(lines, Does.Contain($"{dbName} / data-only / data.account [pk=id=2] -> expected id=2, login=beta, coins=200 vs actual <MISSING>"));
        Assert.That(lines, Does.Contain($"{dbName} / data-only / data.account [pk=id=3] -> expected <MISSING> vs actual id=3, login=gamma, coins=300"));
    }

    [Test]
    public void CompareData_ColumnRule_NormalizesOnlyAllowlistedColumnAndKeepsSetValUnlessOptedIn()
    {
        var policy = DbSnapshotNormalizationPolicy.WithColumnRules(
            new DbDataColumnRule
            {
                Table = "data.account",
                Column = "last_login_utc",
                Reason = "Wall-clock login timestamp varies between replay runs",
            });

        const string oldData = """
            COPY data.account (id, last_login_utc, coins) FROM stdin;
            1	2026-12-20T00:00:00Z	500
            \.
            SELECT pg_catalog.setval('data.account_id_seq', 10, true);
            """;
        const string newData = """
            COPY data.account (id, last_login_utc, coins) FROM stdin;
            1	2026-12-21T09:30:00Z	500
            \.
            SELECT pg_catalog.setval('data.account_id_seq', 10, true);
            """;

        var runner = new DbSnapshotDiffRunner(policy);
        Assert.That(runner.CompareData(RealmId.S6, oldData, newData).Success, Is.True);

        // Non-allowlisted column change (coins) must still fail.
        var badCoins = newData.Replace("500", "501", StringComparison.Ordinal);
        Assert.That(runner.CompareData(RealmId.S6, oldData, badCoins).Success, Is.False);

        // setval difference must fail unless opted in.
        var badSetVal = newData.Replace("10, true", "11, true", StringComparison.Ordinal);
        Assert.That(runner.CompareData(RealmId.S6, oldData, badSetVal).Success, Is.False);

        var optInSetVal = new DbSnapshotNormalizationPolicy(
            stripDumpMetadata: true,
            stripSetValSequences: true,
            columnRules: policy.ColumnRules);
        Assert.That(new DbSnapshotDiffRunner(optInSetVal).CompareData(RealmId.S6, oldData, badSetVal).Success, Is.True);
    }

    [Test]
    public void CompareDirectories_AcrossAllFourRealmDatabases_DetectsSingleRowDriftInClassic()
    {
        var oldDir = Directory.CreateTempSubdirectory("hnmo-db-old-");
        var newDir = Directory.CreateTempSubdirectory("hnmo-db-new-");
        try
        {
            foreach (var realm in RealmCatalog.All)
            {
                File.WriteAllText(Path.Combine(oldDir.FullName, $"{realm.DatabaseName}.schema.sql"), "CREATE TABLE data.t (id integer PRIMARY KEY, v text);");
                File.WriteAllText(Path.Combine(newDir.FullName, $"{realm.DatabaseName}.schema.sql"), "CREATE TABLE data.t (id integer PRIMARY KEY, v text);");
                File.WriteAllText(Path.Combine(oldDir.FullName, $"{realm.DatabaseName}.data.sql"), "COPY data.t (id, v) FROM stdin;\n1\tok\n\\.\n");
                var newVal = realm.Id == RealmId.Classic ? "drift" : "ok";
                File.WriteAllText(Path.Combine(newDir.FullName, $"{realm.DatabaseName}.data.sql"), $"COPY data.t (id, v) FROM stdin;\n1\t{newVal}\n\\.\n");
            }

            var reports = new DbSnapshotDiffRunner().CompareDirectories(AllRealms, oldDir.FullName, newDir.FullName, includeSchema: true, includeData: true);
            Assert.That(reports, Has.Count.EqualTo(8));
            Assert.That(reports.Count(r => r.Success), Is.EqualTo(7));
            var failed = reports.Single(r => !r.Success);
            Assert.That(failed.DatabaseName, Is.EqualTo("hnmo_classic"));
            Assert.That(failed.Mismatches.Single().ToString(), Does.Contain("expected id=1, v=ok vs actual id=1, v=drift"));
        }
        finally
        {
            oldDir.Delete(recursive: true);
            newDir.Delete(recursive: true);
        }
    }
}
