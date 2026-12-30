// <copyright file="CloudflareTunnelConfigHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Result of validating and generating a safe <c>cloudflared</c> ingress YAML (<c>HVR-110-TUNNEL-HELPER</c>).</summary>
public sealed record CloudflareTunnelConfigResult(
    bool Succeeded,
    string? IngressYaml,
    string? ErrorCode,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Deterministic <c>cloudflared</c> ingress YAML generator and validator.
/// Routes public hostnames to HTTP/WebGame ports and strictly refuses to expose PostgreSQL (<c>5432</c>/custom DB port)
/// or internal infrastructure ports.
/// </summary>
public static partial class CloudflareTunnelConfigHelper
{
    private static readonly HashSet<int> ForbiddenInternalPorts = [5432, 56932, 59932, 47390];

    /// <summary>
    /// Validates <paramref name="publicHostname"/> and <paramref name="targetHttpPort"/> (ensuring it is not a DB or internal port)
    /// and generates deterministic <c>cloudflared</c> ingress YAML.
    /// </summary>
    public static CloudflareTunnelConfigResult GenerateIngressYaml(
        string tunnelId,
        string publicHostname,
        int targetHttpPort,
        int? databasePort = null)
    {
        if (string.IsNullOrWhiteSpace(tunnelId) || tunnelId.IndexOfAny(['\r', '\n', ' ']) >= 0)
        {
            return Fail(
                "invalid_tunnel_id",
                "Tunnel ID is required and must not contain whitespace.",
                "Cần Tunnel ID hợp lệ và không chứa khoảng trắng.");
        }

        if (string.IsNullOrWhiteSpace(publicHostname) || !HostnameRegex().IsMatch(publicHostname.Trim()))
        {
            return Fail(
                "invalid_hostname",
                "Public hostname must be a valid DNS domain (e.g. play.example.com).",
                "Tên miền công khai phải hợp lệ (ví dụ play.example.com).");
        }

        if (targetHttpPort < 1024 || targetHttpPort > 65535)
        {
            return Fail(
                "invalid_target_port",
                "Target HTTP port must be in 1024..65535.",
                "Cổng HTTP đích phải nằm trong khoảng 1024..65535.");
        }

        if (ForbiddenInternalPorts.Contains(targetHttpPort) || (databasePort is { } db && targetHttpPort == db))
        {
            return Fail(
                "forbidden_db_or_internal_port",
                string.Create(CultureInfo.InvariantCulture, $"Refused: port {targetHttpPort} is a PostgreSQL/internal service port and must never be exposed via Cloudflare Tunnel."),
                string.Create(CultureInfo.InvariantCulture, $"Từ chối: cổng {targetHttpPort} là cổng PostgreSQL/nội bộ, tuyệt đối không được mở qua Cloudflare Tunnel."));
        }

        var cleanHost = publicHostname.Trim().ToLowerInvariant();
        var cleanTunnel = tunnelId.Trim();

        var yaml = new StringBuilder()
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"tunnel: {cleanTunnel}"))
            .AppendLine("ingress:")
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"  - hostname: {cleanHost}"))
            .AppendLine(string.Create(CultureInfo.InvariantCulture, $"    service: http://127.0.0.1:{targetHttpPort}"))
            .AppendLine("  - service: http_status:404")
            .ToString();

        return new CloudflareTunnelConfigResult(
            Succeeded: true,
            IngressYaml: yaml,
            ErrorCode: null,
            MessageEn: string.Create(CultureInfo.InvariantCulture, $"Generated safe cloudflared ingress for {cleanHost} -> http://127.0.0.1:{targetHttpPort}."),
            MessageVi: string.Create(CultureInfo.InvariantCulture, $"Đã tạo cấu hình cloudflared an toàn cho {cleanHost} -> http://127.0.0.1:{targetHttpPort}."));
    }

    private static CloudflareTunnelConfigResult Fail(string code, string en, string vi) =>
        new(false, null, code, en, vi);

    [GeneratedRegex(@"^(?=.{3,253}$)(?:[a-zA-Z0-9](?:[a-zA-Z0-9\-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex HostnameRegex();
}
