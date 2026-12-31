// <copyright file="SeasonDiagnosticsCollector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Diagnostics;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;

/// <summary>
/// Collects lightweight per-season tick stopwatch buckets, tick latency samples,
/// and cached OS/process resource metrics for <c>DIAG-AE-01</c>.
/// Designed for zero sampling overhead when not polled.
/// </summary>
public sealed class SeasonDiagnosticsCollector
{
    /// <summary>Canonical bucket key for AI bot ticks.</summary>
    public const string BucketAiBots = "ai_bots";

    /// <summary>Canonical bucket key for active map and monster ticks.</summary>
    public const string BucketActiveMapsMonsters = "active_maps_monsters";

    /// <summary>Canonical bucket key for events, world boss, and item trail work.</summary>
    public const string BucketEventsBossItemTrail = "events_boss_item_trail";

    /// <summary>Canonical bucket key for PostgreSQL query and backup work.</summary>
    public const string BucketPostgresql = "postgresql";

    private const int LatencyRingSize = 64;

    private static readonly string[] CanonicalBuckets =
    [
        BucketAiBots,
        BucketActiveMapsMonsters,
        BucketEventsBossItemTrail,
        BucketPostgresql,
    ];

    private readonly string _realmKey;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<ProcessResourceSample>? _processSampler;
    private readonly ConcurrentDictionary<string, long> _bucketTicks = new(StringComparer.Ordinal);
    private readonly double[] _latencyRing = new double[LatencyRingSize];
    private readonly object _latencyLock = new();
    private readonly object _processCacheLock = new();

    private int _latencyIndex;
    private int _latencyCount;

    private int _realPlayers;
    private int _bots;
    private int _activeMonsters;
    private int _activeMaps;

    private long _kbpsInBits;
    private long _kbpsOutBits;
    private int _connections;
    private int _wsRelayConnections;

    private long _pgCpuBits;
    private int _pgRamMb;
    private int _online = 1;

    private DateTime _lastProcessSampleUtc = DateTime.MinValue;
    private TimeSpan _lastProcessCpuTime = TimeSpan.Zero;
    private ProcessResourceSample _cachedProcessSample;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonDiagnosticsCollector"/> class.
    /// </summary>
    /// <param name="realmKey">Normalized realm key (e.g. <c>s6</c>, <c>s9</c>, <c>classic</c>).</param>
    /// <param name="utcNow">Optional UTC clock for deterministic testing.</param>
    /// <param name="processSampler">Optional process/OS resource sampler for deterministic testing.</param>
    public SeasonDiagnosticsCollector(
        string realmKey,
        Func<DateTime>? utcNow = null,
        Func<ProcessResourceSample>? processSampler = null)
    {
        this._realmKey = string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();
        this._utcNow = utcNow ?? (() => DateTime.UtcNow);
        this._processSampler = processSampler;
        foreach (var bucket in CanonicalBuckets)
        {
            this._bucketTicks.TryAdd(bucket, 0);
        }
    }

    /// <summary>Gets the normalized realm key.</summary>
    public string RealmKey => this._realmKey;

    /// <summary>Marks whether the realm is currently online/reachable.</summary>
    public void SetOnline(bool isOnline) => Volatile.Write(ref this._online, isOnline ? 1 : 0);

    /// <summary>Starts a lightweight stopwatch scope for a subsystem bucket.</summary>
    public BucketScope BeginBucket(string bucketKey) => new(this, bucketKey, Stopwatch.GetTimestamp());

    /// <summary>Records elapsed stopwatch ticks for a subsystem bucket.</summary>
    public void RecordBucketTicks(string bucketKey, long elapsedStopwatchTicks)
    {
        if (string.IsNullOrWhiteSpace(bucketKey) || elapsedStopwatchTicks <= 0)
        {
            return;
        }

        this._bucketTicks.AddOrUpdate(bucketKey, elapsedStopwatchTicks, (_, current) => current + elapsedStopwatchTicks);
    }

    /// <summary>Records a single tick latency sample in milliseconds.</summary>
    public void RecordTickLatency(double latencyMs)
    {
        if (double.IsNaN(latencyMs) || double.IsInfinity(latencyMs) || latencyMs < 0)
        {
            return;
        }

        lock (this._latencyLock)
        {
            this._latencyRing[this._latencyIndex] = latencyMs;
            this._latencyIndex = (this._latencyIndex + 1) % LatencyRingSize;
            if (this._latencyCount < LatencyRingSize)
            {
                this._latencyCount++;
            }
        }
    }

    /// <summary>Updates entity and map counts.</summary>
    public void SetCounts(int realPlayers, int bots, int activeMonsters, int activeMaps)
    {
        Volatile.Write(ref this._realPlayers, Math.Max(0, realPlayers));
        Volatile.Write(ref this._bots, Math.Max(0, bots));
        Volatile.Write(ref this._activeMonsters, Math.Max(0, activeMonsters));
        Volatile.Write(ref this._activeMaps, Math.Max(0, activeMaps));
    }

    /// <summary>Updates network throughput and connection counts.</summary>
    public void SetNetwork(double kbpsIn, double kbpsOut, int connections, int wsRelayConnections)
    {
        Volatile.Write(ref this._kbpsInBits, BitConverter.DoubleToInt64Bits(Math.Max(0.0, kbpsIn)));
        Volatile.Write(ref this._kbpsOutBits, BitConverter.DoubleToInt64Bits(Math.Max(0.0, kbpsOut)));
        Volatile.Write(ref this._connections, Math.Max(0, connections));
        Volatile.Write(ref this._wsRelayConnections, Math.Max(0, wsRelayConnections));
    }

    /// <summary>Updates PostgreSQL CPU and RAM metrics.</summary>
    public void SetPostgres(double cpuPercent, int ramMb)
    {
        Volatile.Write(ref this._pgCpuBits, BitConverter.DoubleToInt64Bits(Math.Clamp(cpuPercent, 0.0, 100.0)));
        Volatile.Write(ref this._pgRamMb, Math.Max(0, ramMb));
    }

    /// <summary>
    /// Builds a lightweight diagnostics snapshot from current in-memory counters and cached OS/process stats.
    /// </summary>
    public SeasonDiagnosticsSnapshotDto CreateSnapshot()
    {
        var now = this._utcNow();
        var isOnline = Volatile.Read(ref this._online) == 1;
        var proc = this.GetCachedProcessSample(now);

        var realPlayers = Volatile.Read(ref this._realPlayers);
        var bots = Volatile.Read(ref this._bots);
        var activeMonsters = Volatile.Read(ref this._activeMonsters);
        var activeMaps = Volatile.Read(ref this._activeMaps);

        var kbpsIn = Math.Round(BitConverter.Int64BitsToDouble(Volatile.Read(ref this._kbpsInBits)), 1);
        var kbpsOut = Math.Round(BitConverter.Int64BitsToDouble(Volatile.Read(ref this._kbpsOutBits)), 1);
        var connections = Volatile.Read(ref this._connections);
        var wsRelayConnections = Volatile.Read(ref this._wsRelayConnections);

        var pgCpu = Math.Round(BitConverter.Int64BitsToDouble(Volatile.Read(ref this._pgCpuBits)), 1);
        var pgRamMb = Volatile.Read(ref this._pgRamMb);

        var (avgLatency, p95Latency) = this.ComputeLatencyStats();
        var hotspots = this.BuildHotspots(bots, activeMonsters, activeMaps, pgCpu, pgRamMb);

        return new SeasonDiagnosticsSnapshotDto
        {
            SchemaVersion = 1,
            RealmKey = this._realmKey,
            SampledAtUtc = now.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Online = isOnline,
            Status = isOnline ? "online" : "offline",
            Cpu = new SeasonDiagnosticsCpuDto
            {
                SeasonPercent = Math.Round(proc.SeasonCpuPercent, 1),
                OsTotalPercent = Math.Round(proc.OsTotalCpuPercent, 1),
            },
            TickLatencyMs = new SeasonDiagnosticsTickLatencyDto
            {
                Avg = Math.Round(avgLatency, 1),
                P95 = Math.Round(p95Latency, 1),
            },
            Memory = new SeasonDiagnosticsMemoryDto
            {
                SeasonRamMb = proc.SeasonRamMb,
                OsRamPercent = Math.Round(proc.OsRamPercent, 1),
            },
            Postgres = new SeasonDiagnosticsPostgresDto
            {
                CpuPercent = pgCpu,
                RamMb = pgRamMb,
            },
            Network = new SeasonDiagnosticsNetworkDto
            {
                KbpsIn = kbpsIn,
                KbpsOut = kbpsOut,
                Connections = connections,
                WsRelayConnections = wsRelayConnections,
            },
            Counts = new SeasonDiagnosticsCountsDto
            {
                RealPlayers = realPlayers,
                Bots = bots,
                ActiveMonsters = activeMonsters,
                ActiveMaps = activeMaps,
            },
            Hotspots = hotspots,
        };
    }

    /// <summary>Creates a clean offline snapshot for a stopped or unreachable realm without throwing.</summary>
    public static SeasonDiagnosticsSnapshotDto CreateOfflineSnapshot(string? realmKey, DateTime? utcNow = null)
    {
        var normalized = string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();
        var now = (utcNow ?? DateTime.UtcNow).ToUniversalTime();
        return new SeasonDiagnosticsSnapshotDto
        {
            SchemaVersion = 1,
            RealmKey = normalized,
            SampledAtUtc = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Online = false,
            Status = "offline",
            Cpu = new SeasonDiagnosticsCpuDto(),
            TickLatencyMs = new SeasonDiagnosticsTickLatencyDto(),
            Memory = new SeasonDiagnosticsMemoryDto(),
            Postgres = new SeasonDiagnosticsPostgresDto(),
            Network = new SeasonDiagnosticsNetworkDto(),
            Counts = new SeasonDiagnosticsCountsDto(),
            Hotspots = [],
        };
    }

    private (double Avg, double P95) ComputeLatencyStats()
    {
        double[] samples;
        lock (this._latencyLock)
        {
            if (this._latencyCount == 0)
            {
                return (0.0, 0.0);
            }

            samples = new double[this._latencyCount];
            Array.Copy(this._latencyRing, samples, this._latencyCount);
        }

        Array.Sort(samples);
        var avg = samples.Average();
        var p95Index = Math.Clamp((int)Math.Ceiling(samples.Length * 0.95) - 1, 0, samples.Length - 1);
        return (avg, samples[p95Index]);
    }

    private List<SeasonDiagnosticsHotspotDto> BuildHotspots(
        int bots,
        int activeMonsters,
        int activeMaps,
        double pgCpu,
        int pgRamMb)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        long grandTotal = 0;
        foreach (var pair in this._bucketTicks)
        {
            if (pair.Value > 0)
            {
                totals[pair.Key] = pair.Value;
                grandTotal += pair.Value;
            }
        }

        if (grandTotal <= 0)
        {
            return [];
        }

        var result = new List<SeasonDiagnosticsHotspotDto>(totals.Count);
        foreach (var (source, ticks) in totals)
        {
            var share = Math.Clamp((int)Math.Round((ticks * 100.0) / grandTotal, MidpointRounding.AwayFromZero), 0, 100);
            if (share <= 0)
            {
                continue;
            }

            var severity = share >= 60 ? "critical" : share >= 25 ? "warn" : "info";
            result.Add(new SeasonDiagnosticsHotspotDto
            {
                Source = source,
                EstimatedTickSharePercent = share,
                Severity = severity,
                Suggestion = BuildLocalizedSuggestion(source, share, bots, activeMonsters, activeMaps, pgCpu, pgRamMb),
            });
        }

        result.Sort((a, b) =>
        {
            var cmp = b.EstimatedTickSharePercent.CompareTo(a.EstimatedTickSharePercent);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Source, b.Source);
        });

        return result;
    }

    private static SeasonDiagnosticsSuggestionDto BuildLocalizedSuggestion(
        string source,
        int sharePercent,
        int bots,
        int activeMonsters,
        int activeMaps,
        double pgCpu,
        int pgRamMb)
    {
        return source switch
        {
            BucketAiBots => bots > 0
                ? new SeasonDiagnosticsSuggestionDto
                {
                    En = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{bots} Bots using ~{sharePercent}% tick load — reduce to {Math.Max(0, bots / 2)} bots."),
                    Vi = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{bots} Bot đang chiếm ~{sharePercent}% tải tick — nên giảm xuống {Math.Max(0, bots / 2)} bot."),
                }
                : new SeasonDiagnosticsSuggestionDto
                {
                    En = string.Create(
                        CultureInfo.InvariantCulture,
                        $"AI bots using ~{sharePercent}% tick load — review bot navigation intervals."),
                    Vi = string.Create(
                        CultureInfo.InvariantCulture,
                        $"AI bot đang chiếm ~{sharePercent}% tải tick — kiểm tra lại chu kỳ điều hướng bot."),
                },
            BucketActiveMapsMonsters => new SeasonDiagnosticsSuggestionDto
            {
                En = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{activeMonsters} active monsters across {activeMaps} maps using ~{sharePercent}% tick load — trim inactive maps."),
                Vi = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{activeMonsters} quái trên {activeMaps} bản đồ đang chiếm ~{sharePercent}% tải tick — nên giảm bớt bản đồ không hoạt động."),
            },
            BucketEventsBossItemTrail => new SeasonDiagnosticsSuggestionDto
            {
                En = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Events, world bosses, and item trail using ~{sharePercent}% tick load — stagger event intervals."),
                Vi = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Sự kiện, boss thế giới và lịch sử vật phẩm chiếm ~{sharePercent}% tải tick — nên giãn cách lịch sự kiện."),
            },
            BucketPostgresql => new SeasonDiagnosticsSuggestionDto
            {
                En = string.Create(
                    CultureInfo.InvariantCulture,
                    $"PostgreSQL queries/backups using ~{sharePercent}% load ({pgCpu:0.0}% CPU, {pgRamMb} MB RAM) — schedule heavy backups off-peak."),
                Vi = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Truy vấn/sao lưu PostgreSQL chiếm ~{sharePercent}% tải ({pgCpu:0.0}% CPU, {pgRamMb} MB RAM) — nên dời sao lưu nặng sang giờ thấp điểm."),
            },
            _ => new SeasonDiagnosticsSuggestionDto
            {
                En = string.Create(CultureInfo.InvariantCulture, $"{source} using ~{sharePercent}% tick load."),
                Vi = string.Create(CultureInfo.InvariantCulture, $"{source} đang chiếm ~{sharePercent}% tải tick."),
            },
        };
    }

    private ProcessResourceSample GetCachedProcessSample(DateTime nowUtc)
    {
        lock (this._processCacheLock)
        {
            if (this._lastProcessSampleUtc != DateTime.MinValue
                && (nowUtc - this._lastProcessSampleUtc) < TimeSpan.FromSeconds(1.5))
            {
                return this._cachedProcessSample;
            }

            if (this._processSampler is not null)
            {
                this._cachedProcessSample = this._processSampler();
                this._lastProcessSampleUtc = nowUtc;
                return this._cachedProcessSample;
            }

            try
            {
                using var proc = Process.GetCurrentProcess();
                var cpuTime = proc.TotalProcessorTime;
                var ramMb = (int)Math.Max(0, proc.WorkingSet64 / (1024L * 1024L));

                double seasonCpuPercent = 0;
                if (this._lastProcessSampleUtc != DateTime.MinValue)
                {
                    var elapsedMs = (nowUtc - this._lastProcessSampleUtc).TotalMilliseconds;
                    if (elapsedMs > 10)
                    {
                        var cpuDeltaMs = (cpuTime - this._lastProcessCpuTime).TotalMilliseconds;
                        var cores = Math.Max(1, Environment.ProcessorCount);
                        seasonCpuPercent = Math.Clamp((cpuDeltaMs / (elapsedMs * cores)) * 100.0, 0.0, 100.0);
                    }
                }

                var gcInfo = GC.GetGCMemoryInfo();
                var totalAvailableBytes = gcInfo.TotalAvailableMemoryBytes;
                var osRamPercent = totalAvailableBytes > 0
                    ? Math.Clamp((proc.WorkingSet64 * 100.0) / totalAvailableBytes, 0.0, 100.0)
                    : 0.0;

                this._lastProcessCpuTime = cpuTime;
                this._lastProcessSampleUtc = nowUtc;
                this._cachedProcessSample = new ProcessResourceSample(
                    SeasonCpuPercent: seasonCpuPercent,
                    OsTotalCpuPercent: seasonCpuPercent,
                    SeasonRamMb: ramMb,
                    OsRamPercent: osRamPercent);
            }
            catch
            {
                this._lastProcessSampleUtc = nowUtc;
            }

            return this._cachedProcessSample;
        }
    }

    /// <summary>Lightweight stopwatch scope for timing a subsystem bucket.</summary>
    public readonly struct BucketScope : IDisposable
    {
        private readonly SeasonDiagnosticsCollector _collector;
        private readonly string _bucketKey;
        private readonly long _startTimestamp;

        internal BucketScope(SeasonDiagnosticsCollector collector, string bucketKey, long startTimestamp)
        {
            this._collector = collector;
            this._bucketKey = bucketKey;
            this._startTimestamp = startTimestamp;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            var elapsed = Stopwatch.GetTimestamp() - this._startTimestamp;
            this._collector.RecordBucketTicks(this._bucketKey, elapsed);
        }
    }
}

/// <summary>Cached OS/process resource sample.</summary>
public readonly record struct ProcessResourceSample(
    double SeasonCpuPercent,
    double OsTotalCpuPercent,
    int SeasonRamMb,
    double OsRamPercent);

/// <summary>Top-level diagnostics snapshot DTO for <c>GET /api/admin/season-diagnostics</c>.</summary>
public sealed class SeasonDiagnosticsSnapshotDto
{
    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the normalized realm key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = "default";

    /// <summary>Gets or sets the UTC ISO-8601 timestamp when the snapshot was sampled.</summary>
    [JsonPropertyName("sampledAtUtc")]
    public string SampledAtUtc { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the realm is online and reachable.</summary>
    [JsonPropertyName("online")]
    public bool Online { get; set; } = true;

    /// <summary>Gets or sets the realm status (<c>online</c> or <c>offline</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "online";

    /// <summary>Gets or sets CPU metrics.</summary>
    [JsonPropertyName("cpu")]
    public SeasonDiagnosticsCpuDto Cpu { get; set; } = new();

    /// <summary>Gets or sets tick latency metrics in milliseconds.</summary>
    [JsonPropertyName("tickLatencyMs")]
    public SeasonDiagnosticsTickLatencyDto TickLatencyMs { get; set; } = new();

    /// <summary>Gets or sets memory metrics.</summary>
    [JsonPropertyName("memory")]
    public SeasonDiagnosticsMemoryDto Memory { get; set; } = new();

    /// <summary>Gets or sets PostgreSQL metrics.</summary>
    [JsonPropertyName("postgres")]
    public SeasonDiagnosticsPostgresDto Postgres { get; set; } = new();

    /// <summary>Gets or sets network throughput and connection metrics.</summary>
    [JsonPropertyName("network")]
    public SeasonDiagnosticsNetworkDto Network { get; set; } = new();

    /// <summary>Gets or sets active entity and map counts.</summary>
    [JsonPropertyName("counts")]
    public SeasonDiagnosticsCountsDto Counts { get; set; } = new();

    /// <summary>Gets or sets hotspots sorted descending by estimated tick share.</summary>
    [JsonPropertyName("hotspots")]
    public List<SeasonDiagnosticsHotspotDto> Hotspots { get; set; } = [];
}

/// <summary>CPU metrics for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsCpuDto
{
    /// <summary>Gets or sets the season process CPU percentage.</summary>
    [JsonPropertyName("seasonPercent")]
    public double SeasonPercent { get; set; }

    /// <summary>Gets or sets the host OS total CPU percentage.</summary>
    [JsonPropertyName("osTotalPercent")]
    public double OsTotalPercent { get; set; }
}

/// <summary>Tick latency metrics for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsTickLatencyDto
{
    /// <summary>Gets or sets the average tick latency in milliseconds.</summary>
    [JsonPropertyName("avg")]
    public double Avg { get; set; }

    /// <summary>Gets or sets the 95th percentile tick latency in milliseconds.</summary>
    [JsonPropertyName("p95")]
    public double P95 { get; set; }
}

/// <summary>Memory metrics for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsMemoryDto
{
    /// <summary>Gets or sets the season process RAM usage in megabytes.</summary>
    [JsonPropertyName("seasonRamMb")]
    public int SeasonRamMb { get; set; }

    /// <summary>Gets or sets the host OS RAM usage percentage.</summary>
    [JsonPropertyName("osRamPercent")]
    public double OsRamPercent { get; set; }
}

/// <summary>PostgreSQL metrics for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsPostgresDto
{
    /// <summary>Gets or sets PostgreSQL CPU percentage.</summary>
    [JsonPropertyName("cpuPercent")]
    public double CpuPercent { get; set; }

    /// <summary>Gets or sets PostgreSQL RAM usage in megabytes.</summary>
    [JsonPropertyName("ramMb")]
    public int RamMb { get; set; }
}

/// <summary>Network throughput and connection metrics for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsNetworkDto
{
    /// <summary>Gets or sets inbound traffic in kbps.</summary>
    [JsonPropertyName("kbpsIn")]
    public double KbpsIn { get; set; }

    /// <summary>Gets or sets outbound traffic in kbps.</summary>
    [JsonPropertyName("kbpsOut")]
    public double KbpsOut { get; set; }

    /// <summary>Gets or sets total active game connections.</summary>
    [JsonPropertyName("connections")]
    public int Connections { get; set; }

    /// <summary>Gets or sets active WebSocket relay connections.</summary>
    [JsonPropertyName("wsRelayConnections")]
    public int WsRelayConnections { get; set; }
}

/// <summary>Entity and map counts for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsCountsDto
{
    /// <summary>Gets or sets the number of real (human) players online.</summary>
    [JsonPropertyName("realPlayers")]
    public int RealPlayers { get; set; }

    /// <summary>Gets or sets the number of AI bots active.</summary>
    [JsonPropertyName("bots")]
    public int Bots { get; set; }

    /// <summary>Gets or sets the number of active monsters.</summary>
    [JsonPropertyName("activeMonsters")]
    public int ActiveMonsters { get; set; }

    /// <summary>Gets or sets the number of active maps.</summary>
    [JsonPropertyName("activeMaps")]
    public int ActiveMaps { get; set; }
}

/// <summary>Hotspot entry for <see cref="SeasonDiagnosticsSnapshotDto"/>.</summary>
public sealed class SeasonDiagnosticsHotspotDto
{
    /// <summary>Gets or sets the subsystem bucket source key.</summary>
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the estimated tick share percentage (0..100).</summary>
    [JsonPropertyName("estimatedTickSharePercent")]
    public int EstimatedTickSharePercent { get; set; }

    /// <summary>Gets or sets the severity (<c>info</c>, <c>warn</c>, or <c>critical</c>).</summary>
    [JsonPropertyName("severity")]
    public string Severity { get; set; } = "info";

    /// <summary>Gets or sets the localized EN/VI actionable suggestion.</summary>
    [JsonPropertyName("suggestion")]
    public SeasonDiagnosticsSuggestionDto Suggestion { get; set; } = new();
}

/// <summary>Bilingual EN/VI suggestion text.</summary>
public sealed class SeasonDiagnosticsSuggestionDto
{
    /// <summary>Gets or sets the English suggestion.</summary>
    [JsonPropertyName("en")]
    public string En { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese suggestion.</summary>
    [JsonPropertyName("vi")]
    public string Vi { get; set; } = string.Empty;
}
