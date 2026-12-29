// <copyright file="Batch14DbPoolRetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.IO;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

/// <summary>Offline resilience tests for transient PostgreSQL retry classification, multi-realm pool budgeting, connection-string rewrites, and baseline migration idempotency.</summary>
[TestFixture]
internal sealed class Batch14DbPoolRetryTests
{
    /// <summary>Verifies transient PostgreSQL SQL states and transient NpgsqlExceptions are classified for retry while permanent/constraint/cancelled errors are not.</summary>
    /// <param name="sqlState">PostgreSQL SQLSTATE code.</param>
    /// <param name="expectedTransient">Expected retry classification.</param>
    [TestCase("08000", true)]
    [TestCase("08003", true)]
    [TestCase("08006", true)]
    [TestCase("57P01", true)]
    [TestCase("40001", true)]
    [TestCase("23505", false)]
    [TestCase("23503", false)]
    [TestCase("42704", false)]
    [TestCase("42P01", false)]
    public void ClassifiesPostgresSqlStatesCorrectly(string sqlState, bool expectedTransient)
    {
        var ex = new PostgresException("err", "ERROR", "ERROR", sqlState);
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(ex), Is.EqualTo(expectedTransient));
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(new InvalidOperationException("wrapped", ex)), Is.EqualTo(expectedTransient));
        });
    }

    /// <summary>Verifies transient IO-backed NpgsqlExceptions retry while cancellation, disposed, and non-transient exceptions do not.</summary>
    [Test]
    public void ClassifiesNonPostgresExceptionsCorrectly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(new NpgsqlException("reset", new IOException())), Is.True);
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(new OperationCanceledException()), Is.False);
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(new ObjectDisposedException("conn")), Is.False);
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(new ArgumentException("bad")), Is.False);
            Assert.That(PostgresSharedAccountStore.IsTransientPostgresError(null), Is.False);
        });
    }

    /// <summary>Verifies ExecuteIdempotentWithRetryAsync retries transient faults up to the bound and aborts immediately on non-transient faults or cancellation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExecuteIdempotentWithRetryRetriesOnlyTransientErrorsAsync()
    {
        var transientAttempts = 0;
        var value = await PostgresSharedAccountStore.ExecuteIdempotentWithRetryAsync(
            _ =>
            {
                transientAttempts++;
                if (transientAttempts < 3)
                {
                    throw new PostgresException("conn lost", "ERROR", "ERROR", "08006");
                }

                return ValueTask.FromResult(42);
            },
            CancellationToken.None,
            maxAttempts: 3,
            delaySelector: _ => TimeSpan.Zero).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(value, Is.EqualTo(42));
            Assert.That(transientAttempts, Is.EqualTo(3));
        });

        // Permanent constraint violation must fail on attempt 1 without retrying.
        var permAttempts = 0;
        Assert.ThrowsAsync<PostgresException>(async () =>
            await PostgresSharedAccountStore.ExecuteIdempotentWithRetryAsync<int>(
                _ =>
                {
                    permAttempts++;
                    throw new PostgresException("dup key", "ERROR", "ERROR", "23505");
                },
                CancellationToken.None,
                maxAttempts: 3,
                delaySelector: _ => TimeSpan.Zero).ConfigureAwait(false));
        Assert.That(permAttempts, Is.EqualTo(1));

        // Exhausting transient attempts surfaces the fault after maxAttempts.
        var exhaustAttempts = 0;
        Assert.ThrowsAsync<PostgresException>(async () =>
            await PostgresSharedAccountStore.ExecuteIdempotentWithRetryAsync<int>(
                _ =>
                {
                    exhaustAttempts++;
                    throw new PostgresException("shutdown", "ERROR", "ERROR", "57P01");
                },
                CancellationToken.None,
                maxAttempts: 3,
                delaySelector: _ => TimeSpan.Zero).ConfigureAwait(false));
        Assert.That(exhaustAttempts, Is.EqualTo(3));
    }

    /// <summary>Verifies multi-realm connection-pool budget clamping stays safely below server max_connections across varied capacities and invalid inputs.</summary>
    /// <param name="serverConnections">Configured PostgreSQL max_connections.</param>
    [TestCase(300)]
    [TestCase(200)]
    [TestCase(100)]
    [TestCase(50)]
    [TestCase(20)]
    [TestCase(0)]
    [TestCase(-10)]
    public void MultiRealmPoolBudgetClampsSafely(int serverConnections)
    {
        var profile4 = DatabaseConnectionLimits.GetProfile(4);
        var profile8 = DatabaseConnectionLimits.GetProfile(8);
        Assert.Multiple(() =>
        {
            Assert.That(profile8, Is.EqualTo(profile4));
            Assert.That(DatabaseConnectionLimits.ScaledPoolSize(profile4.Main, serverConnections), Is.GreaterThanOrEqualTo(2));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(serverConnections, true), Is.GreaterThan(0));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(serverConnections, false), Is.GreaterThanOrEqualTo(DatabaseConnectionLimits.ProgramConnectionsFor(serverConnections, true)));
        });

        if (serverConnections >= 100)
        {
            var total = DatabaseConnectionLimits.AllProgramsConnectionsFor(serverConnections);
            Assert.That(total, Is.LessThan(serverConnections - DatabaseConnectionLimits.ReservedConnections), $"serverConnections={serverConnections}, total={total}");
        }
    }

    /// <summary>Verifies Npgsql connection-string helpers preserve unrelated options (SSL Mode, Timeout, SearchPath) when applying pool sizing and lock timeouts.</summary>
    [Test]
    public void ConnectionStringRewritesPreserveUnrelatedParameters()
    {
        const string input = "Host=db.example;Port=5432;Database=hnmo_s9;Username=u;Password=p;SSL Mode=Require;Search Path=data,config;Command Timeout=45";
        var sized = DatabaseConnectionLimits.WithPoolWait(DatabaseConnectionLimits.WithPoolSize(input, 14));
        var locked = ConnectionConfigurator.WithLockTimeout(sized);
        var builder = new NpgsqlConnectionStringBuilder(locked);

        Assert.Multiple(() =>
        {
            Assert.That(builder.Host, Is.EqualTo("db.example"));
            Assert.That(builder.Database, Is.EqualTo("hnmo_s9"));
            Assert.That(builder.MaxPoolSize, Is.EqualTo(14));
            Assert.That(builder.Timeout, Is.EqualTo(DatabaseConnectionLimits.PoolWaitSeconds));
            Assert.That(builder.SslMode, Is.EqualTo(SslMode.Require));
            Assert.That(builder.SearchPath, Is.EqualTo("data,config"));
            Assert.That(builder.CommandTimeout, Is.EqualTo(45));
            Assert.That(builder.Options, Does.Contain("lock_timeout"));
        });

        // Explicit MaxPoolSize from host is preserved rather than overwritten.
        var explicitPool = "Host=db.example;Database=hnmo_s9;MaxPoolSize=9";
        Assert.That(DatabaseConnectionLimits.HasPoolSize(explicitPool), Is.True);
        Assert.That(DatabaseConnectionLimits.WithPoolSize(explicitPool, 20), Is.EqualTo(explicitPool));
    }

    /// <summary>Verifies repeated GameBaseline and AdminBaseline model inspections remain single-migration and idempotent with zero pending changes.</summary>
    [Test]
    public void BaselineMigrationsRemainSingleAndIdempotentAcrossRepeatedChecks()
    {
        for (var i = 0; i < 3; i++)
        {
            using var game = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql("Host=127.0.0.1").Options);
            using var admin = new AdminPanelContext(new DbContextOptionsBuilder().UseNpgsql(
                "Host=127.0.0.1",
                x => x.MigrationsHistoryTable(AdminPanelContext.HistoryTableName, AdminPanelContext.SchemaName)).Options);

            Assert.Multiple(() =>
            {
                Assert.That(game.GetService<IMigrationsAssembly>().Migrations.Keys, Has.Count.EqualTo(1));
                Assert.That(admin.GetService<IMigrationsAssembly>().Migrations.Keys, Has.Count.EqualTo(1));
                Assert.That(game.Database.HasPendingModelChanges(), Is.False);
                Assert.That(admin.Database.HasPendingModelChanges(), Is.False);
            });
        }
    }
}
