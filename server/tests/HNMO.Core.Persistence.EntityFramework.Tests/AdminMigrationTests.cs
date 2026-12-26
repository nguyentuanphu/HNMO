// <copyright file="AdminMigrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.IO;
using System.Threading;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

/// <summary>Tests the first migration of the administration.</summary>
[TestFixture]
public class AdminMigrationTests
{
    private const string Entry = "INSERT INTO admin.\"AdminAuditEntry\" (\"Id\", \"PrincipalId\", \"PrincipalName\", \"Frontend\", \"Operation\", \"ArgumentsJson\", \"ResultJson\", \"Outcome\", \"StartedAt\", \"ChainSequence\", \"EntryHash\")";

    private TestDatabase? _database;

    /// <summary>Migrates a new database.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task MigrateDatabaseAsync()
    {
        this._database = TestDatabase.Create();
        await using var context = this.CreateContext();
        await context.Database.MigrateAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._database is { } database)
        {
            this._database = null;
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The migration makes the model of today, in its own schema and with its own history. A second start changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TablesAreCreatedAsync()
    {
        await using var context = this.CreateContext();
        Assert.That(context.Database.HasPendingModelChanges(), Is.False);
        Assert.That(context.Database.GetMigrations().Single(), Does.EndWith("_AdminBaseline"));
        await context.Database.MigrateAsync().ConfigureAwait(false);
        Assert.That(
            await this._database!.GetTextAsync("SELECT string_agg(table_schema || '.' || table_name, ' ' ORDER BY table_name COLLATE \"C\") FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog', 'information_schema')").ConfigureAwait(false),
            Is.EqualTo("admin.AdminAuditEntry admin.AdminUser admin.AdminUserExternalLogin admin.ApiKey admin.KeyRole admin.Role admin.RoleGrant admin.UserRole admin.__EFMigrationsHistory"));

        Assert.That(
            await this._database.GetTextAsync("SELECT string_agg(indexname, ' ' ORDER BY indexname COLLATE \"C\") FROM pg_indexes WHERE schemaname = 'admin' AND indexname LIKE 'IX%'").ConfigureAwait(false),
            Is.EqualTo("IX_AdminAuditEntry_ChainSequence IX_AdminAuditEntry_StartedAt_Id IX_AdminUserExternalLogin_AdminUserId_Provider IX_AdminUserExternalLogin_Provider_NormalizedEmail IX_AdminUserExternalLogin_Provider_ProviderSubject IX_AdminUser_NormalizedLoginName IX_ApiKey_KeyHash IX_Role_Name"));

        await context.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase).ConfigureAwait(false);
        Assert.That(await this._database.GetTextAsync("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'admin'").ConfigureAwait(false), Is.EqualTo("1"));
        await context.Database.MigrateAsync().ConfigureAwait(false);
    }

    /// <summary>The generator writes the next migration into the folder of the administration.</summary>
    [Test]
    public void GeneratorWritesMigration()
    {
        var target = Directory.CreateTempSubdirectory();
        try
        {
            Assert.That(DesignTime.Program.Main(target.FullName, "Next", "admin"), Is.Zero);
            var file = Directory.GetFiles(Path.Combine(target.FullName, "AdminAuth", "Migrations"), "*_Next.cs").Single();
            Assert.That(File.ReadAllText(file), Does.Contain("namespace HNMO.Persistence.EntityFramework.AdminAuth.Migrations").And.Not.Contain("migrationBuilder."));
            Assert.That(DesignTime.Program.Main(target.FullName, "Next", "other"), Is.EqualTo(1));
        }
        finally
        {
            target.Delete(true);
        }
    }

    /// <summary>Section 7.4 of the db-schema spec: an entry can be changed until it's finished.</summary>
    /// <param name="sequence">The number in the chain.</param>
    /// <param name="hash">The hash.</param>
    /// <param name="allowed">Whether it can be changed and deleted.</param>
    /// <returns>The task.</returns>
    [TestCase(0, "", true)]
    [TestCase(1, "AB", false)]
    [TestCase(0, "AB", false)]
    [TestCase(1, "", false)]
    public async Task FinishedEntriesStayAsync(int sequence, string hash, bool allowed)
    {
        await this.ExecuteAsync($"{Entry} VALUES ('{Guid.NewGuid()}', '', '', '', '', '', '', 'Pending', now(), {sequence}, '{hash}')").ConfigureAwait(false);
        var expected = allowed ? null : PostgresErrorCodes.InsufficientPrivilege;
        Assert.That(await this.ExecuteAsync("UPDATE admin.\"AdminAuditEntry\" SET \"Outcome\" = 'Succeeded'").ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(await this._database!.GetTextAsync("SELECT \"Outcome\" FROM admin.\"AdminAuditEntry\"").ConfigureAwait(false), Is.EqualTo(allowed ? "Succeeded" : "Pending"));
        Assert.That(await this.ExecuteAsync("TRUNCATE admin.\"AdminAuditEntry\"").ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));
        Assert.That(await this.ExecuteAsync("DELETE FROM admin.\"AdminAuditEntry\"").ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(await this._database.GetTextAsync("SELECT count(*) FROM admin.\"AdminAuditEntry\"").ConfigureAwait(false), Is.EqualTo(allowed ? "0" : "1"));
    }

    /// <summary>An empty audit can't be emptied either.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyAuditCannotBeTruncatedAsync()
        => Assert.That(await this.ExecuteAsync("TRUNCATE admin.\"AdminAuditEntry\"").ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));

    /// <summary>Only the numbers of finished entries are unique.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChainHasEachNumberOnceAsync()
    {
        var results = new List<string?>();
        foreach (var number in new[] { 0, 0, 1, 1, 2 })
        {
            results.Add(await this.ExecuteAsync($"{Entry} VALUES ('{Guid.NewGuid()}', '', '', '', '', '', '', '', now(), {number}, '')").ConfigureAwait(false));
        }

        Assert.That(results, Is.EqualTo(new[] { null, null, null, PostgresErrorCodes.UniqueViolation, null }));
    }

    /// <summary>With a role its rights and its links are deleted. The users of the links aren't checked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RoleIsDeletedWithItsRightsAsync()
    {
        var role = Guid.NewGuid();
        Assert.That(await this.ExecuteAsync($"INSERT INTO admin.\"Role\" (\"Id\", \"Name\", \"CreatedAt\") VALUES ('{role}', 'Viewer', now())").ConfigureAwait(false), Is.Null);
        Assert.That(await this._database!.GetTextAsync("SELECT \"Description\" || '/' || \"IsBuiltIn\" FROM admin.\"Role\"").ConfigureAwait(false), Is.EqualTo("/false"));
        Assert.That(await this.ExecuteAsync($"INSERT INTO admin.\"RoleGrant\" (\"RoleId\", \"PermissionId\", \"Level\") VALUES ('{role}', 'server', 1)").ConfigureAwait(false), Is.Null);
        Assert.That(await this.ExecuteAsync($"INSERT INTO admin.\"UserRole\" (\"RoleId\", \"UserId\") VALUES ('{role}', '{Guid.NewGuid()}')").ConfigureAwait(false), Is.Null);
        Assert.That(await this.ExecuteAsync($"INSERT INTO admin.\"KeyRole\" (\"RoleId\", \"KeyId\") VALUES ('{role}', '{Guid.NewGuid()}')").ConfigureAwait(false), Is.Null);
        Assert.That(await this.ExecuteAsync($"INSERT INTO admin.\"KeyRole\" (\"RoleId\", \"KeyId\") VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}')").ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));
        Assert.That(await this.ExecuteAsync("DELETE FROM admin.\"Role\"").ConfigureAwait(false), Is.Null);
        Assert.That(await this._database.GetTextAsync("SELECT (SELECT count(*) FROM admin.\"RoleGrant\") + (SELECT count(*) FROM admin.\"UserRole\") + (SELECT count(*) FROM admin.\"KeyRole\")").ConfigureAwait(false), Is.EqualTo("0"));
    }

    /// <summary>A user has one login of each provider, and a login belongs to one user. Several invitations wait without the identifier of the provider.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExternalLoginsAreUniqueAsync()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var context = this.CreateContext())
        {
            foreach (var user in new[] { first, second })
            {
                context.Set<Dictionary<string, object>>("AdminUser").Add(new()
                {
                    ["Id"] = user, ["LoginName"] = "a", ["NormalizedLoginName"] = user.ToString(), ["PasswordHash"] = string.Empty, ["Roles"] = "Viewer", ["SecurityStamp"] = string.Empty, ["CreatedAt"] = DateTime.UtcNow,
                });
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await AddAsync(first, "Google", "a@b", null).ConfigureAwait(false), Is.Null);
        Assert.That(await AddAsync(first, "Google", "c@d", null).ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        Assert.That(await AddAsync(second, "Google", "a@b", null).ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        Assert.That(await AddAsync(second, "Google", "c@d", null).ConfigureAwait(false), Is.Null);
        Assert.That(await AddAsync(first, "Other", "a@b", "'x'").ConfigureAwait(false), Is.Null);
        Assert.That(await AddAsync(second, "Other", "c@d", "'x'").ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        Assert.That(await AddAsync(Guid.NewGuid(), "Google", "e@f", null).ConfigureAwait(false), Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));

        Task<string?> AddAsync(Guid user, string provider, string mail, string? subject) => this.ExecuteAsync(
            $"INSERT INTO admin.\"AdminUserExternalLogin\" (\"Id\", \"AdminUserId\", \"Provider\", \"NormalizedEmail\", \"ProviderSubject\", \"CreatedAtUtc\") VALUES ('{Guid.NewGuid()}', '{user}', '{provider}', '{mail}', {subject ?? "NULL"}, now())");
    }

    private AdminPanelContext CreateContext()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(new FixedProvider(this._database!.ConnectionString));
        return new AdminPanelContext(ConnectionConfigurator.GetOptions(typeof(AdminPanelContext)));
    }

    /// <summary>Executes a command and gets the code of its error.</summary>
    private async Task<string?> ExecuteAsync(string text)
    {
        await using var connection = new NpgsqlConnection(this._database!.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // The command comes from this test.
        await using var command = new NpgsqlCommand(text, connection);
#pragma warning restore CA2100
        try
        {
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
    }

    private sealed class FixedProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting(Type contextType) => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
