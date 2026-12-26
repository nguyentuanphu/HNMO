// <copyright file="UriSchemeRegistrar.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// Parses <c>hnmo://join?...</c> deep links, enforces parameter safety rules,
/// and validates bundle/executable paths for protocol registration.
/// </summary>
public static class UriSchemeRegistrar
{
    /// <summary>
    /// Custom URI scheme registered in <c>Info.plist</c> and per-user protocol handlers.
    /// </summary>
    public const string Scheme = "hnmo";

    private const int DefaultConnectPort = 44406;
    private const int MaxUriLength = 2048;

    private static readonly string[] StagingMarkerSegments =
    {
        "/.hnmo-update-staging/",
        "\\.hnmo-update-staging\\",
    };

    /// <summary>
    /// Normalizes a realm season key to one of <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>.
    /// </summary>
    /// <param name="rawSeason">Input season key or label.</param>
    /// <returns>The normalized key, defaulting to <c>s6</c>.</returns>
    public static string NormalizeSeason(string? rawSeason)
    {
        if (string.IsNullOrWhiteSpace(rawSeason))
        {
            return "s6";
        }

        return rawSeason.Trim().ToLowerInvariant() switch
        {
            "s9" or "season9" or "season-9" or "season 9" => "s9",
            "arena" or "hnmo-arena" or "arena-s6" => "arena",
            "classic" or "0.97d" or "097d" or "c097" => "classic",
            _ => "s6",
        };
    }

    /// <summary>
    /// Returns whether <paramref name="candidatePath"/> points inside an update staging folder,
    /// which must never overwrite the user's stable <c>hnmo://</c> app registration.
    /// </summary>
    /// <param name="candidatePath">Executable or bundle path to inspect.</param>
    /// <returns><c>true</c> when the path lies inside an <c>.hnmo-update-staging</c> folder.</returns>
    public static bool IsPathInsideUpdateStaging(string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(candidatePath).Replace('\\', '/');
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalized = candidatePath.Replace('\\', '/');
        }

        if (normalized.Contains(StagingMarkerSegments[0], StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.EndsWith("/.hnmo-update-staging", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates and parses an <c>hnmo://join?...</c> link into a <see cref="JoinRequest"/>.
    /// Refuses URLs carrying password parameters or malformed hosts/ports/URLs.
    /// </summary>
    /// <param name="rawUri">Raw URI string from AppleEvent, CLI, or single-instance IPC.</param>
    /// <param name="request">Parsed request when valid; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if the URI is a valid <c>hnmo://join</c> link; otherwise <c>false</c>.</returns>
    public static bool TryParseJoinUri(string? rawUri, out JoinRequest? request)
    {
        request = null;
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return false;
        }

        var trimmed = rawUri.Trim();
        if (trimmed.Length > MaxUriLength)
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var action = uri.Host;
        if (!string.Equals(action, "join", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Read the query from the raw input string because Uri.Query re-escapes bare '%' as '%25'.
        var queryStart = trimmed.IndexOf('?');
        var rawQuery = string.Empty;
        if (queryStart >= 0)
        {
            var fragmentStart = trimmed.IndexOf('#', queryStart);
            rawQuery = fragmentStart >= 0 ? trimmed[queryStart..fragmentStart] : trimmed[queryStart..];
        }

        if (!TryParseQueryString(rawQuery, out var query))
        {
            return false;
        }

        if (query.ContainsKey("password") || query.ContainsKey("pass") || query.ContainsKey("pwd"))
        {
            return false;
        }

        query.TryGetValue("host", out var rawHost);
        var host = GameLauncher.ValidateClientHost(rawHost);
        if (host is null)
        {
            return false;
        }

        var port = DefaultConnectPort;
        if (query.TryGetValue("port", out var rawPort) && !string.IsNullOrWhiteSpace(rawPort))
        {
            if (!int.TryParse(rawPort, out port) || port < 1 || port > 65535)
            {
                return false;
            }
        }

        var name = query.TryGetValue("name", out var rawName) && !string.IsNullOrWhiteSpace(rawName)
            ? rawName.Trim()
            : host;

        query.TryGetValue("season", out var rawSeason);
        var season = NormalizeSeason(rawSeason);

        string? websiteUrl = null;
        if (query.TryGetValue("url", out var rawWebsite) && !string.IsNullOrWhiteSpace(rawWebsite))
        {
            if (Uri.TryCreate(rawWebsite.Trim(), UriKind.Absolute, out var parsedSite) &&
                (string.Equals(parsedSite.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parsedSite.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                websiteUrl = parsedSite.GetLeftPart(UriPartial.Authority);
            }
        }

        var serverId = query.TryGetValue("serverId", out var rawServerId) && !string.IsNullOrWhiteSpace(rawServerId)
            ? rawServerId.Trim()
            : null;

        query.TryGetValue("user", out var rawUser);
        query.TryGetValue("ticket", out var rawTicket);
        var username = string.IsNullOrWhiteSpace(rawUser) ? null : rawUser.Trim();
        var ticket = string.IsNullOrWhiteSpace(rawTicket) ? null : rawTicket.Trim();

        // A one-time ticket without an account name cannot log in, and vice versa.
        if (ticket is not null && username is null)
        {
            return false;
        }

        request = new JoinRequest(host, port, name, season, websiteUrl, serverId, username, ticket);
        return true;
    }

    /// <summary>
    /// Formats a sanitized <c>hnmo://join?...</c> URI (excluding credentials) for sharing or IPC.
    /// </summary>
    /// <param name="request">The join request.</param>
    /// <returns>The encoded deep-link URI string.</returns>
    public static string BuildJoinUri(JoinRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sb = new StringBuilder();
        sb.Append("hnmo://join?host=").Append(Uri.EscapeDataString(request.Host));
        sb.Append("&port=").Append(request.Port);
        sb.Append("&season=").Append(Uri.EscapeDataString(NormalizeSeason(request.Season)));
        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            sb.Append("&name=").Append(Uri.EscapeDataString(request.Name));
        }

        if (!string.IsNullOrWhiteSpace(request.WebsiteUrl))
        {
            sb.Append("&url=").Append(Uri.EscapeDataString(request.WebsiteUrl));
        }

        if (!string.IsNullOrWhiteSpace(request.ServerId))
        {
            sb.Append("&serverId=").Append(Uri.EscapeDataString(request.ServerId));
        }

        return sb.ToString();
    }

    private static bool TryParseQueryString(string query, out Dictionary<string, string> result)
    {
        result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var trimmed = query.StartsWith('?') ? query[1..] : query;
        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var sepIndex = pair.IndexOf('=');
            var rawKey = (sepIndex >= 0 ? pair[..sepIndex] : pair).Replace('+', ' ');
            var rawValue = sepIndex >= 0 ? pair[(sepIndex + 1)..].Replace('+', ' ') : string.Empty;
            if (!HasValidPercentEncoding(rawKey) || !HasValidPercentEncoding(rawValue))
            {
                return false;
            }

            string key;
            string value;
            try
            {
                key = Uri.UnescapeDataString(rawKey);
                value = Uri.UnescapeDataString(rawValue);
            }
            catch (UriFormatException)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(key))
            {
                result[key] = value;
            }
        }

        return true;
    }

    private static bool HasValidPercentEncoding(string raw)
    {
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '%')
            {
                continue;
            }

            if (i + 2 >= raw.Length || !char.IsAsciiHexDigit(raw[i + 1]) || !char.IsAsciiHexDigit(raw[i + 2]))
            {
                return false;
            }

            i += 2;
        }

        return true;
    }
}
