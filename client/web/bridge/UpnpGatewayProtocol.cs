// <copyright file="UpnpGatewayProtocol.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Represents a discovered local gateway supporting UPnP IGD, NAT-PMP, or PCP.</summary>
internal sealed record UpnpDiscoveredGateway(
    UpnpProtocolKind Protocol,
    IPAddress GatewayAddress,
    Uri? ControlUrl,
    string? ServiceType);

/// <summary>Result of querying the gateway for its external WAN IP address.</summary>
internal sealed record UpnpGatewayExternalIpResult(
    bool Ok,
    IPAddress? ExternalIp,
    string? ErrorCode,
    string? ErrorDetail);

/// <summary>Result of adding or renewing a port mapping on the gateway.</summary>
internal sealed record UpnpGatewayMapResult(
    bool Ok,
    int GrantedLeaseSeconds,
    string? ErrorCode,
    string? ErrorDetail,
    IPAddress? AssignedExternalIp = null,
    int? AssignedExternalPort = null);

/// <summary>Result of removing a port mapping from the gateway.</summary>
internal sealed record UpnpGatewayUnmapResult(
    bool Ok,
    string? ErrorCode,
    string? ErrorDetail);

/// <summary>Injectable gateway transport boundary separating protocol I/O from engine policy.</summary>
internal interface IUpnpGatewayTransport
{
    Task<UpnpDiscoveredGateway?> DiscoverGatewayAsync(CancellationToken cancellationToken);

    Task<UpnpGatewayExternalIpResult> GetExternalIpAsync(UpnpDiscoveredGateway gateway, CancellationToken cancellationToken);

    Task<UpnpGatewayMapResult> AddPortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        IPAddress localAddress,
        int leaseDurationSeconds,
        CancellationToken cancellationToken);

    Task<UpnpGatewayUnmapResult> DeletePortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        CancellationToken cancellationToken);

    Task<IPAddress?> GetLocalAddressForGatewayAsync(IPAddress gatewayAddress, CancellationToken cancellationToken);
}

/// <summary>Classifies IP addresses for CGNAT, RFC 1918 double NAT, loopback, and link-local detection.</summary>
internal static class UpnpIpClassifier
{
    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="address"/> is non-public (CGNAT <c>100.64.0.0/10</c>,
    /// RFC 1918 <c>10/8</c>, <c>172.16/12</c>, <c>192.168/16</c>, loopback, link-local, unspecified, multicast, or IPv6 ULA).
    /// </summary>
    public static bool IsCgnatOrPrivateOrNonPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (!address.TryWriteBytes(b, out _))
            {
                return true;
            }

            if (b[0] == 0)
            {
                return true; // 0.0.0.0/8
            }

            if (b[0] == 10)
            {
                return true; // 10.0.0.0/8
            }

            if (b[0] == 100 && (b[1] & 0xC0) == 64)
            {
                return true; // 100.64.0.0/10 (RFC 6598 CGNAT)
            }

            if (b[0] == 127)
            {
                return true; // 127.0.0.0/8 loopback
            }

            if (b[0] == 169 && b[1] == 254)
            {
                return true; // 169.254.0.0/16 link-local
            }

            if (b[0] == 172 && (b[1] & 0xF0) == 16)
            {
                return true; // 172.16.0.0/12
            }

            if (b[0] == 192 && b[1] == 0 && b[2] == 0)
            {
                return true; // IETF protocol assignments (includes DS-Lite /29 and /24)
            }

            if (b[0] == 192 && b[1] == 168)
            {
                return true; // private LAN /16
            }

            if (b[0] == 198 && (b[1] & 0xFE) == 18)
            {
                return true; // benchmarking range /15
            }

            if (b[0] >= 224)
            {
                return true; // multicast & reserved
            }

            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(address)
                || address.Equals(IPAddress.IPv6None)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast)
            {
                return true;
            }

            Span<byte> b6 = stackalloc byte[16];
            if (!address.TryWriteBytes(b6, out _))
            {
                return true;
            }

            if ((b6[0] & 0xFE) == 0xFC)
            {
                return true; // IPv6 ULA fc00::/7
            }

            // Deprecated IPv4-compatible IPv6 (first 12 bytes zero).
            var first12Zero = true;
            for (var i = 0; i < 12; i++)
            {
                if (b6[i] != 0)
                {
                    first12Zero = false;
                    break;
                }
            }

            if (first12Zero)
            {
                return true;
            }

            // NAT64 well-known prefix 64:ff9b::/96 and local-use prefix 64:ff9b:1::/48.
            if (b6[0] == 0x00 && b6[1] == 0x64 && b6[2] == 0xFF && b6[3] == 0x9B)
            {
                var bytes4To11Zero = true;
                for (var i = 4; i < 12; i++)
                {
                    if (b6[i] != 0)
                    {
                        bytes4To11Zero = false;
                        break;
                    }
                }

                if (bytes4To11Zero || (b6[4] == 0x00 && b6[5] == 0x01))
                {
                    return true;
                }
            }

            return false;
        }

        return true;
    }

    /// <summary>Returns <see langword="true"/> strictly for RFC 1918 private LAN IPv4 addresses.</summary>
    public static bool IsPrivateLanGateway(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        Span<byte> b = stackalloc byte[4];
        if (!address.TryWriteBytes(b, out _))
        {
            return false;
        }

        return b[0] == 10
            || (b[0] == 172 && (b[1] & 0xF0) == 16)
            || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>Normalizes IPv4-mapped IPv6 addresses to IPv4 for exact comparisons.</summary>
    public static IPAddress Normalize(IPAddress address)
        => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}

/// <summary>SSRF and XML parser hardening helpers for UPnP SSDP descriptions and SOAP responses.</summary>
internal static class UpnpSsrfGuard
{
    public const int MaxXmlBytes = 64 * 1024;

    /// <summary>
    /// Validates that <paramref name="candidate"/> is an HTTP URL with no userinfo whose literal IP host matches
    /// the discovered private LAN <paramref name="expectedGatewayIp"/> (blocking redirects, DNS rebinding,
    /// loopback, link-local metadata, and external hosts).
    /// </summary>
    public static bool ValidateDeviceUrl(Uri? candidate, IPAddress expectedGatewayIp, out string? reason)
    {
        if (candidate is null || !candidate.IsAbsoluteUri)
        {
            reason = "Gateway URL must be absolute.";
            return false;
        }

        if (!string.Equals(candidate.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            reason = "Only plain http:// gateway URLs are accepted.";
            return false;
        }

        if (!string.IsNullOrEmpty(candidate.UserInfo))
        {
            reason = "Gateway URL must not contain userinfo.";
            return false;
        }

        if (!string.IsNullOrEmpty(candidate.Fragment))
        {
            reason = "Gateway URL must not contain a fragment.";
            return false;
        }

        if (expectedGatewayIp is null)
        {
            reason = "Discovered gateway address is missing.";
            return false;
        }

        var normalizedGateway = UpnpIpClassifier.Normalize(expectedGatewayIp);
        if (normalizedGateway.AddressFamily != AddressFamily.InterNetwork
            || normalizedGateway.IsIPv4MappedToIPv6
            || !UpnpIpClassifier.IsPrivateLanGateway(normalizedGateway))
        {
            reason = "Discovered gateway address is not a private LAN IPv4 address.";
            return false;
        }

        if (!IPAddress.TryParse(candidate.Host, out var urlHostIp)
            || urlHostIp.AddressFamily != AddressFamily.InterNetwork
            || urlHostIp.IsIPv4MappedToIPv6)
        {
            reason = "Gateway URL host must be a literal IPv4 address matching the discovered gateway.";
            return false;
        }

        if (!string.Equals(candidate.Host, normalizedGateway.ToString(), StringComparison.Ordinal)
            || !UpnpIpClassifier.IsPrivateLanGateway(urlHostIp)
            || !urlHostIp.Equals(normalizedGateway))
        {
            reason = "Gateway URL host does not match the discovered LAN gateway IP.";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>Reads an HTTP response body up to <paramref name="maxBytes"/> bytes, failing closed when exceeded.</summary>
    public static async Task<string> ReadBoundedStringAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxBytes)
        {
            throw new InvalidDataException($"Gateway XML response exceeds {maxBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream(Math.Min(maxBytes, 4096));
        var buffer = new byte[4096];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException($"Gateway XML response exceeds {maxBytes} bytes.");
            }

            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.ToArray());
    }

    /// <summary>Parses XML with DTD processing prohibited, no resolver, and strict character limits.</summary>
    public static XDocument ParseXmlSecurely(string xml, int maxCharacters = MaxXmlBytes)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > maxCharacters)
        {
            throw new InvalidDataException($"Gateway XML document exceeds {maxCharacters} characters.");
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxCharacters,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        using var stringReader = new StringReader(xml);
        using var xmlReader = XmlReader.Create(stringReader, settings);
        return XDocument.Load(xmlReader, LoadOptions.None);
    }
}

/// <summary>Wire-format builders and parsers for SSDP/IGD SOAP, NAT-PMP (RFC 6886), and PCP (RFC 6887).</summary>
internal static class UpnpWireProtocol
{
    public const int SsdpPort = 1900;
    public const int NatPmpPcpPort = 5351;
    public const int MaxSsdpPacketBytes = 8 * 1024;
    public const int MaxSsdpPacketsPerTarget = 16;

    public const string IgdDeviceTypeV2 = "urn:schemas-upnp-org:device:InternetGatewayDevice:2";
    public const string IgdDeviceTypeV1 = "urn:schemas-upnp-org:device:InternetGatewayDevice:1";
    public const string WanIpServiceV2 = "urn:schemas-upnp-org:service:WANIPConnection:2";
    public const string WanIpServiceV1 = "urn:schemas-upnp-org:service:WANIPConnection:1";
    public const string WanPppServiceV1 = "urn:schemas-upnp-org:service:WANPPPConnection:1";

    private const byte NatPmpVersion = 0;
    private const byte NatPmpOpcodeExternalAddress = 0;
    private const byte NatPmpOpcodeMapTcp = 2;

    private const byte PcpVersion = 2;
    private const byte PcpOpcodeAnnounce = 0;
    private const byte PcpOpcodeMap = 1;
    private const byte PcpProtocolTcp = 6;

    /// <summary>Standard SSDP multicast address (RFC octets 239, 255, 255, 250) constructed from byte array.</summary>
    public static IPAddress SsdpMulticastAddress { get; } = new([239, 255, 255, 250]);

    /// <summary>Builds an SSDP M-SEARCH UDP datagram for the given search target.</summary>
    public static byte[] BuildSsdpSearchPacket(string searchTarget, int mxSeconds = 2)
    {
        var payload =
            "M-SEARCH * HTTP/1.1\r\n"
            + $"HOST: {SsdpMulticastAddress}:{SsdpPort}\r\n"
            + "MAN: \"ssdp:discover\"\r\n"
            + $"MX: {Math.Clamp(mxSeconds, 1, 5)}\r\n"
            + $"ST: {searchTarget}\r\n"
            + "\r\n";
        return Encoding.ASCII.GetBytes(payload);
    }

    /// <summary>Extracts the <c>LOCATION</c> header URI from an SSDP HTTP-like UDP response.</summary>
    public static Uri? ParseSsdpLocation(string responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText) || responseText.Length > MaxSsdpPacketBytes)
        {
            return null;
        }

        var lines = responseText.Split(["\r\n", "\n"], StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var statusLine = lines[0].TrimEnd();
        if (!statusLine.Equals("HTTP/1.1 200 OK", StringComparison.OrdinalIgnoreCase)
            && !statusLine.StartsWith("HTTP/1.1 200 OK ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        for (var i = 1; i < lines.Length; i++)
        {
            var rawLine = lines[i];
            if (rawLine.Length == 0)
            {
                break;
            }

            if (rawLine.Length > MaxSsdpPacketBytes)
            {
                return null;
            }

            var colon = rawLine.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            if (rawLine[..colon].Trim().Equals("LOCATION", StringComparison.OrdinalIgnoreCase))
            {
                var value = rawLine[(colon + 1)..].Trim();
                return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;
            }
        }

        return null;
    }

    /// <summary>Parses a UPnP IGD device description XML and selects WANIPConnection:2 over v1/WANPPPConnection:1.</summary>
    public static (UpnpProtocolKind Protocol, string ServiceType, Uri ControlUrl)? ParseIgdDescription(
        string xml,
        Uri descriptionUrl,
        IPAddress expectedGatewayIp,
        out string? errorDetail)
    {
        XDocument doc;
        try
        {
            doc = UpnpSsrfGuard.ParseXmlSecurely(xml);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            errorDetail = $"Invalid gateway description XML: {ex.Message}";
            return null;
        }

        var services = doc.Descendants()
            .Where(e => string.Equals(e.Name.LocalName, "service", StringComparison.Ordinal))
            .Select(e => (
                ServiceType: e.Elements().FirstOrDefault(c => c.Name.LocalName == "serviceType")?.Value.Trim(),
                ControlUrl: e.Elements().FirstOrDefault(c => c.Name.LocalName == "controlURL")?.Value.Trim()))
            .Where(s => !string.IsNullOrWhiteSpace(s.ServiceType) && !string.IsNullOrWhiteSpace(s.ControlUrl))
            .ToList();

        (string ServiceType, UpnpProtocolKind Protocol)[] preference =
        [
            (WanIpServiceV2, UpnpProtocolKind.UpnpIgdV2),
            (WanIpServiceV1, UpnpProtocolKind.UpnpIgdV1),
            (WanPppServiceV1, UpnpProtocolKind.UpnpIgdV1),
        ];

        foreach (var (wantedType, protocol) in preference)
        {
            var match = services.FirstOrDefault(s => string.Equals(s.ServiceType, wantedType, StringComparison.OrdinalIgnoreCase));
            if (match.ControlUrl is null)
            {
                continue;
            }

            var resolved = Uri.TryCreate(descriptionUrl, match.ControlUrl, out var controlUri) ? controlUri : null;
            if (!UpnpSsrfGuard.ValidateDeviceUrl(resolved, expectedGatewayIp, out var ssrfError))
            {
                errorDetail = ssrfError;
                return null;
            }

            errorDetail = null;
            return (protocol, wantedType, resolved!);
        }

        errorDetail = "No supported WANIPConnection/WANPPPConnection service found in gateway description.";
        return null;
    }

    /// <summary>Builds a SOAP envelope for <c>GetExternalIPAddress</c>.</summary>
    public static string BuildGetExternalIpEnvelope(string serviceType) =>
        BuildSoapEnvelope(serviceType, "GetExternalIPAddress", string.Empty);

    /// <summary>Builds a SOAP envelope for <c>AddPortMapping</c> with XML-escaped fields.</summary>
    public static string BuildAddPortMappingEnvelope(
        string serviceType,
        UpnpPortMappingRequest request,
        IPAddress localAddress,
        int leaseDurationSeconds)
    {
        var safeDesc = SecurityElement.Escape(TruncateDescription(request.Description)) ?? "HNMO";
        var safeClient = SecurityElement.Escape(UpnpIpClassifier.Normalize(localAddress).ToString()) ?? string.Empty;
        var body =
            "<NewRemoteHost></NewRemoteHost>"
            + $"<NewExternalPort>{request.ExternalPort}</NewExternalPort>"
            + "<NewProtocol>TCP</NewProtocol>"
            + $"<NewInternalPort>{request.InternalPort}</NewInternalPort>"
            + $"<NewInternalClient>{safeClient}</NewInternalClient>"
            + "<NewEnabled>1</NewEnabled>"
            + $"<NewPortMappingDescription>{safeDesc}</NewPortMappingDescription>"
            + $"<NewLeaseDuration>{leaseDurationSeconds}</NewLeaseDuration>";
        return BuildSoapEnvelope(serviceType, "AddPortMapping", body);
    }

    /// <summary>Builds a SOAP envelope for <c>DeletePortMapping</c>.</summary>
    public static string BuildDeletePortMappingEnvelope(string serviceType, UpnpPortMappingRequest request)
    {
        var body =
            "<NewRemoteHost></NewRemoteHost>"
            + $"<NewExternalPort>{request.ExternalPort}</NewExternalPort>"
            + "<NewProtocol>TCP</NewProtocol>";
        return BuildSoapEnvelope(serviceType, "DeletePortMapping", body);
    }

    /// <summary>Parses <c>NewExternalIPAddress</c> from a SOAP response.</summary>
    public static IPAddress? ParseSoapExternalIp(string xml)
    {
        var doc = UpnpSsrfGuard.ParseXmlSecurely(xml);
        var raw = doc.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, "NewExternalIPAddress", StringComparison.OrdinalIgnoreCase))
            ?.Value.Trim();
        return !string.IsNullOrWhiteSpace(raw) && IPAddress.TryParse(raw, out var ip) ? ip : null;
    }

    /// <summary>Parses a UPnP SOAP fault and maps error codes to locked <see cref="UpnpErrorCodes"/> values.</summary>
    public static (string ErrorCode, string ErrorDetail) ParseSoapFault(string xml, HttpStatusCode httpStatus)
    {
        if (httpStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return (UpnpErrorCodes.PermissionDenied, $"Gateway returned HTTP {(int)httpStatus}.");
        }

        try
        {
            var doc = UpnpSsrfGuard.ParseXmlSecurely(xml);
            var upnpCode = SanitizeGatewayText(
                doc.Descendants()
                    .FirstOrDefault(e => string.Equals(e.Name.LocalName, "errorCode", StringComparison.OrdinalIgnoreCase))
                    ?.Value,
                maxLength: 200);
            var upnpDesc = SanitizeGatewayText(
                doc.Descendants()
                    .FirstOrDefault(e => string.Equals(e.Name.LocalName, "errorDescription", StringComparison.OrdinalIgnoreCase))
                    ?.Value,
                maxLength: 200);

            var mapped = upnpCode switch
            {
                "714" => UpnpErrorCodes.NoSuchMapping,
                "718" => UpnpErrorCodes.PortConflict,
                "725" => UpnpErrorCodes.PermanentOnly,
                "606" => UpnpErrorCodes.PermissionDenied,
                "716" or "727" => UpnpErrorCodes.InvalidPortRefused,
                _ => UpnpErrorCodes.UnknownError,
            };
            var detail = !string.IsNullOrWhiteSpace(upnpCode)
                ? $"UPnP error {upnpCode}: {(string.IsNullOrWhiteSpace(upnpDesc) ? "gateway fault" : upnpDesc)}"
                : $"Gateway returned HTTP {(int)httpStatus}.";
            return (mapped, detail);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return (UpnpErrorCodes.UnknownError, $"Gateway returned HTTP {(int)httpStatus}.");
        }
    }

    /// <summary>Builds a 2-byte NAT-PMP external address request (RFC 6886 §3.2).</summary>
    public static byte[] BuildNatPmpExternalAddressRequest() => [NatPmpVersion, NatPmpOpcodeExternalAddress];

    /// <summary>Parses a 12-byte NAT-PMP external address response (RFC 6886 §3.2).</summary>
    public static UpnpGatewayExternalIpResult ParseNatPmpExternalAddressResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length < 12)
        {
            return new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.UnknownError, "NAT-PMP external address response too short.");
        }

        if (response[0] != NatPmpVersion || response[1] != (NatPmpOpcodeExternalAddress | 0x80))
        {
            return new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.UnknownError, "Unexpected NAT-PMP header.");
        }

        var resultCode = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(2, 2));
        if (resultCode != 0)
        {
            var (code, detail) = MapNatPmpResultCode(resultCode);
            return new UpnpGatewayExternalIpResult(false, null, code, detail);
        }

        var ip = new IPAddress(response.Slice(8, 4));
        return new UpnpGatewayExternalIpResult(true, ip, null, null);
    }

    /// <summary>Builds a 12-byte NAT-PMP TCP mapping request (RFC 6886 §3.3). Lifetime 0 removes the mapping.</summary>
    public static byte[] BuildNatPmpMapTcpRequest(int internalPort, int externalPort, int lifetimeSeconds)
    {
        if (!UpnpPortAllowlist.IsValidPort(internalPort))
        {
            throw new ArgumentOutOfRangeException(nameof(internalPort), internalPort, "Port must be between 1 and 65535.");
        }

        if (!UpnpPortAllowlist.IsValidPort(externalPort))
        {
            throw new ArgumentOutOfRangeException(nameof(externalPort), externalPort, "Port must be between 1 and 65535.");
        }

        if (lifetimeSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds), lifetimeSeconds, "Lifetime seconds must be non-negative.");
        }

        var buffer = new byte[12];
        buffer[0] = NatPmpVersion;
        buffer[1] = NatPmpOpcodeMapTcp;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(4, 2), (ushort)internalPort);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(6, 2), (ushort)externalPort);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(8, 4), (uint)lifetimeSeconds);
        return buffer;
    }

    /// <summary>Parses a 16-byte NAT-PMP TCP mapping response (RFC 6886 §3.3) and validates echoed ports.</summary>
    public static UpnpGatewayMapResult ParseNatPmpMapResponse(
        ReadOnlySpan<byte> response,
        int expectedInternalPort = 0,
        int expectedExternalPort = 0,
        bool isUnmap = false)
    {
        if (response.Length < 16)
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, "NAT-PMP map response too short.");
        }

        if (response[0] != NatPmpVersion || response[1] != (NatPmpOpcodeMapTcp | 0x80))
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, "Unexpected NAT-PMP map header.");
        }

        var resultCode = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(2, 2));
        if (resultCode != 0)
        {
            var (code, detail) = MapNatPmpResultCode(resultCode);
            return new UpnpGatewayMapResult(false, 0, code, detail);
        }

        var assignedInternalPort = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(8, 2));
        var assignedExternalPort = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(10, 2));
        if (expectedInternalPort > 0 && assignedInternalPort != expectedInternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.InvalidPortRefused,
                $"NAT-PMP internal port mismatch (expected {expectedInternalPort}, got {assignedInternalPort}).",
                AssignedExternalPort: assignedExternalPort);
        }

        if (!isUnmap && expectedExternalPort > 0 && assignedExternalPort != expectedExternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.PortConflict,
                $"NAT-PMP gateway assigned external port {assignedExternalPort} instead of {expectedExternalPort}.",
                AssignedExternalPort: assignedExternalPort);
        }

        if (isUnmap && expectedExternalPort > 0 && assignedExternalPort != 0 && assignedExternalPort != expectedExternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.PortConflict,
                $"NAT-PMP unmap echoed external port {assignedExternalPort} instead of {expectedExternalPort}.",
                AssignedExternalPort: assignedExternalPort);
        }

        var lifetime = BinaryPrimitives.ReadUInt32BigEndian(response.Slice(12, 4));
        return new UpnpGatewayMapResult(
            true,
            (int)Math.Min(lifetime, int.MaxValue),
            null,
            null,
            AssignedExternalPort: assignedExternalPort);
    }

    /// <summary>Builds a 24-byte PCP v2 ANNOUNCE request (RFC 6887 §14.1).</summary>
    public static byte[] BuildPcpAnnounceRequest(IPAddress clientAddress)
    {
        var buffer = new byte[24];
        buffer[0] = PcpVersion;
        buffer[1] = PcpOpcodeAnnounce;
        WriteIpv4MappedOrIpv6(clientAddress, buffer.AsSpan(8, 16));
        return buffer;
    }

    /// <summary>Parses a 24-byte PCP v2 ANNOUNCE response (RFC 6887 §14.1).</summary>
    public static bool IsValidPcpAnnounceResponse(ReadOnlySpan<byte> response) =>
        response.Length >= 24
        && response[0] == PcpVersion
        && response[1] == (PcpOpcodeAnnounce | 0x80)
        && response[3] == 0;

    /// <summary>Builds a 60-byte PCP v2 MAP TCP request (RFC 6887 §11.1). Lifetime 0 removes the mapping.</summary>
    public static byte[] BuildPcpMapTcpRequest(
        IPAddress clientAddress,
        int internalPort,
        int suggestedExternalPort,
        int lifetimeSeconds,
        ReadOnlySpan<byte> nonce)
    {
        ArgumentNullException.ThrowIfNull(clientAddress);
        if (!UpnpPortAllowlist.IsValidPort(internalPort))
        {
            throw new ArgumentOutOfRangeException(nameof(internalPort), internalPort, "Port must be between 1 and 65535.");
        }

        if (!UpnpPortAllowlist.IsValidPort(suggestedExternalPort))
        {
            throw new ArgumentOutOfRangeException(nameof(suggestedExternalPort), suggestedExternalPort, "Port must be between 1 and 65535.");
        }

        if (lifetimeSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds), lifetimeSeconds, "Lifetime seconds must be non-negative.");
        }

        if (nonce.Length != 12)
        {
            throw new ArgumentException("PCP mapping nonce must be 12 bytes.", nameof(nonce));
        }

        var buffer = new byte[60];
        buffer[0] = PcpVersion;
        buffer[1] = PcpOpcodeMap;
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4, 4), (uint)lifetimeSeconds);
        WriteIpv4MappedOrIpv6(clientAddress, buffer.AsSpan(8, 16));

        nonce.CopyTo(buffer.AsSpan(24, 12));
        buffer[36] = PcpProtocolTcp;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(40, 2), (ushort)internalPort);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(42, 2), (ushort)suggestedExternalPort);
        // Suggested external IP left as all-zeroes (::) so the gateway assigns its WAN address.
        return buffer;
    }

    /// <summary>Parses a 60-byte PCP v2 MAP response and verifies the 12-byte mapping nonce, protocol, and ports.</summary>
    public static UpnpGatewayMapResult ParsePcpMapResponse(
        ReadOnlySpan<byte> response,
        ReadOnlySpan<byte> expectedNonce,
        int expectedInternalPort = 0,
        int expectedExternalPort = 0,
        bool isUnmap = false)
    {
        if (expectedNonce.Length != 12)
        {
            throw new ArgumentException("PCP mapping nonce must be 12 bytes.", nameof(expectedNonce));
        }

        if (response.Length < 60)
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, "PCP map response too short.");
        }

        if (response[0] != PcpVersion || response[1] != (PcpOpcodeMap | 0x80))
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, "Unexpected PCP map header.");
        }

        if (!response.Slice(24, 12).SequenceEqual(expectedNonce))
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.UnknownError, "PCP response nonce mismatch.");
        }

        var resultCode = response[3];
        if (resultCode != 0)
        {
            var (code, detail) = MapPcpResultCode(resultCode);
            return new UpnpGatewayMapResult(false, 0, code, detail);
        }

        if (response[36] != PcpProtocolTcp)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.InvalidPortRefused,
                $"PCP response protocol mismatch (expected {PcpProtocolTcp}, got {response[36]}).");
        }

        var assignedInternalPort = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(40, 2));
        var assignedExternalPort = BinaryPrimitives.ReadUInt16BigEndian(response.Slice(42, 2));
        if (expectedInternalPort > 0 && assignedInternalPort != expectedInternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.InvalidPortRefused,
                $"PCP internal port mismatch (expected {expectedInternalPort}, got {assignedInternalPort}).",
                AssignedExternalPort: assignedExternalPort);
        }

        if (!isUnmap && expectedExternalPort > 0 && assignedExternalPort != expectedExternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.PortConflict,
                $"PCP gateway assigned external port {assignedExternalPort} instead of {expectedExternalPort}.",
                AssignedExternalPort: assignedExternalPort);
        }

        if (isUnmap && expectedExternalPort > 0 && assignedExternalPort != 0 && assignedExternalPort != expectedExternalPort)
        {
            return new UpnpGatewayMapResult(
                false,
                0,
                UpnpErrorCodes.PortConflict,
                $"PCP unmap echoed external port {assignedExternalPort} instead of {expectedExternalPort}.",
                AssignedExternalPort: assignedExternalPort);
        }

        var lifetime = BinaryPrimitives.ReadUInt32BigEndian(response.Slice(4, 4));
        var assignedIp = UpnpIpClassifier.Normalize(new IPAddress(response.Slice(44, 16)));
        return new UpnpGatewayMapResult(
            true,
            (int)Math.Min(lifetime, int.MaxValue),
            null,
            null,
            assignedIp,
            assignedExternalPort);
    }

    private static (string Code, string Detail) MapNatPmpResultCode(ushort code) => code switch
    {
        2 => (UpnpErrorCodes.PermissionDenied, "NAT-PMP gateway refused mapping (not authorized)."),
        3 => (UpnpErrorCodes.NoGateway, "NAT-PMP gateway reported network failure."),
        4 => (UpnpErrorCodes.PortConflict, "NAT-PMP gateway out of mapping resources."),
        _ => (UpnpErrorCodes.UnknownError, $"NAT-PMP error code {code}."),
    };

    private static (string Code, string Detail) MapPcpResultCode(byte code) => code switch
    {
        2 or 12 => (UpnpErrorCodes.PermissionDenied, $"PCP gateway refused mapping (code {code})."),
        7 => (UpnpErrorCodes.NoGateway, "PCP gateway reported network failure."),
        8 or 11 => (UpnpErrorCodes.PortConflict, $"PCP gateway could not assign external port (code {code})."),
        _ => (UpnpErrorCodes.UnknownError, $"PCP error code {code}."),
    };

    private static void WriteIpv4MappedOrIpv6(IPAddress address, Span<byte> destination)
    {
        var mapped = address.AddressFamily == AddressFamily.InterNetwork ? address.MapToIPv6() : address;
        if (!mapped.TryWriteBytes(destination, out var written) || written != 16)
        {
            destination.Clear();
        }
    }

    private static string BuildSoapEnvelope(string serviceType, string action, string innerBody)
    {
        var escapedType = SecurityElement.Escape(serviceType) ?? string.Empty;
        return "<?xml version=\"1.0\"?>"
            + "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">"
            + "<s:Body>"
            + $"<u:{action} xmlns:u=\"{escapedType}\">{innerBody}</u:{action}>"
            + "</s:Body></s:Envelope>";
    }

    private static string TruncateDescription(string? description)
    {
        var raw = string.IsNullOrWhiteSpace(description) ? "HNMO" : description.Trim();
        return raw.Length > 60 ? raw[..60] : raw;
    }

    private static string SanitizeGatewayText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || maxLength <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var c in value)
        {
            if (char.IsControl(c)
                || c is '\u061C' or >= '\u200E' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069')
            {
                continue;
            }

            builder.Append(c);
            if (builder.Length >= maxLength)
            {
                break;
            }
        }

        return builder.ToString().Trim();
    }
}

/// <summary>
/// Dependency-free default implementation of <see cref="IUpnpGatewayTransport"/> supporting SSDP/IGD v1/v2 SOAP
/// (with strict SSRF and XML hardening), PCP (RFC 6887), and NAT-PMP (RFC 6886).
/// </summary>
internal sealed class DefaultUpnpGatewayTransport : IUpnpGatewayTransport, IDisposable
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(4);

    private readonly ILogger _logger;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Func<IPEndPoint, byte[], CancellationToken, Task<byte[]?>>? _udpExchangeOverride;
    private readonly Func<IPAddress?>? _defaultGatewayOverride;
    private readonly Dictionary<(IPAddress Gateway, int InternalPort, int ExternalPort), byte[]> _pcpNonces = new();
    private readonly object _nonceGate = new();

    public DefaultUpnpGatewayTransport(
        ILogger logger,
        HttpMessageHandler? httpHandlerOverride = null,
        Func<IPEndPoint, byte[], CancellationToken, Task<byte[]?>>? udpExchangeOverride = null,
        Func<IPAddress?>? defaultGatewayOverride = null)
    {
        this._logger = logger;
        if (httpHandlerOverride is not null)
        {
            this._http = new HttpClient(httpHandlerOverride, disposeHandler: false) { Timeout = OperationTimeout };
            this._ownsHttp = true;
        }
        else
        {
            this._http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(3),
            })
            {
                Timeout = OperationTimeout,
            };
            this._ownsHttp = true;
        }

        this._udpExchangeOverride = udpExchangeOverride;
        this._defaultGatewayOverride = defaultGatewayOverride;
    }

    public async Task<UpnpDiscoveredGateway?> DiscoverGatewayAsync(CancellationToken cancellationToken)
    {
        // 1. Try UPnP SSDP IGD discovery (prefer v2 over v1).
        var ssdpGateway = await this.DiscoverSsdpAsync(cancellationToken).ConfigureAwait(false);
        if (ssdpGateway is not null)
        {
            return ssdpGateway;
        }

        // 2. Fallback to PCP (RFC 6887) then NAT-PMP (RFC 6886) against the default private LAN gateway.
        var defaultGateway = this.ResolveDefaultGateway();
        if (defaultGateway is null || !UpnpIpClassifier.IsPrivateLanGateway(defaultGateway))
        {
            return null;
        }

        var localAddress = await this.GetLocalAddressForGatewayAsync(defaultGateway, cancellationToken).ConfigureAwait(false);
        var pcpEndpoint = new IPEndPoint(defaultGateway, UpnpWireProtocol.NatPmpPcpPort);
        if (localAddress is not null)
        {
            var announce = UpnpWireProtocol.BuildPcpAnnounceRequest(localAddress);
            var pcpResp = await this.ExchangeUdpAsync(pcpEndpoint, announce, cancellationToken).ConfigureAwait(false);
            if (pcpResp is not null && UpnpWireProtocol.IsValidPcpAnnounceResponse(pcpResp))
            {
                return new UpnpDiscoveredGateway(UpnpProtocolKind.Pcp, UpnpIpClassifier.Normalize(defaultGateway), null, null);
            }
        }

        var natPmpProbe = UpnpWireProtocol.BuildNatPmpExternalAddressRequest();
        var natPmpResp = await this.ExchangeUdpAsync(pcpEndpoint, natPmpProbe, cancellationToken).ConfigureAwait(false);
        if (natPmpResp is not null && UpnpWireProtocol.ParseNatPmpExternalAddressResponse(natPmpResp).Ok)
        {
            return new UpnpDiscoveredGateway(UpnpProtocolKind.NatPmp, UpnpIpClassifier.Normalize(defaultGateway), null, null);
        }

        return null;
    }

    public async Task<UpnpGatewayExternalIpResult> GetExternalIpAsync(UpnpDiscoveredGateway gateway, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);

        if (gateway.Protocol is UpnpProtocolKind.UpnpIgdV1 or UpnpProtocolKind.UpnpIgdV2)
        {
            if (!UpnpSsrfGuard.ValidateDeviceUrl(gateway.ControlUrl, gateway.GatewayAddress, out var ssrfError)
                || string.IsNullOrWhiteSpace(gateway.ServiceType))
            {
                return new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.InvalidPortRefused, ssrfError ?? "Invalid gateway control URL.");
            }

            var envelope = UpnpWireProtocol.BuildGetExternalIpEnvelope(gateway.ServiceType);
            var (ok, statusCode, body, errorCode, errorDetail) = await this.SendSoapAsync(
                gateway.ControlUrl!,
                gateway.ServiceType,
                "GetExternalIPAddress",
                envelope,
                cancellationToken).ConfigureAwait(false);
            if (!ok)
            {
                return new UpnpGatewayExternalIpResult(false, null, errorCode, errorDetail);
            }

            try
            {
                var ip = UpnpWireProtocol.ParseSoapExternalIp(body);
                return ip is not null
                    ? new UpnpGatewayExternalIpResult(true, ip, null, null)
                    : new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.UnknownError, $"Missing NewExternalIPAddress (HTTP {(int)statusCode}).");
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            {
                return new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.UnknownError, ex.Message);
            }
        }

        if (gateway.Protocol is UpnpProtocolKind.NatPmp or UpnpProtocolKind.Pcp)
        {
            var endpoint = new IPEndPoint(gateway.GatewayAddress, UpnpWireProtocol.NatPmpPcpPort);
            var resp = await this.ExchangeUdpAsync(endpoint, UpnpWireProtocol.BuildNatPmpExternalAddressRequest(), cancellationToken).ConfigureAwait(false);
            if (resp is null)
            {
                // Pure PCP gateways may not implement NAT-PMP external address query; the PCP MAP response returns AssignedExternalIp.
                return gateway.Protocol == UpnpProtocolKind.Pcp
                    ? new UpnpGatewayExternalIpResult(true, null, null, null)
                    : new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.Timeout, "NAT-PMP gateway did not respond.");
            }

            var parsed = UpnpWireProtocol.ParseNatPmpExternalAddressResponse(resp);
            return parsed.Ok || gateway.Protocol != UpnpProtocolKind.Pcp
                ? parsed
                : new UpnpGatewayExternalIpResult(true, null, null, null);
        }

        return new UpnpGatewayExternalIpResult(false, null, UpnpErrorCodes.NoGateway, "No active gateway protocol.");
    }

    public async Task<UpnpGatewayMapResult> AddPortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        IPAddress localAddress,
        int leaseDurationSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(localAddress);

        if (!string.Equals(request.Protocol, UpnpPortAllowlist.TcpProtocol, StringComparison.Ordinal))
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.InvalidPortRefused, "Only TCP port mappings are allowed.");
        }

        if (leaseDurationSeconds < 0)
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.InvalidPortRefused, "Lease duration must be non-negative.");
        }

        if (!UpnpPortAllowlist.IsValidPort(request.InternalPort) || !UpnpPortAllowlist.IsValidPort(request.ExternalPort))
        {
            return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.InvalidPortRefused, "Port must be between 1 and 65535.");
        }

        if (gateway.Protocol is UpnpProtocolKind.UpnpIgdV1 or UpnpProtocolKind.UpnpIgdV2)
        {
            if (!UpnpSsrfGuard.ValidateDeviceUrl(gateway.ControlUrl, gateway.GatewayAddress, out var ssrfError)
                || string.IsNullOrWhiteSpace(gateway.ServiceType))
            {
                return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.InvalidPortRefused, ssrfError ?? "Invalid gateway control URL.");
            }

            var envelope = UpnpWireProtocol.BuildAddPortMappingEnvelope(gateway.ServiceType, request, localAddress, leaseDurationSeconds);
            var (ok, _, _, errorCode, errorDetail) = await this.SendSoapAsync(
                gateway.ControlUrl!,
                gateway.ServiceType,
                "AddPortMapping",
                envelope,
                cancellationToken).ConfigureAwait(false);
            return ok
                ? new UpnpGatewayMapResult(true, leaseDurationSeconds, null, null, AssignedExternalPort: request.ExternalPort)
                : new UpnpGatewayMapResult(false, 0, errorCode, errorDetail);
        }

        if (gateway.Protocol == UpnpProtocolKind.NatPmp)
        {
            var endpoint = new IPEndPoint(gateway.GatewayAddress, UpnpWireProtocol.NatPmpPcpPort);
            var packet = UpnpWireProtocol.BuildNatPmpMapTcpRequest(request.InternalPort, request.ExternalPort, leaseDurationSeconds);
            var resp = await this.ExchangeUdpAsync(endpoint, packet, cancellationToken).ConfigureAwait(false);
            if (resp is null)
            {
                return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.Timeout, "NAT-PMP map request timed out.");
            }

            var parsed = UpnpWireProtocol.ParseNatPmpMapResponse(resp, request.InternalPort, request.ExternalPort, isUnmap: false);
            if (!parsed.Ok
                && parsed.ErrorCode == UpnpErrorCodes.PortConflict
                && parsed.AssignedExternalPort is { } unexpectedNatPmpPort
                && UpnpPortAllowlist.IsValidPort(unexpectedNatPmpPort)
                && unexpectedNatPmpPort != request.ExternalPort)
            {
                var unmapPacket = UpnpWireProtocol.BuildNatPmpMapTcpRequest(request.InternalPort, unexpectedNatPmpPort, 0);
                _ = await this.ExchangeUdpAsync(endpoint, unmapPacket, cancellationToken).ConfigureAwait(false);
            }

            return parsed;
        }

        if (gateway.Protocol == UpnpProtocolKind.Pcp)
        {
            var endpoint = new IPEndPoint(gateway.GatewayAddress, UpnpWireProtocol.NatPmpPcpPort);
            var nonce = this.GetOrCreatePcpNonce(gateway.GatewayAddress, request.InternalPort, request.ExternalPort);
            var packet = UpnpWireProtocol.BuildPcpMapTcpRequest(localAddress, request.InternalPort, request.ExternalPort, leaseDurationSeconds, nonce);
            var resp = await this.ExchangeUdpAsync(endpoint, packet, cancellationToken).ConfigureAwait(false);
            if (resp is null)
            {
                return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.Timeout, "PCP map request timed out.");
            }

            var parsed = UpnpWireProtocol.ParsePcpMapResponse(resp, nonce, request.InternalPort, request.ExternalPort, isUnmap: false);
            if (!parsed.Ok
                && parsed.ErrorCode == UpnpErrorCodes.PortConflict
                && parsed.AssignedExternalPort is { } unexpectedPcpPort
                && UpnpPortAllowlist.IsValidPort(unexpectedPcpPort)
                && unexpectedPcpPort != request.ExternalPort)
            {
                var unmapPacket = UpnpWireProtocol.BuildPcpMapTcpRequest(localAddress, request.InternalPort, unexpectedPcpPort, 0, nonce);
                _ = await this.ExchangeUdpAsync(endpoint, unmapPacket, cancellationToken).ConfigureAwait(false);
            }

            return parsed;
        }

        return new UpnpGatewayMapResult(false, 0, UpnpErrorCodes.NoGateway, "No active gateway protocol.");
    }

    public async Task<UpnpGatewayUnmapResult> DeletePortMappingAsync(
        UpnpDiscoveredGateway gateway,
        UpnpPortMappingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(request);

        if (!string.Equals(request.Protocol, UpnpPortAllowlist.TcpProtocol, StringComparison.Ordinal))
        {
            return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.InvalidPortRefused, "Only TCP port mappings are allowed.");
        }

        if (!UpnpPortAllowlist.IsValidPort(request.InternalPort) || !UpnpPortAllowlist.IsValidPort(request.ExternalPort))
        {
            return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.InvalidPortRefused, "Port must be between 1 and 65535.");
        }

        if (gateway.Protocol is UpnpProtocolKind.UpnpIgdV1 or UpnpProtocolKind.UpnpIgdV2)
        {
            if (!UpnpSsrfGuard.ValidateDeviceUrl(gateway.ControlUrl, gateway.GatewayAddress, out var ssrfError)
                || string.IsNullOrWhiteSpace(gateway.ServiceType))
            {
                return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.InvalidPortRefused, ssrfError ?? "Invalid gateway control URL.");
            }

            var envelope = UpnpWireProtocol.BuildDeletePortMappingEnvelope(gateway.ServiceType, request);
            var (ok, _, _, errorCode, errorDetail) = await this.SendSoapAsync(
                gateway.ControlUrl!,
                gateway.ServiceType,
                "DeletePortMapping",
                envelope,
                cancellationToken).ConfigureAwait(false);

            // An entry which the router doesn't know (any more), for example after its restart, is closed already.
            return ok || errorCode == UpnpErrorCodes.NoSuchMapping
                ? new UpnpGatewayUnmapResult(true, null, null)
                : new UpnpGatewayUnmapResult(false, errorCode, errorDetail);
        }

        if (gateway.Protocol == UpnpProtocolKind.NatPmp)
        {
            var endpoint = new IPEndPoint(gateway.GatewayAddress, UpnpWireProtocol.NatPmpPcpPort);
            var packet = UpnpWireProtocol.BuildNatPmpMapTcpRequest(request.InternalPort, request.ExternalPort, 0);
            var resp = await this.ExchangeUdpAsync(endpoint, packet, cancellationToken).ConfigureAwait(false);
            if (resp is null)
            {
                return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.Timeout, "NAT-PMP unmap request timed out.");
            }

            var parsed = UpnpWireProtocol.ParseNatPmpMapResponse(resp, request.InternalPort, request.ExternalPort, isUnmap: true);
            return new UpnpGatewayUnmapResult(parsed.Ok, parsed.ErrorCode, parsed.ErrorDetail);
        }

        if (gateway.Protocol == UpnpProtocolKind.Pcp)
        {
            var localAddress = await this.GetLocalAddressForGatewayAsync(gateway.GatewayAddress, cancellationToken).ConfigureAwait(false);
            if (localAddress is null)
            {
                return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.NoGateway, "Could not determine local LAN address for PCP unmap.");
            }

            var endpoint = new IPEndPoint(gateway.GatewayAddress, UpnpWireProtocol.NatPmpPcpPort);
            var nonce = this.GetOrCreatePcpNonce(gateway.GatewayAddress, request.InternalPort, request.ExternalPort);
            var packet = UpnpWireProtocol.BuildPcpMapTcpRequest(localAddress, request.InternalPort, request.ExternalPort, 0, nonce);
            var resp = await this.ExchangeUdpAsync(endpoint, packet, cancellationToken).ConfigureAwait(false);
            if (resp is null)
            {
                return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.Timeout, "PCP unmap request timed out.");
            }

            var parsed = UpnpWireProtocol.ParsePcpMapResponse(resp, nonce, request.InternalPort, request.ExternalPort, isUnmap: true);
            return new UpnpGatewayUnmapResult(parsed.Ok, parsed.ErrorCode, parsed.ErrorDetail);
        }

        return new UpnpGatewayUnmapResult(false, UpnpErrorCodes.NoGateway, "No active gateway protocol.");
    }

    public Task<IPAddress?> GetLocalAddressForGatewayAsync(IPAddress gatewayAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gatewayAddress);
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(UpnpIpClassifier.Normalize(gatewayAddress), UpnpWireProtocol.NatPmpPcpPort);
            if (socket.LocalEndPoint is IPEndPoint ep)
            {
                return Task.FromResult<IPAddress?>(UpnpIpClassifier.Normalize(ep.Address));
            }
        }
        catch (SocketException)
        {
        }

        return Task.FromResult<IPAddress?>(null);
    }

    /// <summary>Fetches and validates an IGD description XML from <paramref name="locationUrl"/> (no redirects, bounded XML, DTD disabled).</summary>
    internal async Task<UpnpDiscoveredGateway?> FetchAndParseDescriptionAsync(
        Uri locationUrl,
        IPAddress responderGatewayIp,
        CancellationToken cancellationToken)
    {
        if (!UpnpSsrfGuard.ValidateDeviceUrl(locationUrl, responderGatewayIp, out var urlError))
        {
            this._logger.LogWarning("Rejected UPnP description URL due to SSRF guard: {Reason}", urlError);
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, locationUrl);
            using var response = await this._http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                this._logger.LogWarning("Rejected UPnP description redirect (HTTP {StatusCode}).", (int)response.StatusCode);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var xml = await UpnpSsrfGuard.ReadBoundedStringAsync(response, UpnpSsrfGuard.MaxXmlBytes, cancellationToken).ConfigureAwait(false);
            var parsed = UpnpWireProtocol.ParseIgdDescription(xml, locationUrl, responderGatewayIp, out var errorDetail);
            if (parsed is null)
            {
                this._logger.LogWarning("Rejected UPnP description XML: {Reason}", errorDetail);
                return null;
            }

            return new UpnpDiscoveredGateway(
                parsed.Value.Protocol,
                UpnpIpClassifier.Normalize(responderGatewayIp),
                parsed.Value.ControlUrl,
                parsed.Value.ServiceType);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            this._logger.LogDebug("UPnP description fetch failed: {Message}", ex.Message);
            return null;
        }
    }

    internal async Task<UpnpDiscoveredGateway?> DiscoverSsdpAsync(CancellationToken cancellationToken)
    {
        var defaultGateway = this.ResolveDefaultGateway();
        if (defaultGateway is null || !UpnpIpClassifier.IsPrivateLanGateway(defaultGateway))
        {
            return null;
        }

        var normalizedGateway = UpnpIpClassifier.Normalize(defaultGateway);
        string[] searchTargets = [UpnpWireProtocol.IgdDeviceTypeV2, UpnpWireProtocol.IgdDeviceTypeV1];
        var multicast = new IPEndPoint(UpnpWireProtocol.SsdpMulticastAddress, UpnpWireProtocol.SsdpPort);

        foreach (var target in searchTargets)
        {
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.ReceiveTimeout = 1500;
                udp.EnableBroadcast = false;
                var query = UpnpWireProtocol.BuildSsdpSearchPacket(target, mxSeconds: 2);
                await udp.SendAsync(query, query.Length, multicast).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
                var packetsProcessed = 0;
                while (!timeoutCts.IsCancellationRequested && packetsProcessed < UpnpWireProtocol.MaxSsdpPacketsPerTarget)
                {
                    var result = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                    packetsProcessed++;

                    if (result.Buffer.Length > UpnpWireProtocol.MaxSsdpPacketBytes)
                    {
                        continue;
                    }

                    var responderIp = UpnpIpClassifier.Normalize(result.RemoteEndPoint.Address);
                    if (!UpnpIpClassifier.IsPrivateLanGateway(responderIp) || !responderIp.Equals(normalizedGateway))
                    {
                        continue;
                    }

                    var text = Encoding.ASCII.GetString(result.Buffer);
                    var location = UpnpWireProtocol.ParseSsdpLocation(text);
                    if (location is null)
                    {
                        continue;
                    }

                    var gateway = await this.FetchAndParseDescriptionAsync(location, responderIp, timeoutCts.Token).ConfigureAwait(false);
                    if (gateway is not null)
                    {
                        return gateway;
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return null;
                }
            }
        }

        return null;
    }

    private async Task<(bool Ok, HttpStatusCode StatusCode, string Body, string? ErrorCode, string? ErrorDetail)> SendSoapAsync(
        Uri controlUrl,
        string serviceType,
        string action,
        string envelope,
        CancellationToken cancellationToken)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, controlUrl);
            req.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{serviceType}#{action}\"");
            req.Content = new StringContent(envelope, Encoding.UTF8, "text/xml");

            using var resp = await this._http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)resp.StatusCode is >= 300 and < 400)
            {
                return (false, resp.StatusCode, string.Empty, UpnpErrorCodes.UnknownError, "Gateway redirected SOAP request; redirects are forbidden.");
            }

            var body = await UpnpSsrfGuard.ReadBoundedStringAsync(resp, UpnpSsrfGuard.MaxXmlBytes, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var (code, detail) = UpnpWireProtocol.ParseSoapFault(body, resp.StatusCode);
                return (false, resp.StatusCode, body, code, detail);
            }

            return (true, resp.StatusCode, body, null, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (false, 0, string.Empty, UpnpErrorCodes.Timeout, $"Gateway SOAP {action} timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            return (false, 0, string.Empty, UpnpErrorCodes.UnknownError, ex.Message);
        }
    }

    internal static bool IsExpectedUdpSource(IPEndPoint remoteEndPoint, IPEndPoint expectedTarget)
    {
        ArgumentNullException.ThrowIfNull(remoteEndPoint);
        ArgumentNullException.ThrowIfNull(expectedTarget);

        return UpnpIpClassifier.Normalize(remoteEndPoint.Address).Equals(UpnpIpClassifier.Normalize(expectedTarget.Address))
            && remoteEndPoint.Port == expectedTarget.Port;
    }

    internal async Task<byte[]?> ExchangeUdpAsync(IPEndPoint target, byte[] request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);

        if (this._udpExchangeOverride is not null)
        {
            return await this._udpExchangeOverride(target, request, cancellationToken).ConfigureAwait(false);
        }

        var normalizedTarget = new IPEndPoint(UpnpIpClassifier.Normalize(target.Address), target.Port);
        if (normalizedTarget.Address.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(normalizedTarget);
            await udp.SendAsync(request.AsMemory(), cancellationToken).ConfigureAwait(false);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
            while (!timeoutCts.IsCancellationRequested)
            {
                var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                if (!IsExpectedUdpSource(received.RemoteEndPoint, normalizedTarget))
                {
                    continue;
                }

                return received.Buffer;
            }

            return null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        {
            return null;
        }
    }

    private IPAddress? ResolveDefaultGateway() =>
        this._defaultGatewayOverride is not null
            ? this._defaultGatewayOverride()
            : FindDefaultIpv4Gateway();

    private byte[] GetOrCreatePcpNonce(IPAddress gateway, int internalPort, int externalPort)
    {
        var key = (UpnpIpClassifier.Normalize(gateway), internalPort, externalPort);
        lock (this._nonceGate)
        {
            if (!this._pcpNonces.TryGetValue(key, out var nonce))
            {
                nonce = RandomNumberGenerator.GetBytes(12);
                this._pcpNonces[key] = nonce;
            }

            return nonce;
        }
    }

    private static IPAddress? FindDefaultIpv4Gateway()
    {
        IPAddress? virtualFallback = null;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var isVirtual = IsLikelyVirtualAdapter(nic.Name, nic.Description);
                var props = nic.GetIPProperties();
                foreach (var gw in props.GatewayAddresses)
                {
                    var normalized = UpnpIpClassifier.Normalize(gw.Address);
                    if (!UpnpIpClassifier.IsPrivateLanGateway(normalized))
                    {
                        continue;
                    }

                    if (!isVirtual)
                    {
                        return normalized;
                    }

                    virtualFallback ??= normalized;
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return virtualFallback;
    }

    private static bool IsLikelyVirtualAdapter(string? name, string? description)
    {
        static bool Matches(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string[] tokens = ["vethernet", "wsl", "hyper-v", "docker", "vmware", "virtualbox", "vbox", "tailscale", "zerotier", "wireguard", "npcap", "loopback"];
            foreach (var token in tokens)
            {
                if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            foreach (var part in value.Split([' ', '-', '_', '.', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Equals("tun", StringComparison.OrdinalIgnoreCase)
                    || part.Equals("tap", StringComparison.OrdinalIgnoreCase)
                    || part.StartsWith("utun", StringComparison.OrdinalIgnoreCase)
                    || (part.StartsWith("tun", StringComparison.OrdinalIgnoreCase) && part.Length > 3 && char.IsDigit(part[3]))
                    || (part.StartsWith("tap", StringComparison.OrdinalIgnoreCase) && part.Length > 3 && char.IsDigit(part[3])))
                {
                    return true;
                }
            }

            return false;
        }

        return Matches(name) || Matches(description);
    }

    public void Dispose()
    {
        if (this._ownsHttp)
        {
            this._http.Dispose();
        }
    }
}
