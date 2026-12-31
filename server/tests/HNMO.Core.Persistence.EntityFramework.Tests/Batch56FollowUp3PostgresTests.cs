// <copyright file="Batch56FollowUp3PostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using Npgsql;

/// <summary>Tests for <see cref="PostgresAdvisoryLockLease"/> key normalization and real PostgreSQL exclusivity.</summary>
[TestFixture]
internal sealed class Batch56FollowUp3PostgresTests
{
    /// <summary>Lock keys normalize host/database casing, credentials, application name, and default port, while separating distinct databases.</summary>
    [Test]
    public void ComputeLockKeyNormalizesConnectionStringAndIsolatesDatabases()
    {
        var keyA = PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("Host=DB.Local;Port=5432;Database=Mu_S6;Username=app1;Password=p1;Application Name=node1");
        var keyB = PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("Host=db.local;Database=mu_s6;Username=app2;Password=p2;Application Name=node2");
        var keyOtherDb = PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("Host=db.local;Port=5432;Database=mu_s9;Username=app1;Password=p1");
        var keyOtherPort = PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("Host=db.local;Port=5433;Database=mu_s6;Username=app1;Password=p1");
        var keyFallback = PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("Host=db.local", "CustomScope");

        Assert.Multiple(() =>
        {
            Assert.That(keyA, Is.EqualTo(keyB));
            Assert.That(keyA, Is.Not.EqualTo(keyOtherDb));
            Assert.That(keyA, Is.Not.EqualTo(keyOtherPort));
            Assert.That(keyFallback, Is.EqualTo(PostgresAdvisoryLockLease.ComputeLockKey("customscope")));
            Assert.Throws<ArgumentException>(() => PostgresAdvisoryLockLease.ComputeLockKey(string.Empty));
            Assert.Throws<ArgumentException>(() => PostgresAdvisoryLockLease.ComputeLockKeyFromConnectionString("   "));
        });
    }

    /// <summary>Two leases against one PostgreSQL database cannot both lead, and terminating the leader's session lets the standby take over.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PostgresAdvisoryLockLeaseIsExclusiveAcrossTwoConnectionsAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var conn1 = new NpgsqlConnectionStringBuilder(db.ConnectionString) { ApplicationName = "hnmo-siege-test-1" }.ConnectionString;
        var conn2 = new NpgsqlConnectionStringBuilder(db.ConnectionString) { ApplicationName = "hnmo-siege-test-2" }.ConnectionString;

        using var first = new PostgresAdvisoryLockLease(conn1);
        using var second = new PostgresAdvisoryLockLease(conn2);
        using var otherKey = new PostgresAdvisoryLockLease(conn2, lockKey: first.LockKey + 1);

        Assert.Multiple(() =>
        {
            Assert.That(first.LockKey, Is.EqualTo(second.LockKey));
            Assert.That(first.TryAcquire(), Is.True);
            Assert.That(first.IsHeld, Is.True);
            Assert.That(second.TryAcquire(), Is.False);
            Assert.That(second.IsHeld, Is.False);
            Assert.That(otherKey.TryAcquire(), Is.True);
        });

        first.Release();
        Assert.Multiple(() =>
        {
            Assert.That(first.IsHeld, Is.False);
            Assert.That(second.TryAcquire(), Is.True);
            Assert.That(second.IsHeld, Is.True);
        });

        second.Release();
        Assert.That(first.TryAcquire(), Is.True);

        // Terminate node 1's backend session directly in PostgreSQL to simulate a dropped connection.
        await using (var admin = new NpgsqlConnection(db.ConnectionString))
        {
            await admin.OpenAsync().ConfigureAwait(false);
            await using var terminate = new NpgsqlCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = 'hnmo-siege-test-1' AND pid <> pg_backend_pid()", admin);
            var terminated = await terminate.ExecuteScalarAsync().ConfigureAwait(false);
            Assert.That(terminated, Is.True);
        }

        Assert.Multiple(() =>
        {
            Assert.That(first.TryAcquire(), Is.False);
            Assert.That(first.IsHeld, Is.False);
            Assert.That(second.TryAcquire(), Is.True);
            Assert.That(second.IsHeld, Is.True);
        });
    }
}
