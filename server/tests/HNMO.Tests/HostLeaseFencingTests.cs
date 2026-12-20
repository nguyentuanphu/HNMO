// <copyright file="HostLeaseFencingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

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
            Assert.That(PostgresHostLeaseStore.EnsureSeedRowSql, Does.Contain("ON CONFLICT (role_key) DO NOTHING"));
            Assert.That(PostgresHostLeaseStore.SelectForUpdateSql, Does.Contain("clock_timestamp()"));
            Assert.That(PostgresHostLeaseStore.SelectForUpdateSql, Does.Contain("FOR UPDATE"));
            Assert.That(PostgresHostLeaseStore.UpdateLeaseWithDbClockSql, Does.Contain("clock_timestamp()"));
            Assert.That(PostgresHostLeaseStore.UpdateLeaseWithDbClockSql, Does.Contain("make_interval"));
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

    /// <summary>
    /// Verifies renewals fail on released/expired leases and that re-acquiring as the same node after release,
    /// expiry, or drain always increments the fencing epoch.
    /// </summary>
    [Test]
    public async Task LeaseStore_RejectsRenewOnReleasedOrExpiredAndBumpsEpochOnSameNodeReacquireAsync()
    {
        var store = new InMemoryHostLeaseStore();
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var acq1 = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0);
        Assert.That(acq1.Granted && acq1.Lease!.FenceEpoch == 1, Is.True);

        // Live renewal keeps epoch 1.
        var renewOk = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", 1, TimeSpan.FromSeconds(30), t0.AddSeconds(5));
        Assert.That(renewOk.Granted && renewOk.Lease!.FenceEpoch == 1, Is.True);

        // Released lease rejects renewal and same-node re-acquire bumps epoch to 2.
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-a"), Is.True);
        var renewReleased = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", 1, TimeSpan.FromSeconds(30), t0.AddSeconds(6));
        Assert.Multiple(() =>
        {
            Assert.That(renewReleased.Granted, Is.False);
            Assert.That(renewReleased.Reason, Is.EqualTo("lease_released"));
        });

        var acq2 = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0.AddSeconds(7));
        Assert.Multiple(() =>
        {
            Assert.That(acq2.Granted, Is.True);
            Assert.That(acq2.Reason, Is.EqualTo("acquired"));
            Assert.That(acq2.Lease!.FenceEpoch, Is.EqualTo(2));
        });

        // Expired lease rejects renewal and same-node re-acquire bumps epoch to 3.
        var renewExpired = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", 2, TimeSpan.FromSeconds(30), t0.AddSeconds(60));
        Assert.Multiple(() =>
        {
            Assert.That(renewExpired.Granted, Is.False);
            Assert.That(renewExpired.Reason, Is.EqualTo("lease_expired"));
        });

        var acq3 = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0.AddSeconds(61));
        Assert.That(acq3.Granted && acq3.Lease!.FenceEpoch == 3, Is.True);

        // Draining lease re-acquired by same node bumps epoch to 4.
        Assert.That(await store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, "node-a"), Is.True);
        var acq4 = await store.TryAcquireAsync(HostLeaseRules.PrimaryRoleKey, "node-a", TimeSpan.FromSeconds(30), t0.AddSeconds(62));
        Assert.That(acq4.Granted && acq4.Lease!.FenceEpoch == 4, Is.True);
    }

    /// <summary>Verifies <see cref="HostLeaseHostedService"/> fences split-brain promotes with 409, stops listeners on demote, and fences on lease loss.</summary>
    [Test]
    public async Task HostLeaseHostedService_CoordinatesPromoteDemoteAndRenewalLossAsync()
    {
        var store = new InMemoryHostLeaseStore();
        var startsA = 0;
        var stopsA = 0;
        var startsB = 0;
        var stopsB = 0;
        HnmoNodeRole roleA = HnmoNodeRole.Standby;
        HnmoNodeRole roleB = HnmoNodeRole.Standby;

        using var nodeA = new HostLeaseHostedService(
            store,
            () => "node-a",
            () => HnmoNodeRole.Active,
            _ => { startsA++; return Task.CompletedTask; },
            _ => { stopsA++; return Task.CompletedTask; },
            NullLogger<HostLeaseHostedService>.Instance,
            leaseTtl: TimeSpan.FromSeconds(30),
            renewInterval: TimeSpan.FromSeconds(10),
            enforceInitialAcquire: true,
            onRoleChanged: r => roleA = r);

        using var nodeB = new HostLeaseHostedService(
            store,
            () => "node-b",
            () => HnmoNodeRole.Active,
            _ => { startsB++; return Task.CompletedTask; },
            _ => { stopsB++; return Task.CompletedTask; },
            NullLogger<HostLeaseHostedService>.Instance,
            leaseTtl: TimeSpan.FromSeconds(30),
            renewInterval: TimeSpan.FromSeconds(10),
            enforceInitialAcquire: true,
            onRoleChanged: r => roleB = r);

        await nodeA.AcquireOnStartupAsync();
        await nodeB.AcquireOnStartupAsync();
        Assert.Multiple(() =>
        {
            Assert.That(roleA, Is.EqualTo(HnmoNodeRole.Active));
            Assert.That(roleB, Is.EqualTo(HnmoNodeRole.Standby));
        });

        var denied = await nodeB.PromoteAsync();
        Assert.Multiple(() =>
        {
            Assert.That(denied.Ok, Is.False);
            Assert.That(denied.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(denied.Reason, Is.EqualTo("held_by_other"));
            Assert.That(startsB, Is.EqualTo(0));
        });

        var demoted = await nodeA.DemoteAsync();
        Assert.Multiple(() =>
        {
            Assert.That(demoted.Ok, Is.True);
            Assert.That(roleA, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(stopsA, Is.EqualTo(1));
        });

        var promoted = await nodeB.PromoteAsync();
        Assert.Multiple(() =>
        {
            Assert.That(promoted.Ok, Is.True);
            Assert.That(promoted.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(promoted.Status.FenceEpoch, Is.EqualTo(2));
            Assert.That(roleB, Is.EqualTo(HnmoNodeRole.Active));
            Assert.That(startsB, Is.EqualTo(1));
        });

        // External lease release triggers fail-closed stop on renewal tick.
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-b"), Is.True);
        var renewed = await nodeB.RunRenewalTickAsync();
        Assert.Multiple(() =>
        {
            Assert.That(renewed, Is.False);
            Assert.That(roleB, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(stopsB, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies <see cref="Program.ShouldStartGameServersForCurrentSeason"/> refuses non-active node roles.</summary>
    [Test]
    [NonParallelizable]
    public void StartupProgram_RespectsNodeRoleListenerGate()
    {
        var previousRole = Program.AuthoritativeNodeRole;
        try
        {
            Program.AuthoritativeNodeRole = HnmoNodeRole.Standby;
            Assert.Multiple(() =>
            {
                Assert.That(Program.CanStartGameListenersForCurrentRole(), Is.False);
                Assert.That(Program.ShouldStartGameServersForCurrentSeason(hostMode: HnmoHostMode.AllInOne), Is.False);
            });

            Program.AuthoritativeNodeRole = HnmoNodeRole.Draining;
            Assert.That(Program.CanStartGameListenersForCurrentRole(), Is.False);

            Program.AuthoritativeNodeRole = HnmoNodeRole.Active;
            Assert.That(Program.CanStartGameListenersForCurrentRole(), Is.True);

            var standbySettings = new HostSettings { SeasonSixEnabled = true, NodeRole = "standby" };
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings: standbySettings, hostMode: HnmoHostMode.AllInOne), Is.False);
        }
        finally
        {
            Program.AuthoritativeNodeRole = previousRole;
        }
    }
}
