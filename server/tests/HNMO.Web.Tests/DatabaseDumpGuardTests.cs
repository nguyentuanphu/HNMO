// <copyright file="DatabaseDumpGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Web;

/// <summary>Tests of <see cref="DatabaseDumpGuard"/>: a backup may only hold what a dump of an HNMO database consists of.</summary>
[TestFixture]
public class DatabaseDumpGuardTests
{
    private const string GoodDump = """
        -- PostgreSQL database dump
        \restrict abcDEF123
        SET statement_timeout = 0;
        SET client_encoding = 'UTF8';
        SET standard_conforming_strings = on;
        SELECT pg_catalog.set_config('search_path', '', false);
        SET default_tablespace = '';
        CREATE SCHEMA data;
        ALTER SCHEMA data OWNER TO postgres;
        CREATE TABLE data."Account" (
            "Id" uuid NOT NULL,
            "LoginName" character varying(10) DEFAULT ''::character varying NOT NULL,
            "Note" text DEFAULT 'if(level == 0, 0, 5; 6)'::text,
            "Price" numeric(10,2) DEFAULT 1.5,
            "At" timestamp with time zone DEFAULT now()
        );
        ALTER TABLE data."Account" OWNER TO postgres;
        COPY data."Account" ("Id", "LoginName") FROM stdin;
        1	a\\b; DROP
        \N	\\! x
        \.

        SELECT pg_catalog.setval('data."X_seq"', 43, true);
        ALTER TABLE ONLY data."Account"
            ADD CONSTRAINT "PK_Account" PRIMARY KEY ("Id");
        ALTER TABLE ONLY data."Account"
            ADD CONSTRAINT "FK_A" FOREIGN KEY ("Id") REFERENCES data."Account"("Id") ON DELETE CASCADE;
        CREATE UNIQUE INDEX "IX_A" ON data."Account" USING btree (lower(("LoginName")::text)) WHERE ("Price" > (0)::numeric);
        GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE data."Account" TO account;
        ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA data GRANT ALL ON TABLES TO account;
        \unrestrict abcDEF123
        """;

    /// <summary>A usual dump passes, however it is cut into pieces and with both kinds of line ends.</summary>
    /// <param name="size">The size of the pieces.</param>
    /// <param name="lineEnd">The line end.</param>
    [Test]
    public void UsualDumpPasses([Values(1, 7, 100000)] int size, [Values("\n", "\r\n")] string lineEnd) =>
        Assert.That(() => Check(GoodDump.ReplaceLineEndings(lineEnd), size), Throws.Nothing);

    /// <summary>Each of these lines makes the whole backup unusable, wherever it stands outside of the rows of a table.</summary>
    /// <param name="line">The line.</param>
    [TestCase("\\! x")]
    [TestCase("  \\! x")]
    [TestCase("SET lock_timeout = 0; \\! x")]
    [TestCase("SET lock_timeout \\! x")]
    [TestCase("\\restrict a \\! x")]
    [TestCase("\\copy t from program 'x'")]
    [TestCase("COPY data.t (a) FROM PROGRAM 'x';")]
    [TestCase("COPY data.t (a) FROM '/x';")]
    [TestCase("COPY data.t (a) TO stdout;")]
    [TestCase("COPY (SELECT 1) TO PROGRAM 'x';")]
    [TestCase("COPY data.t (a) FROM stdin; \\! x")]
    [TestCase("COPY data.t (a) FROM stdin; SELECT 1;")]
    [TestCase("DO $$ BEGIN END; $$;")]
    [TestCase("SELECT 1;")]
    [TestCase("SELECT pg_catalog.set_config('search_path', 'x', false);")]
    [TestCase("SELECT pg_catalog.setval(x(), 1, true);")]
    [TestCase("SET standard_conforming_strings = off;")]
    [TestCase("SET client_encoding = 'SJIS';")]
    [TestCase("SET ROLE postgres;")]
    [TestCase("CREATE EXTENSION x;")]
    [TestCase("ALTER SYSTEM SET archive_command = 'x';")]
    [TestCase("ALTER ROLE account SUPERUSER;")]
    [TestCase("GRANT postgres TO account;")]
    [TestCase("CREATE FUNCTION data.f() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END; $$;")]
    [TestCase("CREATE TRIGGER t BEFORE INSERT ON data.t FOR EACH ROW EXECUTE FUNCTION data.f();")]
    [TestCase("CREATE TABLE data.t (a text DEFAULT pg_read_file('x'));")]
    [TestCase("CREATE TABLE data.t (a text DEFAULT \"pg_read_file\"('x'));")]
    [TestCase("CREATE TABLE data.t (a text DEFAULT pg_catalog.lower('x'));")]
    [TestCase("CREATE TABLE data.t (a oid CHECK (lo_import('x') > 0));")]
    [TestCase("CREATE TABLE data.t (a) AS (SELECT 1);")]
    [TestCase("CREATE INDEX i ON data.t USING btree (query_to_xml(a));")]
    [TestCase("INSERT INTO data.t (a) VALUES (lo_import('x'));")]
    [TestCase("SET lock_timeout = :x;")]
    [TestCase("SET lock_timeout = `x`;")]
    [TestCase("/* */ SET lock_timeout = 0;")]
    [TestCase("DROP TABLE data.t;")]
    [TestCase("SET lock_timeout = 0")]
    [TestCase("COPY data.t (a) FROM stdin;")]
    public void OtherStatementsAreRefused(string line)
    {
        Assert.That(() => Check(line + "\n", 100000), Throws.InstanceOf<InvalidDataException>(), "alone");
        Assert.That(() => Check(GoodDump.ReplaceLineEndings("\n") + "\n" + line, 5), Throws.InstanceOf<InvalidDataException>(), "at the end");
    }

    /// <summary>A zero byte ends a line for some programs and not for others, so it is refused everywhere.</summary>
    [Test]
    public void ZeroByteIsRefused() =>
        Assert.That(() => Check("COPY data.t (a) FROM stdin;\nx\0\n\\.\n", 100000), Throws.InstanceOf<InvalidDataException>());

    /// <summary>Only the end mark alone on its line ends the rows.</summary>
    [Test]
    public void RowsEndOnlyWithTheMark() =>
        Assert.That(() => Check("COPY data.t (a) FROM stdin;\n\\.x\n \\.\n\\! x\n\\.\n", 1), Throws.Nothing);

    /// <summary>In a backup of several databases each section is checked, and each one has to be complete.</summary>
    /// <param name="second">The second section.</param>
    /// <param name="passes">Whether the backup is accepted.</param>
    /// <returns>The task.</returns>
    [TestCase("SET lock_timeout = 0;", true)]
    [TestCase("\\! x", false)]
    [TestCase("COPY data.t (a) FROM stdin;", false)]
    public async Task EverySectionIsCheckedAsync(string second, bool passes)
    {
        var text = $"-- HNMO_DB_BEGIN hnmo\nSET lock_timeout = 0;\n-- HNMO_DB_END hnmo\n-- HNMO_DB_BEGIN hnmo_s9\n{second}\n-- HNMO_DB_END hnmo_s9\n";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        string? refused = null;
        try
        {
            await DatabaseRestoreCoordinator.CheckDumpAsync(stream, true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            refused = ex.Message;
        }

        Assert.That(refused is null, Is.EqualTo(passes), refused);
    }

    /// <summary>Real backups pass. <c>HNMO_TEST_BACKUPS</c> names a folder with unencrypted backup files.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealBackupsPassAsync()
    {
        var folder = Environment.GetEnvironmentVariable("HNMO_TEST_BACKUPS");
        if (string.IsNullOrEmpty(folder))
        {
            Assert.Ignore("Set HNMO_TEST_BACKUPS to a folder with unencrypted backups.");
        }

        var checkedFiles = 0;
        foreach (var file in Directory.EnumerateFiles(folder!, "*.zip", SearchOption.AllDirectories))
        {
            await using var content = File.OpenRead(file);
            if (content.ReadByte() != 'P')
            {
                continue;
            }

            content.Position = 0;
            using var zip = new ZipArchive(content, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".sql", StringComparison.Ordinal)))
            {
                await using var first = entry.Open();
                var sections = await DatabaseRestoreCoordinator.InspectDumpSectionsAsync(first, CancellationToken.None).ConfigureAwait(false);
                await using var second = entry.Open();
                await DatabaseRestoreCoordinator.CheckDumpAsync(second, sections is not null, CancellationToken.None).ConfigureAwait(false);
                checkedFiles++;
            }
        }

        TestContext.Out.WriteLine($"{checkedFiles} dumps passed");
        Assert.That(checkedFiles, Is.GreaterThan(0));
    }

    private static void Check(string text, int size)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var guard = new DatabaseDumpGuard();
        for (var i = 0; i < bytes.Length; i += size)
        {
            guard.Add(bytes.AsSpan(i, Math.Min(size, bytes.Length - i)));
        }

        guard.EndSection();
    }
}
