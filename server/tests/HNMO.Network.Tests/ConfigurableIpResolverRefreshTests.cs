// <copyright file="ConfigurableIpResolverRefreshTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Net;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tests for the periodic refresh of <see cref="ConfigurableIpResolver"/> and <see cref="AdvertisedAddressRefresher"/>.
/// </summary>
[TestFixture]
public class ConfigurableIpResolverRefreshTests
{
    private static readonly IPAddress First = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress Second = IPAddress.Parse("203.0.113.20");

    /// <summary>
    /// A changed address is reported once; the same address again raises nothing.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ChangedAddressIsReportedOnceAsync()
    {
        var lookup = new FakeLookup(First);
        var logs = new RecordingLoggerFactory();
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, logs, true, (_, _) => lookup);
        var changes = new List<AdvertisedAddressChangedEventArgs>();
        resolver.AddressChanged += (_, e) => changes.Add(e);

        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(First));
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False, "same address");

        lookup.Answer = Second;
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);

        Assert.That(changes, Has.Count.EqualTo(1));
        Assert.That(changes[0].OldAddress, Is.EqualTo(First));
        Assert.That(changes[0].NewAddress, Is.EqualTo(Second));
        Assert.That(resolver.LastGoodAddress, Is.EqualTo(Second));
        Assert.That(logs.Count(LogLevel.Information, "changed"), Is.EqualTo(1));
    }

    /// <summary>
    /// A failing lookup keeps the last good address, logs one warning for the whole outage, and the next good
    /// lookup is used again.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task FailedLookupKeepsTheLastGoodAddressAndWarnsOnceAsync()
    {
        var lookup = new FakeLookup(First);
        var logs = new RecordingLoggerFactory();
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, logs, true, (_, _) => lookup);
        var changes = 0;
        resolver.AddressChanged += (_, _) => changes++;
        await resolver.ResolveIPv4Async().ConfigureAwait(false);

        lookup.Fail = true;
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        }

        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(First), "the last good one");
        Assert.That(resolver.LastGoodAddress, Is.EqualTo(First));
        Assert.That(logs.Count(LogLevel.Warning), Is.EqualTo(1));
        Assert.That(changes, Is.Zero);

        lookup.Fail = false;
        lookup.Answer = Second;
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
        Assert.That(logs.Count(LogLevel.Information, "looked up again"), Is.EqualTo(1));
        Assert.That(changes, Is.EqualTo(1));

        // A second outage warns once more.
        lookup.Fail = true;
        await resolver.RefreshAsync().ConfigureAwait(false);
        await resolver.RefreshAsync().ConfigureAwait(false);
        Assert.That(logs.Count(LogLevel.Warning), Is.EqualTo(2));
    }

    /// <summary>
    /// The first lookup at start fails: the fallback (this computer's echo address) is advertised instead of an
    /// exception, so the servers still start. Later callers get it without waiting for another lookup, one warning is
    /// logged, and the first good refresh replaces it like any other change.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task FirstLookupFailureAdvertisesTheFallbackUntilARefreshWorksAsync()
    {
        var lookup = new FakeLookup(First) { Fail = true };
        var logs = new RecordingLoggerFactory();
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, logs, true, (_, _) => lookup);
        var changes = new List<AdvertisedAddressChangedEventArgs>();
        resolver.AddressChanged += (_, e) => changes.Add(e);

        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(ConfigurableIpResolver.FallbackAddress, Is.EqualTo(IPAddress.Parse("127.127.127.127")));
        Assert.That(resolver.IsUsingFallback, Is.True);
        Assert.That(resolver.LastGoodAddress, Is.Null, "the fallback is not a looked up address");
        Assert.That(lookup.Lookups, Is.EqualTo(1));

        // Every other server and chat client which asks meanwhile: the fallback at once, no lookup.
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        }

        Assert.That(lookup.Lookups, Is.EqualTo(1));

        // The refresh timer retries; still failing keeps the fallback and logs nothing more.
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        Assert.That(lookup.Lookups, Is.EqualTo(3));
        Assert.That(resolver.IsUsingFallback, Is.True);
        Assert.That(logs.Count(LogLevel.Warning), Is.EqualTo(1));
        Assert.That(logs.Count(LogLevel.Warning, "127.127.127.127"), Is.EqualTo(1));
        Assert.That(changes, Is.Empty);

        lookup.Fail = false;
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
        Assert.That(changes, Has.Count.EqualTo(1));
        Assert.That(changes[0].OldAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(changes[0].NewAddress, Is.EqualTo(First));
        Assert.That(resolver.IsUsingFallback, Is.False);
        Assert.That(resolver.LastGoodAddress, Is.EqualTo(First));
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(First));
        Assert.That(logs.Count(LogLevel.Information, "looked up again"), Is.EqualTo(1));
        Assert.That(logs.Count(LogLevel.Information, "changed"), Is.EqualTo(1));

        // From now on a failure keeps the looked up address, not the fallback.
        lookup.Fail = true;
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        Assert.That(resolver.IsUsingFallback, Is.False);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(First));
    }

    /// <summary>
    /// A first lookup which never answers (a public IP service or DNS that hangs) counts as failed after
    /// <see cref="ConfigurableIpResolver.LookupTimeout"/>; so does one that reports its own timeout as a cancellation,
    /// as HttpClient does. Both start on the fallback.
    /// </summary>
    /// <param name="mode">How the lookup fails.</param>
    /// <returns>The asynchronous operation.</returns>
    [TestCase("hang")]
    [TestCase("cancelled")]
    public async Task FirstLookupTimeoutAdvertisesTheFallbackAsync(string mode)
    {
        var lookup = new FakeLookup(First) { Mode = mode };
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, new RecordingLoggerFactory(), true, (_, _) => lookup)
        {
            LookupTimeout = TimeSpan.FromMilliseconds(200),
        };

        var resolving = resolver.ResolveIPv4Async().AsTask();
        var completed = await Task.WhenAny(resolving, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(resolving), "the start doesn't wait for the lookup");
        Assert.That(resolving.Result, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(resolver.IsUsingFallback, Is.True);

        lookup.Mode = null;
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.True);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(First));
    }

    /// <summary>
    /// A refresh which the timer's own stop cancels is not counted as a failed lookup.
    /// </summary>
    [Test]
    public void ARefreshCancelledByItsCallerIsNotAFailure()
    {
        var lookup = new FakeLookup(First) { Mode = "hang" };
        var logs = new RecordingLoggerFactory();
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, logs, true, (_, _) => lookup);
        using var cancel = new System.Threading.CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Assert.That(async () => await resolver.RefreshAsync(cancel.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(logs.Count(LogLevel.Warning), Is.Zero);
    }

    /// <summary>
    /// The fallback is one of this computer's own addresses, so the advertised address policy tells every client the
    /// address it reached this computer on, also in gateway mode, as the local default does.
    /// </summary>
    [Test]
    public void TheFallbackIsEchoedToEveryClient()
    {
        var fallback = ConfigurableIpResolver.FallbackAddress;
        var local = IPAddress.Parse("10.0.0.5");
        var internet = IPAddress.Parse("198.51.100.7");
        Assert.Multiple(() =>
        {
            Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(fallback, local, internet, gatewayMode: true, inContainer: false), Is.EqualTo(local));
            Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(fallback, local, internet, gatewayMode: false, inContainer: false), Is.EqualTo(local));
            Assert.That(AdvertisedAddressPolicy.SelectEchoAddress(fallback, IPAddress.Loopback, IPAddress.Loopback, gatewayMode: true, inContainer: false), Is.EqualTo(IPAddress.Loopback));
        });
    }

    /// <summary>
    /// The refresh timer replaces the start fallback by itself once the lookup works.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task RefresherReplacesTheStartFallbackAsync()
    {
        var lookup = new FakeLookup(First) { Fail = true };
        var resolver = new ConfigurableIpResolver(IpResolverType.Custom, "play.example.test", new RecordingLoggerFactory(), true, (_, _) => lookup);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        var changed = new TaskCompletionSource<AdvertisedAddressChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        resolver.AddressChanged += (_, e) => changed.TrySetResult(e);
        lookup.Fail = false;

        using var refresher = new AdvertisedAddressRefresher(resolver, TimeSpan.FromMilliseconds(50), new RecordingLoggerFactory().CreateLogger("test"));
        refresher.Start();
        var completed = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
        Assert.That(completed, Is.SameAs(changed.Task));
        Assert.That(changed.Task.Result.OldAddress, Is.EqualTo(ConfigurableIpResolver.FallbackAddress));
        Assert.That(changed.Task.Result.NewAddress, Is.EqualTo(First));
    }

    /// <summary>
    /// A reconfiguration starts over: the fallback of the old configuration is not kept.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ReconfigurationDropsTheFallbackAsync()
    {
        var failing = new FakeLookup(First) { Fail = true };
        var working = new FakeLookup(Second);
        var current = failing;
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, new RecordingLoggerFactory(), true, (_, _) => current);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(ConfigurableIpResolver.FallbackAddress));

        current = working;
        resolver.Configure(IpResolverType.Public, null);
        Assert.That(resolver.IsUsingFallback, Is.False);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(Second));
    }

    /// <summary>
    /// A fixed IP and the loopback default are never looked up again.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task FixedAddressesAreNotRefreshedAsync()
    {
        var loopback = new ConfigurableIpResolver(IpResolverType.Loopback, null, new RecordingLoggerFactory());
        Assert.That(loopback.IsRefreshable, Is.False);
        Assert.That(await loopback.RefreshAsync().ConfigureAwait(false), Is.False);

        var custom = new ConfigurableIpResolver(IpResolverType.Custom, "203.0.113.5", new RecordingLoggerFactory());
        Assert.That(custom.IsRefreshable, Is.False);

        var hostName = new ConfigurableIpResolver(IpResolverType.Custom, "play.example.test", new RecordingLoggerFactory());
        Assert.That(hostName.IsRefreshable, Is.True);
        Assert.That(new ConfigurableIpResolver(IpResolverType.Public, null, new RecordingLoggerFactory()).IsRefreshable, Is.True);
    }

    /// <summary>
    /// A reconfiguration while a lookup runs: the old lookup's answer is dropped.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task ReconfigurationDropsTheOldAnswerAsync()
    {
        var first = new FakeLookup(First);
        var second = new FakeLookup(Second);
        var current = first;
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, new RecordingLoggerFactory(), true, (_, _) => current);
        await resolver.ResolveIPv4Async().ConfigureAwait(false);
        var changes = 0;
        resolver.AddressChanged += (_, _) => changes++;

        first.OnLookup = () =>
        {
            current = second;
            resolver.Configure(IpResolverType.Public, null);
        };
        first.Answer = IPAddress.Parse("203.0.113.99");
        Assert.That(await resolver.RefreshAsync().ConfigureAwait(false), Is.False);
        Assert.That(changes, Is.Zero);
        Assert.That(await resolver.ResolveIPv4Async().ConfigureAwait(false), Is.EqualTo(Second));
    }

    /// <summary>
    /// The interval values.
    /// </summary>
    [Test]
    public void IntervalValues()
    {
        Assert.That(AdvertisedAddressRefresher.ParseInterval(null), Is.EqualTo(TimeSpan.FromMinutes(5)));
        Assert.That(AdvertisedAddressRefresher.ParseInterval("abc"), Is.EqualTo(TimeSpan.FromMinutes(5)));
        Assert.That(AdvertisedAddressRefresher.ParseInterval("0"), Is.Null);
        Assert.That(AdvertisedAddressRefresher.ParseInterval("-5"), Is.Null);
        Assert.That(AdvertisedAddressRefresher.ParseInterval("5"), Is.EqualTo(TimeSpan.FromSeconds(30)));
        Assert.That(AdvertisedAddressRefresher.ParseInterval("600"), Is.EqualTo(TimeSpan.FromMinutes(10)));
        Assert.That(AdvertisedAddressRefresher.ParseInterval("999999999"), Is.EqualTo(TimeSpan.FromDays(1)));
    }

    /// <summary>
    /// The timer looks the address up on its own and stops when disposed.
    /// </summary>
    /// <returns>The asynchronous operation.</returns>
    [Test]
    public async Task RefresherLooksUpOnItsIntervalAsync()
    {
        var lookup = new FakeLookup(First);
        var resolver = new ConfigurableIpResolver(IpResolverType.Public, null, new RecordingLoggerFactory(), true, (_, _) => lookup);
        await resolver.ResolveIPv4Async().ConfigureAwait(false);
        var changed = new TaskCompletionSource<AdvertisedAddressChangedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        resolver.AddressChanged += (_, e) => changed.TrySetResult(e);
        lookup.Answer = Second;

        using (var refresher = new AdvertisedAddressRefresher(resolver, TimeSpan.FromMilliseconds(50), new RecordingLoggerFactory().CreateLogger("test")))
        {
            refresher.Start();
            var completed = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
            Assert.That(completed, Is.SameAs(changed.Task));
            Assert.That(changed.Task.Result.NewAddress, Is.EqualTo(Second));
        }

        await Task.Delay(200).ConfigureAwait(false);
        var lookupsAfterStop = lookup.Lookups;
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(lookup.Lookups, Is.EqualTo(lookupsAfterStop), "no lookups after Dispose");
    }

    private sealed class FakeLookup : IIpAddressResolver
    {
        public FakeLookup(IPAddress answer) => this.Answer = answer;

        public IPAddress Answer { get; set; }

        public bool Fail { get; set; }

        public int Lookups { get; private set; }

        public Action? OnLookup { get; set; }

        /// <summary>Gets or sets "hang" (never answers) or "cancelled" (a timeout reported as a cancellation).</summary>
        public string? Mode { get; set; }

        public ValueTask<IPAddress> ResolveIPv4Async()
        {
            this.Lookups++;
            var hook = this.OnLookup;
            this.OnLookup = null;
            hook?.Invoke();
            if (this.Mode == "hang")
            {
                return new ValueTask<IPAddress>(new TaskCompletionSource<IPAddress>().Task);
            }

            if (this.Mode == "cancelled")
            {
                return ValueTask.FromException<IPAddress>(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException()));
            }

            return this.Fail
                ? ValueTask.FromException<IPAddress>(new InvalidOperationException("lookup failed"))
                : ValueTask.FromResult(this.Answer);
        }
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory, ILogger
    {
        private readonly List<(LogLevel Level, string Message)> _entries = new();

        public int Count(LogLevel level, string? containing = null)
        {
            lock (this._entries)
            {
                return this._entries.Count(e => e.Level == level && (containing is null || e.Message.Contains(containing, StringComparison.Ordinal)));
            }
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (this._entries)
            {
                this._entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
