// <copyright file="HostLeaseFencingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Unit tests verifying active/standby lease fencing, split-brain refusal, expired takeover with
/// incremented fencing epoch, demotion/release, and standby listener gating.
/// </summary>
[TestFixture]
public sealed class HostLeaseFencingTests
{
    /// <summary>Verifies initial acquisition succeeds at epoch 1 and blocks a second node until expired or released.</summary>
    [Test]
    public async Task LeaseStore_RefusesSplitBrainWhileActiveLeaseUnexpiredAsync()
    {
        var store = new InMemoryHostLeaseStore();
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var nodeA = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", HostLeaseRules.DefaultLeaseTtl, t0);
        Assert.Multiple(() =>
        {
            Assert.That(nodeA.Granted, Is.True);
            Assert.That(nodeA.Lease!.FenceEpoch, Is.EqualTo(1));
            Assert.That(nodeA.Lease.HolderNodeId, Is.EqualTo("node-a"));
        });

        var splitAttempt = await store.TryPromoteAsync(HostLeaseRules.PrimaryRoleKey, "node-b", HostLeaseRules.DefaultLeaseTtl, t0.AddSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(splitAttempt.Granted, Is.False);
            Assert.That(splitAttempt.Reason, Is.EqualTo("held_by_other"));
            Assert.That(splitAttempt.Lease!.HolderNodeId, Is.EqualTo("node-a"));
            Assert.That(splitAttempt.Lease.FenceEpoch, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies takeover after expiry and after explicit release both increment the fencing epoch.</summary>
    [Test]
    public async Task LeaseStore_TakeoverAndReleaseIncrementFenceEpochAsync()
    {
        var store = new InMemoryHostLeaseStore();
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var a = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0);
        Assert.That(a.Granted, Is.True);

        // Renew keeps epoch 1.
        var renewed = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", expectedEpoch: 1, TimeSpan.FromSeconds(30), t0.AddSeconds(10));
        Assert.That(renewed.Granted && renewed.Lease!.FenceEpoch == 1, Is.True);

        // After expiry, node-b promotes to epoch 2.
        var b = await store.TryPromoteAsync(HostLeaseRules.PrimaryRoleKey, "node-b", TimeSpan.FromSeconds(30), t0.AddSeconds(41));
        Assert.Multiple(() =>
        {
            Assert.That(b.Granted, Is.True);
            Assert.That(b.Lease!.HolderNodeId, Is.EqualTo("node-b"));
            Assert.That(b.Lease.FenceEpoch, Is.EqualTo(2));
        });

        // Stale epoch 1 renewal from node-a fails closed.
        var staleRenew = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", expectedEpoch: 1, TimeSpan.FromSeconds(30), t0.AddSeconds(45));
        Assert.That(staleRenew.Granted, Is.False);

        // node-b drains and releases; node-a can immediately promote to epoch 3.
        Assert.That(await store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, "node-b"), Is.True);
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-b"), Is.True);

        var aAgain = await store.TryPromoteAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0.AddSeconds(46));
        Assert.Multiple(() =>
        {
            Assert.That(aAgain.Granted, Is.True);
            Assert.That(aAgain.Lease!.FenceEpoch, Is.EqualTo(3));
        });
    }

    /// <summary>Verifies <c>hnmo.host_lease</c> DDL is logged (no <c>UNLOGGED</c>) and uses the bootstrap advisory lock delegate.</summary>
    [Test]
    public async Task PostgresHostLeaseStore_UsesLoggedTableAndBootstrapLockAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresHostLeaseStore.CreateTableSql, Does.Contain("CREATE TABLE IF NOT EXISTS hnmo.host_lease"));
            Assert.That(PostgresHostLeaseStore.CreateTableSql, Does.Not.Contain("UNLOGGED").IgnoreCase);
        });

        var lockCalls = 0;
        await PostgresHostLeaseStore.EnsureTableWithBootstrapLockAsync(
            "Host=pg.internal;Port=5432;Database=hnmo;Username=u;Password=p",
            (_, _, _) =>
            {
                lockCalls++;
                return Task.CompletedTask;
            });
        Assert.That(lockCalls, Is.EqualTo(1));
    }

    /// <summary>Verifies standby and draining roles block game listeners while active permits them.</summary>
    [Test]
    public void CanStartGameListeners_OnlyAllowsActiveRole()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostLeaseRules.CanStartGameListeners(HnmoNodeRole.Active), Is.True);
            Assert.That(HostLeaseRules.CanStartGameListeners(HnmoNodeRole.Standby), Is.False);
            Assert.That(HostLeaseRules.CanStartGameListeners(HnmoNodeRole.Draining), Is.False);
            Assert.That(HostLeaseRules.TryParseNodeRole("standby", out var s) && s == HnmoNodeRole.Standby, Is.True);
            Assert.That(HostLeaseRules.TryParseNodeRole("draining", out var d) && d == HnmoNodeRole.Draining, Is.True);
            Assert.That(HostLeaseRules.TryParseNodeRole("leader", out _), Is.False);
        });
    }
}
