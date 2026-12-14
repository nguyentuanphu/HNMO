// <copyright file="TailscaleHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;
using QRCoder;

namespace HNMO.Web;

/// <summary>
/// Helpers for Tailscale (<c>100.64.0.0/10</c> and <c>*.ts.net</c>) detection, origin checks, and QR rendering (i094).
/// </summary>
internal static class TailscaleHelper
{
    public static bool IsTailscaleIpv4(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        // Tailscale CGNAT range: 100.64.0.0/10 (100.64.0.0 - 100.127.255.255).
        return bytes[0] == 100 && (bytes[1] & 0xC0) == 64;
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
            && !trimmed.Contains('/', StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
            && !trimmed.Any(char.IsWhiteSpace);
    }

    public static bool IsRelayOriginAllowed(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin))
        {
            return true;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
        {
            return false;
        }

        if (string.Equals(originUri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return originUri.IsLoopback || IsTailscaleHost(originUri.Host);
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
