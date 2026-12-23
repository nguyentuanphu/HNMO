// <copyright file="VectorPreAuthAndAddressingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Net;
using System.Net.Http;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

[TestFixture]
public sealed class VectorPreAuthAndAddressingTests
{
    [Test]
    public void PreAuthVectorsAndAllTwelveEnvVarsPass()
    {
        using var doc = VectorLoader.Load("preauth-and-ip-resolvers.json");
        var root = doc.RootElement;
        var defs = root.GetProperty("preauth_defaults");
        var opts = new PreAuthGateOptions();

        Assert.That(opts.MaxConcurrentPerIp, Is.EqualTo(defs.GetProperty("max_concurrent_per_ip").GetInt32()));
        Assert.That(opts.BurstPerIp, Is.EqualTo(defs.GetProperty("burst_per_ip").GetInt32()));
        Assert.That(opts.ReplenishPerSecond, Is.EqualTo(defs.GetProperty("replenish_per_second").GetDouble()));
        Assert.That(opts.MalformedStrikeThreshold, Is.EqualTo(defs.GetProperty("malformed_strike_threshold").GetInt32()));
        Assert.That(opts.MalformedIpStrikeThreshold, Is.EqualTo(defs.GetProperty("malformed_ip_strike_threshold").GetInt32()));
        Assert.That(opts.StrikeWindow, Is.EqualTo(TimeSpan.FromSeconds(defs.GetProperty("strike_window_seconds").GetInt32())));
        Assert.That(opts.BanDuration, Is.EqualTo(TimeSpan.FromSeconds(defs.GetProperty("ban_duration_seconds").GetInt32())));
        Assert.That(opts.ConnectionRateBurst, Is.EqualTo(defs.GetProperty("connection_rate_burst").GetInt32()));
        Assert.That(opts.ConnectionRateReplenishPerSecond, Is.EqualTo(defs.GetProperty("connection_rate_replenish_per_second").GetDouble()));
        Assert.That(opts.AuthenticatedConnectionRateBurst, Is.EqualTo(defs.GetProperty("authenticated_connection_rate_burst").GetInt32()));
        Assert.That(opts.AuthenticatedConnectionRateReplenishPerSecond, Is.EqualTo(defs.GetProperty("authenticated_connection_rate_replenish_per_second").GetDouble()));
        Assert.That(opts.ExemptLoopback, Is.EqualTo(defs.GetProperty("exempt_loopback").GetBoolean()));
        Assert.That(opts.MaxTrackedEntries, Is.EqualTo(defs.GetProperty("max_tracked_entries").GetInt32()));
        Assert.That(opts.IdleEntryExpiry, Is.EqualTo(TimeSpan.FromSeconds(defs.GetProperty("idle_entry_expiry_seconds").GetInt32())));

        // IPv4-mapped IPv6 and IPv6 /64 normalization.
        Assert.That(PreAuthIpGate.NormalizeIp(IPAddress.Parse("::ffff:198.51.100.7")), Is.EqualTo("198.51.100.7"));
        Assert.That(
            PreAuthIpGate.NormalizeIp(IPAddress.Parse("2001:db8:abcd:0001::1")),
            Is.EqualTo("2001:db8:abcd:1::/64"));
        Assert.That(
            PreAuthIpGate.NormalizeIp(IPAddress.Parse("2001:db8:abcd:0001:ffff:ffff:ffff:ffff")),
            Is.EqualTo("2001:db8:abcd:1::/64"));

        // Loopback exemption & null endpoint handling.
        var gate = new PreAuthIpGate();
        foreach (var loop in new[] { "127.0.0.1", "::1", "::ffff:127.0.0.1" })
        {
            var ep = new IPEndPoint(IPAddress.Parse(loop), 5000);
            Assert.That(gate.IsExempt(ep), Is.True);
            Assert.That(gate.TryAcquire(ep, out var lease), Is.True);
            Assert.That(lease, Is.Null);
        }

        Assert.That(gate.TryAcquire(null, out var nullLease), Is.True);
        Assert.That(nullLease, Is.Null);
        Assert.That(gate.IsExempt((EndPoint?)null), Is.False);
        Assert.That(gate.TryConsumeConnectionRate((EndPoint?)null), Is.True);

        // Strict '>' strike window: at 61000ms same window; at 61001ms resets.
        var clock = new ManualTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000));
        var strikeGate = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 2, MalformedIpStrikeThreshold = 10 }, clock);
        var clientEp = new IPEndPoint(IPAddress.Parse("198.51.100.20"), 40001);
        strikeGate.RecordMalformedPacket(clientEp);
        clock.Advance(TimeSpan.FromMilliseconds(60000)); // now = 61000ms (exact boundary)
        strikeGate.RecordMalformedPacket(clientEp);
        Assert.That(strikeGate.IsConnectionBlocked(clientEp), Is.True, "Exact 60000ms stays in same strike window.");

        var clock2 = new ManualTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000));
        var strikeGate2 = new PreAuthIpGate(new PreAuthGateOptions { MalformedStrikeThreshold = 2, MalformedIpStrikeThreshold = 10 }, clock2);
        strikeGate2.RecordMalformedPacket(clientEp);
        clock2.Advance(TimeSpan.FromMilliseconds(60001)); // now = 61001ms (> window)
        strikeGate2.RecordMalformedPacket(clientEp);
        Assert.That(strikeGate2.IsConnectionBlocked(clientEp), Is.False, "60001ms resets strike count to 1.");

        // NAT isolation: 5 strikes block conn A without blocking conn B or banning IP; 25 strikes ban IP and disconnect live socket.
        var natClock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var natGate = new PreAuthIpGate(new PreAuthGateOptions(), natClock);
        var ip = IPAddress.Parse("198.51.100.33");
        using var connA = new Connection(new DuplexPipe(), null, null, NullLogger<Connection>.Instance, new IPEndPoint(ip, 50001));
        using var connB = new Connection(new DuplexPipe(), null, null, NullLogger<Connection>.Instance, new IPEndPoint(ip, 50002));
        natGate.TrackConnection(connA);
        natGate.TrackConnection(connB);

        for (var i = 0; i < 5; i++)
        {
            natGate.RecordMalformedPacket(connA);
        }

        Assert.That(natGate.IsConnectionBlocked(connA), Is.True);
        Assert.That(natGate.IsConnectionBlocked(connB), Is.False);
        Assert.That(natGate.IsIpBlocked(ip), Is.False);

        for (var i = 0; i < 20; i++)
        {
            natGate.RecordMalformedPacket(connB);
        }

        Assert.That(natGate.IsIpBlocked(ip), Is.True);
        SpinWait.SpinUntil(() => !connA.Connected && !connB.Connected, TimeSpan.FromSeconds(2));
        Assert.That(connA.Connected, Is.False);
        Assert.That(connB.Connected, Is.False);

        // IPv6 /64 shared bucket ban.
        var v6Gate = new PreAuthIpGate(new PreAuthGateOptions { MalformedIpStrikeThreshold = 1 });
        v6Gate.RecordMalformedPacket(new IPEndPoint(IPAddress.Parse("2001:db8:1:2::10"), 1234));
        Assert.That(v6Gate.IsIpBlocked(IPAddress.Parse("2001:db8:1:2:ffff::99")), Is.True);

        // Map eviction cap (50,000 -> prunes to 45,000).
        var evictClock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var evictGate = new PreAuthIpGate(new PreAuthGateOptions { MaxTrackedEntries = 100, IdleEntryExpiry = TimeSpan.FromSeconds(60) }, evictClock);
        for (var i = 0; i < 100; i++)
        {
            var addr = new IPEndPoint(IPAddress.Parse($"198.51.100.{i + 1}"), 1000);
            Assert.That(evictGate.TryAcquire(addr, out var l), Is.True);
            l?.Dispose();
        }

        Assert.That(evictGate.TrackedIpCount, Is.EqualTo(100));
        Assert.That(evictGate.TryAcquire(new IPEndPoint(IPAddress.Parse("203.0.113.1"), 1000), out var newLease), Is.True);
        newLease?.Dispose();
        Assert.That(evictGate.TrackedIpCount, Is.EqualTo(91)); // evicted 10% (to 90) + inserted 1

        // All 12 env vars round-trip.
        var envValues = new Dictionary<string, string?>
        {
            [PreAuthGateOptions.EnvMaxConcurrentPerIp] = "12",
            [PreAuthGateOptions.EnvBurstPerIp] = "34",
            [PreAuthGateOptions.EnvReplenishPerSecond] = "5.5",
            [PreAuthGateOptions.EnvMalformedThreshold] = "3",
            [PreAuthGateOptions.EnvMalformedIpThreshold] = "15",
            [PreAuthGateOptions.EnvBanSeconds] = "90",
            [PreAuthGateOptions.EnvConnectionBurst] = "40",
            [PreAuthGateOptions.EnvConnectionReplenishPerSecond] = "20.5",
            [PreAuthGateOptions.EnvAuthConnectionBurst] = "250",
            [PreAuthGateOptions.EnvAuthConnectionReplenishPerSecond] = "125.5",
            [PreAuthGateOptions.EnvExemptLoopback] = "no",
            [PreAuthGateOptions.EnvExemptIps] = "203.0.113.0/24; ::ffff:198.51.100.0/120",
        };
        var saved = envValues.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (k, v) in envValues)
            {
                Environment.SetEnvironmentVariable(k, v);
            }

            var overridden = PreAuthGateOptions.FromEnvironment();
            Assert.That(overridden.MaxConcurrentPerIp, Is.EqualTo(12));
            Assert.That(overridden.BurstPerIp, Is.EqualTo(34));
            Assert.That(overridden.ReplenishPerSecond, Is.EqualTo(5.5));
            Assert.That(overridden.MalformedStrikeThreshold, Is.EqualTo(3));
            Assert.That(overridden.MalformedIpStrikeThreshold, Is.EqualTo(15));
            Assert.That(overridden.BanDuration, Is.EqualTo(TimeSpan.FromSeconds(90)));
            Assert.That(overridden.ConnectionRateBurst, Is.EqualTo(40));
            Assert.That(overridden.ConnectionRateReplenishPerSecond, Is.EqualTo(20.5));
            Assert.That(overridden.AuthenticatedConnectionRateBurst, Is.EqualTo(250));
            Assert.That(overridden.AuthenticatedConnectionRateReplenishPerSecond, Is.EqualTo(125.5));
            Assert.That(overridden.ExemptLoopback, Is.False);
            Assert.That(overridden.ExemptIps, Has.Count.EqualTo(2));

            var exemptGate = new PreAuthIpGate(overridden);
            Assert.That(exemptGate.IsExempt(IPAddress.Loopback), Is.False);
            Assert.That(exemptGate.IsExempt(IPAddress.Parse("203.0.113.99")), Is.True);
            Assert.That(exemptGate.IsExempt(IPAddress.Parse("198.51.100.42")), Is.True);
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
    public async Task AddressingPolicyPublicIpRefresherAndClientVersionQuirkPass()
    {
        using var doc = VectorLoader.Load("preauth-and-ip-resolvers.json");
        var root = doc.RootElement;

        foreach (var vec in root.GetProperty("public_ip_strict_ipv4_cases").EnumerateArray())
        {
            var body = vec.GetProperty("body").GetString()!;
            var accepted = vec.GetProperty("accepted").GetBoolean();
            var actual = PublicIpResolver.TryParseStrictIPv4(body, out var ip);
            Assert.That(actual, Is.EqualTo(accepted), body);
            if (accepted)
            {
                Assert.That(ip?.ToString(), Is.EqualTo(vec.GetProperty("address").GetString()), body);
            }
        }

        foreach (var vec in root.GetProperty("advertised_address_policy_cases").EnumerateArray())
        {
            var echo = AdvertisedAddressPolicy.SelectEchoAddress(
                vec.GetProperty("registered_on_host").GetBoolean(),
                IPAddress.Parse(vec.GetProperty("registered").GetString()!),
                IPAddress.Parse(vec.GetProperty("client_local").GetString()!),
                IPAddress.Parse(vec.GetProperty("client_remote").GetString()!),
                vec.GetProperty("gateway_mode").GetBoolean(),
                vec.GetProperty("in_container").GetBoolean());
            var expected = vec.GetProperty("echo").ValueKind == JsonValueKind.Null ? null : vec.GetProperty("echo").GetString();
            Assert.That(echo?.ToString(), Is.EqualTo(expected));
        }

        foreach (var vec in root.GetProperty("refresher_parse_interval_cases").EnumerateArray())
        {
            var env = vec.GetProperty("env").ValueKind == JsonValueKind.Null ? null : vec.GetProperty("env").GetString();
            var expectedSec = vec.GetProperty("seconds").ValueKind == JsonValueKind.Null ? (int?)null : vec.GetProperty("seconds").GetInt32();
            var actual = AdvertisedAddressRefresher.ParseInterval(env);
            Assert.That(actual, Is.EqualTo(expectedSec.HasValue ? TimeSpan.FromSeconds(expectedSec.Value) : (TimeSpan?)null), $"env={env}");
        }

        // Q1 ClientVersion strict '>'/'<' quirk.
        var a = new ClientVersion(6, 3, ClientLanguage.English);
        var b = new ClientVersion(6, 3, ClientLanguage.English);
        Assert.That(a.CompareTo(b), Is.EqualTo(0));
        Assert.That(a >= b, Is.False);
        Assert.That(a <= b, Is.False);
        Assert.That(new ClientVersion(6, 3, ClientLanguage.English).CompareTo(new ClientVersion(6, 3, ClientLanguage.Invariant)), Is.EqualTo(1));
        Assert.That(new ClientVersion(6, 3, ClientLanguage.English).CompareTo(new ClientVersion(6, 3, ClientLanguage.Vietnamese)), Is.EqualTo(int.MinValue));

        // PublicIpResolver fallback, caching, and cancellation semantics.
        var calls = 0;
        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            var attempt = Interlocked.Increment(ref calls);
            if (req.RequestUri!.Host == "slow.invalid")
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }

            if (req.RequestUri.Host == "html.invalid")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>10.0.0.1</html>") };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(attempt <= 3 ? "198.51.100.88\n" : "198.51.100.99\n") };
        });
        using var http = new HttpClient(handler);
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var resolver = new PublicIpResolver(
            http,
            ["https://slow.invalid/", "https://html.invalid/", "https://good.invalid/"],
            TimeSpan.FromMilliseconds(50),
            TimeSpan.FromMinutes(5),
            clock);
        Assert.That((await resolver.ResolveIPv4Async()).ToString(), Is.EqualTo("198.51.100.88"));
        Assert.That((await resolver.ResolveIPv4Async()).ToString(), Is.EqualTo("198.51.100.88")); // cached
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.That((await resolver.ResolveIPv4Async()).ToString(), Is.EqualTo("198.51.100.99")); // refreshed

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () => await resolver.ResolveFreshIPv4Async(cts.Token));

        // ConfigurableIpResolver non-blocking fallback & recovery & locked reconfiguration.
        var release = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var configurable = new ConfigurableIpResolver(
            IpResolverType.Public,
            allowRuntimeReconfiguration: false,
            resolverBuilder: (_, _) => new DelegateResolver(() => new ValueTask<IPAddress>(release.Task)))
        {
            InitialLookupWaitBudget = TimeSpan.FromMilliseconds(40),
        };
        var initial = await configurable.ResolveInitialNonBlockingAsync();
        Assert.That(initial, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(configurable.IsUsingFallback, Is.True);
        configurable.Configure(IpResolverType.Loopback); // ignored because locked
        Assert.That(configurable.IsRefreshable, Is.True);

        var changedTcs = new TaskCompletionSource<AdvertisedAddressChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        configurable.AddressChanged += (_, e) => changedTcs.TrySetResult(e);
        release.SetResult(IPAddress.Parse("203.0.113.55"));
        var changed = await changedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.That(changed.OldAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(changed.NewAddress, Is.EqualTo(IPAddress.Parse("203.0.113.55")));

        // AdvertisedAddressRefresher Phase 1 recovers from fallback even when SteadyInterval is disabled.
        var failFirst = true;
        var recoverResolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            resolverBuilder: (_, _) => new DelegateResolver(() =>
            {
                if (failFirst)
                {
                    failFirst = false;
                    return ValueTask.FromException<IPAddress>(new InvalidOperationException("transient"));
                }

                return ValueTask.FromResult(IPAddress.Parse("203.0.113.77"));
            }));
        Assert.That(await recoverResolver.ResolveIPv4Async(), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(recoverResolver.IsUsingFallback, Is.True);
        var recoveredTcs = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        recoverResolver.AddressChanged += (_, e) => recoveredTcs.TrySetResult(e.NewAddress);
        using (var refresher = new AdvertisedAddressRefresher(recoverResolver, TimeSpan.Zero))
        {
            refresher.Start();
            refresher.Start(); // idempotent
            Assert.That(await recoveredTcs.Task.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo(IPAddress.Parse("203.0.113.77")));
        }

        // Factory precedence: CLI arg locks reconfig off.
        var best = IpAddressResolverFactory.DetermineBestFittingResolver(["-resolveIP:loopback"], (IpResolverType.Public, null));
        Assert.That(best, Is.EqualTo((IpResolverType.Loopback, (string?)null, false)));
        Assert.That(IPAddress.Loopback.IsOnSameHost(), Is.True);
        Assert.That(((IPAddress?)null).IsOnSameHost(), Is.False);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class DelegateResolver(Func<ValueTask<IPAddress>> fn) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => fn();
    }
}
