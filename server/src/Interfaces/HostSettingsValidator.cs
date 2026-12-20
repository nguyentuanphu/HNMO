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
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <returns>A list of validation error messages; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(
        HostSettings settings,
        bool checkPortAvailability = false,
        IReadOnlySet<int>? currentlyBoundPorts = null,
        bool isHubLinked = false)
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
                errors.Add(T($"Port {port} is assigned to both {first} and {name}.", $"Cổng {port} được gán cho cả {Vi(first)} và {Vi(name)}."));
            }
            else
            {
                seen[port] = name;
                if (checkPortAvailability && (currentlyBoundPorts is null || !currentlyBoundPorts.Contains(port)) && !IsPortAvailable(port))
                {
                    errors.Add(T($"Port {port} ({name}) is already in use.", $"Cổng {port} ({Vi(name)}) đang được dùng."));
                }
            }
        }

        if (string.IsNullOrWhiteSpace(settings.PublicAddress) || !IsValidHostOrUrl(settings.PublicAddress))
        {
            errors.Add(T("PublicAddress must be a valid hostname, IP address, or HTTP(S) URL.", $"{Vi(nameof(HostSettings.PublicAddress))} phải là tên máy, địa chỉ IP hoặc URL HTTP(S) hợp lệ."));
        }

        if (!IsValidGameAddress(settings.GameAddress))
        {
            errors.Add(T("GameAddress must be empty, \"public\", a DNS name or an IPv4 address.", $"{Vi(nameof(HostSettings.GameAddress))} phải để trống, \"public\", một tên miền hoặc một địa chỉ IPv4."));
        }

        if (settings.GameAddressRefreshSeconds != 0 && settings.GameAddressRefreshSeconds is < 30 or > 86400)
        {
            errors.Add(T("GameAddressRefreshSeconds must be 0 (off) or between 30 and 86400.", $"{Vi(nameof(HostSettings.GameAddressRefreshSeconds))} phải là 0 (tắt) hoặc từ 30 đến 86400."));
        }

        if (string.IsNullOrWhiteSpace(settings.OpenBrowserUrl)
            || !Uri.TryCreate(settings.OpenBrowserUrl, UriKind.Absolute, out var browserUri)
            || (browserUri.Scheme != Uri.UriSchemeHttp && browserUri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add(T("OpenBrowserUrl must be a valid HTTP or HTTPS URL.", $"{Vi(nameof(HostSettings.OpenBrowserUrl))} phải là một URL HTTP hoặc HTTPS hợp lệ."));
        }

        if (settings.RelayConnectTimeoutSeconds is < 1 or > 120)
        {
            errors.Add(T("RelayConnectTimeoutSeconds must be between 1 and 120.", $"{Vi(nameof(HostSettings.RelayConnectTimeoutSeconds))} phải từ 1 đến 120."));
        }

        if (settings.ConnectionIdleTimeoutSeconds is < 5 or > 600)
        {
            errors.Add(T("ConnectionIdleTimeoutSeconds must be between 5 and 600.", $"{Vi(nameof(HostSettings.ConnectionIdleTimeoutSeconds))} phải từ 5 đến 600."));
        }

        if (settings.RelayAllowedHosts.Length == 0 || settings.RelayAllowedHosts.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add(T("RelayAllowedHosts must contain at least one valid host.", $"{Vi(nameof(HostSettings.RelayAllowedHosts))} phải có ít nhất một máy hợp lệ."));
        }

        if (!HostLeaseRules.TryParseNodeRole(settings.NodeRole, out _))
        {
            errors.Add(T("NodeRole must be empty, active, standby, or draining.", $"{Vi(nameof(HostSettings.NodeRole))} phải để trống, active, standby hoặc draining."));
        }

        if (settings.FailoverUrls is { Count: > 0 })
        {
            foreach (var rawUrl in settings.FailoverUrls)
            {
                if (!IsValidFailoverUrl(rawUrl, allowLoopbackHttp: false))
                {
                    errors.Add(T(
                        "Each FailoverUrls entry must be a public HTTPS origin without credentials, path, query, or fragment (no private or metadata IPs).",
                        $"Mỗi mục trong {Vi(nameof(HostSettings.FailoverUrls))} phải là origin HTTPS công khai không có thông tin đăng nhập, đường dẫn, truy vấn hay fragment (không dùng IP nội bộ hoặc metadata)."));
                    break;
                }
            }
        }

        if (!IsValidDatabaseMode(settings.DatabaseMode))
        {
            errors.Add(T("DatabaseMode must be empty, \"local\", or \"external\".", $"{Vi(nameof(HostSettings.DatabaseMode))} phải để trống, \"local\" hoặc \"external\"."));
        }

        if (!IsValidDatabaseSslMode(settings.DatabaseSslMode))
        {
            errors.Add(T("DatabaseSslMode must be empty or one of Disable, Allow, Prefer, Require, VerifyCA, or VerifyFull.", $"{Vi(nameof(HostSettings.DatabaseSslMode))} phải để trống hoặc là một trong Disable, Allow, Prefer, Require, VerifyCA, VerifyFull."));
        }

        if (!IsValidDatabaseRootCertPath(settings.DatabaseRootCertPath))
        {
            errors.Add(T("DatabaseRootCertPath must not contain path traversal segments (..) or control characters.", $"{Vi(nameof(HostSettings.DatabaseRootCertPath))} không được chứa đoạn đường dẫn (..) hoặc ký tự điều khiển."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseHost))
        {
            errors.Add(T("DatabaseHost is required.", $"Cần nhập {Vi(nameof(HostSettings.DatabaseHost))}."));
        }
        else if (settings.IsExternalDatabase && Uri.CheckHostName(settings.DatabaseHost.Trim()) == UriHostNameType.Unknown)
        {
            errors.Add(T("DatabaseHost must be a valid hostname or IP address when DatabaseMode is external.", $"{Vi(nameof(HostSettings.DatabaseHost))} phải là tên máy hoặc địa chỉ IP hợp lệ khi dùng cơ sở dữ liệu ngoài."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseName))
        {
            errors.Add(T("DatabaseName is required.", $"Cần nhập {Vi(nameof(HostSettings.DatabaseName))}."));
        }

        if (string.IsNullOrWhiteSpace(settings.DatabaseUser))
        {
            errors.Add(T("DatabaseUser is required.", $"Cần nhập {Vi(nameof(HostSettings.DatabaseUser))}."));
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
                errors.Add(T($"{name} must be a relative path inside the HNMO folder (for example \"../save\").", $"{Vi(name)} phải là đường dẫn tương đối nằm trong thư mục HNMO (ví dụ \"../save\")."));
            }
        }

        if (string.IsNullOrWhiteSpace(settings.ServerProgram) || settings.ServerProgram.IndexOfAny(['/', '\\', ':']) >= 0 || settings.ServerProgram.Contains("..", StringComparison.Ordinal))
        {
            errors.Add(T("ServerProgram must be a program name only, without a folder.", $"{Vi(nameof(HostSettings.ServerProgram))} chỉ được là tên chương trình, không kèm thư mục."));
        }

        if (!HostSettings.IsValidTimeZoneId(settings.TimeZoneId))
        {
            errors.Add(T($"TimeZoneId '{settings.TimeZoneId.Trim()}' is not a known timezone.", $"{Vi(nameof(HostSettings.TimeZoneId))} '{settings.TimeZoneId.Trim()}' không phải là múi giờ đã biết."));
        }

        if (!HostSettings.IsValidQuietTime(settings.HostUpdateQuietTime))
        {
            errors.Add(T($"HostUpdateQuietTime '{settings.HostUpdateQuietTime?.Trim()}' must be a time of day like 04:00 (24 hours).", $"{Vi(nameof(HostSettings.HostUpdateQuietTime))} '{settings.HostUpdateQuietTime?.Trim()}' phải là giờ trong ngày, ví dụ 04:00 (24 giờ)."));
        }

        if (!IsValidAdminGoogleMode(settings.AdminGoogleSignInMode))
        {
            errors.Add(T("AdminGoogleSignInMode must be empty, auto, hub_relay, direct, or off.", $"{Vi(nameof(HostSettings.AdminGoogleSignInMode))} phải để trống, auto, hub_relay, direct hoặc off."));
        }

        if (!IsValidAdminGoogleAllowedOriginList(settings.AdminGoogleAllowedOrigin))
        {
            errors.Add(T("AdminGoogleAllowedOrigin must be valid HTTPS origins (or loopback HTTP) without paths, queries, or userinfo.", $"{Vi(nameof(HostSettings.AdminGoogleAllowedOrigin))} phải là các origin HTTPS hợp lệ (hoặc HTTP loopback) không kèm đường dẫn, tham số hay userinfo."));
        }

        if (!IsValidAdminGoogleClientId(settings.AdminGoogleClientId))
        {
            errors.Add(T("AdminGoogleClientId must be at most 256 characters with no spaces or control characters.", $"{Vi(nameof(HostSettings.AdminGoogleClientId))} tối đa 256 ký tự, không có khoảng trắng hoặc ký tự điều khiển."));
        }

        ValidateRealmCombination(settings, errors, isHubLinked);

        return errors;
    }

    /// <summary>Represents a bilingual validation failure for realm/Arena switch combinations.</summary>
    /// <param name="Key">The machine-readable error key.</param>
    /// <param name="MessageEn">The English message.</param>
    /// <param name="MessageVi">The Vietnamese message.</param>
    public sealed record RealmCombinationError(string Key, string MessageEn, string MessageVi);

    /// <summary>
    /// Validates structural active playable realm and Arena combinations so validator, admin panel, and launcher control
    /// endpoints share one canonical rule (including standalone Classic configs without requiring S6/S9).
    /// </summary>
    /// <param name="settings">The host settings to evaluate.</param>
    /// <returns>Validation failures, or an empty list when the combination is valid.</returns>
    public static IReadOnlyList<RealmCombinationError> ValidateRealmCombination(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var issues = new List<RealmCombinationError>();
        if (!settings.SeasonSixEnabled
            && !settings.SeasonNineEnabled
            && (settings.ClassicEnabled || settings.IsExtensionFlagTrue(HostSettings.ClassicEnabledKey))
            && !HnmoSeasonInstance.SupportsClassicStandalone)
        {
            issues.Add(new RealmCombinationError(
                "classicStandaloneUnsupported",
                "Classic-only configurations are not supported on this build without a Classic server program (enable Season 6.3 or Season 9).",
                "Chưa hỗ trợ chạy riêng máy chủ Classic trên bản này khi chưa có chương trình Classic (hãy bật Season 6.3 hoặc Season 9)."));
        }
        else if (!settings.HasEnabledPlayableRealm)
        {
            issues.Add(new RealmCombinationError(
                "atLeastOneSeasonRequired",
                HnmoSeasonInstance.SupportsClassicStandalone
                    ? "Enable at least one playable season (Season 6.3, Season 9, or Classic)."
                    : "At least one regular season (Season 6.3 or Season 9) must stay enabled.",
                HnmoSeasonInstance.SupportsClassicStandalone
                    ? "Phải bật ít nhất một máy chủ chính (Season 6.3, Season 9 hoặc Classic)."
                    : "Phải bật ít nhất một máy chủ chính (Season 6.3 hoặc Season 9)."));
        }

        if (settings.ArenaEnabled && (!settings.SeasonSixEnabled || !settings.SeasonNineEnabled))
        {
            issues.Add(new RealmCombinationError(
                "arenaRequiresBoth",
                "Arena requires both Season 6.3 and Season 9 to be enabled.",
                "Đấu trường (Arena) yêu cầu bật cả Season 6.3 và Season 9."));
        }

        return issues;
    }

    /// <summary>Validates structural season/realm requirements (at least 1 playable season; Arena requires both S6.3 and S9).</summary>
    /// <param name="settings">Host settings to evaluate.</param>
    /// <returns>Structural validation failures, or empty when valid.</returns>
    public static IReadOnlyList<RealmCombinationError> ValidateStructuralRealmCombination(HostSettings settings)
        => ValidateRealmCombination(settings);

    /// <summary>Validates active playable realm and Arena combinations including the unlinked 1-season limit.</summary>
    /// <param name="settings">Host settings to evaluate.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <returns>Validation failures, or empty when valid.</returns>
    public static IReadOnlyList<RealmCombinationError> ValidateRealmCombination(HostSettings settings, bool isHubLinked = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var issues = ValidateRealmCombination(settings).ToList();
        if (!isHubLinked
            && !HostSettingsStore.IsGrandfatheredAllowedFor(settings)
            && HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count > SeasonAdmissionRules.UnlinkedMaxSeasons)
        {
            issues.Add(new RealmCombinationError(
                SeasonAdmissionRules.HubLinkRequiredErrorKey,
                SeasonAdmissionRules.HubLinkRequiredMessageEn,
                SeasonAdmissionRules.HubLinkRequiredMessageVi));
        }

        return issues;
    }

    /// <summary>Validates season/realm requirements and appends localized messages into <paramref name="errors"/>.</summary>
    /// <param name="settings">Host settings to check.</param>
    /// <param name="errors">Destination error list.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    public static void ValidateRealmCombination(HostSettings settings, ICollection<string> errors, bool isHubLinked = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(errors);

        foreach (var issue in ValidateRealmCombination(settings, isHubLinked))
        {
            errors.Add(T(issue.MessageEn, issue.MessageVi));
        }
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

    /// <summary>Validates <see cref="HostSettings.AdminGoogleSignInMode"/>.</summary>
    /// <param name="value">The mode string.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidAdminGoogleMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("hub_relay", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("hubrelay", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("direct", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("disabled", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates <see cref="HostSettings.AdminGoogleAllowedOrigin"/> (comma-separated origins).</summary>
    /// <param name="value">The origin list.</param>
    /// <returns><c>true</c> if empty or every entry is a valid origin.</returns>
    public static bool IsValidAdminGoogleAllowedOriginList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || (uri.AbsolutePath != "/" && uri.AbsolutePath.Length > 0))
            {
                return false;
            }

            if (uri.Scheme == Uri.UriSchemeHttps)
            {
                continue;
            }

            var isLoopbackHttp = uri.Scheme == Uri.UriSchemeHttp
                && (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                    || (System.Net.IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip)));
            if (!isLoopbackHttp)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Validates <see cref="HostSettings.DatabaseMode"/>.</summary>
    /// <param name="value">The database mode string.</param>
    /// <returns><c>true</c> if empty, <c>local</c>, or <c>external</c>.</returns>
    public static bool IsValidDatabaseMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return string.Equals(trimmed, "local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "external", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates <see cref="HostSettings.DatabaseSslMode"/>.</summary>
    /// <param name="value">The SSL mode string.</param>
    /// <returns><c>true</c> if empty or a supported PostgreSQL SSL mode.</returns>
    public static bool IsValidDatabaseSslMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        return value.Trim().ToLowerInvariant() is "disable" or "allow" or "prefer" or "require" or "verifyca" or "verify-ca" or "verifyfull" or "verify-full";
    }

    /// <summary>
    /// Validates a failover website base URL: requires HTTPS (loopback HTTP only when <paramref name="allowLoopbackHttp"/>
    /// is explicitly opted in), rejects userinfo/query/fragment/non-root paths, and blocks private, link-local,
    /// unspecified, multicast, and cloud metadata addresses.
    /// </summary>
    /// <param name="rawUrl">The candidate URL string.</param>
    /// <param name="allowLoopbackHttp">Whether loopback HTTP/HTTPS hosts (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>) are permitted.</param>
    /// <returns><see langword="true"/> when the URL is valid and safe.</returns>
    public static bool IsValidFailoverUrl(string? rawUrl, bool allowLoopbackHttp = false)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.AbsolutePath != "/")
        {
            return false;
        }

        var host = uri.Host.Trim('[', ']').TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "metadata.google.internal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "metadata.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Reject trailing-dot bypasses of raw authority host and non-canonical numeric IPv4 notations
        // (e.g. decimal 2130706433, hex 0x7f000001, octal 0177.0.0.1, short 127.1) before URI normalization.
        if (TryExtractRawAuthorityHost(trimmed, out var rawHost))
        {
            var normalizedRawHost = rawHost.Trim('[', ']').TrimEnd('.');
            if (System.Net.IPAddress.TryParse(normalizedRawHost, out var rawIp)
                && rawIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && !string.Equals(rawIp.ToString(), normalizedRawHost, StringComparison.Ordinal))
            {
                return false;
            }
        }

        // Block *.localhost subdomains unconditionally so they can never bypass loopback gating.
        if (host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var isLoopbackHost = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }
            else if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && !string.Equals(ip.ToString(), host, StringComparison.Ordinal))
            {
                return false;
            }

            if (System.Net.IPAddress.IsLoopback(ip))
            {
                isLoopbackHost = true;
            }
            else if (IsDisallowedFailoverAddress(ip))
            {
                return false;
            }
        }

        if (isLoopbackHost && !allowLoopbackHttp)
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return allowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && isLoopbackHost;
    }

    private static bool IsDisallowedFailoverAddress(System.Net.IPAddress ip)
    {
        if (ip.Equals(System.Net.IPAddress.Any)
            || ip.Equals(System.Net.IPAddress.IPv6Any)
            || ip.Equals(System.Net.IPAddress.Broadcast)
            || ip.IsIPv6LinkLocal
            || ip.IsIPv6SiteLocal
            || ip.IsIPv6Multicast)
        {
            return true;
        }

        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
        {
            // 0.0.0.0/8, 10.0.0.0/8, 100.64.0.0/10 (CGNAT / cloud metadata), 127.0.0.0/8, 169.254.0.0/16 (link-local / IMDS),
            // 172.16.0.0/12, 192.168.0.0/16, multicast range (first octet >= 224) and reserved range (first octet >= 240)
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] >= 224;
        }

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && bytes.Length == 16)
        {
            // Unique local addresses fc00::/7 (includes fd00:ec2::254 AWS IPv6 IMDS).
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    /// <summary>Extracts the raw host portion from an absolute URL authority before <see cref="Uri"/> canonicalizes numeric IPv4 forms.</summary>
    private static bool TryExtractRawAuthorityHost(string trimmedUrl, out string rawHost)
    {
        rawHost = string.Empty;
        var schemeEnd = trimmedUrl.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return false;
        }

        var authorityStart = schemeEnd + 3;
        var authorityEnd = trimmedUrl.IndexOfAny(['/', '?', '#'], authorityStart);
        var authority = authorityEnd >= 0 ? trimmedUrl[authorityStart..authorityEnd] : trimmedUrl[authorityStart..];
        var atIdx = authority.LastIndexOf('@');
        if (atIdx >= 0)
        {
            authority = authority[(atIdx + 1)..];
        }

        if (authority.StartsWith('['))
        {
            var closeBracket = authority.IndexOf(']');
            if (closeBracket < 0)
            {
                return false;
            }

            rawHost = authority[..(closeBracket + 1)];
            return true;
        }

        var colonIdx = authority.IndexOf(':');
        rawHost = colonIdx >= 0 ? authority[..colonIdx] : authority;
        return rawHost.Length > 0;
    }

    /// <summary>Validates <see cref="HostSettings.DatabaseRootCertPath"/> (rejects traversal, control chars, UNC paths, sensitive system dirs, and non-certificate extensions).</summary>
    /// <param name="value">The certificate path.</param>
    /// <returns><c>true</c> if empty or a safe absolute CA certificate file path.</returns>
    public static bool IsValidDatabaseRootCertPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Any(c => char.IsControl(c) || c == '\0' || c == ';' || c == '"' || c == '\''))
        {
            return false;
        }

        // Reject UNC network paths.
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => string.Equals(s, "..", StringComparison.Ordinal)))
        {
            return false;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            return false;
        }

        var normalized = trimmed.Replace('\\', '/');
        if (normalized.StartsWith("/proc/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("/sys/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("/dev/", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("/etc/passwd", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("/etc/shadow", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/windows/system32/config/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var extension = Path.GetExtension(trimmed);
        return extension.Equals(".pem", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".crt", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".cer", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".der", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates <see cref="HostSettings.AdminGoogleClientId"/>.</summary>
    /// <param name="value">The client ID.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool IsValidAdminGoogleClientId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= 256 && !trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
    }

    /// <summary>Vietnamese labels of the settings, as the host settings page shows them; the key stays in brackets.</summary>
    private static readonly Dictionary<string, string> VietnameseLabels = new(StringComparer.Ordinal)
    {
        [nameof(HostSettings.WebPort)] = "Cổng web",
        [nameof(HostSettings.AdminPort)] = "Cổng trang quản trị",
        [nameof(HostSettings.ConnectServerPort)] = "Cổng Connect Server",
        [nameof(HostSettings.DatabasePort)] = "Cổng cơ sở dữ liệu",
        [nameof(HostSettings.PublicAddress)] = "Địa chỉ công khai",
        [nameof(HostSettings.GameAddress)] = "Địa chỉ game",
        [nameof(HostSettings.GameAddressRefreshSeconds)] = "Thời gian tra lại địa chỉ game",
        [nameof(HostSettings.OpenBrowserUrl)] = "URL mở trong trình duyệt",
        [nameof(HostSettings.RelayConnectTimeoutSeconds)] = "Thời gian chờ relay",
        [nameof(HostSettings.ConnectionIdleTimeoutSeconds)] = "Thời gian chờ kết nối im lặng",
        [nameof(HostSettings.RelayAllowedHosts)] = "Máy được phép relay tới",
        [nameof(HostSettings.DatabaseMode)] = "Chế độ cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseHost)] = "Máy cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseName)] = "Tên cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseUser)] = "Người dùng cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseSslMode)] = "Chế độ SSL cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseRootCertPath)] = "Đường dẫn chứng chỉ gốc SSL cơ sở dữ liệu",
        [nameof(HostSettings.NodeRole)] = "Vai trò nút máy chủ",
        [nameof(HostSettings.FailoverUrls)] = "Danh sách URL dự phòng",
        [nameof(HostSettings.DataPath)] = "Thư mục dữ liệu",
        [nameof(HostSettings.VendorPath)] = "Thư mục thư viện ngoài",
        [nameof(HostSettings.PostgresPath)] = "Thư mục PostgreSQL",
        [nameof(HostSettings.SavePath)] = "Thư mục lưu",
        [nameof(HostSettings.ServerPath)] = "Thư mục máy chủ",
        [nameof(HostSettings.LicenseFilePath)] = "Đường dẫn tệp gói",
        [nameof(HostSettings.ServerProgram)] = "Chương trình máy chủ",
        [nameof(HostSettings.TimeZoneId)] = "Múi giờ máy chủ",
        [nameof(HostSettings.HostUpdateQuietTime)] = "Giờ yên tĩnh để cập nhật",
        [nameof(HostSettings.AdminGoogleSignInMode)] = "Chế độ đăng nhập Google quản trị",
        [nameof(HostSettings.AdminGoogleAllowedOrigin)] = "Origin công khai được phép cho Google",
        [nameof(HostSettings.AdminGoogleClientId)] = "Google Client ID quản trị",
    };

    /// <summary>The Vietnamese label of a setting followed by its key, for example "Cổng web (WebPort)".</summary>
    /// <param name="key">The setting name.</param>
    /// <returns>The label and key, or the key alone when no label is known.</returns>
    private static string Vi(string key) => VietnameseLabels.TryGetValue(key, out var label) ? $"{label} ({key})" : key;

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
            errors.Add(T($"{name} must be between 1 and 65535.", $"{Vi(name)} phải từ 1 đến 65535."));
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
