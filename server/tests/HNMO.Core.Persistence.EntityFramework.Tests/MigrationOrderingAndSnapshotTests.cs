// <copyright file="MigrationOrderingAndSnapshotTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Globalization;
using System.Reflection;
using System.Threading;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.EntityFramework.AdminAuth.Migrations;
using HNMO.Persistence.EntityFramework.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

/// <summary>Offline contract tests for EF Core migration discovery, ordering, snapshots, rollback symmetry, and role SQL generation.</summary>
[TestFixture]
internal sealed class MigrationOrderingAndSnapshotTests
{
    /// <summary>Verifies <see cref="EntityDataContext"/> and <see cref="AdminPanelContext"/> discover ordered baseline migrations with zero pending model changes.</summary>
    [Test]
    public void MigrationsAreOrderedAndSnapshotsMatchCurrentModels()
    {
        using var game = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options);
        using var admin = new AdminPanelContext(new DbContextOptionsBuilder().UseNpgsql(
            "Host=localhost",
            x => x.MigrationsHistoryTable(AdminPanelContext.HistoryTableName, AdminPanelContext.SchemaName)).Options);

        var gameAssembly = game.GetService<IMigrationsAssembly>();
        var adminAssembly = admin.GetService<IMigrationsAssembly>();

        var gameIds = gameAssembly.Migrations.Keys.ToList();
        var adminIds = adminAssembly.Migrations.Keys.ToList();

        Assert.Multiple(() =>
        {
            Assert.That(gameIds, Has.Count.EqualTo(1));
            Assert.That(adminIds, Has.Count.EqualTo(1));
            Assert.That(gameIds[0], Does.EndWith("_GameBaseline"));
            Assert.That(adminIds[0], Does.EndWith("_AdminBaseline"));
            Assert.That(gameIds.Intersect(adminIds, StringComparer.Ordinal), Is.Empty);

            AssertValidTimestampPrefix(gameIds[0]);
            AssertValidTimestampPrefix(adminIds[0]);

            Assert.That(game.Database.HasPendingModelChanges(), Is.False);
            Assert.That(admin.Database.HasPendingModelChanges(), Is.False);

            Assert.That(gameAssembly.ModelSnapshot, Is.InstanceOf<EntityDataContextModelSnapshot>());
            Assert.That(adminAssembly.ModelSnapshot, Is.InstanceOf<AdminPanelContextModelSnapshot>());

            var gameSnapshotAttr = gameAssembly.ModelSnapshot!.GetType().GetCustomAttribute<DbContextAttribute>();
            var adminSnapshotAttr = adminAssembly.ModelSnapshot!.GetType().GetCustomAttribute<DbContextAttribute>();
            Assert.That(gameSnapshotAttr?.ContextType, Is.EqualTo(typeof(EntityDataContext)));
            Assert.That(adminSnapshotAttr?.ContextType, Is.EqualTo(typeof(AdminPanelContext)));
        });
    }

    /// <summary>Verifies <see cref="EntityDataContext"/> and <see cref="AdminPanelContext"/> models have completely disjoint tables and exact per-schema counts.</summary>
    [Test]
    public void GameAndAdminModelsHaveDisjointTablesAndSeparateHistory()
    {
        using var game = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options);
        using var admin = new AdminPanelContext(new DbContextOptionsBuilder().UseNpgsql(
            "Host=localhost",
            x => x.MigrationsHistoryTable(AdminPanelContext.HistoryTableName, AdminPanelContext.SchemaName)).Options);

        var gameTables = GetSchemaTables(game.GetService<IDesignTimeModel>().Model);
        var adminTables = GetSchemaTables(admin.GetService<IDesignTimeModel>().Model);

        Assert.Multiple(() =>
        {
            Assert.That(gameTables, Has.Count.EqualTo(132));
            Assert.That(adminTables, Has.Count.EqualTo(8));
            Assert.That(gameTables.Intersect(adminTables, StringComparer.Ordinal), Is.Empty);
            Assert.That(adminTables.All(t => t.StartsWith("admin.", StringComparison.Ordinal)), Is.True);
            Assert.That(AdminPanelContext.SchemaName, Is.EqualTo("admin"));
            Assert.That(AdminPanelContext.HistoryTableName, Is.EqualTo("__EFMigrationsHistory"));
        });
    }

    /// <summary>Verifies <see cref="GameBaseline"/> and <see cref="AdminBaseline"/> <c>Down</c> migrations drop the exact set of tables created by <c>Up</c>.</summary>
    [Test]
    public void BaselineDownOperationsReverseAllCreatedTables()
    {
        AssertReversible(new GameBaseline());
        AssertReversible(new AdminBaseline());

        static void AssertReversible(Migration migration)
        {
            var created = RunMethod(migration, "Up")
                .OfType<CreateTableOperation>()
                .Select(t => $"{t.Schema}.{t.Name}")
                .ToList();
            var dropped = RunMethod(migration, "Down")
                .OfType<DropTableOperation>()
                .Select(t => $"{t.Schema}.{t.Name}")
                .ToList();

            Assert.Multiple(() =>
            {
                Assert.That(created, Is.Unique);
                Assert.That(dropped, Is.Unique);
                Assert.That(dropped, Is.EquivalentTo(created));
            });
        }
    }

    /// <summary>Verifies <see cref="MyNpgsqlMigrationsSqlGenerator"/> creates role logins only for game schemas and avoids dollar-quote tag collisions.</summary>
    [Test]
    public void MigrationsSqlGeneratorScopesRolesAndEscapesDollarTags()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(new RoleProvider(type => type.Name switch
        {
            nameof(AccountContext) => "Host=localhost;Username=acct_$hnmo$;Password=pw'1",
            nameof(ConfigurationContext) => "Host=localhost;Username=cfg_role;Password=a\\b",
            nameof(GuildContext) => "Host=localhost;Username=gld_role;Password=gp",
            nameof(FriendContext) => "Host=localhost;Username=frd_role;Password=fp",
            _ => "Host=localhost;Username=owner",
        }));
        using var owner = new EntityDataContext(ConnectionConfigurator.GetOptions(typeof(EntityDataContext)));
        var script = owner.Database.GenerateCreateScript();

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("DO $hnmo1$ BEGIN IF NOT EXISTS"));
            Assert.That(script, Does.Contain("CREATE ROLE acct_$hnmo$ LOGIN PASSWORD 'pw''1';"));
            Assert.That(script, Does.Contain("CREATE ROLE cfg_role LOGIN PASSWORD E'a\\\\b';"));
            Assert.That(script, Does.Contain("CREATE ROLE gld_role LOGIN PASSWORD 'gp';"));
            Assert.That(script, Does.Contain("CREATE ROLE frd_role LOGIN PASSWORD 'fp';"));
            Assert.That(script, Does.Not.Contain("CREATE ROLE admin"));
        });
    }

    /// <summary>Verifies <see cref="PostgresBootstrap.BuildMarkMissedWelcomeCoinsSql"/> writes the idempotent skip marker.</summary>
    [Test]
    public void MissedWelcomeCoinsMarkerSqlIsIdempotent()
    {
        var sql = PostgresBootstrap.BuildMarkMissedWelcomeCoinsSql();
        Assert.Multiple(() =>
        {
            Assert.That(PostgresBootstrap.MissedWelcomeCoinsJobName, Is.EqualTo("missed-welcome-coins-2026-12"));
            Assert.That(sql, Does.Contain("INSERT INTO hnmo.one_time_job (name, done_utc) VALUES ('missed-welcome-coins-2026-12', now()) ON CONFLICT DO NOTHING;"));
        });
    }

    private static void AssertValidTimestampPrefix(string migrationId)
    {
        var separator = migrationId.IndexOf('_', StringComparison.Ordinal);
        Assert.That(separator, Is.EqualTo(14), $"Unexpected migration timestamp prefix in '{migrationId}'.");
        var prefix = migrationId[..separator];
        Assert.That(
            DateTime.TryParseExact(prefix, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out _),
            Is.True,
            $"Invalid migration timestamp '{prefix}' in '{migrationId}'.");
    }

    private static HashSet<string> GetSchemaTables(IModel model)
        => model.GetEntityTypes()
            .Select(e => $"{e.GetSchema()}.{e.GetTableName()}")
            .ToHashSet(StringComparer.Ordinal);

    private static List<MigrationOperation> RunMethod(Migration migration, string methodName)
    {
        var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        var method = typeof(Migration).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(migration, [builder]);
        return builder.Operations;
    }

    private sealed class RoleProvider(Func<Type, string> getConnectionString) : IDatabaseConnectionSettingProvider
    {
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new()
            {
                ContextTypeName = contextType.FullName,
                ConnectionString = getConnectionString(contextType),
                DatabaseEngine = DatabaseEngine.Npgsql,
            };
    }
}
