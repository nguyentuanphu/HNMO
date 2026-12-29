// <copyright file="BaselineMigrationContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Reflection;
using HNMO.Persistence.EntityFramework.AdminAuth.Migrations;
using HNMO.Persistence.EntityFramework.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

/// <summary>Verifies <see cref="GameBaseline"/> and <see cref="AdminBaseline"/> schema contracts offline without PostgreSQL.</summary>
[TestFixture]
internal sealed class BaselineMigrationContractTests
{
    /// <summary>Verifies exact table counts across all five EF Core schemas (132 game + 8 admin = 140 tables).</summary>
    [Test]
    public void BaselineTableCountsMatchContract()
    {
        var gameTables = RunUp(new GameBaseline()).OfType<CreateTableOperation>().ToList();
        var adminTables = RunUp(new AdminBaseline()).OfType<CreateTableOperation>().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(gameTables.Count(t => t.Schema == "config"), Is.EqualTo(95));
            Assert.That(gameTables.Count(t => t.Schema == "data"), Is.EqualTo(34));
            Assert.That(gameTables.Count(t => t.Schema == "guild"), Is.EqualTo(2));
            Assert.That(gameTables.Count(t => t.Schema == "friend"), Is.EqualTo(1));
            Assert.That(gameTables, Has.Count.EqualTo(132));
            Assert.That(adminTables.Count(t => t.Schema == "admin"), Is.EqualTo(8));
            Assert.That(gameTables.Count + adminTables.Count, Is.EqualTo(140));
        });
    }

    /// <summary>Verifies key uniqueness and partial/functional lower-case indexes in <see cref="GameBaseline"/>.</summary>
    [Test]
    public void GameBaselineIndexesMatchContract()
    {
        var ops = RunUp(new GameBaseline());
        var indexes = ops.OfType<CreateIndexOperation>().ToDictionary(i => i.Name, StringComparer.Ordinal);
        var sql = string.Join("\n", ops.OfType<SqlOperation>().Select(s => s.Sql));

        Assert.Multiple(() =>
        {
            Assert.That(indexes["IX_Item_Serial"].IsUnique, Is.False);
            Assert.That(indexes["IX_AccountExternalLink_Provider_ExternalUserId"].IsUnique, Is.True);
            Assert.That(indexes["IX_PlugInConfiguration_GameConfigurationId_TypeId"].IsUnique, Is.True);

            Assert.That(sql, Does.Contain("""CREATE UNIQUE INDEX ix_account_login_name_lower ON data."Account" (lower("LoginName")) WHERE NOT "IsTemplate" AND NOT "IsBot";"""));
            Assert.That(sql, Does.Contain("""CREATE UNIQUE INDEX ix_character_name_lower ON data."Character" (lower("Name"));"""));
            Assert.That(sql, Does.Contain("""CREATE UNIQUE INDEX ix_guild_name_lower ON guild."Guild" (lower("Name"));"""));
        });
    }

    /// <summary>Verifies <see cref="AdminBaseline"/> creates all four RBAC tables and audit append-only/no-truncate triggers.</summary>
    [Test]
    public void AdminBaselineIncludesRbacTablesAndAuditTriggers()
    {
        var ops = RunUp(new AdminBaseline());
        var tableNames = ops.OfType<CreateTableOperation>().Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var sql = string.Join("\n", ops.OfType<SqlOperation>().Select(s => s.Sql));

        Assert.Multiple(() =>
        {
            Assert.That(tableNames, Is.SupersetOf(new[] { "Role", "RoleGrant", "UserRole", "KeyRole" }));
            Assert.That(sql, Does.Contain("""CREATE TRIGGER "AdminAuditEntryAppendOnly" BEFORE UPDATE OR DELETE ON admin."AdminAuditEntry" FOR EACH ROW EXECUTE FUNCTION admin."AdminAuditEntryAppendOnly"();"""));
            Assert.That(sql, Does.Contain("""CREATE TRIGGER "AdminAuditEntryNoTruncate" BEFORE TRUNCATE ON admin."AdminAuditEntry" FOR EACH STATEMENT EXECUTE FUNCTION admin."AdminAuditEntryNoTruncate"();"""));
        });
    }

    private static List<MigrationOperation> RunUp(Migration migration)
    {
        var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        var up = typeof(Migration).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)!;
        up.Invoke(migration, [builder]);
        return builder.Operations;
    }
}
