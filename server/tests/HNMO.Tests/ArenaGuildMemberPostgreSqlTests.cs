// <copyright file="ArenaGuildMemberPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Real PostgreSQL tests for <c>data."HnmoArenaGuildMember"</c>, verifying Arena's <see cref="PostgresArenaShared.GuildOf"/>
/// reads only the shared lookup table and works with a restricted login that has no access to <c>guild.*</c> or <c>data."Character"</c>.
/// Runs when <c>HNMO_TEST_POSTGRES</c> is set.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class ArenaGuildMemberPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>Ensures <see cref="PostgresBootstrap.EnsureSharedSchemaAsync"/> creates <c>data."HnmoArenaGuildMember"</c>.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BootstrapEnsureSharedSchema_CreatesHnmoArenaGuildMemberTableAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        await using var conn = new NpgsqlConnection(this.DatabaseConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""SELECT to_regclass('data."HnmoArenaGuildMember"') IS NOT NULL""", conn);
        Assert.That(await cmd.ExecuteScalarAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Verifies Season 6.3 can publish/replace/remove guild memberships in <c>data."HnmoArenaGuildMember"</c>,
    /// and a restricted Arena login (no rights on <c>guild.*</c> or <c>data."Character"</c>) reads <c>GuildOf</c> cleanly.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task GuildOf_ReadsPublishedGuild_WithRestrictedArenaLoginAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var owner = new PostgresArenaShared(this.DatabaseConnection);
        var guildA = Guid.NewGuid();
        var guildB = Guid.NewGuid();

        owner.PublishGuildMember("Alice", guildA, "Legends");
        Assert.That(owner.GuildOf("alice"), Is.EqualTo((guildA, "Legends")));

        var roleName = "arena_guild_ro_" + Guid.NewGuid().ToString("N")[..8];
        var rolePassword = "p_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(this.DatabaseConnection))
        {
            await admin.OpenAsync().ConfigureAwait(false);
            await using var setup = new NpgsqlCommand(
                $"""
                CREATE ROLE "{roleName}" LOGIN PASSWORD '{rolePassword}';
                REVOKE ALL ON SCHEMA public FROM "{roleName}";
                GRANT USAGE ON SCHEMA data TO "{roleName}";
                GRANT SELECT ON data."HnmoArenaGuildMember" TO "{roleName}";
                """,
                admin);
            await setup.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        try
        {
            var restrictedBuilder = new NpgsqlConnectionStringBuilder(this.DatabaseConnection)
            {
                Username = roleName,
                Password = rolePassword,
            };
            var arena = new PostgresArenaShared(restrictedBuilder.ConnectionString);

            Assert.That(arena.GuildOf("ALICE"), Is.EqualTo((guildA, "Legends")));
            Assert.That(arena.GuildOf("nobody"), Is.Null);

            owner.ReplaceGuildMembers([("bob", guildB, "Vanguard")]);
            Assert.That(arena.GuildOf("alice"), Is.Null);
            Assert.That(arena.GuildOf("Bob"), Is.EqualTo((guildB, "Vanguard")));

            owner.PublishGuildMember("bob", null, null);
            Assert.That(arena.GuildOf("bob"), Is.Null);
        }
        finally
        {
            await using var admin = new NpgsqlConnection(this.DatabaseConnection);
            await admin.OpenAsync().ConfigureAwait(false);
            await using var drop = new NpgsqlCommand(
                $"""
                REVOKE ALL ON data."HnmoArenaGuildMember" FROM "{roleName}";
                REVOKE USAGE ON SCHEMA data FROM "{roleName}";
                DROP ROLE IF EXISTS "{roleName}";
                """,
                admin);
            await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies <see cref="PostgresArenaShared.SyncGuildMembersFromSeasonSix"/> picks the highest-rank guild across all
    /// characters of an account (never wiped by a guildless 2nd character) and clears offline kicks and deleted guilds.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task SyncGuildMembersFromSeasonSix_MultiCharacterAndOfflineRemovalAsync()
    {
        await PostgresBootstrap.EnsureSharedSchemaAsync(this.DatabaseConnection).ConfigureAwait(false);
        var owner = new PostgresArenaShared(this.DatabaseConnection);
        var guildAlpha = Guid.NewGuid();
        var guildLegends = Guid.NewGuid();

        await using (var conn = new NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var seed = new NpgsqlCommand(
                """
                CREATE TEMP TABLE t0 AS SELECT c."Id", row_number() OVER (ORDER BY c."Id") AS nr FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" = 'test0';
                CREATE TEMP TABLE t1 AS SELECT c."Id", row_number() OVER (ORDER BY c."Id") AS nr FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId" WHERE a."LoginName" <> 'test0';
                INSERT INTO guild."Guild" ("Id", "Name", "Score")
                VALUES (@guildAlpha, 'Alpha', 0), (@guildLegends, 'Legends', 0)
                ON CONFLICT DO NOTHING;
                INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status")
                SELECT "Id", @guildLegends, 2 FROM t0 WHERE nr = 1;
                INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status")
                SELECT "Id", @guildAlpha, 0 FROM t1 WHERE nr = 1;
                """,
                conn);
            seed.Parameters.AddWithValue("guildAlpha", guildAlpha);
            seed.Parameters.AddWithValue("guildLegends", guildLegends);
            await seed.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        string secondLogin;
        await using (var conn = new NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var q = new NpgsqlCommand(
                """
                SELECT lower(a."LoginName") FROM data."Character" c
                JOIN data."Account" a ON a."Id" = c."AccountId"
                WHERE a."LoginName" <> 'test0'
                ORDER BY c."Id"
                LIMIT 1
                """,
                conn);
            secondLogin = (string)(await q.ExecuteScalarAsync().ConfigureAwait(false))!;
        }

        // Initial snapshot: test0 has multiple characters (only nr=1 is in Legends) and still keeps Legends!
        var count = PostgresArenaShared.SyncGuildMembersFromSeasonSix(this.DatabaseConnection, owner);
        Assert.That(count, Is.EqualTo(2));
        Assert.That(owner.GuildOf("test0"), Is.EqualTo((guildLegends, "Legends")));
        Assert.That(owner.GuildOf(secondLogin), Is.EqualTo((guildAlpha, "Alpha")));

        // Offline deletion of guild Legends clears test0's stale snapshot row on next sync while keeping secondLogin's row.
        await using (var conn = new NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cleanup = new NpgsqlCommand(
                """
                DELETE FROM guild."GuildMember" WHERE "GuildId" = @guildLegends;
                DELETE FROM guild."Guild" WHERE "Id" = @guildLegends;
                """,
                conn);
            cleanup.Parameters.AddWithValue("guildLegends", guildLegends);
            await cleanup.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        Assert.That(PostgresArenaShared.SyncGuildMembersFromSeasonSix(this.DatabaseConnection, owner), Is.EqualTo(1));
        Assert.That(owner.GuildOf("test0"), Is.Null);
        Assert.That(owner.GuildOf(secondLogin), Is.EqualTo((guildAlpha, "Alpha")));
    }
}
