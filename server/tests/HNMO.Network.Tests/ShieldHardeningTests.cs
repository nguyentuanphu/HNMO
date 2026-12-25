// <copyright file="ShieldHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Regression tests for PreAuthIpGate bounded eviction, IPv6 /64 prefix aggregation,
/// finite listener backlogs, and bounded pending handshake concurrency.
/// </summary>
[TestFixture]
public class ShieldHardeningTests
{
    /// <summary>
    /// Verifies that <see cref="PreAuthIpGate"/> keeps <c>_entries</c> strictly within
    /// <see cref="PreAuthGateOptions.MaxTrackedEntries"/> even when all existing entries have active connections.
    /// </summary>
    [Test]
    public void PreAuthIpGate_ActiveConnections_NeverExceedMaxTrackedEntries()
    {
        long nowMs = 10_000;
        const int cap = 4;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 2,
            burstPerIp: 10,
            replenishPerSecond: 1.0,
            maxTrackedEntries: cap,
            exemptLoopback: true,
            nowMilliseconds: () => nowMs);

        var leases = new List<IDisposable>();
        try
        {
            for (var i = 1; i <= 20; i++)
            {
                nowMs += 10;
                var ep = new IPEndPoint(IPAddress.Parse($"198.51.100.{i}"), 1000 + i);
                Assert.That(gate.TryAcquire(ep, out var lease), Is.True);
                Assert.That(lease, Is.Not.Null);
                leases.Add(lease!);

                var entries = (IDictionary)typeof(PreAuthIpGate)
                    .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(gate)!;
                Assert.That(entries.Count, Is.LessThanOrEqualTo(cap), $"Entry count exceeded cap {cap} at IP #{i}.");
            }

            // Most recent IP must still be tracked and enforce concurrency caps.
            var lastEp = new IPEndPoint(IPAddress.Parse("198.51.100.20"), 2000);
            Assert.That(gate.TryAcquire(lastEp, out var secondLease), Is.True);
            if (secondLease is not null)
            {
                leases.Add(secondLease);
            }

            Assert.That(gate.TryAcquire(lastEp, out _), Is.False, "Recent active IP must retain concurrency tracking after eviction.");
        }
        finally
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="PreAuthIpGate"/> keeps <c>_entries</c> strictly within
    /// <see cref="PreAuthGateOptions.MaxTrackedEntries"/> even when all existing entries hold active bans.
    /// </summary>
    [Test]
    public void PreAuthIpGate_BannedEntries_NeverExceedMaxTrackedEntries()
    {
        long nowMs = 10_000;
        const int cap = 4;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 4,
            malformedStrikeThreshold: 1,
            malformedIpStrikeThreshold: 1,
            banDuration: TimeSpan.FromMinutes(10),
            maxTrackedEntries: cap,
            nowMilliseconds: () => nowMs);

        for (var i = 1; i <= 20; i++)
        {
            nowMs += 10;
            var ep = new IPEndPoint(IPAddress.Parse($"203.0.113.{i}"), 4000 + i);
            Assert.That(gate.RecordMalformedPacket(new object(), ep), Is.True);

            var entries = (IDictionary)typeof(PreAuthIpGate)
                .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(gate)!;
            Assert.That(entries.Count, Is.LessThanOrEqualTo(cap), $"Entry count exceeded cap {cap} on ban #{i}.");
        }
    }

    /// <summary>
    /// Verifies that under <see cref="PreAuthGateOptions.MaxTrackedEntries"/> map pressure,
    /// <see cref="PreAuthIpGate"/> evicts non-banned entries before evicting active banned entries.
    /// </summary>
    [Test]
    public void PreAuthIpGate_MapPressure_EvictsNonBannedEntriesBeforeBannedEntries()
    {
        long nowMs = 10_000;
        const int cap = 4;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 4,
            malformedStrikeThreshold: 1,
            malformedIpStrikeThreshold: 1,
            banDuration: TimeSpan.FromMinutes(10),
            maxTrackedEntries: cap,
            nowMilliseconds: () => nowMs);

        var bannedEp = new IPEndPoint(IPAddress.Parse("203.0.113.1"), 4001);
        Assert.That(gate.RecordMalformedPacket(new object(), bannedEp), Is.True);

        var leases = new List<IDisposable>();
        try
        {
            for (var i = 1; i <= cap; i++)
            {
                nowMs += 10;
                var ep = new IPEndPoint(IPAddress.Parse($"198.51.100.{i}"), 5000 + i);
                Assert.That(gate.TryAcquire(ep, out var lease), Is.True);
                if (lease is not null)
                {
                    leases.Add(lease);
                }
            }

            var entries = (IDictionary)typeof(PreAuthIpGate)
                .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(gate)!;
            Assert.That(entries.Count, Is.EqualTo(cap));
            Assert.That(entries.Contains("203.0.113.1"), Is.True, "Active banned entry must not be evicted before non-banned entries.");
            Assert.That(entries.Contains("198.51.100.1"), Is.False, "Oldest non-banned entry should be evicted first under map pressure.");
            Assert.That(gate.TryAcquire(bannedEp, out _), Is.False, "Banned IP must remain blocked after non-banned eviction.");
        }
        finally
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="PreAuthIpGate"/> keeps <c>_endpointTrackers</c> strictly within
    /// <see cref="PreAuthGateOptions.MaxTrackedEntries"/> even when all endpoint entries are blocked.
    /// </summary>
    [Test]
    public void PreAuthIpGate_EndpointTrackers_NeverExceedMaxTrackedEntries()
    {
        long nowMs = 10_000;
        const int cap = 4;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 4,
            malformedStrikeThreshold: 1,
            malformedIpStrikeThreshold: 100,
            strikeWindow: TimeSpan.FromMinutes(5),
            maxTrackedEntries: cap,
            nowMilliseconds: () => nowMs);

        for (var i = 1; i <= 20; i++)
        {
            nowMs += 10;
            var ep = new IPEndPoint(IPAddress.Parse($"192.0.2.{i}"), 5000 + i);
            Assert.That(gate.RecordMalformedPacket(ep, ep), Is.True);

            var endpointTrackers = (IDictionary)typeof(PreAuthIpGate)
                .GetField("_endpointTrackers", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(gate)!;
            Assert.That(endpointTrackers.Count, Is.LessThanOrEqualTo(cap), $"Endpoint tracker count exceeded cap {cap} at #{i}.");
        }
    }

    /// <summary>
    /// Verifies that IPv6 addresses sharing the same <c>/64</c> prefix share concurrency, burst,
    /// and strike/ban limits while leaving <see cref="PreAuthIpGate.NormalizeIp"/> and exemptions intact.
    /// </summary>
    [Test]
    public void PreAuthIpGate_Ipv6Slash64PrefixAggregation_LimitsRotationAcrossSameSubnet()
    {
        long nowMs = 1_000;
        var gate = new PreAuthIpGate(
            maxConcurrentPerIp: 2,
            burstPerIp: 4,
            replenishPerSecond: 1.0,
            malformedStrikeThreshold: 5,
            malformedIpStrikeThreshold: 3,
            strikeWindow: TimeSpan.FromMinutes(1),
            banDuration: TimeSpan.FromMinutes(5),
            exemptLoopback: true,
            exemptIps: ["2001:db8:feed::42"],
            nowMilliseconds: () => nowMs);

        var ep1 = new IPEndPoint(IPAddress.Parse("2001:db8:1234:5678::1"), 10001);
        var ep2 = new IPEndPoint(IPAddress.Parse("2001:db8:1234:5678::2"), 10002);
        var ep3 = new IPEndPoint(IPAddress.Parse("2001:db8:1234:5678::abcd"), 10003);
        var otherSubnet = new IPEndPoint(IPAddress.Parse("2001:db8:1234:5679::1"), 10004);

        Assert.That(PreAuthIpGate.NormalizeIp(ep1), Is.EqualTo("2001:db8:1234:5678::1"));

        Assert.That(gate.TryAcquire(ep1, out var lease1), Is.True);
        Assert.That(gate.TryAcquire(ep2, out var lease2), Is.True);
        try
        {
            Assert.That(gate.TryAcquire(ep3, out _), Is.False, "3rd host in same IPv6 /64 must share concurrent cap 2.");
            Assert.That(gate.TryAcquire(otherSubnet, out var otherLease), Is.True, "Different /64 subnet must stay unaffected.");
            otherLease?.Dispose();
        }
        finally
        {
            lease1?.Dispose();
            lease2?.Dispose();
        }

        // Rotating interface IDs within a /64 must still aggregate malformed strikes and ban the /64.
        var badSubnet1 = new IPEndPoint(IPAddress.Parse("2001:db8:abcd:0001::1"), 20001);
        var badSubnet2 = new IPEndPoint(IPAddress.Parse("2001:db8:abcd:0001::2"), 20002);
        var badSubnet3 = new IPEndPoint(IPAddress.Parse("2001:db8:abcd:0001::3"), 20003);
        var badSubnetUnseen = new IPEndPoint(IPAddress.Parse("2001:db8:abcd:0001::9999"), 20004);

        Assert.That(gate.RecordMalformedPacket(new object(), badSubnet1), Is.False);
        Assert.That(gate.RecordMalformedPacket(new object(), badSubnet2), Is.False);
        Assert.That(gate.RecordMalformedPacket(new object(), badSubnet3), Is.True);
        Assert.That(gate.IsIpBlocked(badSubnetUnseen), Is.True);
        Assert.That(gate.IsIpBlocked(otherSubnet), Is.False);

        // Exempt loopback ::1 and explicit /128 IPv6 entry remain exempt.
        Assert.That(gate.IsExempt(new IPEndPoint(IPAddress.IPv6Loopback, 3000)), Is.True);
        Assert.That(gate.IsExempt(new IPEndPoint(IPAddress.Parse("2001:db8:feed::42"), 3000)), Is.True);
        Assert.That(gate.IsExempt(new IPEndPoint(IPAddress.Parse("2001:db8:feed::43"), 3000)), Is.False);
    }

    /// <summary>
    /// Verifies that <see cref="Listener.Start"/> and <see cref="BridgeListenerHost"/> default to a finite backlog
    /// instead of <see cref="int.MaxValue"/> and that <see cref="Listener"/> bounds pending handshakes.
    /// </summary>
    [Test]
    public void Listener_AndBridgeListenerHost_UseFiniteDefaultBacklogAndBoundPendingHandshakes()
    {
        var listenerBacklogParam = typeof(Listener).GetMethod(nameof(Listener.Start))!.GetParameters()[0];
        Assert.That((int)listenerBacklogParam.DefaultValue!, Is.InRange(1, 4096), "Listener.Start must use a finite default backlog.");

        var bridgeCtorBacklogParam = typeof(BridgeListenerHost)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Single(p => p.Name == "backlog");
        Assert.That((int)bridgeCtorBacklogParam.DefaultValue!, Is.InRange(1, 4096), "BridgeListenerHost must use a finite default backlog.");

        var semaphoreField = typeof(Listener)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .FirstOrDefault(f => f.FieldType == typeof(SemaphoreSlim));
        Assert.That(semaphoreField, Is.Not.Null, "Listener must hold a SemaphoreSlim bounding pending handshakes.");
    }

    /// <summary>
    /// Verifies that <see cref="Listener"/> enforces the pending handshake concurrency cap under saturation
    /// and resumes admitting connections once active handshakes complete.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Listener_PendingHandshakeCap_DropsExcessAndRecoversAfterReleaseAsync()
    {
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance, bridge: false, idleTimeout: null, maxPendingHandshakes: 2);
        var enteredCount = 0;
        var twoEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandshakes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        listener.ClientAccepting += async _ =>
        {
            if (Interlocked.Increment(ref enteredCount) == 2)
            {
                twoEntered.TrySetResult();
            }

            await releaseHandshakes.Task.ConfigureAwait(false);
        };

        listener.Start(Listener.DefaultBacklog);
        var clients = new List<TcpClient>();
        try
        {
            var port = listener.BoundPort;
            for (var i = 0; i < 2; i++)
            {
                var c = new TcpClient(AddressFamily.InterNetwork);
                await c.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                clients.Add(c);
            }

            await twoEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            // While 2 handshakes are held at capacity=2, additional connections must be dropped without entering ClientAccepting.
            var overflow = new TcpClient(AddressFamily.InterNetwork);
            clients.Add(overflow);
            await overflow.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var probeBuffer = new byte[16];
            var closed = false;
            try
            {
                var read = await overflow.GetStream().ReadAsync(probeBuffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                closed = read == 0;
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                closed = true;
            }

            Assert.That(closed, Is.True, "Excess pending handshake must be closed immediately while cap is saturated.");
            Assert.That(Volatile.Read(ref enteredCount), Is.EqualTo(2));

            // Release in-flight handshakes and verify a subsequent connection enters ClientAccepting cleanly.
            releaseHandshakes.TrySetResult();
            await Task.Delay(100).ConfigureAwait(false);

            var recovered = new TcpClient(AddressFamily.InterNetwork);
            clients.Add(recovered);
            await recovered.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (Volatile.Read(ref enteredCount) < 3 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            Assert.That(Volatile.Read(ref enteredCount), Is.GreaterThanOrEqualTo(3), "Listener must recover handshake permits after previous handshakes finish.");
        }
        finally
        {
            releaseHandshakes.TrySetResult();
            foreach (var c in clients)
            {
                c.Dispose();
            }

            listener.Stop();
        }
    }
}
