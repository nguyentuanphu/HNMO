// <copyright file="UriSchemeRegistrar.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

/// <summary>
/// Parsed <c>hnmo://join?...</c> deep link payload.
/// </summary>
public sealed record JoinRequest(
    string Host,
    int Port,
    string Name,
    string Season,
    string? WebsiteUrl,
    string? ServerId,
    string? Username = null,
    string? Ticket = null);

/// <summary>
/// Registers the <c>hnmo://</c> URI scheme under HKCU (no administrator rights required) and parses join links.
/// </summary>
public static class UriSchemeRegistrar
{
    /// <summary>
    /// The custom protocol scheme name.
    /// </summary>
    public const string Scheme = "hnmo";

    /// <summary>
    /// Registers <c>hnmo://</c> for the current Windows user pointing to <paramref name="exePath"/>.
    /// </summary>
    /// <param name="exePath">Full path to <c>HNMO.exe</c>.</param>
    [SupportedOSPlatform("windows")]
    public static void RegisterPerUser(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        try
        {
            using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
            root?.SetValue(string.Empty, "URL:HNMO Protocol");
            root?.SetValue("URL Protocol", string.Empty);

            using var icon = root?.CreateSubKey("DefaultIcon");
            icon?.SetValue(string.Empty, $"\"{exePath}\",0");

            using var command = root?.CreateSubKey(@"shell\open\command");
            command?.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }
        catch (Exception)
        {
            // Non-fatal if registry access is restricted in a sandbox.
        }
    }

    /// <summary>
    /// Parses an <c>hnmo://join?...</c> URI.
    /// </summary>
    /// <param name="rawUri">Raw command-line URI argument.</param>
    /// <param name="request">Parsed join request when valid.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryParseJoinUri(string? rawUri, out JoinRequest? request)
    {
        request = null;
        if (string.IsNullOrWhiteSpace(rawUri)
            || !Uri.TryCreate(rawUri.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "join", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var query = ParseQueryString(uri.Query);
        if (!query.TryGetValue("host", out var host) || string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        host = host.Trim();
        var port = 44406;
        if (query.TryGetValue("port", out var rawPort)
            && (!int.TryParse(rawPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535))
        {
            return false;
        }

        if (query.ContainsKey("password") || query.ContainsKey("pass") || query.ContainsKey("pwd"))
        {
            return false;
        }

        query.TryGetValue("name", out var name);
        query.TryGetValue("season", out var season);
        query.TryGetValue("url", out var url);
        query.TryGetValue("serverId", out var serverId);
        query.TryGetValue("user", out var user);
        if (string.IsNullOrWhiteSpace(user))
        {
            query.TryGetValue("username", out user);
        }

        query.TryGetValue("ticket", out var ticket);
        string? cleanUser = null;
        string? cleanTicket = null;
        if (!string.IsNullOrWhiteSpace(ticket))
        {
            cleanTicket = ticket.Trim();
            if (cleanTicket.Length > 256 || cleanTicket.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(user))
            {
                return false;
            }

            cleanUser = user.Trim();
            if (cleanUser.Length > 32 || cleanUser.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                return false;
            }
        }
        else if (!string.IsNullOrWhiteSpace(user))
        {
            cleanUser = user.Trim();
            if (cleanUser.Length > 32 || cleanUser.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                return false;
            }
        }

        request = new JoinRequest(
            Host: host,
            Port: port,
            Name: string.IsNullOrWhiteSpace(name) ? host : name.Trim(),
            Season: string.IsNullOrWhiteSpace(season) ? "s6" : season.Trim().ToLowerInvariant(),
            WebsiteUrl: string.IsNullOrWhiteSpace(url) ? null : url.Trim().TrimEnd('/'),
            ServerId: string.IsNullOrWhiteSpace(serverId) ? null : serverId.Trim(),
            Username: cleanUser,
            Ticket: cleanTicket);
        return true;
    }

    private static Dictionary<string, string> ParseQueryString(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = query.TrimStart('?');
        if (string.IsNullOrEmpty(trimmed))
        {
            return result;
        }

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..idx].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
            result[key] = value;
        }

        return result;
    }
}
