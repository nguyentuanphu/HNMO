// <copyright file="PhonePlayNetwork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

/// <summary>
/// Shared discovery and URL-building rules for "Play on Phone" across the server bridge, launcher, and Admin Panel.
/// </summary>
public static class PhonePlayNetwork
{
    /// <summary>Address kind for the host's home Wi-Fi/LAN network.</summary>
    public const string HomeKind = "home";

    /// <summary>Address kind for the host's Tailscale network.</summary>
    public const string TailscaleKind = "tailscale";

    /// <summary>Address kind for the host's configured public domain or IP.</summary>
    public const string PublicKind = "public";

    /// <summary>Address kind for the host's configured tunnel or custom HTTPS URL.</summary>
    public const string TunnelKind = "tunnel";

    /// <summary>Empty reason when <c>phone-play</c> is disabled by host rules.</summary>
    public const string EmptyReasonPhonePlayDisabled = "phone-play-disabled";

    /// <summary>Empty reason when the configured public address is invalid.</summary>
    public const string EmptyReasonInvalidPublicAddress = "invalid-public-address";

    /// <summary>Empty reason when the public address is loopback/unspecified and no usable LAN or shown Tailscale address exists.</summary>
    public const string EmptyReasonNoUsableFallback = "no-usable-fallback";

    // Private network programs: their address only works for people who joined the same private network.
    private static readonly string[] PrivateNetworkPrograms =
        ["tailscale", "zerotier", "radmin", "hamachi", "wireguard", "wintun", "openvpn", "tap-windows", "vpn", "nordlynx", "cloudflare warp", "netbird"];

    // Cards for virtual computers on this one; other computers can't reach them.
    private static readonly string[] VirtualCards = ["virtualbox", "vmware", "vethernet", "hyper-v virtual", "docker", "virbr", "podman"];

    /// <summary>Finds the address of this computer in the home network.</summary>
    /// <returns>The address, or <see langword="null"/> if this computer is not on a home network.</returns>
    public static IPAddress? FindHomeNetworkAddress()
    {
        try
        {
            return ChooseHomeNetworkAddress(ReadHomeNetworkCards(NetworkInterface.GetAllNetworkInterfaces()));
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <summary>Chooses the address of the home network: the card leading to the router, never a private network program.</summary>
    /// <param name="cards">The addresses of the network cards.</param>
    /// <returns>The chosen IPv4 address, or <see langword="null"/> if none is suitable.</returns>
    public static IPAddress? ChooseHomeNetworkAddress(IEnumerable<HomeNetworkCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(c.Address)
                && !c.Address.Equals(IPAddress.Any)
                && c.Address.GetAddressBytes() is not [169, 254, ..]
                && !HostSettingsValidator.IsTailscaleIpv4(c.Address)
                && !IsTunnel(c.Type)
                && !Names(c, PrivateNetworkPrograms))
            .OrderBy(c => Names(c, VirtualCards))
            .ThenByDescending(c => c.HasRouter)
            .ThenByDescending(c => IsCableOrWifi(c.Type))
            .ThenByDescending(c => IsHomeRange(c.Address))
            .FirstOrDefault()?.Address;
    }

    /// <summary>Reads the addresses of operational non-loopback cards, skipping individual cards that fail to query.</summary>
    /// <param name="cards">The network cards to inspect.</param>
    /// <returns>The card descriptors.</returns>
    public static List<HomeNetworkCard> ReadHomeNetworkCards(IEnumerable<NetworkInterface> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var result = new List<HomeNetworkCard>();
        foreach (var card in cards)
        {
            try
            {
                if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                var properties = card.GetIPProperties();
                var hasRouter = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                result.AddRange(properties.UnicastAddresses.Select(a => new HomeNetworkCard(a.Address, $"{card.Name} {card.Description}", card.NetworkInterfaceType, hasRouter)));
            }
            catch (Exception)
            {
                // A card can disappear or refuse while it is read.
            }
        }

        return result;
    }

    /// <summary>Finds an active Tailscale IPv4 address (<c>100.64.0.0/10</c>) on this computer.</summary>
    /// <returns>The Tailscale IPv4 string, or <see langword="null"/> if none is active.</returns>
    public static string? FindLocalTailscaleIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                foreach (var unicast in ni.GetIPProperties().UnicastAddresses)
                {
                    if (HostSettingsValidator.IsTailscaleIpv4(unicast.Address))
                    {
                        var ip = unicast.Address.IsIPv4MappedToIPv6 ? unicast.Address.MapToIPv4() : unicast.Address;
                        return ip.ToString();
                    }
                }
            }
        }
        catch
        {
            // Ignore enumeration failures in restricted environments.
        }

        return null;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="hostOrAddress"/> is empty, <c>localhost</c>, any loopback IP,
    /// or an unspecified address (<c>0.0.0.0</c>, <c>::</c>) that a phone cannot use to reach the host.
    /// </summary>
    /// <param name="hostOrAddress">The configured public address, host name, or URL.</param>
    /// <returns><see langword="true"/> if empty, loopback, or unspecified; otherwise <see langword="false"/>.</returns>
    public static bool IsLoopbackOrUnspecifiedHost(string? hostOrAddress)
    {
        if (string.IsNullOrWhiteSpace(hostOrAddress))
        {
            return true;
        }

        var candidate = hostOrAddress.Trim();
        if (candidate.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(candidate, UriKind.Absolute, out var absolute))
        {
            candidate = absolute.Host;
        }

        var unbracketed = candidate.Trim('[', ']').TrimEnd('.');
        if (IsLocalhostNameOrLoopbackIp(unbracketed))
        {
            return true;
        }

        if (Uri.TryCreate($"http://{candidate}", UriKind.Absolute, out var withScheme))
        {
            return IsLocalhostNameOrLoopbackIp(withScheme.Host.Trim('[', ']').TrimEnd('.'));
        }

        return false;
    }

    /// <summary>Creates HTTP URLs for non-loopback home and Tailscale IP addresses, matching launcher <c>PhonePlay.Create</c>.</summary>
    /// <param name="webPort">The web game HTTP port.</param>
    /// <param name="homeAddress">The home network address, if any.</param>
    /// <param name="tailscaleAddress">The Tailscale address, if any.</param>
    /// <returns>The non-loopback targets in home-first order.</returns>
    public static IReadOnlyList<PhonePlayTarget> CreateAddressUrls(int webPort, string? homeAddress, string? tailscaleAddress)
    {
        var result = new List<PhonePlayTarget>(2);
        if (TryCreateAddressUrl(homeAddress, webPort, out var homeUrl))
        {
            result.Add(new(HomeKind, homeUrl));
        }

        if (TryCreateAddressUrl(tailscaleAddress, webPort, out var tailscaleUrl))
        {
            result.Add(new(TailscaleKind, tailscaleUrl));
        }

        return result;
    }

    /// <summary>Formats a single non-loopback, non-unspecified IP address into its HTTP phone play URL.</summary>
    /// <param name="rawAddress">The IP address string.</param>
    /// <param name="webPort">The web game HTTP port.</param>
    /// <param name="url">The formatted URL when valid.</param>
    /// <returns><see langword="true"/> if formatted; otherwise <see langword="false"/>.</returns>
    public static bool TryCreateAddressUrl(string? rawAddress, int webPort, out string url)
    {
        url = string.Empty;
        if (webPort is < 1 or > 65535 || string.IsNullOrWhiteSpace(rawAddress))
        {
            return false;
        }

        var trimmed = rawAddress.Trim().Trim('[', ']');
        if (!IPAddress.TryParse(trimmed, out var parsed))
        {
            return false;
        }

        var ip = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        var formattedHost = ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        url = $"http://{formattedHost}{(webPort == 80 ? string.Empty : ":" + webPort)}/";
        return true;
    }

    /// <summary>Validates an HTTP or HTTPS URL without credentials or whitespace.</summary>
    /// <param name="value">The candidate URL.</param>
    /// <param name="normalized">The normalized absolute URL when valid.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool TryValidateHttpUrl(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        normalized = uri.AbsoluteUri;
        return true;
    }

    /// <summary>Resolves the playable phone URLs shown on the Admin Panel Host Profile page.</summary>
    /// <param name="publicAddress">The configured <see cref="HostSettings.PublicAddress"/>.</param>
    /// <param name="tunnelUrl">The configured custom tunnel/public URL.</param>
    /// <param name="isAutoTunnelAllowed">Whether custom tunnel URLs are allowed.</param>
    /// <param name="webPort">The configured web port.</param>
    /// <param name="isPhonePlayAllowed">Whether <c>phone-play</c> is allowed by host rules.</param>
    /// <param name="showTailscaleToPlayers">Whether <see cref="HostSettings.ShowTailscaleToPlayers"/> is enabled.</param>
    /// <param name="isTailscaleAllowed">Whether <c>tailscale</c> is allowed by host rules.</param>
    /// <param name="findHomeAddress">Optional test override for home-network address discovery.</param>
    /// <param name="findTailscaleAddress">Optional test override for Tailscale address discovery.</param>
    /// <returns>The resolved phone-play targets and diagnostic reason if empty.</returns>
    public static HostProfileResolution ResolveHostProfilePhoneReach(
        string? publicAddress,
        string? tunnelUrl,
        bool isAutoTunnelAllowed,
        int webPort,
        bool isPhonePlayAllowed,
        bool showTailscaleToPlayers,
        bool isTailscaleAllowed,
        Func<string?>? findHomeAddress = null,
        Func<string?>? findTailscaleAddress = null)
    {
        var effectivePort = webPort is >= 1 and <= 65535 ? webPort : 8080;
        if (!isPhonePlayAllowed)
        {
            return new([], false, EmptyReasonPhonePlayDisabled, false);
        }

        var trimmedTunnel = tunnelUrl?.Trim() ?? string.Empty;
        if (isAutoTunnelAllowed && trimmedTunnel.Length > 0 && TryValidateHttpUrl(trimmedTunnel, out var normalizedTunnel))
        {
            return new([new(TunnelKind, normalizedTunnel)], false, string.Empty, false);
        }

        var addr = publicAddress?.Trim() ?? string.Empty;
        if (!IsLoopbackOrUnspecifiedHost(addr))
        {
            if (addr.Any(char.IsWhiteSpace) || addr.Contains('@', StringComparison.Ordinal))
            {
                return new([], false, EmptyReasonInvalidPublicAddress, false);
            }

            var formattedHost = addr.Contains(':', StringComparison.Ordinal) && !addr.StartsWith('[') ? $"[{addr}]" : addr;
            var candidate = effectivePort == 80 ? $"http://{formattedHost}/" : $"http://{formattedHost}:{effectivePort}/";
            return TryValidateHttpUrl(candidate, out var normalizedPublic)
                ? new([new(PublicKind, normalizedPublic)], false, string.Empty, false)
                : new([], false, EmptyReasonInvalidPublicAddress, false);
        }

        var rawHome = (findHomeAddress ?? (() => FindHomeNetworkAddress()?.ToString()))();
        var rawTailscale = isTailscaleAllowed ? (findTailscaleAddress ?? FindLocalTailscaleIpv4)() : null;
        var hasDetectedTailscale = TryCreateAddressUrl(rawTailscale, effectivePort, out _);
        var targets = CreateAddressUrls(effectivePort, rawHome, showTailscaleToPlayers ? rawTailscale : null);
        return targets.Count > 0
            ? new(targets, true, string.Empty, !showTailscaleToPlayers && hasDetectedTailscale)
            : new([], true, EmptyReasonNoUsableFallback, !showTailscaleToPlayers && hasDetectedTailscale);
    }

    private static bool IsLocalhostNameOrLoopbackIp(string host)
    {
        if (host.Length == 0)
        {
            return true;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(host, out var parsed))
        {
            var ip = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
            return IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any);
        }

        return false;
    }

    private static bool Names(HomeNetworkCard card, string[] words) =>
        words.Any(w => card.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static bool IsTunnel(NetworkInterfaceType type) =>
        type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp;

    private static bool IsCableOrWifi(NetworkInterfaceType type) =>
        type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Wireless80211;

    private static bool IsHomeRange(IPAddress address) =>
        address.GetAddressBytes() is [192, 168, ..] or [10, ..] or [172, >= 16 and <= 31, ..];

    /// <summary>One address of a network card inspected during home-network discovery.</summary>
    /// <param name="Address">The IP address.</param>
    /// <param name="Name">The name and description of the network card.</param>
    /// <param name="Type">The network interface type.</param>
    /// <param name="HasRouter">Whether the card has a default IPv4 gateway.</param>
    public sealed record HomeNetworkCard(IPAddress Address, string Name, NetworkInterfaceType Type, bool HasRouter);

    /// <summary>A single playable phone target resolved for host profile display.</summary>
    /// <param name="Kind">One of <see cref="HomeKind"/>, <see cref="TailscaleKind"/>, <see cref="PublicKind"/>, or <see cref="TunnelKind"/>.</param>
    /// <param name="Url">The resolved HTTP/HTTPS URL.</param>
    public sealed record PhonePlayTarget(string Kind, string Url);

    /// <summary>Result of resolving phone-play targets for <c>HostProfile</c>.</summary>
    /// <param name="Targets">The resolved playable targets, empty if none are usable.</param>
    /// <param name="UsedLoopbackFallback">Whether discovery fell back from a loopback/unspecified public address.</param>
    /// <param name="EmptyReason">Reason constant when <paramref name="Targets"/> is empty.</param>
    /// <param name="HasHiddenTailscale">Whether a Tailscale IPv4 was found while <c>ShowTailscaleToPlayers</c> is off.</param>
    public sealed record HostProfileResolution(
        IReadOnlyList<PhonePlayTarget> Targets,
        bool UsedLoopbackFallback,
        string EmptyReason,
        bool HasHiddenTailscale);
}
