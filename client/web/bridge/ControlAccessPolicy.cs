// <copyright file="ControlAccessPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace HNMO.Web;

/// <summary>Result of evaluating access to a Bridge control API endpoint.</summary>
internal sealed record ControlAccessResult(
    bool Allowed,
    ControlDeviceRole? Role,
    bool ViaHostToken,
    AuthenticatedControlDevice? Device);

/// <summary>
/// Private-network control access policy (i262 Slice 2):
/// keeps <see cref="HostOnly"/> strict for unauthenticated and loopback host-token IPC, and allows
/// bearer-authenticated paired devices arriving from loopback, a verified Tailscale peer, or an
/// explicitly configured trusted private-link proxy CIDR/IP (<c>HostSettings.TrustedControlProxies</c>).
/// Spoofed forwarding headers from untrusted peers are always rejected.
/// </summary>
internal static class ControlAccessPolicy
{
    private static readonly string[] ForwardingHeaders =
    [
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "Forwarded", "X-Real-IP", "CF-Connecting-IP", "True-Client-IP", "Via",
    ];

    public static ControlAccessResult Authorize(
        HttpContext context,
        string expectedHostToken,
        PairedDeviceStore? deviceStore,
        IReadOnlyCollection<string>? trustedProxies,
        ControlDeviceRole minimumRole = ControlDeviceRole.Viewer)
    {
        // Local loopback host-setup.token remains strictly reserved for local IPC (Tray, AdminPanel, CLI, Updater).
        if (HostOnly.HasHostToken(context, expectedHostToken))
        {
            return new ControlAccessResult(true, ControlDeviceRole.Administrator, ViaHostToken: true, Device: null);
        }

        if (deviceStore is null || !IsPrivateNetworkPeer(context, trustedProxies))
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null);
        }

        var bearer = ReadBearerToken(context);
        if (bearer is null)
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null);
        }

        var device = deviceStore.Authenticate(bearer);
        if (device is null)
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null);
        }

        return device.ParsedRole >= minimumRole
            ? new ControlAccessResult(true, device.ParsedRole, ViaHostToken: false, Device: device)
            : new ControlAccessResult(false, device.ParsedRole, ViaHostToken: false, Device: device);
    }

    public static bool IsPrivateNetworkPeer(HttpContext context, IReadOnlyCollection<string>? trustedProxies)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return false;
        }

        var normalizedRemote = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
        var hasForwardingHeaders = HasAnyForwardingHeader(context);

        // 1. Explicitly configured trusted private-link reverse proxy (e.g. dktx private-link proxy).
        // Forwarding headers are only accepted when the direct socket peer matches this allowlist.
        if (IsTrustedPrivateProxy(normalizedRemote, trustedProxies))
        {
            return true;
        }

        // Untrusted peers carrying forwarding headers are always rejected to defeat spoofing.
        if (hasForwardingHeaders)
        {
            return false;
        }

        // 2. Direct loopback peer (with no forwarding headers).
        if (IPAddress.IsLoopback(normalizedRemote))
        {
            return true;
        }

        // 3. Direct verified Tailscale peer (100.64.0.0/10) addressing a Tailscale host (*.ts.net or 100.64.0.0/10).
        if (TailscaleHelper.IsTailscaleIpv4(normalizedRemote) && TailscaleHelper.IsTailscaleHost(context.Request.Host.Host))
        {
            return true;
        }

        return false;
    }

    public static bool IsTrustedPrivateProxy(IPAddress address, IReadOnlyCollection<string>? trustedProxies)
    {
        if (trustedProxies is null || trustedProxies.Count == 0)
        {
            return false;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        foreach (var raw in trustedProxies)
        {
            if (!TryParsePrivateProxyNetwork(raw, out var network))
            {
                continue;
            }

            if (network.Contains(normalized))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryParsePrivateProxyNetwork(string? raw, out IPNetwork network)
    {
        network = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            if (!IPNetwork.TryParse(trimmed, out var parsed))
            {
                return false;
            }

            var baseIp = parsed.BaseAddress.IsIPv4MappedToIPv6 ? parsed.BaseAddress.MapToIPv4() : parsed.BaseAddress;
            // Never allow catch-all or broad public CIDRs (must be private/loopback/CGNAT/ULA and reasonably narrow).
            if (parsed.PrefixLength == 0 || !IsPrivateOrLoopbackAddress(baseIp))
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetwork && parsed.PrefixLength < 8)
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetworkV6 && parsed.PrefixLength < 7)
            {
                return false;
            }

            network = new IPNetwork(baseIp, parsed.PrefixLength);
            return true;
        }

        if (!IPAddress.TryParse(trimmed, out var single))
        {
            return false;
        }

        var normalizedSingle = single.IsIPv4MappedToIPv6 ? single.MapToIPv4() : single;
        if (!IsPrivateOrLoopbackAddress(normalizedSingle))
        {
            return false;
        }

        network = new IPNetwork(normalizedSingle, normalizedSingle.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
        return true;
    }

    private static bool IsPrivateOrLoopbackAddress(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || TailscaleHelper.IsTailscaleIpv4(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            // Unique Local Address fc00::/7.
            return (b[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    private static bool HasAnyForwardingHeader(HttpContext context)
    {
        foreach (var header in ForwardingHeaders)
        {
            if (context.Request.Headers.ContainsKey(header))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ReadBearerToken(HttpContext context)
    {
        var raw = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = raw["Bearer ".Length..].Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }
}
