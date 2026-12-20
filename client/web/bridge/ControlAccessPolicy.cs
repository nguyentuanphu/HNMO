// <copyright file="ControlAccessPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace HNMO.Web;

/// <summary>Structured reason returned when <see cref="ControlAccessPolicy.Authorize"/> denies a request.</summary>
internal enum ControlAccessDenyReason
{
    None = 0,
    ForbiddenPeer,
    Unauthorized,
    InsufficientRole,
}

/// <summary>Result of evaluating access to a Bridge control API endpoint.</summary>
internal sealed record ControlAccessResult(
    bool Allowed,
    ControlDeviceRole? Role,
    bool ViaHostToken,
    AuthenticatedControlDevice? Device,
    ControlAccessDenyReason DenyReason = ControlAccessDenyReason.None);

/// <summary>
/// Private-network control access policy (i262 Slice 2):
/// keeps <see cref="HostOnly"/> strict for unauthenticated and loopback host-token IPC, and allows
/// bearer-authenticated paired devices arriving from loopback, a verified Tailscale peer, or an
/// explicitly configured trusted private-link proxy CIDR/IP (<c>HostSettings.TrustedControlProxies</c>).
/// Spoofed forwarding headers from untrusted peers are always rejected.
/// </summary>
internal static class ControlAccessPolicy
{
    /// <summary>
    /// <see cref="HttpContext.Items"/> key populated before <c>UseForwardedHeaders</c> so access checks always inspect
    /// the direct socket peer IP rather than a rewritten forwarded client address.
    /// </summary>
    public const string RawRemoteIpItemKey = "HNMO.RawRemoteIpAddress";

    /// <summary>Optional environment variable overriding <see cref="HostSettings.ManagementControlPort"/>.</summary>
    public const string ManagementPortEnvironmentVariable = "HNMO_MANAGEMENT_PORT";

    private static readonly string[] ForwardingHeaders =
    [
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto",
        "X-Original-For", "X-Original-Host", "X-Original-Proto",
        "Forwarded", "X-Real-IP", "CF-Connecting-IP", "True-Client-IP", "Via",
    ];

    /// <summary>
    /// Resolves the optional dedicated management listener port from <see cref="ManagementPortEnvironmentVariable"/>
    /// or <paramref name="settings"/>. Returns <c>0</c> when disabled, or <c>-1</c> when misconfigured (fail closed).
    /// </summary>
    public static int ResolveManagementControlPort(HostSettings? settings, string? envOverride = null)
    {
        var rawEnv = envOverride ?? Environment.GetEnvironmentVariable(ManagementPortEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(rawEnv))
        {
            return int.TryParse(rawEnv.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                && parsed is >= 0 and <= 65535
                    ? parsed
                    : -1;
        }

        if (settings is not null)
        {
            return settings.ManagementControlPort is >= 0 and <= 65535 ? settings.ManagementControlPort : -1;
        }

        return 0;
    }

    /// <summary>
    /// Enforces the optional dedicated management listener port check. Returns <see langword="true"/> when
    /// disabled (<c>null</c> or <c>0</c>), <see langword="false"/> when misconfigured (<c>&lt; 0</c>), and
    /// otherwise requires <c>context.Connection.LocalPort == managementPort</c>.
    /// </summary>
    public static bool IsManagementPortAllowed(HttpContext context, int? managementPort)
    {
        if (managementPort is null or 0)
        {
            return true;
        }

        if (managementPort < 0)
        {
            return false;
        }

        return context.Connection.LocalPort == managementPort.Value;
    }

    public static ControlAccessResult Authorize(
        HttpContext context,
        string expectedHostToken,
        PairedDeviceStore? deviceStore,
        IReadOnlyCollection<string>? trustedProxies,
        ControlDeviceRole minimumRole = ControlDeviceRole.Viewer,
        IReadOnlyCollection<string>? managementAllowedPeers = null,
        int? managementPort = null)
    {
        // Local loopback host-setup.token remains strictly reserved for local IPC (Tray, AdminPanel, CLI, Updater).
        if (HostOnly.HasHostToken(context, expectedHostToken))
        {
            return new ControlAccessResult(true, ControlDeviceRole.Administrator, ViaHostToken: true, Device: null, ControlAccessDenyReason.None);
        }

        if (!IsManagementPortAllowed(context, managementPort))
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null, ControlAccessDenyReason.ForbiddenPeer);
        }

        if (deviceStore is null || !IsPrivateNetworkPeer(context, trustedProxies, managementAllowedPeers))
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null, ControlAccessDenyReason.ForbiddenPeer);
        }

        var bearer = ReadBearerToken(context);
        if (bearer is null)
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null, ControlAccessDenyReason.Unauthorized);
        }

        var device = deviceStore.Authenticate(bearer);
        if (device is null)
        {
            return new ControlAccessResult(false, null, ViaHostToken: false, Device: null, ControlAccessDenyReason.Unauthorized);
        }

        return device.ParsedRole >= minimumRole
            ? new ControlAccessResult(true, device.ParsedRole, ViaHostToken: false, Device: device, ControlAccessDenyReason.None)
            : new ControlAccessResult(false, device.ParsedRole, ViaHostToken: false, Device: device, ControlAccessDenyReason.InsufficientRole);
    }

    public static bool IsPrivateNetworkPeer(
        HttpContext context,
        IReadOnlyCollection<string>? trustedProxies,
        IReadOnlyCollection<string>? managementAllowedPeers = null)
    {
        var remoteIp = context.Items.TryGetValue(RawRemoteIpItemKey, out var rawObj) && rawObj is IPAddress rawIp
            ? rawIp
            : context.Connection.RemoteIpAddress;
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

        // 3. Explicit owner/management peer allowlist (no forwarding headers).
        if (IsTrustedPrivateProxy(normalizedRemote, managementAllowedPeers))
        {
            return true;
        }

        // 4. When either explicit allowlist is configured, disable blanket Tailscale 100.64.0.0/10 access so
        //    players sharing a private game network cannot reach management endpoints.
        if (HasAnyConfiguredEntry(trustedProxies) || HasAnyConfiguredEntry(managementAllowedPeers))
        {
            return false;
        }

        // 5. Default (no explicit allowlist configured): direct verified Tailscale peer (100.64.0.0/10)
        //    addressing a Tailscale host (*.ts.net or 100.64.0.0/10).
        if (TailscaleHelper.IsTailscaleIpv4(normalizedRemote) && TailscaleHelper.IsTailscaleHost(context.Request.Host.Host))
        {
            return true;
        }

        return false;
    }

    private static bool HasAnyConfiguredEntry(IReadOnlyCollection<string>? entries)
        => entries is not null && entries.Any(s => !string.IsNullOrWhiteSpace(s));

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

    /// <summary>
    /// Adds validated private-network entries from <c>HostSettings.TrustedControlProxies</c> to
    /// <paramref name="options"/>, rejecting catch-all and public ranges and normalizing IPv4-mapped IPv6 CIDRs.
    /// </summary>
    public static void ApplyTrustedControlProxies(ForwardedHeadersOptions options, IEnumerable<string>? trustedProxies)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (trustedProxies is null)
        {
            return;
        }

        foreach (var raw in trustedProxies)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (trimmed.Contains('/', StringComparison.Ordinal))
            {
                if (TryParsePrivateProxyNetwork(trimmed, out var network))
                {
                    options.KnownIPNetworks.Add(network);
                }
            }
            else if (TryParsePrivateProxyNetwork(trimmed, out var singleNet))
            {
                options.KnownProxies.Add(singleNet.BaseAddress);
            }
        }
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

            IPAddress baseIp;
            int prefixLength;
            if (parsed.BaseAddress.IsIPv4MappedToIPv6)
            {
                // A mapped IPv6 prefix shorter than /96 spans beyond the IPv4 space (::ffff:0.0.0.0/96).
                if (parsed.PrefixLength < 96)
                {
                    return false;
                }

                baseIp = parsed.BaseAddress.MapToIPv4();
                prefixLength = parsed.PrefixLength - 96;
            }
            else
            {
                baseIp = parsed.BaseAddress;
                prefixLength = parsed.PrefixLength;
            }

            var maxPrefix = baseIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            // Never allow catch-all or broad public CIDRs (must be private/loopback/CGNAT/ULA and reasonably narrow).
            if (prefixLength <= 0 || prefixLength > maxPrefix || !IsPrivateOrLoopbackAddress(baseIp))
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetwork && prefixLength < 8)
            {
                return false;
            }

            if (baseIp.AddressFamily == AddressFamily.InterNetworkV6 && prefixLength < 7)
            {
                return false;
            }

            network = new IPNetwork(baseIp, prefixLength);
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
