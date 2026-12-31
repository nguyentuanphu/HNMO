// <copyright file="HubOfflineResilienceClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

/// <summary>Reachability status of the remote HNMO Hub.</summary>
public enum HubProbeStatus
{
    /// <summary>Hub responded successfully.</summary>
    Online = 0,

    /// <summary>Hub could not be reached (DNS/network failure).</summary>
    OfflineUnreachable = 1,

    /// <summary>Hub returned HTTP 5xx.</summary>
    OfflineServerError = 2,

    /// <summary>Hub request exceeded the bounded timeout.</summary>
    OfflineTimeout = 3,
}

/// <summary>
/// Snapshot of Hub reachability with cached last-known state and EN/VI offline-mode indicator (<c>HVR-110-OFFLINE-RESILIENCE</c>).
/// </summary>
public sealed record HubReachabilitySnapshot(
    HubProbeStatus Status,
    string? CachedPayloadJson,
    DateTimeOffset? CachedAtUtc,
    int? HttpStatusCode,
    string IndicatorEn,
    string IndicatorVi)
{
    /// <summary>Gets a value indicating whether the host is operating in offline fallback mode.</summary>
    public bool IsOffline => this.Status != HubProbeStatus.Online;
}

/// <summary>
/// Non-blocking, bounded-timeout client wrapper for Host-to-Hub calls that guarantees zero startup crash
/// and preserves cached last-known state with EN/VI offline indicators when <c>hnmo.au</c> is unreachable.
/// </summary>
public sealed class HubOfflineResilienceClient
{
    private readonly object _cacheLock = new();
    private readonly TimeProvider _timeProvider;
    private string? _cachedPayloadJson;
    private DateTimeOffset? _cachedAtUtc;

    /// <summary>Initializes a new instance of the <see cref="HubOfflineResilienceClient"/> class.</summary>
    /// <param name="requestTimeout">Bounded per-request timeout (defaults to 5 seconds; clamped to 100ms..15s).</param>
    /// <param name="timeProvider">Optional clock override.</param>
    public HubOfflineResilienceClient(TimeSpan? requestTimeout = null, TimeProvider? timeProvider = null)
    {
        var timeout = requestTimeout ?? TimeSpan.FromSeconds(5);
        if (timeout < TimeSpan.FromMilliseconds(100))
        {
            timeout = TimeSpan.FromMilliseconds(100);
        }
        else if (timeout > TimeSpan.FromSeconds(15))
        {
            timeout = TimeSpan.FromSeconds(15);
        }

        this.RequestTimeout = timeout;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the bounded per-request timeout.</summary>
    public TimeSpan RequestTimeout { get; }

    /// <summary>
    /// Probes <paramref name="endpointUrl"/> with bounded timeout, catching DNS, HTTP 5xx, and timeout failures
    /// without throwing and returning cached last-known state plus EN/VI offline-mode indicators.
    /// </summary>
    public async Task<HubReachabilitySnapshot> ProbeAsync(
        HttpClient client,
        string endpointUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointUrl);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(this.RequestTimeout);

        try
        {
            using var response = await client.GetAsync(endpointUrl, timeoutCts.Token).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code >= 500)
            {
                return this.BuildOfflineSnapshot(
                    HubProbeStatus.OfflineServerError,
                    code,
                    $"Offline mode — Hub returned HTTP {code}. Using cached local state.",
                    $"Chế độ ngoại tuyến — Hub trả về lỗi HTTP {code}. Đang dùng trạng thái đã lưu cục bộ.");
            }

            if (response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var now = this._timeProvider.GetUtcNow();
                lock (this._cacheLock)
                {
                    this._cachedPayloadJson = body;
                    this._cachedAtUtc = now;
                }

                return new HubReachabilitySnapshot(
                    Status: HubProbeStatus.Online,
                    CachedPayloadJson: body,
                    CachedAtUtc: now,
                    HttpStatusCode: code,
                    IndicatorEn: "Connected to HNMO Hub.",
                    IndicatorVi: "Đã kết nối HNMO Hub.");
            }

            return this.BuildOfflineSnapshot(
                HubProbeStatus.OfflineUnreachable,
                code,
                $"Offline mode — Hub returned HTTP {code}. Using cached local state.",
                $"Chế độ ngoại tuyến — Hub trả về HTTP {code}. Đang dùng trạng thái đã lưu cục bộ.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return this.BuildOfflineSnapshot(
                HubProbeStatus.OfflineTimeout,
                null,
                "Offline mode — Hub request timed out. Using cached local state.",
                "Chế độ ngoại tuyến — Kết nối tới Hub quá thời gian chờ. Đang dùng trạng thái đã lưu cục bộ.");
        }
        catch (HttpRequestException)
        {
            return this.BuildOfflineSnapshot(
                HubProbeStatus.OfflineUnreachable,
                null,
                "Offline mode — Hub is unreachable. Using cached local state.",
                "Chế độ ngoại tuyến — Không kết nối được Hub. Đang dùng trạng thái đã lưu cục bộ.");
        }
    }

    private HubReachabilitySnapshot BuildOfflineSnapshot(
        HubProbeStatus status,
        int? httpStatusCode,
        string indicatorEn,
        string indicatorVi)
    {
        lock (this._cacheLock)
        {
            return new HubReachabilitySnapshot(
                Status: status,
                CachedPayloadJson: this._cachedPayloadJson,
                CachedAtUtc: this._cachedAtUtc,
                HttpStatusCode: httpStatusCode,
                IndicatorEn: indicatorEn,
                IndicatorVi: indicatorVi);
        }
    }
}
