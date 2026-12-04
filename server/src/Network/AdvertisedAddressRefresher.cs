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
/// </summary>
/// <remarks>
/// A fixed IP and the loopback address are never looked up (<see cref="ConfigurableIpResolver.IsRefreshable"/>), so
/// the packaged default (<c>-resolveIP:loopback</c>) does nothing here.
/// </remarks>
public sealed class AdvertisedAddressRefresher : IDisposable
{
    /// <summary>The environment variable with the interval in seconds; 0 turns the refresh off.</summary>
    public const string IntervalVariable = "HNMO_ADDRESS_REFRESH_SECONDS";

    /// <summary>The interval when <see cref="IntervalVariable"/> is not set.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(5);

    /// <summary>The shortest interval: a public IP service is not asked more often.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(30);

    /// <summary>The longest interval.</summary>
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(1);

    private readonly ConfigurableIpResolver _resolver;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdvertisedAddressRefresher"/> class.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="interval">The interval.</param>
    /// <param name="logger">The logger.</param>
    public AdvertisedAddressRefresher(ConfigurableIpResolver resolver, TimeSpan interval, ILogger logger)
    {
        this._resolver = resolver;
        this.Interval = interval;
        this._logger = logger;
    }

    /// <summary>
    /// Gets the interval.
    /// </summary>
    public TimeSpan Interval { get; }

    /// <summary>
    /// Reads a value of <see cref="IntervalVariable"/>: not set, empty or not a whole number gives
    /// <see cref="DefaultInterval"/>; 0 or less gives <c>null</c> (off); other values are kept between
    /// <see cref="MinimumInterval"/> and <see cref="MaximumInterval"/>.
    /// </summary>
    /// <param name="text">The value.</param>
    /// <returns>The interval, or <c>null</c> when the refresh is off.</returns>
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
    /// Starts the timer. Every tick looks the address up once; a tick which is still running delays the next one.
    /// </summary>
    public void Start()
    {
        if (this._loop is not null)
        {
            return;
        }

        this._logger.LogDebug("The advertised address is looked up again every {Interval}.", this.Interval);
        this._loop = Task.Run(() => this.RunAsync(this._stop.Token));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Not disposed: the loop may still look at its token while it ends.
        this._stop.Cancel();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(this.Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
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
        }
        catch (OperationCanceledException)
        {
        }
    }
}
