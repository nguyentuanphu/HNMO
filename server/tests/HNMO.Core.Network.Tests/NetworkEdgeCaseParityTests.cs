// <copyright file="NetworkEdgeCaseParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Net;
using System.Threading;
using HNMO.Network;

/// <summary>Deterministic edge-case tests for <see cref="PreAuthGateOptions"/>, <see cref="PreAuthIpGate"/>, <see cref="ProxyHeader"/>, and <see cref="CapturedPacketReader"/>.</summary>
[TestFixture]
public sealed class NetworkEdgeCaseParityTests
{
    [Test]
    public void PreAuthEnvOverridesIgnoreZeroNegativeNonFiniteAndGarbageValues()
    {
        var baseOptions = new PreAuthGateOptions
        {
            MaxConcurrentPerIp = 7,
            BurstPerIp = 11,
            ReplenishPerSecond = 2.5,
            MalformedStrikeThreshold = 4,
            MalformedIpStrikeThreshold = 13,
            BanDuration = TimeSpan.FromSeconds(45),
            ConnectionRateBurst = 19,
            ConnectionRateReplenishPerSecond = 8.5,
            AuthenticatedConnectionRateBurst = 90,
            AuthenticatedConnectionRateReplenishPerSecond = 33.5,
            ExemptLoopback = false,
        };

        var invalidEnv = new Dictionary<string, string?>
        {
            [PreAuthGateOptions.EnvMaxConcurrentPerIp] = "0",
            [PreAuthGateOptions.EnvBurstPerIp] = "-5",
            [PreAuthGateOptions.EnvReplenishPerSecond] = "NaN",
            [PreAuthGateOptions.EnvMalformedThreshold] = "abc",
            [PreAuthGateOptions.EnvMalformedIpThreshold] = "0",
            [PreAuthGateOptions.EnvBanSeconds] = "Infinity",
            [PreAuthGateOptions.EnvConnectionBurst] = "-1",
            [PreAuthGateOptions.EnvConnectionReplenishPerSecond] = "0",
            [PreAuthGateOptions.EnvAuthConnectionBurst] = " ",
            [PreAuthGateOptions.EnvAuthConnectionReplenishPerSecond] = "-2.5",
        };

        var saved = invalidEnv.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (k, v) in invalidEnv)
            {
                Environment.SetEnvironmentVariable(k, v);
            }

            var actual = PreAuthGateOptions.ApplyEnvironmentOverrides(baseOptions);
            Assert.That(actual.MaxConcurrentPerIp, Is.EqualTo(7));
            Assert.That(actual.BurstPerIp, Is.EqualTo(11));
            Assert.That(actual.ReplenishPerSecond, Is.EqualTo(2.5));
            Assert.That(actual.MalformedStrikeThreshold, Is.EqualTo(4));
            Assert.That(actual.MalformedIpStrikeThreshold, Is.EqualTo(13));
            Assert.That(actual.BanDuration, Is.EqualTo(TimeSpan.FromSeconds(45)));
            Assert.That(actual.ConnectionRateBurst, Is.EqualTo(19));
            Assert.That(actual.ConnectionRateReplenishPerSecond, Is.EqualTo(8.5));
            Assert.That(actual.AuthenticatedConnectionRateBurst, Is.EqualTo(90));
            Assert.That(actual.AuthenticatedConnectionRateReplenishPerSecond, Is.EqualTo(33.5));
            Assert.That(actual.ExemptLoopback, Is.False);
        }
        finally
        {
            foreach (var (k, v) in saved)
            {
                Environment.SetEnvironmentVariable(k, v);
            }
        }
    }

    [Test]
    public void PreAuthGateSharesConcurrentSlotBucketBetweenIpv4AndIpv4MappedIpv6()
    {
        var gate = new PreAuthIpGate(new PreAuthGateOptions
        {
            MaxConcurrentPerIp = 1,
            BurstPerIp = 10,
            ReplenishPerSecond = 10,
            ExemptLoopback = true,
        });

        var v4 = new IPEndPoint(IPAddress.Parse("203.0.113.55"), 40001);
        var mappedV6 = new IPEndPoint(IPAddress.Parse("203.0.113.55").MapToIPv6(), 40002);

        Assert.That(gate.TryAcquire(v4, out var lease1), Is.True);
        Assert.That(lease1, Is.Not.Null);
        Assert.That(gate.TryAcquire(mappedV6, out var lease2), Is.False);
        Assert.That(lease2, Is.Null);

        lease1!.Dispose();
        Assert.That(gate.TryAcquire(mappedV6, out var lease3), Is.True);
        Assert.That(lease3, Is.Not.Null);
        lease3!.Dispose();
    }

    [Test]
    public void ProxyHeaderEdgeCasesHandleUntrustedPeersMalformedTokensAndOverflow()
    {
        Assert.That(ProxyHeader.IsTrustedPeer(null), Is.False);
        Assert.That(ProxyHeader.IsTrustedPeer(new DnsEndPoint("localhost", 44405)), Is.False);
        Assert.That(ProxyHeader.IsTrustedPeer(new IPEndPoint(IPAddress.Loopback.MapToIPv6(), 5000)), Is.True);
        Assert.That(ProxyHeader.IsTrustedPeer(new IPEndPoint(IPAddress.IPv6Loopback, 5000)), Is.True);
        Assert.That(ProxyHeader.IsTrustedPeer(new IPEndPoint(IPAddress.Parse("198.51.100.1").MapToIPv6(), 5000)), Is.False);

        Assert.That(ProxyHeader.Parse(null), Is.Null);
        Assert.That(ProxyHeader.Parse(string.Empty), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 0 44405\r\n"), Is.Null);
        Assert.That(ProxyHeader.Parse("PROXY TCP4 203.0.113.7 127.0.0.1 65536 44405\r\n"), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(int.MaxValue, 10), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(55536, 10000), Is.Null);
        Assert.That(ProxyHeader.BridgePortFor(55535, 10000), Is.EqualTo(65535));
    }

    [Test]
    public async Task CapturedPacketReaderHandlesCoalescedFragmentedAndInvalidFrames()
    {
        var packets = new List<byte[]>();
        var allThree = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completedCount = 0;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reader = new CapturedPacketReader(
            frame =>
            {
                packets.Add(frame.ToArray());
                if (packets.Count == 3)
                {
                    allThree.TrySetResult();
                }
            },
            () =>
            {
                Interlocked.Increment(ref completedCount);
                completed.TrySetResult();
            });

        byte[] p1 = [0xC1, 0x04, 0xF1, 0x01];
        byte[] p2 = [0xC2, 0x00, 0x05, 0xF3, 0x02];
        byte[] p3 = [0xC3, 0x04, 0x0E, 0xAA];

        await reader.Write([.. p1, .. p2, .. p3]);
        await allThree.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(packets, Is.EqualTo(new[] { p1, p2, p3 }));

        // Invalid leading byte terminates capture once and subsequent writes are ignored.
        await reader.Write([0x00, 0x04, 0x01, 0x02]);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(Volatile.Read(ref completedCount), Is.EqualTo(1));

        var afterEnd = await reader.Write(p1);
        Assert.That(afterEnd.IsCompleted, Is.True);
        Assert.That(packets, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task CapturedPacketReaderReassemblesByteByByteFragmentedC2Packet()
    {
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new CapturedPacketReader(
            frame => received.TrySetResult(frame.ToArray()),
            () => completed.TrySetResult());

        byte[] expected = [0xC2, 0x00, 0x06, 0xD2, 0x01, 0x7F];
        for (var i = 0; i < expected.Length; i++)
        {
            await reader.Write(expected.AsSpan(i, 1));
        }

        var actual = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(actual, Is.EqualTo(expected));
        await reader.CompleteAsync();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
