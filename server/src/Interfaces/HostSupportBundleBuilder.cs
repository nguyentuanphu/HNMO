// <copyright file="HostSupportBundleBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Input snapshot for <see cref="HostSupportBundleBuilder"/> (<c>HVR-110-SUPPORT-BUNDLE</c>).</summary>
public sealed record HostSupportBundleInput(
    string Version,
    string OsSummary,
    double RamGb,
    double FreeDiskGb,
    string PortConflictSummary,
    string Pg16PoolSummary,
    string ClockDriftSummary,
    string PackLayoutSummary,
    IEnumerable<string>? RecentLogLines,
    int MaxLogLines = 200);

/// <summary>Deterministic EN/VI support bundle with strict secret/PII redaction.</summary>
public sealed record HostSupportBundleResult(
    string HeaderEn,
    string HeaderVi,
    IReadOnlyList<string> ChecklistEn,
    IReadOnlyList<string> ChecklistVi,
    IReadOnlyList<string> SanitizedLogLines,
    string BundleJson);

/// <summary>
/// Deterministic support diagnostics bundle builder (<c>HVR-110-SUPPORT-BUNDLE</c>):
/// aggregates <c>VERSION</c>, OS/RAM/disk, port conflicts, PG16 pool telemetry, clock drift,
/// pack layout verification, and capped recent log lines, then runs a strict redaction pass
/// scrubbing passwords, PostgreSQL connection strings, JWT/Bearer tokens, Hub API keys, Stripe keys,
/// emails, and non-loopback IPs.
/// </summary>
public static partial class HostSupportBundleBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    [GeneratedRegex(@"(?i)(Host|Server|Data Source|Username|User Id|Password|Pwd)\s*=\s*[^;\r\n]+", RegexOptions.Compiled)]
    private static partial Regex PgConnStringPartRegex();

    [GeneratedRegex(@"(?i)postgres(?:ql)?://[^\s""']+", RegexOptions.Compiled)]
    private static partial Regex PgUriRegex();

    [GeneratedRegex(@"(?i)eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9._~+/=-]{8,}", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?i)\b(?:sk|pk|rk)_(?:live|test)_[A-Za-z0-9]{8,}\b", RegexOptions.Compiled)]
    private static partial Regex StripeKeyRegex();

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|token|apikey|api_key|hub_key|hubkey)\s*[:=]\s*[^\s,;""']+", RegexOptions.Compiled)]
    private static partial Regex SecretKvRegex();

    [GeneratedRegex(@"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?!(?:127\.0\.0\.1|::1)\b)(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled)]
    private static partial Regex NonLoopbackIpv4Regex();

    /// <summary>Builds a redacted support diagnostics bundle.</summary>
    /// <param name="input">Host diagnostics input.</param>
    /// <returns>Deterministic, redacted <see cref="HostSupportBundleResult"/>.</returns>
    public static HostSupportBundleResult Build(HostSupportBundleInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        int cap = Math.Clamp(input.MaxLogLines <= 0 ? 200 : input.MaxLogLines, 1, 1000);
        string version = Scrub(input.Version);
        string os = Scrub(input.OsSummary);
        double ram = double.IsFinite(input.RamGb) && input.RamGb >= 0 ? Math.Round(input.RamGb, 2) : 0;
        double disk = double.IsFinite(input.FreeDiskGb) && input.FreeDiskGb >= 0 ? Math.Round(input.FreeDiskGb, 2) : 0;
        string ports = Scrub(input.PortConflictSummary);
        string pg16 = Scrub(input.Pg16PoolSummary);
        string clock = Scrub(input.ClockDriftSummary);
        string pack = Scrub(input.PackLayoutSummary);

        var logs = (input.RecentLogLines ?? Array.Empty<string>())
            .Where(l => l is not null)
            .TakeLast(cap)
            .Select(Scrub)
            .ToList();

        string headerEn = $"HNMO Support Bundle (v{version}) — secrets & non-loopback IPs redacted.";
        string headerVi = $"Gói chẩn đoán hỗ trợ HNMO (v{version}) — đã ẩn toàn bộ mật khẩu, khóa và IP ngoài loopback.";

        var checklistEn = new List<string>
        {
            $"Version & OS: {version} | {os} ({ram:0.#} GB RAM, {disk:0.#} GB free)",
            $"Ports: {ports}",
            $"PG16 Pool: {pg16}",
            $"Clock Drift: {clock}",
            $"Pack Layout: {pack}",
        };

        var checklistVi = new List<string>
        {
            $"Phiên bản & Hệ điều hành: {version} | {os} ({ram:0.#} GB RAM, trống {disk:0.#} GB)",
            $"Kiểm tra cổng: {ports}",
            $"PG16 Pool: {pg16}",
            $"Lệch giờ hệ thống: {clock}",
            $"Cấu trúc gói: {pack}",
        };

        var payload = new
        {
            headerEn,
            headerVi,
            version,
            osSummary = os,
            ramGb = ram,
            freeDiskGb = disk,
            portConflictSummary = ports,
            pg16PoolSummary = pg16,
            clockDriftSummary = clock,
            packLayoutSummary = pack,
            checklistEn,
            checklistVi,
            recentLogLines = logs,
        };

        string json = JsonSerializer.Serialize(payload, JsonOptions);
        return new HostSupportBundleResult(headerEn, headerVi, checklistEn, checklistVi, logs, json);
    }

    /// <summary>Scrubs all secrets, connection strings, tokens, emails, and non-loopback IPs from a string.</summary>
    /// <param name="raw">Raw text.</param>
    /// <returns>Redacted text.</returns>
    public static string Scrub(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string s = PgUriRegex().Replace(raw.Trim(), "postgresql://[REDACTED]");
        s = PgConnStringPartRegex().Replace(s, "$1=[REDACTED]");
        s = JwtRegex().Replace(s, "[REDACTED_JWT]");
        s = BearerRegex().Replace(s, "$1[REDACTED_TOKEN]");
        s = StripeKeyRegex().Replace(s, "[REDACTED_STRIPE_KEY]");
        s = SecretKvRegex().Replace(s, "$1=[REDACTED]");
        s = EmailRegex().Replace(s, "[REDACTED_EMAIL]");
        s = NonLoopbackIpv4Regex().Replace(s, "[REDACTED_IP]");
        return s;
    }
}
