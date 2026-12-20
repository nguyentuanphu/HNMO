// <copyright file="HostLeaseFencingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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
        Assert.That(await store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, "node-b", expectedEpoch: 2), Is.True);
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-b", expectedEpoch: 2), Is.True);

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
            Assert.That(PostgresHostLeaseStore.RenewActiveLeaseWithDbClockSql, Does.Contain("status = 'active'"));
            Assert.That(PostgresHostLeaseStore.RenewActiveLeaseWithDbClockSql, Does.Contain("fence_epoch = @expectedEpoch"));
            Assert.That(PostgresHostLeaseStore.BeginDrainSql, Does.Contain("fence_epoch = @expectedEpoch"));
            Assert.That(PostgresHostLeaseStore.BeginDrainSql, Does.Contain("status = 'active'"));
            Assert.That(PostgresHostLeaseStore.ReleaseSql, Does.Contain("fence_epoch = @expectedEpoch"));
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
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-a", expectedEpoch: 1), Is.True);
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

        // Draining lease rejects renewal and re-acquired by same node bumps epoch to 4.
        Assert.That(await store.BeginDrainAsync(HostLeaseRules.PrimaryRoleKey, "node-a", expectedEpoch: 3), Is.True);
        var renewDraining = await store.TryRenewAsync(HostLeaseRules.PrimaryRoleKey, "node-a", 3, TimeSpan.FromSeconds(30), t0.AddSeconds(61));
        Assert.Multiple(() =>
        {
            Assert.That(renewDraining.Granted, Is.False);
            Assert.That(renewDraining.Reason, Is.EqualTo("lease_draining"));
        });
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
        Assert.That(await store.ReleaseAsync(HostLeaseRules.PrimaryRoleKey, "node-b", expectedEpoch: 2), Is.True);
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
            Assert.That(Program.ShouldRunMutatingDatabaseStartup(HnmoNodeRole.Active), Is.True);
            Assert.That(Program.ShouldRunMutatingDatabaseStartup(HnmoNodeRole.Standby), Is.False);
            Assert.That(Program.ShouldRunMutatingDatabaseStartup(HnmoNodeRole.Draining), Is.False);
        }
        finally
        {
            Program.AuthoritativeNodeRole = previousRole;
        }
    }

    /// <summary>Verifies role keys and default node IDs are scoped per split-realm process while preserving single-host AllInOne.</summary>
    [Test]
    public void ResolveRoleKeyAndNodeId_ScopesSplitRealmsWithoutCollisions()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.AllInOne, "s6"), Is.EqualTo("primary"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.AllInOne, "s9"), Is.EqualTo("realm:s9"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.Shared, "s6"), Is.EqualTo("shared"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.Realm, "s6"), Is.EqualTo("realm:s6"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.Realm, "s9"), Is.EqualTo("realm:s9"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.Realm, "arena"), Is.EqualTo("realm:arena"));
            Assert.That(HostLeaseRules.ResolveRoleKey(HnmoHostMode.Realm, "classic"), Is.EqualTo("realm:classic"));
            Assert.That(HostLeaseRules.ResolveNodeId("vps-1", "primary"), Is.EqualTo("vps-1"));
            Assert.That(HostLeaseRules.ResolveNodeId("vps-1", "shared"), Is.EqualTo("vps-1:shared"));
            Assert.That(HostLeaseRules.ResolveNodeId("vps-1", "realm:s6"), Is.EqualTo("vps-1:realm:s6"));
            Assert.That(HostLeaseRules.ResolveNodeId(null, "realm:s9", "host-a"), Is.EqualTo("host-a:realm:s9"));
            Assert.That(HostLeaseRules.ResolveNodeId(null, "primary", "host-a"), Is.EqualTo("host-a"));
        });
    }

    /// <summary>Verifies mismatched fencing epochs cannot drain or release another epoch's lease.</summary>
    [Test]
    public async Task BeginDrainAndRelease_RejectMismatchedEpochAsync()
    {
        var store = new InMemoryHostLeaseStore();
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var acq = await store.TryAcquireAsync("realm:s6", "node-a:realm:s6", TimeSpan.FromSeconds(30), t0);
        Assert.That(acq.Granted && acq.Lease!.FenceEpoch == 1, Is.True);

        // Release and re-acquire to move to epoch 2.
        Assert.That(await store.ReleaseAsync("realm:s6", "node-a:realm:s6", expectedEpoch: 1), Is.True);
        var acq2 = await store.TryAcquireAsync("realm:s6", "node-a:realm:s6", TimeSpan.FromSeconds(30), t0.AddSeconds(1));
        Assert.That(acq2.Granted && acq2.Lease!.FenceEpoch == 2, Is.True);

        // Stale epoch 1 cannot drain or release epoch 2.
        Assert.Multiple(async () =>
        {
            Assert.That(await store.BeginDrainAsync("realm:s6", "node-a:realm:s6", expectedEpoch: 1), Is.False);
            Assert.That(await store.ReleaseAsync("realm:s6", "node-a:realm:s6", expectedEpoch: 1), Is.False);
            Assert.That((await store.GetAsync("realm:s6"))!.Status, Is.EqualTo("active"));
        });
    }

    /// <summary>Verifies partial listener startup stops opened listeners BEFORE releasing the lease with the held epoch.</summary>
    [Test]
    public async Task PromoteAsync_PartialStartFailureStopsListenersBeforeReleasingLeaseAsync()
    {
        var events = new List<string>();
        var inner = new InMemoryHostLeaseStore();
        var spyStore = new SpyReleaseHostLeaseStore(inner, (rk, nid, epoch) => events.Add($"release:{rk}:{epoch}"));

        using var service = new HostLeaseHostedService(
            spyStore,
            () => "node-a:realm:s6",
            () => HnmoNodeRole.Standby,
            _ => { events.Add("start"); throw new InvalidOperationException("chat bind failed"); },
            _ => { events.Add("stop"); return Task.CompletedTask; },
            NullLogger<HostLeaseHostedService>.Instance,
            roleKey: "realm:s6");

        Assert.ThrowsAsync<InvalidOperationException>(() => service.PromoteAsync());
        var status = await service.GetStatusAsync();
        Assert.Multiple(() =>
        {
            Assert.That(events, Is.EqualTo(new[] { "start", "stop", "release:realm:s6:1" }));
            Assert.That(status.Role, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(status.LeaseHeld, Is.False);
            Assert.That(status.Reason, Is.EqualTo("listener_start_failed"));
        });
    }

    /// <summary>Verifies transient renewal failure fences listeners based on monotonic elapsed time, not wall clock.</summary>
    [Test]
    public async Task RenewalTick_TransientFailureFencesByMonotonicElapsedTimeAsync()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        var inner = new InMemoryHostLeaseStore();
        var failRenew = false;
        var store = new FlakyRenewHostLeaseStore(inner, () => failRenew);
        var stops = 0;

        using var service = new HostLeaseHostedService(
            store,
            () => "node-a",
            () => HnmoNodeRole.Active,
            _ => Task.CompletedTask,
            _ => { stops++; return Task.CompletedTask; },
            NullLogger<HostLeaseHostedService>.Instance,
            leaseTtl: TimeSpan.FromSeconds(10),
            renewInterval: TimeSpan.FromSeconds(3),
            enforceInitialAcquire: true,
            roleKey: "primary",
            timeProvider: clock,
            expirySafetyMargin: TimeSpan.FromSeconds(1));

        await service.AcquireOnStartupAsync();
        failRenew = true;

        // Advance monotonic clock by 5s (< 9s budget): stays active.
        clock.AdvanceMonotonic(TimeSpan.FromSeconds(5));
        Assert.That(await service.RunRenewalTickAsync(), Is.False);
        Assert.That((await service.GetStatusAsync()).Role, Is.EqualTo(HnmoNodeRole.Active));
        Assert.That(stops, Is.EqualTo(0));

        // Advance monotonic clock by another 4s (= 9s budget) WITHOUT moving wall clock: fences to standby!
        clock.AdvanceMonotonic(TimeSpan.FromSeconds(4));
        Assert.That(await service.RunRenewalTickAsync(), Is.False);
        var status = await service.GetStatusAsync();
        Assert.Multiple(() =>
        {
            Assert.That(status.Role, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(status.Reason, Is.EqualTo("renew_failed_expired"));
            Assert.That(stops, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies <see cref="HostLeaseHostedService.DemoteAsync"/> returns 503 <c>release_failed</c> when release fails.</summary>
    [Test]
    public async Task DemoteAsync_WhenReleaseFails_Reports503ReleaseFailedAsync()
    {
        var inner = new InMemoryHostLeaseStore();
        var store = new SpyReleaseHostLeaseStore(inner, null, forceReleaseReturn: false);

        using var service = new HostLeaseHostedService(
            store,
            () => "node-a",
            () => HnmoNodeRole.Active,
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            NullLogger<HostLeaseHostedService>.Instance);

        await service.AcquireOnStartupAsync();
        var result = await service.DemoteAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
            Assert.That(result.Reason, Is.EqualTo("release_failed"));
            Assert.That(result.Status.Role, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(result.Status.LeaseHeld, Is.False);
        });
    }

    /// <summary>Verifies <see cref="PersistenceContextProvider.MigrateAdminPanelUnderLockAsync"/> locks on the AdminPanel DB connection string.</summary>
    [Test]
    public async Task MigrateAdminPanelUnderLockAsync_UsesAdminConnectionStringAsync()
    {
        const string adminConn = "Host=pg.internal;Port=5432;Database=hnmo;Username=u;Password=p";
        string? lockedConn = null;
        var migrated = false;

        await PersistenceContextProvider.MigrateAdminPanelUnderLockAsync(
            adminConn,
            () => { migrated = true; return Task.CompletedTask; },
            (conn, action, _) =>
            {
                lockedConn = conn;
                return action(null!);
            });

        Assert.Multiple(() =>
        {
            Assert.That(lockedConn, Is.EqualTo(adminConn));
            Assert.That(migrated, Is.True);
        });
    }

    /// <summary>Verifies internal HA and ConnectServer controllers sanitize <see cref="InvalidOperationException"/> messages and return EN/VI text.</summary>
    [Test]
    public async Task InternalControllers_SanitizeExceptionMessagesAndUseFixedTimeHashAsync()
    {
        const string token = "test-setup-token-12345";
        var previousToken = Environment.GetEnvironmentVariable(HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenVariableName, token);
        try
        {
            var haController = new HNMO.Web.AdminPanel.API.InternalHostLeaseController(new ThrowingLeaseCoordinator());
            haController.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    Connection = { RemoteIpAddress = System.Net.IPAddress.Loopback },
                    Request = { Host = new HostString("127.0.0.1") },
                },
            };
            haController.Request.Headers[HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenHeaderName] = token;

            var promoteResult = await haController.Promote(CancellationToken.None) as Microsoft.AspNetCore.Mvc.ObjectResult;
            Assert.That(promoteResult, Is.Not.Null);
            var promoteJson = System.Text.Json.JsonSerializer.Serialize(promoteResult!.Value);
            using var promoteDoc = System.Text.Json.JsonDocument.Parse(promoteJson);
            Assert.Multiple(() =>
            {
                Assert.That(promoteResult.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
                Assert.That(promoteJson, Does.Not.Contain("SECRET_INTERNAL_DETAIL"));
                Assert.That(promoteDoc.RootElement.GetProperty("reason").GetString(), Is.EqualTo("ha_operation_failed"));
                Assert.That(promoteDoc.RootElement.GetProperty("error").GetString(), Does.Contain("Thao tác HA thất bại"));
            });

            // Different-length token must be rejected with 401.
            haController.Request.Headers[HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenHeaderName] = "short";
            var unauth = await haController.Status(CancellationToken.None) as Microsoft.AspNetCore.Mvc.StatusCodeResult;
            Assert.That(unauth?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

            var csController = new HNMO.Web.AdminPanel.API.InternalConnectServerController(new ThrowingConnectServerRegistry());
            csController.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    Connection = { RemoteIpAddress = System.Net.IPAddress.Loopback },
                    Request = { Host = new HostString("127.0.0.1") },
                },
            };
            csController.Request.Headers[HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenHeaderName] = token;

            var regResult = csController.Register(new ConnectServerRegisterRequest(1, "GS1", 0, 100, "127.0.0.1", 55901)) as Microsoft.AspNetCore.Mvc.ObjectResult;
            Assert.That(regResult, Is.Not.Null);
            var regJson = System.Text.Json.JsonSerializer.Serialize(regResult!.Value);
            Assert.Multiple(() =>
            {
                Assert.That(regResult.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
                Assert.That(regJson, Does.Not.Contain("SECRET_CS_DETAIL"));
                Assert.That(regJson, Does.Contain("connect_server_registration_failed"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(HNMO.Web.AdminPanel.Auth.HostSetupEndpoints.TokenVariableName, previousToken);
        }
    }

    /// <summary>Verifies <see cref="Program.RegisterHostedServerContainers"/> forwards <see cref="ChatServerContainer"/> via singleton factory and honors cancellation.</summary>
    [Test]
    public void RegisterHostedServerContainers_ForwardsChatServerContainerSingletonAndHonorsCancel()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Program.RegisterHostedServerContainers(services, HnmoHostMode.AllInOne, sharedHostUrl: null);
        var hostedDescriptors = services
            .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(hostedDescriptors, Has.Count.EqualTo(3));
            // None of the container hosted services should use raw ImplementationType (which creates a duplicate instance separate from the DI singleton).
            Assert.That(hostedDescriptors.All(d => d.ImplementationType is null && d.ImplementationFactory is not null), Is.True);
        });

        // In Realm + HNMO_SHARED_HOST_URL mode, ConnectServerContainer is omitted (only Chat + Game hosted services).
        var realmServices = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Program.RegisterHostedServerContainers(realmServices, HnmoHostMode.Realm, sharedHostUrl: "http://127.0.0.1:8095");
        Assert.That(realmServices.Count(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)), Is.EqualTo(2));

        // StartHostLeaseListenersAsync should honor an already-canceled token immediately.
        var emptyProvider = new Microsoft.Extensions.DependencyInjection.ServiceCollection().BuildServiceProvider();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.DoesNotThrowAsync(() => Program.StartHostLeaseListenersAsync(emptyProvider, HnmoHostMode.AllInOne, sharedHostUrl: null, cts.Token));
    }

    private sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => startUtc;

        public override long GetTimestamp() => this._ticks;

        public void AdvanceMonotonic(TimeSpan delta) => this._ticks += delta.Ticks;
    }

    private sealed class SpyReleaseHostLeaseStore(IHostLeaseStore inner, Action<string, string, long>? onRelease, bool? forceReleaseReturn = null) : IHostLeaseStore
    {
        public Task<HostLeaseRecord?> GetAsync(string roleKey, CancellationToken cancellationToken = default) => inner.GetAsync(roleKey, cancellationToken);

        public Task<HostLeaseDecision> TryAcquireAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => inner.TryAcquireAsync(roleKey, nodeId, ttl, nowUtc, cancellationToken);

        public Task<HostLeaseDecision> TryRenewAsync(string roleKey, string nodeId, long expectedEpoch, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => inner.TryRenewAsync(roleKey, nodeId, expectedEpoch, ttl, nowUtc, cancellationToken);

        public Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => inner.TryPromoteAsync(roleKey, nodeId, ttl, nowUtc, cancellationToken);

        public Task<bool> BeginDrainAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default) => inner.BeginDrainAsync(roleKey, nodeId, expectedEpoch, cancellationToken);

        public async Task<bool> ReleaseAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default)
        {
            onRelease?.Invoke(roleKey, nodeId, expectedEpoch);
            if (forceReleaseReturn is { } forced)
            {
                return forced;
            }

            return await inner.ReleaseAsync(roleKey, nodeId, expectedEpoch, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class FlakyRenewHostLeaseStore(IHostLeaseStore inner, Func<bool> shouldFailRenew) : IHostLeaseStore
    {
        public Task<HostLeaseRecord?> GetAsync(string roleKey, CancellationToken cancellationToken = default) => inner.GetAsync(roleKey, cancellationToken);

        public Task<HostLeaseDecision> TryAcquireAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => inner.TryAcquireAsync(roleKey, nodeId, ttl, nowUtc, cancellationToken);

        public Task<HostLeaseDecision> TryRenewAsync(string roleKey, string nodeId, long expectedEpoch, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
            => shouldFailRenew()
                ? Task.FromException<HostLeaseDecision>(new InvalidOperationException("transient DB outage"))
                : inner.TryRenewAsync(roleKey, nodeId, expectedEpoch, ttl, nowUtc, cancellationToken);

        public Task<HostLeaseDecision> TryPromoteAsync(string roleKey, string nodeId, TimeSpan ttl, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => inner.TryPromoteAsync(roleKey, nodeId, ttl, nowUtc, cancellationToken);

        public Task<bool> BeginDrainAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default) => inner.BeginDrainAsync(roleKey, nodeId, expectedEpoch, cancellationToken);

        public Task<bool> ReleaseAsync(string roleKey, string nodeId, long expectedEpoch, CancellationToken cancellationToken = default) => inner.ReleaseAsync(roleKey, nodeId, expectedEpoch, cancellationToken);
    }

    private sealed class ThrowingLeaseCoordinator : IHostLeaseCoordinator
    {
        public Task<HostLeaseStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new HostLeaseStatusSnapshot("node-a", HnmoNodeRole.Standby, false, null, null, "standby"));

        public Task<HostLeaseActionResult> PromoteAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("SECRET_INTERNAL_DETAIL");

        public Task<HostLeaseActionResult> DemoteAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("SECRET_INTERNAL_DETAIL");
    }

    private sealed class ThrowingConnectServerRegistry : IRemoteConnectServerRegistry
    {
        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
            => throw new InvalidOperationException("SECRET_CS_DETAIL");

        public bool Heartbeat(ConnectServerHeartbeatRequest request) => false;

        public bool Unregister(ConnectServerUnregisterRequest request) => false;
    }
}
