// <copyright file="ConfigurableIpResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// A resolver, which can be re-configured during runtime.
/// </summary>
/// <remarks>
/// A looked up address (a public IP service, a host name) can change while the server runs, for example when the
/// provider gives the router another public IP. <see cref="RefreshAsync"/> looks it up again (see
/// <see cref="AdvertisedAddressRefresher"/> for the timer) and raises <see cref="AddressChanged"/> once per change.
/// A failed lookup keeps the last address which was found.
/// <para>
/// The first lookup at start is fail-safe: when it fails or takes longer than <see cref="LookupTimeout"/>, the
/// <see cref="FallbackAddress"/> is advertised, so the servers still start and register. It is one of this computer's
/// own addresses, so every client is told the address it reached this computer on (the "echo" of
/// <see cref="AdvertisedAddressPolicy"/>), which is what the local default does. The refresh timer looks the address
/// up again; the first good answer replaces the fallback like any other change (<see cref="AddressChanged"/>).
/// </para>
/// </remarks>
public class ConfigurableIpResolver : IIpAddressResolver
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly bool _allowRuntimeReconfiguration;
    private readonly Func<IpResolverType, string?, IIpAddressResolver>? _resolverFactory;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _initialTaskLock = new();

    private IpResolverType _resolverType;
    private string? _parameter;
    private IIpAddressResolver? _effectiveResolver;
    private volatile IPAddress? _lastGoodAddress;
    private volatile IPAddress? _fallbackInUse;
    private volatile bool _lookupFailing;
    private Task<IPAddress?>? _initialLookupTask;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurableIpResolver"/> class.
    /// </summary>
    /// <param name="resolverType">Type of the resolver.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="allowRuntimeReconfiguration">
    /// If set to <c>false</c>, calls to <see cref="Configure"/> are ignored after construction.
    /// </param>
    /// <exception cref="System.ArgumentException">When using a custom resolver type, a parameter with an IP or host name is required. - parameter.</exception>
    public ConfigurableIpResolver(IpResolverType resolverType, string? parameter, ILoggerFactory loggerFactory, bool allowRuntimeReconfiguration = true)
        : this(resolverType, parameter, loggerFactory, allowRuntimeReconfiguration, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurableIpResolver"/> class.
    /// </summary>
    /// <param name="resolverType">Type of the resolver.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="allowRuntimeReconfiguration">
    /// If set to <c>false</c>, calls to <see cref="Configure"/> are ignored after construction.
    /// </param>
    /// <param name="resolverFactory">Creates the effective resolver of a type and parameter; <c>null</c> for the built-in ones.</param>
    public ConfigurableIpResolver(IpResolverType resolverType, string? parameter, ILoggerFactory loggerFactory, bool allowRuntimeReconfiguration, Func<IpResolverType, string?, IIpAddressResolver>? resolverFactory)
    {
        this._loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        this._logger = this._loggerFactory.CreateLogger<ConfigurableIpResolver>();
        this._allowRuntimeReconfiguration = allowRuntimeReconfiguration;
        this._resolverFactory = resolverFactory;
        this.ApplyConfiguration(resolverType, parameter, raiseEvent: false);
    }

    /// <summary>
    /// Occurs when the configuration has been changed.
    /// </summary>
    public event EventHandler? ConfigurationChanged;

    /// <summary>
    /// Occurs when <see cref="RefreshAsync"/> found another address than before. Raised once per change.
    /// </summary>
    public event EventHandler<AdvertisedAddressChangedEventArgs>? AddressChanged;

    /// <summary>
    /// Gets the address which is advertised while no lookup has worked yet: 127.127.127.127, the address of
    /// <c>-resolveIP:loopback</c>. Being one of this computer's own, every client is told the address it used.
    /// </summary>
    public static IPAddress FallbackAddress => LoopbackIpResolver.LoopbackAddress;

    /// <summary>
    /// Gets a value indicating whether the address is looked up (a public IP service, a host name, this computer's
    /// name), so that it can change while the server runs. A fixed IP and the loopback address never change.
    /// </summary>
    public bool IsRefreshable => this.GetEffectiveResolver() is not CustomIpResolver;

    /// <summary>
    /// Gets or sets how long a lookup may take before it counts as failed. Default 15 seconds.
    /// </summary>
    public TimeSpan LookupTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets or sets the maximum synchronous/startup wait before <see cref="ResolveInitialNonBlockingAsync"/>
    /// seeds <see cref="FallbackAddress"/> and lets the lookup finish in the background. Defaults to 250ms.
    /// </summary>
    public TimeSpan InitialLookupWaitBudget { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets the last address which was found, if any.
    /// </summary>
    public IPAddress? LastGoodAddress => this._lastGoodAddress;

    /// <summary>
    /// Gets a value indicating whether the <see cref="FallbackAddress"/> is advertised, because no lookup has worked yet.
    /// </summary>
    public bool IsUsingFallback => this._fallbackInUse is not null;

    /// <inheritdoc />
    public async ValueTask<IPAddress> ResolveIPv4Async()
    {
        var resolver = this.GetEffectiveResolver();
        if (resolver is CustomIpResolver)
        {
            return await resolver.ResolveIPv4Async().ConfigureAwait(false);
        }

        if (this._lastGoodAddress is { } cached && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return cached;
        }

        if (this._fallbackInUse is { } fallbackInUse && ReferenceEquals(resolver, this._effectiveResolver))
        {
            // The first lookup failed: the refresh timer looks it up again, so that every server (and every chat
            // client) which asks meanwhile doesn't wait for another lookup to time out.
            return fallbackInUse;
        }

        await this._refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            resolver = this.GetEffectiveResolver();
            if (resolver is CustomIpResolver)
            {
                return await resolver.ResolveIPv4Async().ConfigureAwait(false);
            }

            if (this._lastGoodAddress is { } resolvedAfterWait && ReferenceEquals(resolver, this._effectiveResolver))
            {
                return resolvedAfterWait;
            }

            if (this._fallbackInUse is { } fallbackAfterWait && ReferenceEquals(resolver, this._effectiveResolver))
            {
                return fallbackAfterWait;
            }

            try
            {
                var address = await this.LookUpAsync(resolver, fresh: false, CancellationToken.None).ConfigureAwait(false);
                this.Remember(resolver, address);
                return address;
            }
            catch (Exception ex) when (ReferenceEquals(resolver, this._effectiveResolver))
            {
                // Nobody cancels this lookup, so a cancellation is a timeout (HttpClient reports its timeout as one).
                if (this._lastGoodAddress is { } last)
                {
                    this.ReportLookupFailure(ex, last);
                    return last;
                }

                var fallback = FallbackAddress;
                this._fallbackInUse = fallback;
                this._lookupFailing = true;
                this._logger.LogWarning(ex, "The advertised address could not be looked up at start; {Fallback} is used meanwhile (every client is told the address it reached this computer on), and it is looked up again on the refresh timer.", fallback);
                return fallback;
            }
        }
        finally
        {
            this._refreshLock.Release();
        }
    }

    /// <summary>
    /// Returns the advertised address without letting an unresponsive external lookup stall server startup.
    /// Fast/synchronous resolvers finish inline within <see cref="InitialLookupWaitBudget"/>; slower lookups
    /// immediately return <see cref="FallbackAddress"/> and raise <see cref="AddressChanged"/> once resolved.
    /// </summary>
    /// <returns>The resolved address or <see cref="FallbackAddress"/>.</returns>
    public async ValueTask<IPAddress> ResolveInitialNonBlockingAsync()
    {
        var resolver = this.GetEffectiveResolver();
        if (resolver is CustomIpResolver)
        {
            return await resolver.ResolveIPv4Async().ConfigureAwait(false);
        }

        if (this._lastGoodAddress is { } cached && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return cached;
        }

        if (this._fallbackInUse is { } activeFallback && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return activeFallback;
        }

        Task<IPAddress?> sharedTask;
        lock (this._initialTaskLock)
        {
            if (this._initialLookupTask is null || this._initialLookupTask.IsCompleted)
            {
                this._initialLookupTask = this.RunInitialLookupLockedAsync();
            }

            sharedTask = this._initialLookupTask;
        }

        if (!sharedTask.IsCompleted && this.InitialLookupWaitBudget > TimeSpan.Zero)
        {
            await Task.WhenAny(sharedTask, Task.Delay(this.InitialLookupWaitBudget)).ConfigureAwait(false);
        }

        if (sharedTask.IsCompletedSuccessfully
            && ReferenceEquals(resolver, this._effectiveResolver)
            && await sharedTask.ConfigureAwait(false) is { } resolved)
        {
            return resolved;
        }

        if (this._lastGoodAddress is { } concurrentGood && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return concurrentGood;
        }

        lock (this._initialTaskLock)
        {
            if (this._lastGoodAddress is { } lockedGood && ReferenceEquals(resolver, this._effectiveResolver))
            {
                return lockedGood;
            }

            this._fallbackInUse ??= FallbackAddress;
            return this._fallbackInUse;
        }
    }

    /// <summary>
    /// Legacy alias seeding fallback immediately without wait budget and queueing background resolution.
    /// </summary>
    /// <returns>The immediate address to bind and advertise right now.</returns>
    public IPAddress ResolveImmediateAndQueueRefresh()
    {
        var resolver = this.GetEffectiveResolver();
        if (resolver is CustomIpResolver customResolver)
        {
            return customResolver.ResolvedAddress;
        }

        if (this._lastGoodAddress is { } cached && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return cached;
        }

        if (this._fallbackInUse is { } activeFallback && ReferenceEquals(resolver, this._effectiveResolver))
        {
            return activeFallback;
        }

        lock (this._initialTaskLock)
        {
            this._fallbackInUse ??= FallbackAddress;
            if (this._initialLookupTask is null || this._initialLookupTask.IsCompleted)
            {
                this._initialLookupTask = this.RunInitialLookupLockedAsync();
            }

            return this._lastGoodAddress ?? this._fallbackInUse;
        }
    }

    /// <summary>
    /// Looks the address up again, if it can change (<see cref="IsRefreshable"/>). When it differs from the last
    /// address found, it's logged once and <see cref="AddressChanged"/> is raised. A failed lookup keeps the last address.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when the address changed.</returns>
    public async ValueTask<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var resolver = this.GetEffectiveResolver();
        if (resolver is CustomIpResolver)
        {
            return false;
        }

        await this._refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IPAddress address;
            try
            {
                address = await this.LookUpAsync(resolver, fresh: true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                this.ReportLookupFailure(ex, this._lastGoodAddress ?? this._fallbackInUse);
                return false;
            }

            if (!ReferenceEquals(resolver, this._effectiveResolver))
            {
                // Reconfigured meanwhile: the new configuration registers its own address.
                return false;
            }

            var previous = this._lastGoodAddress ?? this._fallbackInUse;
            this.Remember(resolver, address);
            if (previous is null || previous.Equals(address))
            {
                return false;
            }

            this._logger.LogInformation("The advertised address changed from {OldAddress} to {NewAddress}; the servers are registered again with the new one.", previous, address);
            this.AddressChanged?.Invoke(this, new AdvertisedAddressChangedEventArgs(previous, address));
            return true;
        }
        finally
        {
            this._refreshLock.Release();
        }
    }

    /// <summary>
    /// Configures this resolver.
    /// </summary>
    /// <param name="resolverType">Type of the resolver.</param>
    /// <param name="parameter">The parameter.</param>
    public void Configure(IpResolverType resolverType, string? parameter)
    {
        if (!this._allowRuntimeReconfiguration)
        {
            return;
        }

        this.ApplyConfiguration(resolverType, parameter, raiseEvent: true);
    }

    private IIpAddressResolver GetEffectiveResolver() => this._effectiveResolver ??= this.CreateResolver();

    private async Task<IPAddress> LookUpAsync(IIpAddressResolver resolver, bool fresh, CancellationToken cancellationToken)
    {
        var lookup = fresh && resolver is PublicIpResolver publicResolver
            ? publicResolver.ResolveFreshIPv4Async(cancellationToken)
            : resolver.ResolveIPv4Async();
        var timeout = this.LookupTimeout > TimeSpan.Zero ? this.LookupTimeout : Timeout.InfiniteTimeSpan;
        return await lookup.AsTask().WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IPAddress?> RunInitialLookupLockedAsync()
    {
        var resolver = this.GetEffectiveResolver();
        await this._refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            resolver = this.GetEffectiveResolver();
            if (resolver is CustomIpResolver)
            {
                return await resolver.ResolveIPv4Async().ConfigureAwait(false);
            }

            if (this._lastGoodAddress is { } cached && ReferenceEquals(resolver, this._effectiveResolver))
            {
                return cached;
            }

            try
            {
                var address = await this.LookUpAsync(resolver, fresh: false, CancellationToken.None).ConfigureAwait(false);
                if (!ReferenceEquals(resolver, this._effectiveResolver))
                {
                    return null;
                }

                IPAddress? previous;
                lock (this._initialTaskLock)
                {
                    previous = this._lastGoodAddress ?? this._fallbackInUse;
                    this.Remember(resolver, address);
                }

                if (previous is not null && !previous.Equals(address))
                {
                    this._logger.LogInformation("The advertised address changed from {OldAddress} to {NewAddress}; the servers are registered again with the new one.", previous, address);
                    this.AddressChanged?.Invoke(this, new AdvertisedAddressChangedEventArgs(previous, address));
                }

                return address;
            }
            catch (Exception ex) when (ReferenceEquals(resolver, this._effectiveResolver))
            {
                lock (this._initialTaskLock)
                {
                    if (this._lastGoodAddress is { } last)
                    {
                        this.ReportLookupFailure(ex, last);
                        return last;
                    }

                    var fallback = FallbackAddress;
                    this._fallbackInUse = fallback;
                    this.ReportLookupFailure(ex, fallback);
                    return fallback;
                }
            }
        }
        finally
        {
            this._refreshLock.Release();
        }
    }

    private void Remember(IIpAddressResolver resolver, IPAddress address)
    {
        if (!ReferenceEquals(resolver, this._effectiveResolver))
        {
            return;
        }

        if (this._lookupFailing)
        {
            this._lookupFailing = false;
            this._logger.LogInformation("The advertised address can be looked up again: {Address}.", address);
        }

        this._lastGoodAddress = address;
        this._fallbackInUse = null;
    }

    private void ReportLookupFailure(Exception ex, IPAddress? kept)
    {
        // Logged once until a lookup works again, so that a long outage doesn't fill the log.
        if (this._lookupFailing)
        {
            this._logger.LogDebug(ex, "The advertised address could not be looked up (still).");
            return;
        }

        this._lookupFailing = true;
        if (kept is null)
        {
            this._logger.LogWarning(ex, "The advertised address could not be looked up.");
        }
        else
        {
            this._logger.LogWarning(ex, "The advertised address could not be looked up; {Address} stays in use until a lookup works again.", kept);
        }
    }

    private void ApplyConfiguration(IpResolverType resolverType, string? parameter, bool raiseEvent)
    {
        if (resolverType == IpResolverType.Custom && string.IsNullOrWhiteSpace(parameter))
        {
            throw new ArgumentException("When using a custom resolver type, a parameter with an IP or host name is required.", nameof(parameter));
        }

        lock (this._initialTaskLock)
        {
            this._effectiveResolver = null;
            this._lastGoodAddress = null;
            this._fallbackInUse = null;
            this._lookupFailing = false;
            this._initialLookupTask = null;
            this._resolverType = resolverType;
            this._parameter = parameter;
        }

        if (raiseEvent)
        {
            this.ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private IIpAddressResolver CreateResolver()
    {
        if (this._resolverFactory is { } factory)
        {
            return factory(this._resolverType, this._parameter);
        }

        switch (this._resolverType)
        {
            case IpResolverType.Local:
                return new LocalIpResolver();
            case IpResolverType.Loopback:
                return new LoopbackIpResolver();
            case IpResolverType.Custom when IPAddress.TryParse(this._parameter, out var ip):
                return new CustomIpResolver(ip);
            case IpResolverType.Custom:
                return new HostNameIpResolver(this._parameter!);

            case IpResolverType.Auto when Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Development":
                // During development, we use a loopback IP (127.127.127.127).
                return new LoopbackIpResolver();

            // In production our systems should expose itself with their corresponding public IPs.
            case IpResolverType.Auto:
            case IpResolverType.Public:
            default:
                return new PublicIpResolver(this._loggerFactory.CreateLogger<PublicIpResolver>());
        }
    }
}
