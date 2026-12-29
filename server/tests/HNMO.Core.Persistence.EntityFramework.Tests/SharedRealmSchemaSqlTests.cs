// <copyright file="SharedRealmSchemaSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Text.RegularExpressions;

/// <summary>Verifies <see cref="SharedRealmSchemaSql"/> matches the database schema contract without requiring PostgreSQL.</summary>
[TestFixture]
internal sealed class SharedRealmSchemaSqlTests
{
    /// <summary>Verifies the unlogged login ticket table DDL matches schema, nullability, types, and primary key.</summary>
    [Test]
    public void SharedLoginTicketMatchesContract()
    {
        var sql = SharedRealmSchemaSql.SharedLoginTicketSql;
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("CREATE UNLOGGED TABLE IF NOT EXISTS public.hnmo_login_ticket"));
            Assert.That(sql, Does.Contain("hash text NOT NULL"));
            Assert.That(sql, Does.Contain("login_name text NOT NULL"));
            Assert.That(sql, Does.Contain("expires_at timestamp with time zone NOT NULL"));
            Assert.That(sql, Does.Contain("PRIMARY KEY (hash)"));
        });
    }

    /// <summary>Verifies every <c>data</c> raw-SQL table matches exact table name, columns, types, nullability, defaults, PKs, and indexes.</summary>
    /// <param name="tableName">Expected table name in schema <c>data</c>.</param>
    /// <param name="expectedLines">Exact expected column/key lines inside the table definition.</param>
    [TestCaseSource(nameof(ExpectedDataTables))]
    public void DataRawSqlTableMatchesContract(string tableName, string[] expectedLines)
    {
        var body = ExtractTableBody(SharedRealmSchemaSql.AllTablesSql, "data", tableName);
        var actualLines = body
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.TrimEnd(','))
            .ToArray();

        Assert.That(actualLines, Is.EqualTo(expectedLines), $"Mismatch for data.\"{tableName}\".");
    }

    /// <summary>Verifies the descending <c>IX_GmCommandLog_TimeUtc</c> index is declared idempotently.</summary>
    [Test]
    public void GmCommandLogIndexMatchesContract()
    {
        Assert.That(
            SharedRealmSchemaSql.GmCommandLogSql,
            Does.Contain("""CREATE INDEX IF NOT EXISTS "IX_GmCommandLog_TimeUtc" ON data."GmCommandLog" ("TimeUtc" DESC);"""));
    }

    /// <summary>Verifies <c>hnmo.player_feature_state</c> upsert increments <c>version</c> on conflict (Q6).</summary>
    [Test]
    public void FeatureStateUpsertIncrementsVersionOnConflict()
    {
        var state = new FeatureStateWrite("bank", "row", """{"a":2}""", DateTimeOffset.UnixEpoch);
        var sql = PlayerContext.BuildFeatureStateUpsertSql(state).Format;
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("INSERT INTO hnmo.player_feature_state"));
            Assert.That(sql, Does.Contain("ON CONFLICT (feature, scope_id) DO UPDATE SET"));
            Assert.That(sql, Does.Contain("version = hnmo.player_feature_state.version + 1"));
        });
    }

    /// <summary>Verifies the combined script contains exactly all 9 runtime raw-SQL tables and uses idempotent DDL.</summary>
    [Test]
    public void AllTablesSqlContainsAllNineTablesIdempotently()
    {
        var matches = Regex.Matches(
            SharedRealmSchemaSql.AllTablesSql,
            @"CREATE\s+(?:UNLOGGED\s+)?TABLE\s+IF\s+NOT\s+EXISTS\s+(?:public\.hnmo_login_ticket|data\.""([^""]+)"")");

        var names = matches.Select(m => m.Groups[1].Success ? $"data.{m.Groups[1].Value}" : "public.hnmo_login_ticket").ToArray();
        Assert.That(
            names,
            Is.EquivalentTo(new[]
            {
                "public.hnmo_login_ticket",
                "data.GiftItemTag",
                "data.GmCommandLog",
                "data.HnmoArenaAccount",
                "data.HnmoArenaGuildXp",
                "data.HnmoArenaSchedule",
                "data.HnmoCrossWhisper",
                "data.HnmoLicensedLogin",
                "data.HnmoOnlinePlayer",
            }));
    }

    private static IEnumerable<TestCaseData> ExpectedDataTables()
    {
        yield return new TestCaseData(
            "GiftItemTag",
            new[]
            {
                """ "Serial" uuid NOT NULL """.Trim(),
                """ "IsGift" boolean NOT NULL DEFAULT true """.Trim(),
                """ "IsBound" boolean NOT NULL DEFAULT true """.Trim(),
                """ "GiftId" uuid NOT NULL """.Trim(),
                """ "Source" text NOT NULL DEFAULT '' """.Trim(),
                """ "GrantedBy" text NOT NULL DEFAULT '' """.Trim(),
                """ "Reason" text NOT NULL DEFAULT '' """.Trim(),
                """ "CreatedAtUtc" timestamp with time zone NOT NULL """.Trim(),
                """ "UnboundBy" text """.Trim(),
                """ "UnboundReason" text """.Trim(),
                """ "UnboundAtUtc" timestamp with time zone """.Trim(),
                """ PRIMARY KEY ("Serial") """.Trim(),
            });

        yield return new TestCaseData(
            "GmCommandLog",
            new[]
            {
                """ "Id" uuid NOT NULL """.Trim(),
                """ "TimeUtc" timestamp with time zone NOT NULL """.Trim(),
                """ "AccountLogin" text NOT NULL """.Trim(),
                """ "CharacterName" text NOT NULL """.Trim(),
                """ "Command" text NOT NULL """.Trim(),
                """ "Target" text NOT NULL """.Trim(),
                """ "Values" text NOT NULL """.Trim(),
                """ "Reason" text NOT NULL """.Trim(),
                """ "Outcome" text NOT NULL """.Trim(),
                """ "RefusalReason" text """.Trim(),
                """ PRIMARY KEY ("Id") """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoArenaAccount",
            new[]
            {
                """ "Login" text NOT NULL """.Trim(),
                """ "Points" integer NOT NULL DEFAULT 0 """.Trim(),
                """ "EarnedDay" text NOT NULL DEFAULT '' """.Trim(),
                """ "EarnedToday" integer NOT NULL DEFAULT 0 """.Trim(),
                """ "Rating" integer """.Trim(),
                """ PRIMARY KEY ("Login") """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoArenaGuildXp",
            new[]
            {
                """ "Reference" text NOT NULL """.Trim(),
                """ "GuildId" uuid NOT NULL """.Trim(),
                """ "GuildName" text NOT NULL """.Trim(),
                """ "Xp" integer NOT NULL """.Trim(),
                """ "Reason" text NOT NULL DEFAULT '' """.Trim(),
                """ "CreatedUtc" timestamp with time zone NOT NULL """.Trim(),
                """ "ClaimedUtc" timestamp with time zone """.Trim(),
                """ PRIMARY KEY ("Reference") """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoArenaSchedule",
            new[]
            {
                """ "Kind" text NOT NULL """.Trim(),
                """ "Days" text NOT NULL DEFAULT '' """.Trim(),
                """ "Times" text NOT NULL DEFAULT '' """.Trim(),
                """ "NextStartUtc" timestamp with time zone """.Trim(),
                """ "UpdatedUtc" timestamp with time zone NOT NULL """.Trim(),
                """ PRIMARY KEY ("Kind") """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoCrossWhisper",
            new[]
            {
                """ "Id" bigserial PRIMARY KEY """.Trim(),
                """ "From" text NOT NULL """.Trim(),
                """ "FromSeason" text NOT NULL """.Trim(),
                """ "ToSeason" text NOT NULL """.Trim(),
                """ "ToCharacter" text NOT NULL """.Trim(),
                """ "Text" text NOT NULL """.Trim(),
                """ "CreatedUtc" timestamp with time zone NOT NULL """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoLicensedLogin",
            new[]
            {
                """ "Login" text NOT NULL """.Trim(),
                """ "Season" text NOT NULL """.Trim(),
                """ "UpdatedUtc" timestamp with time zone NOT NULL """.Trim(),
                """ PRIMARY KEY ("Login", "Season") """.Trim(),
            });

        yield return new TestCaseData(
            "HnmoOnlinePlayer",
            new[]
            {
                """ "Login" text NOT NULL """.Trim(),
                """ "Character" text NOT NULL """.Trim(),
                """ "Season" text NOT NULL """.Trim(),
                """ "ServerId" integer NOT NULL """.Trim(),
                """ "UpdatedUtc" timestamp with time zone NOT NULL """.Trim(),
                """ PRIMARY KEY ("Login") """.Trim(),
            });
    }

    private static string ExtractTableBody(string sql, string schema, string tableName)
    {
        var pattern = $@"CREATE TABLE IF NOT EXISTS {Regex.Escape(schema)}\.""{Regex.Escape(tableName)}""\s*\((?<body>.*?)\);";
        var match = Regex.Match(sql, pattern, RegexOptions.Singleline);
        Assert.That(match.Success, Is.True, $"Table {schema}.\"{tableName}\" not found.");
        return match.Groups["body"].Value;
    }
}
