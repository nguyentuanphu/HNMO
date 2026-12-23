// <copyright file="AdvertisedAddressRefresher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Background loop retrying fallback lookups with backoff <c>[2, 5, 15, 30, 60]s</c> and performing steady periodic refreshes.
/// </summary>
public sealed class AdvertisedAddressRefresher : IDisposable
{
    /// <summary>Environment variable specifying the steady refresh interval in seconds.</summary>
    public const string IntervalVariable = "HNMO_ADDRESS_REFRESH_SECONDS";

    /// <summary>Default steady refresh interval (5 minutes).</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(5);

    /// <summary>Minimum permitted steady refresh interval (30 seconds).</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(30);

    /// <summary>Maximum permitted steady refresh interval (1 day).</summary>
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(1);

    private static readonly int[] FallbackBackoffSeconds = [2, 5, 15, 30, 60];

    private readonly ConfigurableIpResolver resolver;
    private readonly ILogger? logger;
    private readonly CancellationTokenSource stopCts = new();
    private int started;
    private int disposed;
    private Task? loopTask;

    /// <summary>Initializes a new instance of the <see cref="AdvertisedAddressRefresher"/> class.</summary>
    /// <param name="resolver">Target configurable resolver.</param>
    /// <param name="steadyInterval">Explicit steady interval override, or <see langword="null"/> to read from <see cref="IntervalVariable"/>.</param>
    /// <param name="logger">Optional logger.</param>
    public AdvertisedAddressRefresher(ConfigurableIpResolver resolver, TimeSpan? steadyInterval = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        this.resolver = resolver;
        this.SteadyInterval = steadyInterval ?? ParseInterval(Environment.GetEnvironmentVariable(IntervalVariable));
        this.Interval = this.SteadyInterval ?? TimeSpan.Zero;
        this.logger = logger;
    }

    /// <summary>Gets the steady interval as a non-nullable span (<see cref="TimeSpan.Zero"/> when disabled).</summary>
    public TimeSpan Interval { get; }

    /// <summary>Gets the steady refresh interval, or <see langword="null"/> when steady refresh is turned off.</summary>
    public TimeSpan? SteadyInterval { get; }

    /// <summary>
    /// Parses <see cref="IntervalVariable"/>: unset/invalid -> 300s, <c>&lt;= 0</c> -> <see langword="null"/>, else clamped to 30..86400s.
    /// </summary>
    /// <param name="raw">Raw environment variable string.</param>
    /// <returns>Effective steady refresh interval, or <see langword="null"/> if disabled.</returns>
    public static TimeSpan? ParseInterval(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultInterval;
        }

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            return DefaultInterval;
        }

        if (seconds <= 0)
        {
            return null;
        }

        var clamped = Math.Clamp(seconds, (int)MinimumInterval.TotalSeconds, (int)MaximumInterval.TotalSeconds);
        return TimeSpan.FromSeconds(clamped);
    }

    /// <summary>Idempotently starts the background refresh loop.</summary>
    public void Start()
    {
        if (Volatile.Read(ref this.disposed) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref this.started, 1) != 0)
        {
            return;
        }

        this.loopTask = this.RunAsync();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        try
        {
            this.stopCts.Cancel();
        }
        catch
        {
            // Ignore cancel errors.
        }

        this.stopCts.Dispose();
    }

    private async Task RunAsync()
    {
        var token = this.stopCts.Token;
        try
        {
            var backoffIndex = 0;
            while (!token.IsCancellationRequested && this.resolver.IsRefreshable && this.resolver.IsUsingFallback)
            {
                await this.resolver.RefreshAsync(token).ConfigureAwait(false);
                if (!this.resolver.IsUsingFallback)
                {
                    break;
                }

                var waitSeconds = FallbackBackoffSeconds[Math.Min(backoffIndex, FallbackBackoffSeconds.Length - 1)];
                backoffIndex++;
                await Task.Delay(TimeSpan.FromSeconds(waitSeconds), token).ConfigureAwait(false);
            }

            if (this.SteadyInterval is not { } steady || steady <= TimeSpan.Zero)
            {
                return;
            }

            using var timer = new PeriodicTimer(steady);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (!this.resolver.IsRefreshable)
                {
                    continue;
                }

                try
                {
                    await this.resolver.RefreshAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this.logger?.LogDebug(ex, "Periodic advertised address refresh failed.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
