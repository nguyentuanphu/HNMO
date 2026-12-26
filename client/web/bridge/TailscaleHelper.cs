// <copyright file="TailscaleHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;
using QRCoder;

namespace HNMO.Web;

/// <summary>
/// Helpers for Tailscale (<c>100.64.0.0/10</c> and <c>*.ts.net</c>) detection, origin checks, and QR rendering (i094).
/// </summary>
internal static class TailscaleHelper
{
    public static bool IsTailscaleIpv4(IPAddress? address)
        => HostSettingsValidator.IsTailscaleIpv4(address);

    public static IReadOnlyList<IPAddress> GetLocalPrivateInterfaceAddresses()
    {
        var results = new List<IPAddress>();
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
                    var ip = unicast.Address.IsIPv4MappedToIPv6 ? unicast.Address.MapToIPv4() : unicast.Address;
                    if (!IPAddress.IsLoopback(ip) && HostSettingsValidator.IsPrivateOrLoopbackAddress(ip))
                    {
                        results.Add(ip);
                    }
                }
            }
        }
        catch
        {
            // Ignore enumeration failures in restricted environments.
        }

        return results;
    }

    public static bool IsTailscaleHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253)
        {
            return false;
        }

        var trimmed = host.Trim().Trim('[', ']');
        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return IsTailscaleIpv4(ip);
        }

        return trimmed.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
            && trimmed.Length > ".ts.net".Length
            && !trimmed.StartsWith('.')
            && !trimmed.Contains("..", StringComparison.Ordinal)
            && !trimmed.Contains('/', StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
            && !trimmed.Any(char.IsWhiteSpace)
            && Uri.CheckHostName(trimmed) == UriHostNameType.Dns;
    }

    public static bool IsRelayOriginAllowed(HttpContext context)
    {
        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin))
        {
            // Non-browser WebSocket probes (e.g. RealmReadiness ClientWebSocket) omit Origin.
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
        {
            return false;
        }

        var reqHost = context.Request.Host.Host;
        var reqPort = context.Request.Host.Port
            ?? (string.Equals(context.Request.Scheme, "https", StringComparison.OrdinalIgnoreCase)
                || string.Equals(originUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);
        if (reqHost is { Length: > 0 }
            && string.Equals(originUri.Host, reqHost.Trim('[', ']'), StringComparison.OrdinalIgnoreCase)
            && originUri.Port == reqPort)
        {
            return true;
        }

        // Permit 127.0.0.1 <-> localhost on the same listener port only.
        if (originUri.IsLoopback && reqHost is { Length: > 0 }
            && (string.Equals(reqHost, "localhost", StringComparison.OrdinalIgnoreCase)
                || (IPAddress.TryParse(reqHost.Trim('[', ']'), out var reqIp) && IPAddress.IsLoopback(reqIp))))
        {
            return reqPort == originUri.Port;
        }

        return false;
    }

    public static string? DetectLocalTailscaleIpv4()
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
                    if (IsTailscaleIpv4(unicast.Address))
                    {
                        return unicast.Address.ToString();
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

    public static string BuildQrSvg(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        return new SvgQRCode(data).GetGraphic(4, "#000000", "#ffffff", drawQuietZones: true);
    }
}
