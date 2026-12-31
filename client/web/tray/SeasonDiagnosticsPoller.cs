// <copyright file="SeasonDiagnosticsPoller.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace HNMO.Tray;

internal sealed record SeasonCpuMetrics(
    [property: JsonPropertyName("seasonPercent")] double SeasonPercent,
    [property: JsonPropertyName("osTotalPercent")] double OsTotalPercent);

internal sealed record SeasonTickLatencyMetrics(
    [property: JsonPropertyName("avg")] double Avg,
    [property: JsonPropertyName("p95")] double P95);

internal sealed record SeasonMemoryMetrics(
    [property: JsonPropertyName("seasonRamMb")] double SeasonRamMb,
    [property: JsonPropertyName("osRamPercent")] double OsRamPercent);

internal sealed record SeasonPostgresMetrics(
    [property: JsonPropertyName("cpuPercent")] double CpuPercent,
    [property: JsonPropertyName("ramMb")] double RamMb);

internal sealed record SeasonNetworkMetrics(
    [property: JsonPropertyName("kbpsIn")] double KbpsIn,
    [property: JsonPropertyName("kbpsOut")] double KbpsOut,
    [property: JsonPropertyName("connections")] int Connections,
    [property: JsonPropertyName("wsRelayConnections")] int WsRelayConnections);

internal sealed record SeasonEntityCounts(
    [property: JsonPropertyName("realPlayers")] int RealPlayers,
    [property: JsonPropertyName("bots")] int Bots,
    [property: JsonPropertyName("activeMonsters")] int ActiveMonsters,
    [property: JsonPropertyName("activeMaps")] int ActiveMaps);

internal sealed record SeasonHotspotSuggestion(
    [property: JsonPropertyName("en")] string En,
    [property: JsonPropertyName("vi")] string Vi);

internal sealed record SeasonHotspotItem(
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("estimatedTickSharePercent")] double EstimatedTickSharePercent,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("suggestion")] SeasonHotspotSuggestion? Suggestion);

internal sealed record SeasonDiagnosticsSnapshot(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("realmKey")] string RealmKey,
    [property: JsonPropertyName("sampledAtUtc")] string? SampledAtUtc,
    [property: JsonPropertyName("cpu")] SeasonCpuMetrics? Cpu,
    [property: JsonPropertyName("tickLatencyMs")] SeasonTickLatencyMetrics? TickLatencyMs,
    [property: JsonPropertyName("memory")] SeasonMemoryMetrics? Memory,
    [property: JsonPropertyName("postgres")] SeasonPostgresMetrics? Postgres,
    [property: JsonPropertyName("network")] SeasonNetworkMetrics? Network,
    [property: JsonPropertyName("counts")] SeasonEntityCounts? Counts,
    [property: JsonPropertyName("hotspots")] IReadOnlyList<SeasonHotspotItem>? Hotspots);

internal sealed record SeasonDiagnosticsFetchResult(
    bool Ok,
    int? StatusCode,
    SeasonDiagnosticsSnapshot? Snapshot);

/// <summary>
/// Zero-overhead conditional poller for <c>GET /api/admin/season-diagnostics?realm={realmKey}</c>:
/// issues 0 requests when all Season rows are collapsed and polls every 2.5 s only while expanded.
/// </summary>
internal sealed class SeasonDiagnosticsPoller
{
    public const int DefaultPollIntervalMs = 2500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HashSet<string> _expandedRealms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _latestText = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, Task<SeasonDiagnosticsFetchResult>> _fetcher;

    public SeasonDiagnosticsPoller(Func<string, CancellationToken, Task<SeasonDiagnosticsFetchResult>> fetcher)
    {
        this._fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
    }

    public bool HasExpandedRealms => this._expandedRealms.Count > 0;

    public bool IsExpanded(string realmKey)
        => !string.IsNullOrWhiteSpace(realmKey) && this._expandedRealms.Contains(realmKey);

    public string? GetDisplayText(string realmKey)
        => this._latestText.TryGetValue(realmKey, out var text) ? text : null;

    public void SetExpanded(string realmKey, bool expanded)
    {
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return;
        }

        if (expanded)
        {
            this._expandedRealms.Add(realmKey);
        }
        else
        {
            this._expandedRealms.Remove(realmKey);
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> PollExpandedOnceAsync(
        string language,
        CancellationToken cancellationToken = default)
    {
        if (this._expandedRealms.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        string[] realms = this._expandedRealms.ToArray();
        var updated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string realm in realms)
        {
            if (!this._expandedRealms.Contains(realm))
            {
                continue;
            }

            string text;
            try
            {
                var result = await this._fetcher(realm, cancellationToken).ConfigureAwait(false);
                text = result.Ok && result.Snapshot is not null
                    ? FormatSnapshot(result.Snapshot, language)
                    : FormatOfflineOrDenied(realm, result.StatusCode, language);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                text = FormatOfflineOrDenied(realm, statusCode: null, language);
            }

            this._latestText[realm] = text;
            updated[realm] = text;
        }

        return updated;
    }

    public static SeasonDiagnosticsSnapshot? ParseSnapshot(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return element.Deserialize<SeasonDiagnosticsSnapshot>(JsonOptions);
    }

    public static string FormatSnapshot(SeasonDiagnosticsSnapshot snap, string language)
    {
        bool vi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder();

        double seasonCpu = snap.Cpu?.SeasonPercent ?? 0;
        double osCpu = snap.Cpu?.OsTotalPercent ?? 0;
        double tickAvg = snap.TickLatencyMs?.Avg ?? 0;
        double tickP95 = snap.TickLatencyMs?.P95 ?? 0;
        double ramMb = snap.Memory?.SeasonRamMb ?? 0;
        double osRamPct = snap.Memory?.OsRamPercent ?? 0;
        double pgCpu = snap.Postgres?.CpuPercent ?? 0;
        double pgRam = snap.Postgres?.RamMb ?? 0;
        double netIn = snap.Network?.KbpsIn ?? 0;
        double netOut = snap.Network?.KbpsOut ?? 0;
        int conns = snap.Network?.Connections ?? 0;
        int wsConns = snap.Network?.WsRelayConnections ?? 0;
        int realPlayers = snap.Counts?.RealPlayers ?? 0;
        int bots = snap.Counts?.Bots ?? 0;
        int monsters = snap.Counts?.ActiveMonsters ?? 0;
        int maps = snap.Counts?.ActiveMaps ?? 0;

        sb.AppendLine(vi
            ? $"CPU: {seasonCpu:0.0}% (Máy: {osCpu:0.0}%) · Tick: {tickAvg:0.0} ms (p95 {tickP95:0.0} ms)"
            : $"CPU: {seasonCpu:0.0}% (OS: {osCpu:0.0}%) · Tick: {tickAvg:0.0} ms (p95 {tickP95:0.0} ms)");
        sb.AppendLine(vi
            ? $"RAM: {ramMb:0} MB ({osRamPct:0.0}%) · PG16: {pgCpu:0.0}% / {pgRam:0} MB"
            : $"RAM: {ramMb:0} MB ({osRamPct:0.0}%) · PG16: {pgCpu:0.0}% / {pgRam:0} MB");
        sb.AppendLine(vi
            ? $"Mạng: ↓{netIn:0.0} ↑{netOut:0.0} KB/s · Kết nối: {conns} (WS Relay: {wsConns})"
            : $"Network: ↓{netIn:0.0} ↑{netOut:0.0} KB/s · Conn: {conns} (WS Relay: {wsConns})");
        sb.AppendLine(vi
            ? $"Thực thể: {realPlayers} người · {bots} bot · {monsters} quái · {maps} bản đồ"
            : $"Entities: {realPlayers} players · {bots} bots · {monsters} monsters · {maps} maps");

        if (snap.Hotspots is { Count: > 0 })
        {
            var top = snap.Hotspots
                .OrderByDescending(h => h.EstimatedTickSharePercent)
                .Take(2);
            foreach (var h in top)
            {
                string? tip = vi ? (h.Suggestion?.Vi ?? h.Suggestion?.En) : (h.Suggestion?.En ?? h.Suggestion?.Vi);
                if (!string.IsNullOrWhiteSpace(tip))
                {
                    sb.AppendLine($"• [{h.EstimatedTickSharePercent:0}%] {tip}");
                }
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatOfflineOrDenied(string realmKey, int? statusCode, string language)
    {
        bool vi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        if (statusCode is 401 or 403)
        {
            return vi
                ? $"[{realmKey}] Cần đăng nhập quyền Quản trị để xem chẩn đoán."
                : $"[{realmKey}] Admin sign-in required to view diagnostics.";
        }

        return vi
            ? $"[{realmKey}] Season đang dừng hoặc chưa phản hồi chẩn đoán."
            : $"[{realmKey}] Season is offline or diagnostics are unavailable.";
    }
}
