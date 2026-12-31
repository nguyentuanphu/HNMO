// <copyright file="PublicEndpointReachabilityEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>Host network exposure mode (<c>HVR-110-REACHABILITY-CHECK</c>).</summary>
public enum HostExposureMode
{
    /// <summary>Local area network access.</summary>
    Lan = 0,

    /// <summary>Cloudflare Tunnel (<c>cloudflared</c>) reverse proxy.</summary>
    CloudflareTunnel = 1,

    /// <summary>Direct public VPS IP / reverse proxy with open ports.</summary>
    DirectVps = 2,
}

/// <summary>Classified HTTP/HTTPS/WSS reachability probe outcome.</summary>
public enum ReachabilityOutcomeKind
{
    /// <summary>HTTP 200 + TLS + DNS + WebSocket upgrade all succeeded.</summary>
    Healthy200 = 0,

    /// <summary>502 Bad Gateway from upstream proxy/tunnel.</summary>
    BadGateway502 = 1,

    /// <summary>522 Connection Timed Out reaching origin.</summary>
    ConnectionTimedOut522 = 2,

    /// <summary>TLS certificate hostname mismatch or untrusted chain.</summary>
    TlsMismatch = 3,

    /// <summary>HTTP 200 succeeded, but WebSocket (<c>wss://</c>) upgrade was blocked.</summary>
    WssUpgradeBlocked = 4,

    /// <summary>DNS lookup failed (NXDOMAIN).</summary>
    DnsNxDomain = 5,

    /// <summary>Other unexpected HTTP or transport failure.</summary>
    OtherError = 6,
}

/// <summary>Injectable probe snapshot evaluated by <see cref="PublicEndpointReachabilityEvaluator"/>.</summary>
public sealed record EndpointProbeSnapshot(
    HostExposureMode Mode,
    int? HttpStatusCode,
    bool TlsCertificateMatchesHost,
    bool DnsResolved,
    bool WebSocketUpgradeSucceeded,
    string? ErrorDetail = null);

/// <summary>Actionable EN/VI reachability diagnosis.</summary>
public sealed record ReachabilityEvaluationResult(
    ReachabilityOutcomeKind Kind,
    bool IsReachable,
    string FixEn,
    string FixVi);

/// <summary>
/// Deterministic public URL / Cloudflare Tunnel / WebSocket self-check evaluator (<c>HVR-110-REACHABILITY-CHECK</c>):
/// classifies injectable HTTP/HTTPS/WSS probe outcomes into actionable EN + VI host fixes
/// tailored to LAN, Cloudflare Tunnel, and Direct VPS modes.
/// </summary>
public static class PublicEndpointReachabilityEvaluator
{
    /// <summary>Evaluates an injectable probe snapshot into a classified reachability result with EN/VI fixes.</summary>
    /// <param name="probe">Probe snapshot.</param>
    /// <returns>Classified <see cref="ReachabilityEvaluationResult"/>.</returns>
    public static ReachabilityEvaluationResult Evaluate(EndpointProbeSnapshot probe)
    {
        ArgumentNullException.ThrowIfNull(probe);

        if (!probe.DnsResolved)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.DnsNxDomain,
                false,
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "DNS NXDOMAIN: add a CNAME record pointing your hostname to <tunnel-uuid>.cfargotunnel.com in Cloudflare DNS.",
                    HostExposureMode.DirectVps => "DNS NXDOMAIN: add an A/AAAA record pointing your domain to your VPS public IP.",
                    _ => "DNS NXDOMAIN: use the host LAN IP or configure local mDNS/hosts entry.",
                },
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "Lỗi DNS NXDOMAIN: thêm bản ghi CNAME trỏ tên miền về <tunnel-uuid>.cfargotunnel.com trên Cloudflare DNS.",
                    HostExposureMode.DirectVps => "Lỗi DNS NXDOMAIN: thêm bản ghi A/AAAA trỏ tên miền về IP công khai của VPS.",
                    _ => "Lỗi DNS NXDOMAIN: dùng IP LAN của máy chủ hoặc cấu hình tệp hosts/mDNS nội bộ.",
                });
        }

        if (!probe.TlsCertificateMatchesHost)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.TlsMismatch,
                false,
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "TLS mismatch: ensure Cloudflare SSL/TLS mode is Full (Strict) or tunnel ingress matches the origin certificate.",
                    HostExposureMode.DirectVps => "TLS mismatch: renew/reissue the HTTPS certificate for the exact public hostname.",
                    _ => "TLS mismatch: trust the local development certificate or connect via http:// on trusted LAN.",
                },
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "Lỗi chứng chỉ TLS: kiểm tra chế độ SSL/TLS trên Cloudflare hoặc cấu hình ingress khớp tên miền.",
                    HostExposureMode.DirectVps => "Lỗi chứng chỉ TLS: cấp lại chứng chỉ HTTPS khớp chính xác tên miền công khai.",
                    _ => "Lỗi chứng chỉ TLS: tin cậy chứng chỉ nội bộ hoặc dùng http:// trong mạng LAN tin cậy.",
                });
        }

        if (probe.HttpStatusCode == 502)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.BadGateway502,
                false,
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "502 Bad Gateway: cloudflared is online, but the local HNMO web service is not listening on the configured origin port.",
                    HostExposureMode.DirectVps => "502 Bad Gateway: reverse proxy cannot reach the local HNMO backend port; check that HNMO Web is running.",
                    _ => "502 Bad Gateway: local reverse proxy target is down; start the HNMO web server.",
                },
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "Lỗi 502 Bad Gateway: cloudflared đang chạy nhưng dịch vụ web HNMO chưa mở đúng cổng gốc.",
                    HostExposureMode.DirectVps => "Lỗi 502 Bad Gateway: reverse proxy không kết nối được tới cổng HNMO nội bộ; kiểm tra dịch vụ web đã chạy chưa.",
                    _ => "Lỗi 502 Bad Gateway: dịch vụ đích nội bộ chưa chạy; hãy khởi động web HNMO.",
                });
        }

        if (probe.HttpStatusCode == 522)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.ConnectionTimedOut522,
                false,
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "522 Connection Timed Out: cloudflared daemon is disconnected or blocked by outbound firewall.",
                    HostExposureMode.DirectVps => "522 Connection Timed Out: VPS firewall/security group is blocking inbound TCP 443/80.",
                    _ => "522 Connection Timed Out: local Windows/Linux firewall is blocking the LAN port.",
                },
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "Lỗi 522 Timeout: dịch vụ cloudflared bị ngắt kết nối hoặc tường lửa chặn chiều ra.",
                    HostExposureMode.DirectVps => "Lỗi 522 Timeout: tường lửa VPS đang chặn cổng vào TCP 443/80.",
                    _ => "Lỗi 522 Timeout: tường lửa Windows/Linux đang chặn cổng trong mạng LAN.",
                });
        }

        if (probe.HttpStatusCode == 200 && !probe.WebSocketUpgradeSucceeded)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.WssUpgradeBlocked,
                false,
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "WSS upgrade blocked: enable WebSockets in Cloudflare Network settings and forward Upgrade/Connection headers.",
                    HostExposureMode.DirectVps => "WSS upgrade blocked: configure Nginx/Caddy to pass 'Upgrade' and 'Connection: upgrade' headers for /ws.",
                    _ => "WSS upgrade blocked: ensure local proxy forwards WebSocket Upgrade headers.",
                },
                probe.Mode switch
                {
                    HostExposureMode.CloudflareTunnel => "Chặn nâng cấp WebSocket (WSS): bật WebSockets trong Cloudflare Network và chuyển tiếp header Upgrade/Connection.",
                    HostExposureMode.DirectVps => "Chặn nâng cấp WebSocket (WSS): cấu hình Nginx/Caddy chuyển tiếp header 'Upgrade' và 'Connection: upgrade'.",
                    _ => "Chặn nâng cấp WebSocket (WSS): kiểm tra proxy nội bộ đã chuyển tiếp header WebSocket chưa.",
                });
        }

        if (probe.HttpStatusCode == 200 && probe.WebSocketUpgradeSucceeded)
        {
            return new ReachabilityEvaluationResult(
                ReachabilityOutcomeKind.Healthy200,
                true,
                $"Endpoint reachable (200 OK + WSS ready) in {probe.Mode} mode.",
                $"Kết nối công khai ổn định (200 OK + WSS sẵn sàng) ở chế độ {probe.Mode}.");
        }

        return new ReachabilityEvaluationResult(
            ReachabilityOutcomeKind.OtherError,
            false,
            $"Endpoint probe failed (HTTP {probe.HttpStatusCode?.ToString() ?? "none"}): {probe.ErrorDetail ?? "check service logs"}.",
            $"Kiểm tra kết nối thất bại (HTTP {probe.HttpStatusCode?.ToString() ?? "none"}): {probe.ErrorDetail ?? "kiểm tra nhật ký dịch vụ"}.");
    }
}
