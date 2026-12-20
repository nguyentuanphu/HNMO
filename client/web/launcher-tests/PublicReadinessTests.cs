// <copyright file="PublicReadinessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying public <c>GET /health/ready</c> evaluation across active, standby, draining,
/// DB-unreachable, and unready states without leaking internal metadata.
/// </summary>
[TestFixture]
public sealed class PublicReadinessTests
{
    /// <summary>Verifies readiness matrix matches load balancer routing contract.</summary>
    [Test]
    public void EvaluatePublicReadiness_CoversAllNodeAndDependencyStates()
    {
        var ready = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: true, realmsReady: true);
        var standby = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Standby, databaseReachable: true, realmsReady: true);
        var draining = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Draining, databaseReachable: true, realmsReady: true);
        var dbDown = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: false, realmsReady: true);
        var unready = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: true, realmsReady: false);

        Assert.Multiple(() =>
        {
            Assert.That(ready, Is.EqualTo((StatusCodes.Status200OK, "ready", "active", true)));
            Assert.That(standby, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "standby", "standby", true)));
            Assert.That(draining, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "draining", "draining", true)));
            Assert.That(dbDown, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "unready", "active", false)));
            Assert.That(unready, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "unready", "active", true)));
        });

        var json = JsonSerializer.Serialize(new { status = ready.Status, role = ready.Role, database = ready.Database });
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.That(keys, Is.EqualTo(new[] { "database", "role", "status" }));
    }

    /// <summary>Verifies <see cref="PublicReadinessCache"/> reuses results inside TTL and re-probes once expired.</summary>
    [Test]
    public async Task PublicReadinessCache_CachesWithinTtlAndRefreshesAfterExpiryAsync()
    {
        var cache = new PublicReadinessCache(TimeSpan.FromSeconds(2));
        var calls = 0;
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        Task<(int StatusCode, string Status, string Role, bool Database)> Probe(CancellationToken _)
        {
            calls++;
            return Task.FromResult((StatusCodes.Status200OK, "ready", "active", true));
        }

        var first = await cache.GetOrRefreshAsync(Probe, t0, CancellationToken.None);
        var second = await cache.GetOrRefreshAsync(Probe, t0.AddSeconds(1), CancellationToken.None);
        var third = await cache.GetOrRefreshAsync(Probe, t0.AddSeconds(3), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Status, Is.EqualTo("ready"));
            Assert.That(second.Status, Is.EqualTo("ready"));
            Assert.That(third.Status, Is.EqualTo("ready"));
            Assert.That(calls, Is.EqualTo(2));
        });
    }

    /// <summary>Verifies non-active node roles produce a 409 Conflict start refusal outcome.</summary>
    [Test]
    public void BuildNonActiveRoleOutcome_ReturnsConflictForStandbyAndDraining()
    {
        var standby = GameLauncher.BuildNonActiveRoleOutcome(HnmoNodeRole.Standby);
        var draining = GameLauncher.BuildNonActiveRoleOutcome(HnmoNodeRole.Draining);

        Assert.Multiple(() =>
        {
            Assert.That(standby.Ok, Is.False);
            Assert.That(standby.HttpStatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(standby.MessageKey, Is.EqualTo("nodeNotActive"));
            Assert.That(draining.Ok, Is.False);
            Assert.That(draining.HttpStatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(draining.MessageKey, Is.EqualTo("nodeNotActive"));
        });
    }

    /// <summary>Verifies a canceled caller does not cancel or poison the shared readiness probe for concurrent callers.</summary>
    [Test]
    public async Task PublicReadinessCache_CallerAbortDoesNotPoisonProbeAsync()
    {
        var cache = new PublicReadinessCache(TimeSpan.FromSeconds(5), probeTimeout: TimeSpan.FromSeconds(3));
        var probeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProbe = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probeCanceled = false;
        var probeCalls = 0;
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        async Task<(int StatusCode, string Status, string Role, bool Database)> Probe(CancellationToken ct)
        {
            Interlocked.Increment(ref probeCalls);
            probeStarted.TrySetResult();
            try
            {
                await releaseProbe.Task.WaitAsync(ct);
                return (StatusCodes.Status200OK, "ready", "active", true);
            }
            catch (OperationCanceledException)
            {
                probeCanceled = true;
                throw;
            }
        }

        using var caller1Cts = new CancellationTokenSource();
        var caller1Task = cache.GetOrRefreshAsync(Probe, t0, caller1Cts.Token);
        await probeStarted.Task;
        caller1Cts.Cancel();

        Assert.ThrowsAsync<TaskCanceledException>(async () => await caller1Task);
        Assert.That(probeCanceled, Is.False);

        var caller2Task = cache.GetOrRefreshAsync(Probe, t0.AddMilliseconds(10), CancellationToken.None);
        releaseProbe.SetResult();
        var caller2 = await caller2Task;
        Assert.Multiple(() =>
        {
            Assert.That(caller2, Is.EqualTo((StatusCodes.Status200OK, "ready", "active", true)));
            Assert.That(probeCalls, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies <see cref="LiveNodeRoleCache"/> uses live lease status, fails closed on unreachable/unheld lease, and skips HTTP in local mode.</summary>
    [Test]
    public async Task LiveNodeRoleCache_EvaluatesLiveStatusAndFailsClosedAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(true, 200, """{"role":"active","leaseHeld":true}""", requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Active));
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(true, 200, """{"role":"active","leaseHeld":false}""", requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(true, 200, """{"role":"draining","leaseHeld":false}""", requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Draining));
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(false, 0, string.Empty, requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(true, 503, """{"error":"down"}""", requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(LiveNodeRoleCache.EvaluateLiveStatusResponse(true, 200, "not-json", requireLeaseHeld: true), Is.EqualTo(HnmoNodeRole.Standby));
        });

        var cache = new LiveNodeRoleCache(TimeSpan.FromSeconds(2));
        var fetchCalls = 0;
        var t0 = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var localRole = await cache.ResolveRoleAsync(
            useLiveHaStatus: false,
            staticFallback: () => HnmoNodeRole.Active,
            fetchStatusAsync: _ => { fetchCalls++; return Task.FromResult((true, 200, """{"role":"standby"}""")); },
            t0,
            CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(localRole, Is.EqualTo(HnmoNodeRole.Active));
            Assert.That(fetchCalls, Is.EqualTo(0));
        });

        var liveRole = await cache.ResolveRoleAsync(
            useLiveHaStatus: true,
            staticFallback: () => HnmoNodeRole.Active,
            fetchStatusAsync: _ => { fetchCalls++; return Task.FromResult((true, 200, """{"role":"standby","leaseHeld":false}""")); },
            t0,
            CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(liveRole, Is.EqualTo(HnmoNodeRole.Standby));
            Assert.That(fetchCalls, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies <see cref="ControlEndpoints.SanitizeHaProxyResponse"/> strips unexpected exception fields from upstream responses.</summary>
    [Test]
    public async Task SanitizeHaProxyResponse_StripsRawErrorTextAsync()
    {
        var result = ControlEndpoints.SanitizeHaProxyResponse(
            """{"ok":false,"reason":"ha_operation_failed","error":"SECRET_UPSTREAM_EXCEPTION"}""",
            StatusCodes.Status409Conflict,
            "realm:s6",
            "node-a:realm:s6");

        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddLogging();
        var ctx = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        var json = await new StreamReader(ctx.Response.Body).ReadToEndAsync();

        Assert.Multiple(() =>
        {
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(json, Does.Not.Contain("SECRET_UPSTREAM_EXCEPTION"));
            Assert.That(json, Does.Contain("ha_operation_failed"));
            Assert.That(json, Does.Contain("realm:s6"));
        });
    }
}
