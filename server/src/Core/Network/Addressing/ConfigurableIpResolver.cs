// <copyright file="ConfigurableIpResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Configurable <see cref="IIpAddressResolver"/> supporting non-blocking initial lookup, fallback address caching,
/// runtime reconfiguration control, and background refresh notifications.
/// </summary>
public sealed class ConfigurableIpResolver : IIpAddressResolver
{
    /// <summary>Placeholder address returned when initial lookup cannot complete within budget.</summary>
    public static readonly IPAddress FallbackAddress = IPAddress.Parse("127.127.127.127");

    private readonly SemaphoreSlim resolveSemaphore = new(1, 1);
    private readonly object initLock = new();
    private readonly ILogger? logger;
    private readonly bool allowRuntimeReconfiguration;
    private readonly Func<IpResolverType, string?, IIpAddressResolver>? resolverBuilder;

    private IIpAddressResolver inner;
    private IpResolverType resolverType;
    private bool isRefreshable;
    private IPAddress? lastGoodAddress;
    private bool fallbackInUse;
    private bool lookupFailing;
    private Task<IPAddress>? initialLookupTask;

    /// <summary>Initializes a new instance of the <see cref="ConfigurableIpResolver"/> class.</summary>
    /// <param name="type">Initial resolver type.</param>
    /// <param name="parameter">Optional custom IP or host name.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="allowRuntimeReconfiguration">Whether <see cref="Configure"/> mutates this resolver.</param>
    /// <param name="resolverBuilder">Optional factory hook for testing.</param>
    public ConfigurableIpResolver(
        IpResolverType type,
        string? parameter = null,
        ILogger? logger = null,
        bool allowRuntimeReconfiguration = true,
        Func<IpResolverType, string?, IIpAddressResolver>? resolverBuilder = null)
    {
        this.logger = logger;
        this.allowRuntimeReconfiguration = allowRuntimeReconfiguration;
        this.resolverBuilder = resolverBuilder;
        this.resolverType = type;
        (this.inner, this.isRefreshable) = this.BuildInner(type, parameter);
    }

    /// <summary>Raised when <see cref="Configure"/> applies a new resolver mode.</summary>
    public event EventHandler? ConfigurationChanged;

    /// <summary>Raised when the resolved advertised address changes or recovers from fallback.</summary>
    public event EventHandler<AdvertisedAddressChangedEventArgs>? AddressChanged;

    /// <summary>Gets a value indicating whether the active resolver supports periodic refresh.</summary>
    public bool IsRefreshable => Volatile.Read(ref this.isRefreshable);

    /// <summary>Gets or sets the timeout enforced around each lookup attempt.</summary>
    public TimeSpan LookupTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets or sets the wait budget applied by <see cref="ResolveInitialNonBlockingAsync"/>.</summary>
    public TimeSpan InitialLookupWaitBudget { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the last successfully resolved IPv4 address, if any.</summary>
    public IPAddress? LastGoodAddress => Volatile.Read(ref this.lastGoodAddress);

    /// <summary>Gets a value indicating whether fallback mode (<c>127.127.127.127</c>) is active.</summary>
    public bool IsUsingFallback => Volatile.Read(ref this.fallbackInUse);

    /// <inheritdoc />
    public async ValueTask<IPAddress> ResolveIPv4Async()
    {
        await this.resolveSemaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            return await this.ResolveCoreAsync(preferFresh: false, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            this.resolveSemaphore.Release();
        }
    }

    /// <summary>
    /// Resolves using a bounded wait budget (<see cref="InitialLookupWaitBudget"/>); if still pending, returns
    /// <see cref="FallbackAddress"/> and marks fallback active.
    /// </summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Resolved address or <see cref="FallbackAddress"/>.</returns>
    public async ValueTask<IPAddress> ResolveInitialNonBlockingAsync(CancellationToken cancellationToken = default)
    {
        if (this.LastGoodAddress is { } known)
        {
            return known;
        }

        Task<IPAddress> task;
        lock (this.initLock)
        {
            this.initialLookupTask ??= this.ResolveIPv4Async().AsTask();
            task = this.initialLookupTask;
        }

        try
        {
            return await task.WaitAsync(this.InitialLookupWaitBudget, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Volatile.Write(ref this.fallbackInUse, true);
            return FallbackAddress;
        }
    }

    /// <summary>Returns cached address or <see cref="FallbackAddress"/> immediately while queuing a background refresh.</summary>
    /// <returns>Immediate address without blocking.</returns>
    public IPAddress ResolveImmediateAndQueueRefresh()
    {
        if (this.LastGoodAddress is { } known)
        {
            return known;
        }

        Volatile.Write(ref this.fallbackInUse, true);
        _ = Task.Run(() => this.RefreshAsync(CancellationToken.None));
        return FallbackAddress;
    }

    /// <summary>Performs a fresh lookup and raises <see cref="AddressChanged"/> on fallback recovery or value change.</summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Latest known address (previous or fallback on failure).</returns>
    public async Task<IPAddress> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await this.resolveSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ResolveCoreAsync(preferFresh: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.resolveSemaphore.Release();
        }
    }

    /// <summary>
    /// Updates resolver configuration if runtime reconfiguration is allowed (CLI / <c>RESOLVE_IP</c> locks it off).
    /// </summary>
    /// <param name="type">New resolver type.</param>
    /// <param name="parameter">Optional IP or host name.</param>
    public void Configure(IpResolverType type, string? parameter = null)
    {
        if (!this.allowRuntimeReconfiguration)
        {
            return;
        }

        var (next, refreshable) = this.BuildInner(type, parameter);
        lock (this.initLock)
        {
            this.resolverType = type;
            this.inner = next;
            Volatile.Write(ref this.isRefreshable, refreshable);
            Volatile.Write(ref this.lastGoodAddress, null);
            Volatile.Write(ref this.fallbackInUse, false);
            Volatile.Write(ref this.lookupFailing, false);
            this.initialLookupTask = null;
        }

        this.ConfigurationChanged?.Invoke(this, EventArgs.Empty);
    }

    private (IIpAddressResolver Resolver, bool Refreshable) BuildInner(IpResolverType type, string? parameter)
    {
        if (this.resolverBuilder is not null)
        {
            var built = this.resolverBuilder(type, parameter);
            var refresh = built is CustomIpResolver custom ? custom.IsRefreshable : type != IpResolverType.Loopback;
            return (built, refresh);
        }

        return type switch
        {
            IpResolverType.Loopback => (new LoopbackIpResolver(), false),
            IpResolverType.Local => (new LocalIpResolver(), true),
            IpResolverType.Public => (new PublicIpResolver(this.logger), true),
            IpResolverType.Custom => BuildCustom(parameter),
            _ => Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")?.Equals("Development", StringComparison.OrdinalIgnoreCase) == true
                ? (new LoopbackIpResolver(), false)
                : (new PublicIpResolver(this.logger), true),
        };
    }

    private static (IIpAddressResolver Resolver, bool Refreshable) BuildCustom(string? parameter)
    {
        var custom = new CustomIpResolver(parameter ?? IPAddress.Loopback.ToString());
        return (custom, custom.IsRefreshable);
    }

    private async Task<IPAddress> ResolveCoreAsync(bool preferFresh, CancellationToken cancellationToken)
    {
        var resolver = this.inner;
        var previous = this.LastGoodAddress;
        var wasFallback = this.IsUsingFallback;

        using var timeoutCts = new CancellationTokenSource(this.LookupTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            IPAddress resolved;
            if (preferFresh && resolver is PublicIpResolver publicResolver)
            {
                resolved = await publicResolver.ResolveFreshIPv4Async(linkedCts.Token).ConfigureAwait(false);
            }
            else
            {
                resolved = await resolver.ResolveIPv4Async().AsTask().WaitAsync(linkedCts.Token).ConfigureAwait(false);
            }

            var wasFallbackAfterWait = Volatile.Read(ref this.fallbackInUse);
            Volatile.Write(ref this.lastGoodAddress, resolved);
            Volatile.Write(ref this.fallbackInUse, false);
            Volatile.Write(ref this.lookupFailing, false);

            var oldAddress = (wasFallback || wasFallbackAfterWait) ? FallbackAddress : previous;
            if (oldAddress is not null && !oldAddress.Equals(resolved))
            {
                this.AddressChanged?.Invoke(this, new AdvertisedAddressChangedEventArgs(oldAddress, resolved));
            }
            else if (wasFallback || wasFallbackAfterWait)
            {
                this.AddressChanged?.Invoke(this, new AdvertisedAddressChangedEventArgs(FallbackAddress, resolved));
            }

            return resolved;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (!Volatile.Read(ref this.lookupFailing))
            {
                Volatile.Write(ref this.lookupFailing, true);
                this.logger?.LogWarning(ex, "Advertised address lookup failed for resolver {ResolverType}; retaining {Fallback}.", this.resolverType, previous ?? FallbackAddress);
            }

            if (previous is not null)
            {
                return previous;
            }

            Volatile.Write(ref this.fallbackInUse, true);
            return FallbackAddress;
        }
    }
}
