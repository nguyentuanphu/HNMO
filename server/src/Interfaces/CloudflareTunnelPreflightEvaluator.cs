// <copyright file="CloudflareTunnelPreflightEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>Classified Cloudflare Tunnel preflight failure mode (<c>HVR-110-CLOUDFLARE-TUNNEL-PREFLIGHT</c>).</summary>
public enum TunnelPreflightFailureKind
{
    /// <summary>Mandatory catch-all <c>http_status:404</c> rule is missing.</summary>
    MissingCatchAll404 = 0,

    /// <summary>PostgreSQL port (e.g. 5432) is exposed via tunnel ingress.</summary>
    PgPortExposed = 1,

    /// <summary>Internal admin/bridge port is exposed directly.</summary>
    InternalAdminPortExposed = 2,

    /// <summary>Ingress origin points to a non-loopback address.</summary>
    NonLoopbackOrigin = 3,

    /// <summary>Hostname format is invalid or missing.</summary>
    InvalidHostname = 4,

    /// <summary>No WebSocket-capable HTTP/HTTPS/WS origin rule configured.</summary>
    MissingWebSocketOrigin = 5,
}

/// <summary>Single <c>cloudflared</c> ingress rule entry.</summary>
public sealed record TunnelIngressRule(
    string? Hostname,
    string Service,
    bool SupportsWebSocket = true);

/// <summary>Preflight evaluation result with EN/VI remediation steps.</summary>
public sealed record TunnelPreflightResult(
    bool IsValid,
    IReadOnlyList<TunnelPreflightFailureKind> FailureKinds,
    IReadOnlyList<string> RemediationEn,
    IReadOnlyList<string> RemediationVi);

/// <summary>
/// Deterministic Cloudflare Tunnel preflight evaluator (<c>HVR-110-CLOUDFLARE-TUNNEL-PREFLIGHT</c>):
/// validates <c>cloudflared</c> ingress rules for loopback HTTP/WSS origins, mandatory <c>http_status:404</c> catch-all,
/// zero PostgreSQL (<c>:5432</c>) or internal admin port exposure, and valid hostname format.
/// </summary>
public static partial class CloudflareTunnelPreflightEvaluator
{
    private static readonly int[] ForbiddenInternalPorts = { 5432, 5433, 47390 };

    [GeneratedRegex(@"^(?=.{1,253}$)(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$", RegexOptions.Compiled)]
    private static partial Regex HostnameRegex();

    /// <summary>Validates a list of <c>cloudflared</c> ingress rules.</summary>
    /// <param name="rules">Configured ingress rules in order.</param>
    /// <returns>Deterministic <see cref="TunnelPreflightResult"/>.</returns>
    public static TunnelPreflightResult Evaluate(IEnumerable<TunnelIngressRule>? rules)
    {
        var list = (rules ?? Array.Empty<TunnelIngressRule>()).Where(r => r is not null).ToList();
        var kinds = new List<TunnelPreflightFailureKind>();
        var en = new List<string>();
        var vi = new List<string>();

        if (list.Count == 0 || !string.Equals(list[^1].Service?.Trim(), "http_status:404", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(list[^1].Hostname))
        {
            kinds.Add(TunnelPreflightFailureKind.MissingCatchAll404);
            en.Add("Missing catch-all rule: add final ingress entry with empty hostname and service 'http_status:404'.");
            vi.Add("Thiếu quy tắc catch-all: thêm dòng cuối cùng với hostname trống và service 'http_status:404'.");
        }

        var routedRules = list.Where(r => !string.Equals(r.Service?.Trim(), "http_status:404", StringComparison.OrdinalIgnoreCase)).ToList();
        bool hasWsOrigin = false;

        foreach (var rule in routedRules)
        {
            string host = rule.Hostname?.Trim() ?? string.Empty;
            if (host == "*" || !HostnameRegex().IsMatch(host))
            {
                AddOnce(kinds, en, vi, TunnelPreflightFailureKind.InvalidHostname,
                    $"Invalid or wildcard hostname '{host}'; use an explicit FQDN such as play.example.com.",
                    $"Tên miền không hợp lệ hoặc dùng ký tự đại diện '{host}'; hãy dùng tên miền đầy đủ như play.example.com.");
            }

            if (!Uri.TryCreate(rule.Service?.Trim(), UriKind.Absolute, out var serviceUri))
            {
                AddOnce(kinds, en, vi, TunnelPreflightFailureKind.NonLoopbackOrigin,
                    $"Invalid origin URI '{rule.Service}'; point to http://127.0.0.1:<port>.",
                    $"URI đích không hợp lệ '{rule.Service}'; hãy trỏ về http://127.0.0.1:<port>.");
                continue;
            }

            if (serviceUri.Port == 5432 || serviceUri.Port == 5433)
            {
                AddOnce(kinds, en, vi, TunnelPreflightFailureKind.PgPortExposed,
                    $"PostgreSQL port {serviceUri.Port} must NEVER be exposed through Cloudflare Tunnel.",
                    $"TUYỆT ĐỐI KHÔNG mở cổng PostgreSQL {serviceUri.Port} qua Cloudflare Tunnel.");
            }
            else if (ForbiddenInternalPorts.Contains(serviceUri.Port))
            {
                AddOnce(kinds, en, vi, TunnelPreflightFailureKind.InternalAdminPortExposed,
                    $"Internal admin/helper port {serviceUri.Port} must not be exposed publicly.",
                    $"Không được mở cổng quản trị nội bộ {serviceUri.Port} ra ngoài.");
            }

            if (!IsLoopbackHost(serviceUri.Host))
            {
                AddOnce(kinds, en, vi, TunnelPreflightFailureKind.NonLoopbackOrigin,
                    $"Non-loopback origin '{serviceUri.Host}': bind cloudflared ingress to 127.0.0.1 or localhost.",
                    $"Địa chỉ đích không phải loopback '{serviceUri.Host}': hãy trỏ về 127.0.0.1 hoặc localhost.");
            }

            if (rule.SupportsWebSocket && serviceUri.Scheme is "http" or "https" or "ws" or "wss")
            {
                hasWsOrigin = true;
            }
        }

        if (!hasWsOrigin)
        {
            AddOnce(kinds, en, vi, TunnelPreflightFailureKind.MissingWebSocketOrigin,
                "Missing WebSocket-capable HTTP/WSS origin rule for live Admin/Game traffic.",
                "Thiếu quy tắc origin hỗ trợ WebSocket (HTTP/WSS) cho kết nối trực tiếp.");
        }

        return new TunnelPreflightResult(kinds.Count == 0, kinds, en, vi);
    }

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);

    private static void AddOnce(
        List<TunnelPreflightFailureKind> kinds,
        List<string> en,
        List<string> vi,
        TunnelPreflightFailureKind kind,
        string msgEn,
        string msgVi)
    {
        if (!kinds.Contains(kind))
        {
            kinds.Add(kind);
            en.Add(msgEn);
            vi.Add(msgVi);
        }
    }
}
