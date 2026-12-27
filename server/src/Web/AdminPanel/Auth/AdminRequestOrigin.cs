// <copyright file="AdminRequestOrigin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Reasons why an AdminPanel Google OAuth request origin could not be trusted.
/// </summary>
public enum AdminGoogleStartFailureKind
{
    /// <summary>No failure.</summary>
    None,

    /// <summary>Non-loopback transport must use HTTPS.</summary>
    RequiresHttps,

    /// <summary>The request <c>Host</c> or <c>X-Forwarded-Host</c> is invalid or not in the configured allowlist.</summary>
    OriginNotAllowed,
}

/// <summary>
/// Resolves effective HTTPS transport and allowlisted public callback origins behind <c>AdminGateway</c>
/// or reverse proxies without weakening <see cref="HostComputerRequest.IsFromHostComputer"/>.
/// </summary>
public static class AdminRequestOrigin
{
    /// <summary>
    /// Determines whether the request arrived over HTTPS directly or via a trusted loopback or private-link proxy with <c>X-Forwarded-Proto: https</c>.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="trustedProxyEntries">Optional trusted private-link proxy IP/CIDR entries.</param>
    /// <returns><see langword="true"/> when transport is effectively HTTPS.</returns>
    public static bool IsEffectiveHttps(HttpContext? context, IEnumerable<string>? trustedProxyEntries = null)
    {
        if (context is null)
        {
            return false;
        }

        if (context.Request.IsHttps)
        {
            return true;
        }

        if (context.Connection.RemoteIpAddress is { } remote
            && (IPAddress.IsLoopback(remote) || AdminPanelEdgeProtection.IsTrustedPrivateProxy(remote, trustedProxyEntries))
            && string.Equals(context.Request.Headers["X-Forwarded-Proto"].FirstOrDefault()?.Trim(), Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="host"/> is a valid Tailscale MagicDNS hostname (<c>*.ts.net</c>).
    /// </summary>
    /// <param name="host">The hostname to validate.</param>
    /// <returns><see langword="true"/> when valid MagicDNS host.</returns>
    public static bool IsTailscaleMagicDnsHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253)
        {
            return false;
        }

        var trimmed = host.Trim().Trim('[', ']');
        return trimmed.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
            && trimmed.Length > ".ts.net".Length
            && !trimmed.Contains('/', StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal)
            && !trimmed.Any(char.IsWhiteSpace)
            && Uri.CheckHostName(trimmed) == UriHostNameType.Dns;
    }

    /// <summary>Gets or sets how the addresses of a host name are looked up (tests only).</summary>
    internal static Func<string, IReadOnlyCollection<IPAddress>> ResolveHostAddresses { get; set; } = LookUpHostAddresses;

    /// <summary>Gets or sets how the Tailscale addresses of this computer are read (tests only).</summary>
    internal static Func<IReadOnlyCollection<IPAddress>> OwnTailscaleAddresses { get; set; } = ReadOwnTailscaleAddresses;

    /// <summary>
    /// Whether <paramref name="host"/> is the MagicDNS name of this computer: it leads to a Tailscale address of its own.
    /// The name of any other computer, in this tailnet or another one, is not.
    /// </summary>
    /// <param name="host">The hostname to check.</param>
    /// <returns><see langword="true"/> for this computer's own name.</returns>
    internal static bool IsOwnTailscaleHost(string? host)
    {
        if (!IsTailscaleMagicDnsHost(host))
        {
            return false;
        }

        var own = OwnTailscaleAddresses();
        return own.Count > 0 && ResolveHostAddresses(host!.Trim()).Any(own.Contains);
    }

    private static IReadOnlyCollection<IPAddress> LookUpHostAddresses(string host)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            return Task.Run(() => Dns.GetHostAddressesAsync(host, timeout.Token)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
        {
            return [];
        }
    }

    private static IReadOnlyCollection<IPAddress> ReadOwnTailscaleAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni => ni.OperationalStatus is not OperationalStatus.Down)
                .SelectMany(ni => ni.GetIPProperties().UnicastAddresses)
                .Select(unicast => unicast.Address)
                .Where(HostSettingsValidator.IsTailscaleIpv4)
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>
    /// Gets the normalized <see cref="HttpRequest.PathBase"/> without a trailing slash.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <returns>Empty string or <c>/prefix</c>.</returns>
    public static string EffectivePathBase(HttpContext? context)
    {
        if (context is null || !context.Request.PathBase.HasValue)
        {
            return string.Empty;
        }

        var value = context.Request.PathBase.Value;
        return string.IsNullOrEmpty(value) ? string.Empty : value.TrimEnd('/');
    }

    /// <summary>
    /// Resolves a trusted callback origin (scheme + host + optional non-default port) from <paramref name="context"/>,
    /// enforcing loopback-only for host-computer callers and HTTPS + explicit allowlist for remote callers.
    /// </summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="allowedOriginEntries">Configured origin entries (for example <c>https://mu.example.com</c>).</param>
    /// <param name="publicAddress">Configured <c>HostSettings.PublicAddress</c>.</param>
    /// <param name="openBrowserUrl">Configured <c>HostSettings.OpenBrowserUrl</c>.</param>
    /// <param name="webPort">Configured <c>HostSettings.WebPort</c>.</param>
    /// <param name="origin">The resolved canonical origin when successful.</param>
    /// <param name="failure">The refusal reason when unsuccessful.</param>
    /// <param name="trustedProxyEntries">Optional trusted private-link proxy IP/CIDR entries.</param>
    /// <returns><see langword="true"/> if the origin is valid and trusted; otherwise <see langword="false"/>.</returns>
    public static bool TryResolveCallbackOrigin(
        HttpContext context,
        IEnumerable<string> allowedOriginEntries,
        string? publicAddress,
        string? openBrowserUrl,
        int webPort,
        out string origin,
        out AdminGoogleStartFailureKind failure,
        IEnumerable<string>? trustedProxyEntries = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(allowedOriginEntries);

        origin = string.Empty;
        failure = AdminGoogleStartFailureKind.None;

        var hostHeader = context.Request.Host;
        if (!hostHeader.HasValue || !IsSafeHostHeaderValue(hostHeader.Value))
        {
            failure = AdminGoogleStartFailureKind.OriginNotAllowed;
            return false;
        }

        var forwardedHostValues = context.Request.Headers["X-Forwarded-Host"];
        if (forwardedHostValues.Count > 1)
        {
            failure = AdminGoogleStartFailureKind.OriginNotAllowed;
            return false;
        }

        if (forwardedHostValues.Count == 1)
        {
            var forwardedHost = forwardedHostValues[0]?.Trim() ?? string.Empty;
            if (!IsSafeHostHeaderValue(forwardedHost)
                || forwardedHost.Contains(',', StringComparison.Ordinal)
                || !string.Equals(forwardedHost, hostHeader.Value, StringComparison.OrdinalIgnoreCase))
            {
                failure = AdminGoogleStartFailureKind.OriginNotAllowed;
                return false;
            }
        }

        if (HostComputerRequest.IsFromHostComputer(context))
        {
            var hostName = hostHeader.Host;
            if (!IsLoopbackHost(hostName))
            {
                failure = AdminGoogleStartFailureKind.OriginNotAllowed;
                return false;
            }

            if (hostHeader.Port is { } localPort && (localPort < 1 || localPort > 65535))
            {
                failure = AdminGoogleStartFailureKind.OriginNotAllowed;
                return false;
            }

            var scheme = context.Request.IsHttps ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
            origin = FormatOrigin(scheme, hostName, hostHeader.Port);
            return true;
        }

        // External / proxied request must arrive over HTTPS.
        if (!IsEffectiveHttps(context, trustedProxyEntries))
        {
            failure = AdminGoogleStartFailureKind.RequiresHttps;
            return false;
        }

        var requestHost = hostHeader.Host;
        var requestPort = hostHeader.Port ?? 443;
        if (requestPort < 1 || requestPort > 65535)
        {
            failure = AdminGoogleStartFailureKind.OriginNotAllowed;
            return false;
        }

        var allowlist = BuildAllowlist(allowedOriginEntries, publicAddress, openBrowserUrl, webPort);
        foreach (var candidate in allowlist)
        {
            if (string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.Host, requestHost, StringComparison.OrdinalIgnoreCase)
                && candidate.Port == requestPort)
            {
                origin = FormatOrigin(Uri.UriSchemeHttps, candidate.Host, requestPort == 443 ? null : requestPort);
                return true;
            }
        }

        if (IsOwnTailscaleHost(requestHost))
        {
            origin = FormatOrigin(Uri.UriSchemeHttps, requestHost, requestPort == 443 ? null : requestPort);
            return true;
        }

        failure = AdminGoogleStartFailureKind.OriginNotAllowed;
        return false;
    }

    private static List<(string Scheme, string Host, int Port)> BuildAllowlist(
        IEnumerable<string> allowedOriginEntries,
        string? publicAddress,
        string? openBrowserUrl,
        int webPort)
    {
        var results = new List<(string Scheme, string Host, int Port)>();

        foreach (var rawEntry in allowedOriginEntries)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                continue;
            }

            foreach (var token in rawEntry.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Uri.TryCreate(token, UriKind.Absolute, out var uri)
                    && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(uri.Host)
                    && string.IsNullOrEmpty(uri.UserInfo))
                {
                    results.Add((Uri.UriSchemeHttps, uri.Host, uri.Port));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(publicAddress))
        {
            var trimmed = publicAddress.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var pubUri) && !string.IsNullOrWhiteSpace(pubUri.Host))
            {
                if (!IsLoopbackOrWildcardHost(pubUri.Host))
                {
                    results.Add((Uri.UriSchemeHttps, pubUri.Host, pubUri.Scheme == Uri.UriSchemeHttps ? pubUri.Port : 443));
                }
            }
            else if (Uri.CheckHostName(trimmed) != UriHostNameType.Unknown && !IsLoopbackOrWildcardHost(trimmed))
            {
                results.Add((Uri.UriSchemeHttps, trimmed, 443));
                if (webPort is > 0 and <= 65535 and not 443)
                {
                    results.Add((Uri.UriSchemeHttps, trimmed, webPort));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(openBrowserUrl)
            && Uri.TryCreate(openBrowserUrl.Trim(), UriKind.Absolute, out var browserUri)
            && !string.IsNullOrWhiteSpace(browserUri.Host)
            && !IsLoopbackOrWildcardHost(browserUri.Host))
        {
            results.Add((Uri.UriSchemeHttps, browserUri.Host, browserUri.Scheme == Uri.UriSchemeHttps ? browserUri.Port : 443));
        }

        return results;
    }

    private static bool IsSafeHostHeaderValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 260)
        {
            return false;
        }

        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '@' or '\\' or '/'))
        {
            return false;
        }

        var hostPart = HostString.FromUriComponent(value).Host;
        return !string.IsNullOrWhiteSpace(hostPart) && Uri.CheckHostName(hostPart) != UriHostNameType.Unknown;
    }

    private static bool IsLoopbackHost(string host)
    {
        var unbracketed = host.Trim('[', ']');
        return string.Equals(unbracketed, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(unbracketed, out var ip) && IPAddress.IsLoopback(ip));
    }

    private static bool IsLoopbackOrWildcardHost(string host)
    {
        var unbracketed = host.Trim('[', ']');
        return IsLoopbackHost(host)
            || unbracketed == "0.0.0.0"
            || unbracketed == "::";
    }

    private static string FormatOrigin(string scheme, string host, int? port)
    {
        var formattedHost = host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('[')
            ? $"[{host}]"
            : host;
        if (port is not { } p)
        {
            return $"{scheme}://{formattedHost}";
        }

        var isDefault = (scheme == Uri.UriSchemeHttps && p == 443) || (scheme == Uri.UriSchemeHttp && p == 80);
        return isDefault
            ? $"{scheme}://{formattedHost}"
            : $"{scheme}://{formattedHost}:{p.ToString(CultureInfo.InvariantCulture)}";
    }
}
