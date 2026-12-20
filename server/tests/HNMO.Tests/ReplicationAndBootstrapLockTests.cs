// <copyright file="ReplicationAndBootstrapLockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;

/// <summary>
/// Unit tests verifying replication-safe login tickets, database bootstrap advisory locking,
/// and non-interactive schema update decisions.
/// </summary>
[TestFixture]
public sealed class ReplicationAndBootstrapLockTests
{
    /// <summary>Verifies <c>public.hnmo_login_ticket</c> is created as a replication-safe logged table (no <c>UNLOGGED</c>).</summary>
    [Test]
    public void LoginTicketTableSql_IsLoggedForReplicaFailoverSafety()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedLoginTicketStore.CreateTableSql, Does.Contain("CREATE TABLE IF NOT EXISTS public.hnmo_login_ticket"));
            Assert.That(PostgresSharedLoginTicketStore.CreateTableSql, Does.Not.Contain("UNLOGGED").IgnoreCase);
            Assert.That(PostgresSharedLoginTicketStore.EnsureLoggedSql, Does.Contain("relpersistence = 'u'"));
            Assert.That(PostgresSharedLoginTicketStore.EnsureLoggedSql, Does.Contain("ALTER TABLE public.hnmo_login_ticket SET LOGGED"));
        });
    }

    /// <summary>Verifies <see cref="PostgresSharedLoginTicketStore.EnsureTableWithBootstrapLockAsync"/> routes table creation through the bootstrap advisory lock delegate.</summary>
    [Test]
    public async Task LoginTicketEnsureTable_UsesDatabaseBootstrapLockDelegateAsync()
    {
        const string connStr = "Host=pg.internal;Port=5432;Database=hnmo;Username=u;Password=p";
        string? lockedConnectionString = null;
        var lockInvoked = 0;

        try
        {
            await PostgresSharedLoginTicketStore.EnsureTableWithBootstrapLockAsync(
                connStr,
                (cs, action, _) =>
                {
                    lockInvoked++;
                    lockedConnectionString = cs;
                    return Task.CompletedTask;
                });
        }
        finally
        {
            // No-op cleanup; delegate avoids opening a real socket.
        }

        Assert.Multiple(() =>
        {
            Assert.That(lockInvoked, Is.EqualTo(1));
            Assert.That(lockedConnectionString, Is.EqualTo(connStr));
        });
    }

    /// <summary>Verifies <see cref="Program.EvaluateSchemaUpdateAction"/> matrix across config, DB, env var, stdin redirection, and host modes.</summary>
    [Test]
    public void EvaluateSchemaUpdateAction_CoversInteractiveAndHeadlessModes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: true, autoUpdateDbSetting: false, autoUpdateEnvVar: null, isInputRedirected: true, HnmoHostMode.Shared),
                Is.EqualTo(Program.SchemaUpdateDecision.ApplyAutomatically));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: true, autoUpdateEnvVar: null, isInputRedirected: true, HnmoHostMode.Realm),
                Is.EqualTo(Program.SchemaUpdateDecision.ApplyAutomatically));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: "1", isInputRedirected: true, HnmoHostMode.AllInOne),
                Is.EqualTo(Program.SchemaUpdateDecision.ApplyAutomatically));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: "true", isInputRedirected: true, HnmoHostMode.Realm),
                Is.EqualTo(Program.SchemaUpdateDecision.ApplyAutomatically));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: null, isInputRedirected: true, HnmoHostMode.AllInOne),
                Is.EqualTo(Program.SchemaUpdateDecision.RefuseNonInteractive));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: "0", isInputRedirected: false, HnmoHostMode.Shared),
                Is.EqualTo(Program.SchemaUpdateDecision.RefuseNonInteractive));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: null, isInputRedirected: false, HnmoHostMode.Realm),
                Is.EqualTo(Program.SchemaUpdateDecision.RefuseNonInteractive));
            Assert.That(
                Program.EvaluateSchemaUpdateAction(autoUpdateConfig: false, autoUpdateDbSetting: false, autoUpdateEnvVar: null, isInputRedirected: false, HnmoHostMode.AllInOne),
                Is.EqualTo(Program.SchemaUpdateDecision.PromptUser));
        });
    }

    /// <summary>Verifies <see cref="PostgresBootstrap.ComputeAdvisoryLockKey(string, string)"/> is deterministic and isolated by database, port, host, and purpose.</summary>
    [Test]
    public void ComputeAdvisoryLockKey_IsDeterministicAndScoped()
    {
        var baseKey = PostgresBootstrap.ComputeAdvisoryLockKey("Host=db.internal;Port=5432;Database=hnmo;Username=u;Password=p");
        var normalizedKey = PostgresBootstrap.ComputeAdvisoryLockKey("Host=DB.INTERNAL;Port=5432;Database=HNMO;Username=other;Password=other");
        var differentDbKey = PostgresBootstrap.ComputeAdvisoryLockKey("Host=db.internal;Port=5432;Database=hnmo_s9;Username=u;Password=p");
        var differentPurposeKey = PostgresBootstrap.ComputeAdvisoryLockKey("Host=db.internal;Port=5432;Database=hnmo;Username=u;Password=p", "migrate");

        Assert.Multiple(() =>
        {
            Assert.That(normalizedKey, Is.EqualTo(baseKey));
            Assert.That(differentDbKey, Is.Not.EqualTo(baseKey));
            Assert.That(differentPurposeKey, Is.Not.EqualTo(baseKey));
        });
    }
}
