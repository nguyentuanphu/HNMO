// <copyright file="HostSettingsValidator.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

/// <summary>
/// Provides validation for <see cref="HostSettings"/>.
/// </summary>
public static class HostSettingsValidator
{
    /// <summary>
    /// Validates the given <see cref="HostSettings"/> instance.
    /// </summary>
    /// <param name="settings">The settings to validate.</param>
    /// <param name="checkPortAvailability">Whether to probe TCP port availability for changed ports.</param>
    /// <param name="currentlyBoundPorts">Ports already bound by the running instance (skipped in availability checks).</param>
    /// <returns>A list of validation error messages; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(
        HostSettings settings,
        bool checkPortAvailability = false,
        IReadOnlySet<int>? currentlyBoundPorts = null)
    {
        var errors = new List<string>();
        ValidatePort(settings.WebPort, nameof(settings.WebPort), errors);
        ValidatePort(settings.AdminPort, nameof(settings.AdminPort), errors);
        ValidatePort(settings.ConnectServerPort, nameof(settings.ConnectServerPort), errors);
        ValidatePort(settings.DatabasePort, nameof(settings.DatabasePort), errors);

        var ports = new[]
        {
            (Name: nameof(settings.WebPort), Port: settings.WebPort),
            (Name: nameof(settings.AdminPort), Port: settings.AdminPort),
            (Name: nameof(settings.ConnectServerPort), Port: settings.ConnectServerPort),
            (Name: nameof(settings.DatabasePort), Port: settings.DatabasePort),
        };

        var seen = new Dictionary<int, string>();
        foreach (var (name, port) in ports)
        {
            if (port is < 1 or > 65535)
            {
                continue;
            }

            if (seen.TryGetValue(port, out var first))
            {
                errors.Add(T($"Port {port} is assigned to both {first} and {name}.", $"Cổng {port} được gán cho cả {first} và {name}."));
            }
            else
            {
                seen[port] = name;
                if (checkPortAvailability && (currentlyBoundPorts is null || !currentlyBoundPorts.Contains(port)) && !IsPortAvailable(port))
                {
                    errors.Add(T($"Port {port} ({name}) is already in use.", $"Cổng {port} ({name}) đang được dùng."));
                }
            }
        }

        if (string.IsNullOrWhiteSpace(settings.PublicAddress) || !IsValidHostOrUrl(settings.PublicAddress))
        {
            errors.Add(T("PublicAddress must be a valid hostname, IP address, or HTTP(S) URL.", "PublicAddress phải là tên máy, địa chỉ IP hoặc URL HTTP(S) hợp lệ."));
        }

        if (!IsValidGameAddress(settings.GameAddress))
        {
            errors.Add(T("GameAddress must be empty, \"public\", a DNS name or an IPv4 address.", "GameAddress phải để trống, \"public\", một tên miền hoặc một địa chỉ IPv4."));
        }

        if (settings.GameAddressRefreshSeconds != 0 && settings.GameAddressRefreshSeconds is < 30 or > 86400)
        {
            errors.Add(T("GameAddressRefreshSeconds must be 0 (off) or between 30 and 86400.", "GameAddressRefreshSeconds phải là 0 (tắt) hoặc từ 30 đến 86400."));
        }

        if (string.IsNullOrWhiteSpace(settings.OpenBrowserUrl)
            || !Uri.TryCreate(settings.OpenBrowserUrl, UriKind.Absolute, out var browserUri)
            || (browserUri.Scheme != Uri.UriSchemeHttp && browserUri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add(T("OpenBrowserUrl must be a valid HTTP or HTTPS URL.", "OpenBrowserUrl phải là một URL HTTP hoặc HTTPS hợp lệ."));
        }

        if (settings.RelayConnectTimeoutSeconds is < 1 or > 120)
        {
            errors.Add(T("RelayConnectTimeoutSeconds must be between 1 and 120.", "RelayConnectTimeoutSeconds phải từ 1 đến 120."));
        }

        if (settings.ConnectionIdleTimeoutSeconds is < 5 or > 600)
        {
            errors.Add(T("ConnectionIdleTimeoutSeconds must be between 5 and 600.", "ConnectionIdleTimeoutSeconds phải từ 5 đến 600."));
        }

        if (settings.RelayAllowedHosts.Length == 0 || settings.RelayAllowedHosts.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add(T("RelayAllowedHosts must contain at least one valid host.", "RelayAllowedHosts phải có ít nhất một máy hợp lệ."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseHost))
        {
            errors.Add(T("DatabaseHost is required.", "Cần nhập DatabaseHost."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseName))
        {
            errors.Add(T("DatabaseName is required.", "Cần nhập DatabaseName."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseUser))
        {
            errors.Add(T("DatabaseUser is required.", "Cần nhập DatabaseUser."));
        }

        // The admin panel can be reached from the website: its paths must not point outside the HNMO folder, or an
        // administrator could have files written, or programs started, anywhere on the host.
        foreach (var (name, path) in new[]
        {
            (nameof(HostSettings.DataPath), settings.DataPath),
            (nameof(HostSettings.VendorPath), settings.VendorPath),
            (nameof(HostSettings.PostgresPath), settings.PostgresPath),
            (nameof(HostSettings.SavePath), settings.SavePath),
            (nameof(HostSettings.ServerPath), settings.ServerPath),
            (nameof(HostSettings.LicenseFilePath), settings.LicenseFilePath),
        })
        {
            if (!IsInsideInstallFolder(path))
            {
                errors.Add(T($"{name} must be a relative path inside the HNMO folder (for example \"../save\").", $"{name} phải là đường dẫn tương đối nằm trong thư mục HNMO (ví dụ \"../save\")."));
            }
        }

        if (string.IsNullOrWhiteSpace(settings.ServerProgram) || settings.ServerProgram.IndexOfAny(['/', '\\', ':']) >= 0 || settings.ServerProgram.Contains("..", StringComparison.Ordinal))
        {
            errors.Add(T("ServerProgram must be a program name only, without a folder.", "ServerProgram chỉ được là tên chương trình, không kèm thư mục."));
        }

        if (!HostSettings.IsValidTimeZoneId(settings.TimeZoneId))
        {
            errors.Add(T($"TimeZoneId '{settings.TimeZoneId.Trim()}' is not a known timezone.", $"TimeZoneId '{settings.TimeZoneId.Trim()}' không phải là múi giờ đã biết."));
        }

        return errors;
    }

    /// <summary>
    /// Tells whether a path, taken relative to one of the HNMO folder's parts (server, web), stays inside the HNMO
    /// folder: it is relative and climbs at most out of that part ("../save" is fine, "../../x" or "C:\x" is not).
    /// </summary>
    /// <param name="path">The configured path.</param>
    /// <returns><c>true</c> if the path stays inside the HNMO folder.</returns>
    public static bool IsInsideInstallFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var depth = 1;
        foreach (var segment in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                if (--depth < 0)
                {
                    return false;
                }
            }
            else if (segment != ".")
            {
                depth++;
            }
        }

        return true;
    }

    /// <summary>
    /// Tells whether a value can be <see cref="HostSettings.GameAddress"/>: empty (local default), <c>public</c>, an
    /// IPv4 address or a DNS name (no URL, no port, no IPv6: the connection info carries an IPv4 text of at most 15
    /// characters, a name is looked up by the server).
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><c>true</c> if it can be used.</returns>
    public static bool IsValidGameAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Equals("public", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.Length > 253)
        {
            return false;
        }

        return Uri.CheckHostName(trimmed) switch
        {
            UriHostNameType.IPv4 => System.Net.IPAddress.TryParse(trimmed, out var ip) && ip.ToString() == trimmed,
            UriHostNameType.Dns => true,
            _ => false,
        };
    }

    /// <summary>Picks the message in the UI language: Vietnamese for "vi", English otherwise (the admin panel shows it).</summary>
    /// <param name="english">The English message.</param>
    /// <param name="vietnamese">The Vietnamese message.</param>
    /// <returns>The message in the UI language.</returns>
    private static string T(string english, string vietnamese) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vietnamese : english;

    private static void ValidatePort(int port, string name, List<string> errors)
    {
        if (port is < 1 or > 65535)
        {
            errors.Add(T($"{name} must be between 1 and 65535.", $"{name} phải từ 1 đến 65535."));
        }
    }

    private static bool IsValidHostOrUrl(string value)
    {
        var trimmed = value.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return !string.IsNullOrWhiteSpace(uri.Host);
        }

        return Uri.CheckHostName(trimmed) != UriHostNameType.Unknown;
    }

    private static bool IsPortAvailable(int port)
    {
        try
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
    }
}
