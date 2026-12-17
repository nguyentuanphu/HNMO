// <copyright file="AdvertisedAddressRefresher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Looks the advertised address up again on an interval (<see cref="ConfigurableIpResolver.RefreshAsync"/>), so that a
/// public IP or a host name which changes while the server runs is advertised again without a restart.
/// While <see cref="ConfigurableIpResolver.IsUsingFallback"/> is true, it performs fast exponential backoff retries
/// even when steady periodic refresh is turned off.
/// </summary>
public sealed class AdvertisedAddressRefresher : IDisposable
{
    /// <summary>The environment variable with the interval in seconds; 0 turns steady refresh off.</summary>
    public const string IntervalVariable = "HNMO_ADDRESS_REFRESH_SECONDS";

    /// <summary>The interval when <see cref="IntervalVariable"/> is not set.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(5);

    /// <summary>The shortest steady interval: a public IP service is not asked more often.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(30);

    /// <summary>The longest steady interval.</summary>
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(1);

    private static readonly TimeSpan[] DefaultFallbackRetryDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
    ];

    private readonly ConfigurableIpResolver _resolver;
    private readonly ILogger _logger;
    private readonly IReadOnlyList<TimeSpan> _fallbackRetryDelays;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdvertisedAddressRefresher"/> class.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="interval">The steady periodic interval.</param>
    /// <param name="logger">The logger.</param>
    public AdvertisedAddressRefresher(ConfigurableIpResolver resolver, TimeSpan interval, ILogger logger)
        : this(resolver, (TimeSpan?)interval, logger, null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AdvertisedAddressRefresher"/> class with nullable steady interval and customizable retry timing.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="steadyInterval">The steady periodic interval, or <c>null</c> to stop once fallback recovers.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="fallbackRetryDelays">Optional fallback backoff delays (defaults to 2s, 5s, 15s, 30s, 60s).</param>
    /// <param name="delayAsync">Optional delay function for tests.</param>
    public AdvertisedAddressRefresher(
        ConfigurableIpResolver resolver,
        TimeSpan? steadyInterval,
        ILogger logger,
        IReadOnlyList<TimeSpan>? fallbackRetryDelays = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        this._resolver = resolver;
        this.SteadyInterval = steadyInterval;
        this._logger = logger;
        this._fallbackRetryDelays = fallbackRetryDelays is { Count: > 0 } ? fallbackRetryDelays : DefaultFallbackRetryDelays;
        this._delayAsync = delayAsync ?? Task.Delay;
    }

    /// <summary>
    /// Gets the steady periodic interval (or <see cref="TimeSpan.Zero"/> when steady refresh is disabled).
    /// </summary>
    public TimeSpan Interval => this.SteadyInterval ?? TimeSpan.Zero;

    /// <summary>
    /// Gets the nullable steady periodic interval (<c>null</c> when steady refresh is disabled).
    /// </summary>
    public TimeSpan? SteadyInterval { get; }

    /// <summary>
    /// Reads a value of <see cref="IntervalVariable"/>: not set, empty or not a whole number gives
    /// <see cref="DefaultInterval"/>; 0 or less gives <c>null</c> (off); other values are kept between
    /// <see cref="MinimumInterval"/> and <see cref="MaximumInterval"/>.
    /// </summary>
    /// <param name="text">The value.</param>
    /// <returns>The interval, or <c>null</c> when the steady refresh is off.</returns>
    public static TimeSpan? ParseInterval(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            return DefaultInterval;
        }

        if (seconds <= 0)
        {
            return null;
        }

        var interval = TimeSpan.FromSeconds(seconds);
        return interval < MinimumInterval ? MinimumInterval : interval > MaximumInterval ? MaximumInterval : interval;
    }

    /// <summary>
    /// Starts the refresher loop.
    /// </summary>
    public void Start()
    {
        if (this._loop is not null)
        {
            return;
        }

        this._logger.LogDebug("The advertised address refresher started (steady interval: {Interval}).", this.SteadyInterval);
        this._loop = Task.Run(() => this.RunAsync(this._stop.Token));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Not disposed: the loop may still look at its token while it ends.
        this._stop.Cancel();
    }

    private async Task SafeRefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await this._resolver.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // RefreshAsync handles failed lookups itself; this is only for the unexpected, as the
            // event handlers run inside it. The last address stays in use.
            this._logger.LogError(ex, "Unexpected error while looking up the advertised address again.");
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Phase 1: fast recovery while the startup fallback (127.127.127.127) is active.
            var attempt = 0;
            while (!cancellationToken.IsCancellationRequested
                && this._resolver.IsRefreshable
                && this._resolver.IsUsingFallback)
            {
                await this.SafeRefreshAsync(cancellationToken).ConfigureAwait(false);
                if (!this._resolver.IsUsingFallback || !this._resolver.IsRefreshable)
                {
                    break;
                }

                var delay = this._fallbackRetryDelays[Math.Min(attempt, this._fallbackRetryDelays.Count - 1)];
                attempt++;
                await this._delayAsync(delay, cancellationToken).ConfigureAwait(false);
            }

            if (this.SteadyInterval is not { } steadyInterval || steadyInterval <= TimeSpan.Zero)
            {
                return;
            }

            using var timer = new PeriodicTimer(steadyInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await this.SafeRefreshAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
