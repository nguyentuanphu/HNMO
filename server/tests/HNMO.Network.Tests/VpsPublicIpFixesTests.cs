// <copyright file="VpsPublicIpFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Regression tests for i251 VPS and public-IP fixes (B1–B4).
/// </summary>
[TestFixture]
public class VpsPublicIpFixesTests
{
    private static readonly IPAddress PublicOne = IPAddress.Parse("198.51.100.42");
    private static readonly IPAddress PublicTwo = IPAddress.Parse("203.0.113.99");

    /// <summary>
    /// B1: Startup resolver seed returns FallbackAddress without blocking even when external lookup hangs.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ResolveImmediateAndQueueRefresh_ReturnsFallbackWithoutBlockingAndUpdatesAsync()
    {
        var gate = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            NullLoggerFactory.Instance,
            true,
            (_, _) => new GateResolver(gate.Task));

        var changed = new TaskCompletionSource<AdvertisedAddressChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        resolver.AddressChanged += (_, e) => changed.TrySetResult(e);

        var immediate = resolver.ResolveImmediateAndQueueRefresh();
        Assert.That(immediate, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(resolver.IsUsingFallback, Is.True);

        gate.SetResult(PublicOne);
        var completed = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(changed.Task));
        Assert.That(changed.Task.Result.OldAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(changed.Task.Result.NewAddress, Is.EqualTo(PublicOne));
        Assert.That(resolver.IsUsingFallback, Is.False);
    }

    /// <summary>
    /// B2: Concurrent calls to ResolveIPv4Async are coalesced so only one upstream lookup runs.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ConfigurableIpResolver_CoalescesConcurrentColdStartLookupsAsync()
    {
        var count = 0;
        var gate = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            NullLoggerFactory.Instance,
            true,
            (_, _) => new DelegateResolver(async () =>
            {
                Interlocked.Increment(ref count);
                return await gate.Task.ConfigureAwait(false);
            }));

        var tasks = Enumerable.Range(0, 4).Select(_ => resolver.ResolveIPv4Async().AsTask()).ToArray();
        await Task.Delay(50).ConfigureAwait(false);
        gate.SetResult(PublicOne);
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(Volatile.Read(ref count), Is.EqualTo(1));
        Assert.That(results, Is.All.EqualTo(PublicOne));
    }

    /// <summary>
    /// B2: PublicIpResolver fails over across ordered providers, validates IPv4 strictly, and honors HNMO_PUBLIC_IP_URLS.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task PublicIpResolver_FailsOverAcrossOrderedProvidersAndValidatesIpv4Async()
    {
        var requested = new List<string>();
        using var handler = new StubHttpHandler(url =>
        {
            requested.Add(url);
            if (url.Contains("ipify", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            if (url.Contains("icanhazip", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("2001:db8::1\n", Encoding.UTF8, "text/plain"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("  203.0.113.99 \r\n", Encoding.UTF8, "text/plain"),
            };
        });

        var resolver = new PublicIpResolver(NullLogger<PublicIpResolver>.Instance, handler);
        var ip = await resolver.ResolveIPv4Async().ConfigureAwait(false);
        Assert.That(ip, Is.EqualTo(PublicTwo));
        Assert.That(requested, Is.EqualTo(PublicIpResolver.DefaultProviderUrls));

        var priorEnv = Environment.GetEnvironmentVariable(PublicIpResolver.ProviderUrlsEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(
                PublicIpResolver.ProviderUrlsEnvironmentVariable,
                "https://custom-one.invalid/ip, ; https://custom-two.invalid/ip");
            var urls = PublicIpResolver.ResolveProviderUrls();
            Assert.That(urls, Is.EqualTo(new[] { "https://custom-one.invalid/ip", "https://custom-two.invalid/ip" }));
        }
        finally
        {
            Environment.SetEnvironmentVariable(PublicIpResolver.ProviderUrlsEnvironmentVariable, priorEnv);
        }
    }

    /// <summary>
    /// Rejects HTML/XML 200 OK error or captive-portal bodies containing IPv4 text and fails over to the next provider.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task PublicIpResolver_RejectsHtmlAndIpv6BodiesContainingIpv4AndFailsOverAsync()
    {
        var htmlAndInvalidPayloads = new[]
        {
            "<html><head><title>Captive Portal</title></head><body>Gateway 10.0.0.1</body></html>",
            "<!DOCTYPE html><p>Upstream 192.168.1.1 error</p>",
            "192.168.1.50<br/>",
            "{\"error\":\"upstream 10.0.0.1 failed\"}",
            "::ffff:198.51.100.42",
            "2001:db8::198.51.100.42",
            "198.51.100.42.5",
            "line1\n198.51.100.42",
        };

        foreach (var badPayload in htmlAndInvalidPayloads)
        {
            Assert.That(PublicIpResolver.TryParseStrictIPv4(badPayload, out _), Is.False, $"Should reject: {badPayload}");
        }

        Assert.That(PublicIpResolver.TryParseStrictIPv4("Current IP Address: 198.51.100.42", out var plainIp), Is.True);
        Assert.That(plainIp, Is.EqualTo(PublicOne));

        var requested = new List<string>();
        using var handler = new StubHttpHandler(url =>
        {
            requested.Add(url);
            if (url.Contains("ipify", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<!DOCTYPE html><html><head><title>Portal</title></head><body>10.20.30.40</body></html>", Encoding.UTF8, "text/html"),
                };
            }

            if (url.Contains("icanhazip", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><body>Proxy error 192.168.0.1</body></html>", Encoding.UTF8, "text/html"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("198.51.100.42\n", Encoding.UTF8, "text/plain"),
            };
        });

        var resolver = new PublicIpResolver(NullLogger<PublicIpResolver>.Instance, handler);
        var resolved = await resolver.ResolveIPv4Async().ConfigureAwait(false);
        Assert.That(resolved, Is.EqualTo(PublicOne));
        Assert.That(requested, Is.EqualTo(PublicIpResolver.DefaultProviderUrls));
    }

    /// <summary>
    /// B3: AdvertisedAddressRefresher uses fast backoff while IsUsingFallback is active even when steady interval is null.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task AdvertisedAddressRefresher_RecoversFallbackEvenWhenSteadyRefreshIsOffAsync()
    {
        var attempts = 0;
        var resolver = new ConfigurableIpResolver(
            IpResolverType.Public,
            null,
            NullLoggerFactory.Instance,
            true,
            (_, _) => new DelegateResolver(() =>
            {
                var n = Interlocked.Increment(ref attempts);
                if (n < 3)
                {
                    return ValueTask.FromException<IPAddress>(new HttpRequestException("transient outage"));
                }

                return ValueTask.FromResult(PublicOne);
            }));

        Assert.That(resolver.ResolveImmediateAndQueueRefresh(), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        var recovered = new TaskCompletionSource<IPAddress>(TaskCreationOptions.RunContinuationsAsynchronously);
        resolver.AddressChanged += (_, e) => recovered.TrySetResult(e.NewAddress);

        using var refresher = new AdvertisedAddressRefresher(
            resolver,
            steadyInterval: null,
            NullLogger.Instance,
            fallbackRetryDelays: [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)],
            delayAsync: (d, ct) => Task.Delay(d, ct));
        refresher.Start();

        var completed = await Task.WhenAny(recovered.Task, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(recovered.Task));
        Assert.That(recovered.Task.Result, Is.EqualTo(PublicOne));
        Assert.That(resolver.IsUsingFallback, Is.False);
    }

    /// <summary>
    /// B4: IpAddressExtensions handles IPv4-mapped IPv6 and cache invalidation cleanly.
    /// </summary>
    [Test]
    public void IpAddressExtensions_SupportsIpv4MappedLoopbackAndCacheInvalidation()
    {
        IpAddressExtensions.InvalidateLocalAddressCache();
        Assert.That(IPAddress.Loopback.IsOnSameHost(), Is.True);
        Assert.That(IPAddress.Parse("::ffff:127.0.0.1").IsOnSameHost(), Is.True);
        Assert.That(((IPAddress?)null).IsOnSameHost(), Is.False);
    }

    private sealed class GateResolver(Task<IPAddress> task) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => new(task);
    }

    private sealed class DelegateResolver(Func<ValueTask<IPAddress>> resolve) : IIpAddressResolver
    {
        public ValueTask<IPAddress> ResolveIPv4Async() => resolve();
    }

    private sealed class StubHttpHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request.RequestUri!.ToString()));
    }
}
