// <copyright file="HostSettingsValidator.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// Provides validation for <see cref="HostSettings"/>.
/// </summary>
public static class HostSettingsValidator
{
    /// <summary>The fixed port of the server list for the old game program of Season 6.3, whatever the host sets.</summary>
    public const int OldClientServerListPort = 44405;

    // The ports the installed game servers and the chat server of Season 6.3 listen on; the other seasons add their offset.
    private const int FirstGameServerPort = 45901;
    private const int LastGameServerPort = 45906;
    private const int ChatServerPort = 45980;

    private static readonly System.Threading.AsyncLocal<bool?> VietnameseOverride = new();

    /// <summary>
    /// Validates the given <see cref="HostSettings"/> with the messages in an explicit language (the host window asks for
    /// English and Vietnamese; the launcher process runs with invariant globalization, so its UI culture is never "vi").
    /// </summary>
    /// <param name="settings">The settings to validate.</param>
    /// <param name="checkPortAvailability">Whether to probe TCP port availability for changed ports.</param>
    /// <param name="currentlyBoundPorts">Ports already bound by the running instance (skipped in availability checks).</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <param name="vietnamese"><c>true</c> for Vietnamese messages, <c>false</c> for English.</param>
    /// <returns>A list of validation error messages; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(
        HostSettings settings,
        bool checkPortAvailability,
        IReadOnlySet<int>? currentlyBoundPorts,
        bool isHubLinked,
        bool vietnamese)
    {
        return Validate(settings, checkPortAvailability, currentlyBoundPorts, isHubLinked, isHubLinked, vietnamese);
    }

    public static IReadOnlyList<string> Validate(
        HostSettings settings,
        bool checkPortAvailability,
        IReadOnlySet<int>? currentlyBoundPorts,
        bool isHubLinked,
        bool severalSeasonsAllowed,
        bool vietnamese)
    {
        var before = VietnameseOverride.Value;
        VietnameseOverride.Value = vietnamese;
        try
        {
            return Validate(settings, checkPortAvailability, currentlyBoundPorts, isHubLinked, (bool?)severalSeasonsAllowed);
        }
        finally
        {
            VietnameseOverride.Value = before;
        }
    }

    /// <summary>
    /// Finds which port of the seasons a management port would take. The seasons count whether they are on or not, and
    /// separate or with the Shared Host, so turning one on later never collides.
    /// </summary>
    /// <param name="settings">The settings with the base ports.</param>
    /// <param name="managementPort">The management port to check.</param>
    /// <returns>What uses the port, in English and Vietnamese; <c>null</c> when it is free for the management surface.</returns>
    public static (string En, string Vi)? FindManagementPortSeasonConflict(HostSettings settings, int managementPort)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (managementPort is < 1 or > 65535)
        {
            return null;
        }

        if (managementPort == OldClientServerListPort)
        {
            return ("server list for the old Season 6.3 game program", "danh sách server cho bản game Season 6.3 cũ");
        }

        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            // The base ports themselves are compared by name in Validate.
            if ((season.AdminPortOffset > 0 && managementPort == settings.AdminPort + season.AdminPortOffset)
                || managementPort == settings.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(season.Key, standaloneSharedHost: true))
            {
                return ($"admin panel of {season.Name}", $"trang quản trị của {season.DisplayNameVi}");
            }

            if (season.PortOffset > 0 && managementPort == settings.ConnectServerPort + season.PortOffset)
            {
                return ($"server list of {season.Name}", $"danh sách server của {season.DisplayNameVi}");
            }

            if (managementPort - season.PortOffset is (>= FirstGameServerPort and <= LastGameServerPort) or ChatServerPort)
            {
                return ($"game servers of {season.Name}", $"server game của {season.DisplayNameVi}");
            }
        }

        return null;
    }

    /// <summary>
    /// Validates the given <see cref="HostSettings"/> instance.
    /// </summary>
    /// <param name="settings">The settings to validate.</param>
    /// <param name="checkPortAvailability">Whether to probe TCP port availability for changed ports.</param>
    /// <param name="currentlyBoundPorts">Ports already bound by the running instance (skipped in availability checks).</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <param name="severalSeasonsAllowed">Optional effective <c>several-seasons</c> flag; defaults to <paramref name="isHubLinked"/>.</param>
    /// <returns>A list of validation error messages; empty when valid.</returns>
    public static IReadOnlyList<string> Validate(
        HostSettings settings,
        bool checkPortAvailability = false,
        IReadOnlySet<int>? currentlyBoundPorts = null,
        bool isHubLinked = false,
        bool? severalSeasonsAllowed = null)
    {
        var errors = new List<string>();
        ValidatePort(settings.WebPort, nameof(settings.WebPort), errors);
        ValidatePort(settings.AdminPort, nameof(settings.AdminPort), errors);
        ValidatePort(settings.ConnectServerPort, nameof(settings.ConnectServerPort), errors);
        ValidatePort(settings.DatabasePort, nameof(settings.DatabasePort), errors);
        if (settings.ManagementControlPort != 0)
        {
            ValidatePort(settings.ManagementControlPort, nameof(settings.ManagementControlPort), errors);
        }

        var ports = new List<(string Name, int Port)>
        {
            (nameof(settings.WebPort), settings.WebPort),
            (nameof(settings.AdminPort), settings.AdminPort),
            (nameof(settings.ConnectServerPort), settings.ConnectServerPort),
            (nameof(settings.DatabasePort), settings.DatabasePort),
        };
        if (settings.ManagementControlPort != 0)
        {
            ports.Add((nameof(settings.ManagementControlPort), settings.ManagementControlPort));
        }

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

        if (FindManagementPortSeasonConflict(settings, settings.ManagementControlPort) is { } seasonPort)
        {
            errors.Add(T(
                $"ManagementControlPort {settings.ManagementControlPort} is already used by HNMO: {seasonPort.En}.",
                $"{Vi(nameof(HostSettings.ManagementControlPort))} {settings.ManagementControlPort} đã được HNMO dùng: {seasonPort.Vi}."));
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

        if (settings.UpnpLeaseDurationSeconds is < UpnpErrorCodes.MinLeaseDurationSeconds or > UpnpErrorCodes.MaxLeaseDurationSeconds)
        {
            errors.Add(T(
                $"UpnpLeaseDurationSeconds must be between {UpnpErrorCodes.MinLeaseDurationSeconds} and {UpnpErrorCodes.MaxLeaseDurationSeconds}.",
                $"{Vi(nameof(HostSettings.UpnpLeaseDurationSeconds))} phải từ {UpnpErrorCodes.MinLeaseDurationSeconds} đến {UpnpErrorCodes.MaxLeaseDurationSeconds}."));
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

        ValidateRelayAndProxySettings(settings, errors);

        if (string.IsNullOrWhiteSpace(settings.DatabaseHost))
        {
            errors.Add(T("DatabaseHost is required.", $"Cần nhập {Vi(nameof(HostSettings.DatabaseHost))}."));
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

        // Unbundled Linux/macOS packages use a canonical system PostgreSQL bin directory (for example /usr/lib/postgresql/16/bin),
        // while arbitrary system directories such as /usr/bin remain blocked so arbitrary executables cannot be started.
        if (!IsValidPostgresPath(settings.PostgresPath))
        {
            errors.Add(T(
                $"{nameof(HostSettings.PostgresPath)} must be a relative path inside the HNMO folder (for example \"../postgres/bin\") or a standard system PostgreSQL bin folder (for example \"/usr/lib/postgresql/16/bin\").",
                $"{Vi(nameof(HostSettings.PostgresPath))} phải là đường dẫn tương đối nằm trong thư mục HNMO (ví dụ \"../postgres/bin\") hoặc thư mục bin PostgreSQL hệ thống chuẩn (ví dụ \"/usr/lib/postgresql/16/bin\")."));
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

        if (!IsValidPublicDomainUrl(settings.PublicDomainUrl))
        {
            errors.Add(T("PublicDomainUrl must be empty or a valid HTTPS origin (for example https://mu.example.com).", $"{Vi(nameof(HostSettings.PublicDomainUrl))} phải để trống hoặc là địa chỉ HTTPS hợp lệ (ví dụ https://mu.example.com)."));
        }

        if (!IsValidCloudflaredMode(settings.CloudflaredMode))
        {
            errors.Add(T("CloudflaredMode must be empty, named, or quick.", $"{Vi(nameof(HostSettings.CloudflaredMode))} phải để trống, named hoặc quick."));
        }

        if (!IsValidCloudflaredBinaryPath(settings.CloudflaredBinaryPath))
        {
            errors.Add(T("CloudflaredBinaryPath must be empty or a valid path ending in cloudflared or cloudflared.exe.", $"{Vi(nameof(HostSettings.CloudflaredBinaryPath))} phải để trống hoặc là đường dẫn hợp lệ trỏ tới cloudflared hoặc cloudflared.exe."));
        }

        if (!IsValidCloudflaredExpectedSha256(settings.CloudflaredExpectedSha256))
        {
            errors.Add(T("CloudflaredExpectedSha256 must be empty or a 64-character hexadecimal SHA-256 digest.", $"{Vi(nameof(HostSettings.CloudflaredExpectedSha256))} phải để trống hoặc là chuỗi SHA-256 thập lục phân 64 ký tự."));
        }

        if (!IsValidR2AccountOrKey(settings.R2AccountId, 64))
        {
            errors.Add(T("R2AccountId must be at most 64 non-whitespace characters.", $"{Vi(nameof(HostSettings.R2AccountId))} tối đa 64 ký tự và không chứa khoảng trắng."));
        }

        if (!IsValidR2BucketName(settings.R2BucketName))
        {
            errors.Add(T("R2BucketName must be empty or a valid 3-63 character lowercase bucket name.", $"{Vi(nameof(HostSettings.R2BucketName))} phải để trống hoặc là tên bucket 3-63 ký tự chữ thường/số/gạch ngang."));
        }

        if (!IsValidPublicDomainUrl(settings.R2S3Endpoint))
        {
            errors.Add(T("R2S3Endpoint must be empty or a valid HTTPS origin (for example https://<accountId>.r2.cloudflarestorage.com).", $"{Vi(nameof(HostSettings.R2S3Endpoint))} phải để trống hoặc là địa chỉ HTTPS hợp lệ."));
        }

        if (!IsValidR2AccountOrKey(settings.R2AccessKeyId, 128))
        {
            errors.Add(T("R2AccessKeyId must be at most 128 non-whitespace characters.", $"{Vi(nameof(HostSettings.R2AccessKeyId))} tối đa 128 ký tự và không chứa khoảng trắng."));
        }

        if (!IsValidPublicDomainUrl(settings.R2PublicBaseUrl))
        {
            errors.Add(T("R2PublicBaseUrl must be empty or a valid HTTPS origin (for example https://assets.example.com).", $"{Vi(nameof(HostSettings.R2PublicBaseUrl))} phải để trống hoặc là địa chỉ HTTPS hợp lệ (ví dụ https://assets.example.com)."));
        }

        if (settings.Brand is not null)
        {
            errors.AddRange(ValidateBrand(settings.Brand, requireName: false));
        }

        ValidateRealmCombination(settings, errors, isHubLinked, severalSeasonsAllowed);

        return errors;
    }

    /// <summary>
    /// Validates a custom server name using the unified host account rule (3–40 characters,
    /// refuses default placeholders <c>"HenryN Mu Online"</c> and <c>"HNMO"</c>, refuses
    /// control/hidden/<c>&lt;</c>/<c>&gt;</c>/<c>\</c> characters, and requires at least one letter or digit),
    /// while allowing an already-saved longer legacy name (up to <see cref="HostBrandSettings.MaxNameLength"/>) to remain valid.
    /// </summary>
    /// <param name="rawServerName">The candidate server name.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="errorStatus">Machine-readable status when invalid.</param>
    /// <param name="errorCode">Machine-readable error code when invalid.</param>
    /// <param name="errorMessage">Localized human-readable error message when invalid.</param>
    /// <param name="normalizedServerName">Whitespace-normalized server name.</param>
    /// <param name="existingSavedName">Optional previously saved server name so existing names &gt; 40 chars stay valid.</param>
    /// <returns><c>true</c> when valid; otherwise <c>false</c>.</returns>
    public static bool ValidateServerName(
        string? rawServerName,
        bool isVi,
        out string errorStatus,
        out string errorCode,
        out string errorMessage,
        out string normalizedServerName,
        string? existingSavedName = null)
    {
        errorStatus = string.Empty;
        errorCode = string.Empty;
        errorMessage = string.Empty;
        var raw = rawServerName ?? string.Empty;
        normalizedServerName = HostBrandSettings.NormalizeServerName(raw);

        if (HostBrandSettings.IsDefaultServerName(normalizedServerName))
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name";
            errorMessage = isVi
                ? "Vui lòng đặt tên riêng cho server của bạn (không dùng tên mặc định 'HenryN Mu Online')."
                : "Please choose your own server name (cannot use the default 'HenryN Mu Online').";
            return false;
        }

        if (normalizedServerName.IndexOfAny(['<', '>', '\\']) >= 0
            || raw.Any(c => char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c)))
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name-chars";
            errorMessage = isVi
                ? "Tên server không được chứa ký tự <, >, \\ hoặc ký tự điều khiển."
                : "Server name cannot contain <, >, \\, or control characters.";
            return false;
        }

        var isExistingLegacyName = !string.IsNullOrWhiteSpace(existingSavedName)
            && !HostBrandSettings.IsDefaultServerName(existingSavedName)
            && string.Equals(HostBrandSettings.NormalizeServerName(existingSavedName), normalizedServerName, StringComparison.OrdinalIgnoreCase)
            && normalizedServerName.Length <= HostBrandSettings.MaxNameLength;

        if (!isExistingLegacyName
            && normalizedServerName.Length is < HostBrandSettings.MinCustomNameLength or > HostBrandSettings.MaxCustomNameLength)
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name-length";
            errorMessage = isVi
                ? $"Tên server phải từ {HostBrandSettings.MinCustomNameLength} đến {HostBrandSettings.MaxCustomNameLength} ký tự."
                : $"Server name must be {HostBrandSettings.MinCustomNameLength} to {HostBrandSettings.MaxCustomNameLength} characters.";
            return false;
        }

        if (!normalizedServerName.Any(char.IsLetterOrDigit))
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name-chars";
            errorMessage = isVi
                ? "Tên server phải có ít nhất một chữ cái hoặc chữ số."
                : "Server name must contain at least one letter or digit.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validates <see cref="HostBrandSettings"/> rules (name characters/length, hex colors, HTTPS links, and safe logo fields).
    /// </summary>
    /// <param name="brand">The brand settings to validate.</param>
    /// <param name="requireName">Whether an empty server name should fail validation.</param>
    /// <param name="vi">Optional explicit language override (<c>true</c> for Vietnamese); defaults to <see cref="CultureInfo.CurrentUICulture"/>.</param>
    /// <returns>Validation error messages in the selected language, or empty when valid.</returns>
    public static IReadOnlyList<string> ValidateBrand(HostBrandSettings? brand, bool requireName = true, bool? vi = null)
    {
        var isVi = vi ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        static string Pick(bool vietnamese, string enMsg, string viMsg) => vietnamese ? viMsg : enMsg;

        var errors = new List<string>();
        if (brand is null)
        {
            if (requireName)
            {
                errors.Add(Pick(isVi, "Server name is required (1–60 characters).", "Tên server là bắt buộc (1–60 ký tự)."));
            }

            return errors;
        }

        var name = brand.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            if (requireName)
            {
                errors.Add(Pick(isVi, "Server name is required (1–60 characters).", "Tên server là bắt buộc (1–60 ký tự)."));
            }
        }
        else
        {
            if (name.Length > HostBrandSettings.MaxNameLength)
            {
                errors.Add(Pick(
                    isVi,
                    $"Server name cannot exceed {HostBrandSettings.MaxNameLength} characters.",
                    $"Tên server không được dài quá {HostBrandSettings.MaxNameLength} ký tự."));
            }

            if (name.Any(c => char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c) || c == '<' || c == '>' || c == '\\'))
            {
                errors.Add(Pick(
                    isVi,
                    "Server name cannot contain control/hidden characters, '<', '>', or '\\'.",
                    "Tên server không được chứa ký tự điều khiển/ẩn, '<', '>' hoặc '\\'."));
            }
            else if (!name.Any(char.IsLetterOrDigit))
            {
                errors.Add(Pick(
                    isVi,
                    "Server name must contain at least one letter or digit.",
                    "Tên server phải có ít nhất một chữ cái hoặc chữ số."));
            }
        }

        var desc = brand.ShortDescription?.Trim() ?? string.Empty;
        if (desc.Length > HostBrandSettings.MaxDescriptionLength)
        {
            errors.Add(Pick(
                isVi,
                $"Short description cannot exceed {HostBrandSettings.MaxDescriptionLength} characters.",
                $"Mô tả ngắn không được dài quá {HostBrandSettings.MaxDescriptionLength} ký tự."));
        }
        else if (desc.Any(c => char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c) || c == '<' || c == '>'))
        {
            errors.Add(Pick(
                isVi,
                "Short description cannot contain HTML brackets ('<' / '>') or control/hidden characters.",
                "Mô tả ngắn không được chứa dấu ngoặc HTML ('<' / '>') hoặc ký tự điều khiển/ẩn."));
        }

        ValidateHexColor(brand.AccentColor, "Accent color", "Màu nhấn", isVi, errors);
        ValidateHexColor(brand.BackgroundColor, "Background color", "Màu nền", isVi, errors);
        ValidateHexColor(brand.PanelColor, "Panel color", "Màu khung", isVi, errors);
        ValidateHexColor(brand.TextColor, "Text color", "Màu chữ", isVi, errors);

        ValidateHttpsLink(brand.WebsiteLink, "Website link", "Liên kết website", isVi, errors);
        ValidateHttpsLink(brand.DiscordLink, "Discord link", "Liên kết Discord", isVi, errors);
        ValidateHttpsLink(brand.ZaloLink, "Zalo link", "Liên kết Zalo", isVi, errors);
        ValidateHttpsLink(brand.FacebookLink, "Facebook link", "Liên kết Facebook", isVi, errors);

        var logoFile = brand.LogoFileName?.Trim() ?? string.Empty;
        if (logoFile.Length > 0 && !HostBrandLogoProcessor.IsAllowedStoredFileName(logoFile))
        {
            errors.Add(Pick(
                isVi,
                "Logo file name is invalid.",
                "Tên tệp logo không hợp lệ."));
        }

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
                "Chưa hỗ trợ chạy riêng server Classic trên bản này khi chưa có chương trình Classic (hãy bật Season 6.3 hoặc Season 9)."));
        }
        else if (!settings.HasEnabledPlayableRealm)
        {
            issues.Add(new RealmCombinationError(
                "atLeastOneSeasonRequired",
                HnmoSeasonInstance.SupportsClassicStandalone
                    ? "Enable at least one playable season (Season 6.3, Season 9, or Classic)."
                    : "At least one regular season (Season 6.3 or Season 9) must stay enabled.",
                HnmoSeasonInstance.SupportsClassicStandalone
                    ? "Phải bật ít nhất một season chính (Season 6.3, Season 9 hoặc Classic)."
                    : "Phải bật ít nhất một season chính (Season 6.3 hoặc Season 9)."));
        }

        if (settings.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(settings))
        {
            issues.Add(new RealmCombinationError(
                "arenaRequiresBoth",
                "Arena needs one other season on: Season 6.3, Season 9 or Classic.",
                "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
        }

        return issues;
    }

    /// <summary>Validates structural season/realm requirements (at least 1 playable season; Arena needs one other season: S6.3, S9, or Classic).</summary>
    /// <param name="settings">Host settings to evaluate.</param>
    /// <returns>Structural validation failures, or empty when valid.</returns>
    public static IReadOnlyList<RealmCombinationError> ValidateStructuralRealmCombination(HostSettings settings)
        => ValidateRealmCombination(settings);

    /// <summary>Validates active playable realm and Arena combinations including the unlinked 1-season limit.</summary>
    /// <param name="settings">Host settings to evaluate.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <param name="severalSeasonsAllowed">Optional effective <c>several-seasons</c> flag; defaults to <paramref name="isHubLinked"/>.</param>
    /// <returns>Validation failures, or empty when valid.</returns>
    public static IReadOnlyList<RealmCombinationError> ValidateRealmCombination(
        HostSettings settings,
        bool isHubLinked = false,
        bool? severalSeasonsAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var issues = ValidateRealmCombination(settings).ToList();
        var allowSeveral = severalSeasonsAllowed ?? isHubLinked;
        if (!allowSeveral
            && HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count > SeasonAdmissionRules.UnlinkedMaxSeasons)
        {
            if (isHubLinked && severalSeasonsAllowed == false)
            {
                issues.Add(new RealmCombinationError(
                    SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey,
                    SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn,
                    SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi));
            }
            else if (!HostSettingsStore.IsGrandfatheredAllowedFor(settings))
            {
                issues.Add(new RealmCombinationError(
                    SeasonAdmissionRules.HubLinkRequiredErrorKey,
                    SeasonAdmissionRules.HubLinkRequiredMessageEn,
                    SeasonAdmissionRules.HubLinkRequiredMessageVi));
            }
        }

        return issues;
    }

    /// <summary>Validates season/realm requirements and appends localized messages into <paramref name="errors"/>.</summary>
    /// <param name="settings">Host settings to check.</param>
    /// <param name="errors">Destination error list.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub account link.</param>
    /// <param name="severalSeasonsAllowed">Optional effective <c>several-seasons</c> flag; defaults to <paramref name="isHubLinked"/>.</param>
    public static void ValidateRealmCombination(
        HostSettings settings,
        ICollection<string> errors,
        bool isHubLinked = false,
        bool? severalSeasonsAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(errors);

        foreach (var issue in ValidateRealmCombination(settings, isHubLinked, severalSeasonsAllowed))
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
    /// Tells whether <paramref name="path"/> is valid for <see cref="HostSettings.PostgresPath"/>:
    /// either inside the HNMO install folder (<see cref="IsInsideInstallFolder"/>) or a canonical,
    /// traversal-free system PostgreSQL <c>bin</c> directory written by unbundled Linux/macOS packages
    /// (for example <c>/usr/lib/postgresql/16/bin</c>, <c>/usr/pgsql-16/bin</c>, Homebrew, or Postgres.app).
    /// </summary>
    /// <param name="path">The configured <c>PostgresPath</c>.</param>
    /// <returns><c>true</c> if valid for PostgreSQL tooling lookup; otherwise <c>false</c>.</returns>
    public static bool IsValidPostgresPath(string? path)
        => IsInsideInstallFolder(path) || IsStandardSystemPostgresBinPath(path);

    private static bool IsStandardSystemPostgresBinPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim();
        if (!trimmed.StartsWith('/')
            || trimmed.Any(char.IsControl)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains(':', StringComparison.Ordinal)
            || trimmed.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        trimmed = trimmed.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return false;
        }

        var segments = trimmed[1..].Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                return false;
            }
        }

        return segments switch
        {
            ["usr", "lib", "postgresql", var version, "bin"] => IsPostgresVersionSegment(version),
            ["usr", var pgsql, "bin"] when pgsql.StartsWith("pgsql-", StringComparison.Ordinal) => IsPostgresVersionSegment(pgsql["pgsql-".Length..]),
            ["opt", "homebrew", "opt", var formula, "bin"] => IsHomebrewPostgresFormula(formula),
            ["usr", "local", "opt", var formula, "bin"] => IsHomebrewPostgresFormula(formula),
            ["Applications", "Postgres.app", "Contents", "Versions", var version, "bin"] => version == "latest" || IsPostgresVersionSegment(version),
            _ => false,
        };
    }

    private static bool IsHomebrewPostgresFormula(string formula)
    {
        if (formula == "postgresql")
        {
            return true;
        }

        const string prefix = "postgresql@";
        return formula.StartsWith(prefix, StringComparison.Ordinal)
            && IsPostgresVersionSegment(formula[prefix.Length..]);
    }

    private static bool IsPostgresVersionSegment(string segment)
    {
        if (segment.Length is 0 or > 12)
        {
            return false;
        }

        var seenDot = false;
        for (var i = 0; i < segment.Length; i++)
        {
            var c = segment[i];
            if (c == '.')
            {
                if (seenDot || i == 0 || i == segment.Length - 1)
                {
                    return false;
                }

                seenDot = true;
            }
            else if (!char.IsAsciiDigit(c))
            {
                return false;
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

    /// <summary>Validates <see cref="HostSettings.PublicDomainUrl"/>.</summary>
    /// <param name="value">The candidate domain URL.</param>
    /// <returns><c>true</c> if empty or a valid HTTPS origin without path, query, or userinfo.</returns>
    public static bool IsValidPublicDomainUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && HostSettings.NormalizePublicDomainUrl(trimmed).Length > 0;
    }

    /// <summary>Validates <see cref="HostSettings.CloudflaredMode"/>.</summary>
    /// <param name="value">The mode string.</param>
    /// <returns><c>true</c> if empty, <c>named</c>, or <c>quick</c>.</returns>
    public static bool IsValidCloudflaredMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Equals("named", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("quick", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates <see cref="HostSettings.CloudflaredBinaryPath"/>.</summary>
    /// <param name="value">The binary path.</param>
    /// <returns><c>true</c> if empty or a safe path whose file name is <c>cloudflared</c> or <c>cloudflared.exe</c>.</returns>
    public static bool IsValidCloudflaredBinaryPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > 400
            || trimmed.Any(c => char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c) || c is '"' or '\'' or '<' or '>' or '|' or '*' or '?'))
        {
            return false;
        }

        var fileName = Path.GetFileName(trimmed);
        return fileName.Equals("cloudflared", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("cloudflared.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Validates <see cref="HostSettings.CloudflaredExpectedSha256"/>.</summary>
    /// <param name="value">The SHA-256 hex digest.</param>
    /// <returns><c>true</c> if empty or exactly 64 hex characters.</returns>
    public static bool IsValidCloudflaredExpectedSha256(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 64 && trimmed.All(Uri.IsHexDigit);
    }

    /// <summary>Validates <see cref="HostSettings.R2AccountId"/> and <see cref="HostSettings.R2AccessKeyId"/>.</summary>
    public static bool IsValidR2AccountOrKey(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength
            && !trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '\'');
    }

    /// <summary>Validates <see cref="HostSettings.R2BucketName"/>.</summary>
    public static bool IsValidR2BucketName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        return trimmed.Length is >= 3 and <= 63
            && (char.IsAsciiLetterLower(trimmed[0]) || char.IsAsciiDigit(trimmed[0]))
            && (char.IsAsciiLetterLower(trimmed[^1]) || char.IsAsciiDigit(trimmed[^1]))
            && trimmed.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.');
    }

    /// <summary>Vietnamese labels of the settings, as the host settings page shows them; the key stays in brackets.</summary>
    private static readonly Dictionary<string, string> VietnameseLabels = new(StringComparer.Ordinal)
    {
        [nameof(HostSettings.WebPort)] = "Cổng web",
        [nameof(HostSettings.AdminPort)] = "Cổng trang quản trị",
        [nameof(HostSettings.ConnectServerPort)] = "Cổng Connect Server",
        [nameof(HostSettings.DatabasePort)] = "Cổng cơ sở dữ liệu",
        [nameof(HostSettings.ManagementControlPort)] = "Cổng điều khiển quản lý",
        [nameof(HostSettings.ManagementAllowedPeers)] = "Thiết bị quản lý được phép",
        [nameof(HostSettings.TrustedControlProxies)] = "Proxy riêng đáng tin cậy",
        [nameof(HostSettings.PublicAddress)] = "Địa chỉ công khai",
        [nameof(HostSettings.GameAddress)] = "Địa chỉ game",
        [nameof(HostSettings.GameAddressRefreshSeconds)] = "Thời gian tra lại địa chỉ game",
        [nameof(HostSettings.UpnpLeaseDurationSeconds)] = "Thời hạn thuê cổng UPnP",
        [nameof(HostSettings.OpenBrowserUrl)] = "URL mở trong trình duyệt",
        [nameof(HostSettings.RelayConnectTimeoutSeconds)] = "Thời gian chờ relay",
        [nameof(HostSettings.ConnectionIdleTimeoutSeconds)] = "Thời gian chờ kết nối im lặng",
        [nameof(HostSettings.RelayAllowedHosts)] = "Máy được phép relay tới",
        [nameof(HostSettings.DatabaseHost)] = "Máy cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseName)] = "Tên cơ sở dữ liệu",
        [nameof(HostSettings.DatabaseUser)] = "Người dùng cơ sở dữ liệu",
        [nameof(HostSettings.DataPath)] = "Thư mục dữ liệu",
        [nameof(HostSettings.VendorPath)] = "Thư mục thư viện ngoài",
        [nameof(HostSettings.PostgresPath)] = "Thư mục PostgreSQL",
        [nameof(HostSettings.SavePath)] = "Thư mục lưu",
        [nameof(HostSettings.ServerPath)] = "Thư mục server",
        [nameof(HostSettings.LicenseFilePath)] = "Đường dẫn tệp gói",
        [nameof(HostSettings.ServerProgram)] = "Chương trình server",
        [nameof(HostSettings.TimeZoneId)] = "Múi giờ server",
        [nameof(HostSettings.HostUpdateQuietTime)] = "Giờ yên tĩnh để cập nhật",
        [nameof(HostSettings.AdminGoogleSignInMode)] = "Chế độ đăng nhập Google quản trị",
        [nameof(HostSettings.AdminGoogleAllowedOrigin)] = "Origin công khai được phép cho Google",
        [nameof(HostSettings.AdminGoogleClientId)] = "Google Client ID quản trị",
        [nameof(HostSettings.PublicDomainUrl)] = "URL tên miền HTTPS công khai",
        [nameof(HostSettings.CloudflaredMode)] = "Chế độ Cloudflare Tunnel",
        [nameof(HostSettings.CloudflaredAutoStart)] = "Tự chạy Cloudflare Tunnel khi mở máy",
        [nameof(HostSettings.CloudflaredBinaryPath)] = "Đường dẫn tệp cloudflared",
        [nameof(HostSettings.CloudflaredExpectedSha256)] = "Mã băm SHA-256 cloudflared",
        [nameof(HostSettings.CloudflaredExposeAdminOptIn)] = "Cho phép mở trang quản trị qua Tunnel",
        [nameof(HostSettings.R2Enabled)] = "Bật Cloudflare R2",
        [nameof(HostSettings.R2AccountId)] = "Cloudflare Account ID (R2)",
        [nameof(HostSettings.R2BucketName)] = "Tên bucket Cloudflare R2",
        [nameof(HostSettings.R2S3Endpoint)] = "S3 Endpoint Cloudflare R2",
        [nameof(HostSettings.R2AccessKeyId)] = "R2 Access Key ID",
        [nameof(HostSettings.R2PublicBaseUrl)] = "URL công khai Cloudflare R2",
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
        (VietnameseOverride.Value ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)) ? vietnamese : english;

    /// <summary>
    /// Returns <see langword="true"/> only for a public <c>https://</c> URL (rejecting HTTP, credentials, localhost,
    /// <c>.local</c>/<c>.internal</c>, private/loopback IPs, Tailscale CGNAT <c>100.64.0.0/10</c>, and GitHub hosts).
    /// </summary>
    /// <param name="url">The candidate URL.</param>
    /// <returns><see langword="true"/> if safe for the public server directory.</returns>
    public static bool IsPublicDirectoryUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.Host.Trim().ToLowerInvariant();
        if (host.Length == 0
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.Split('.').Any(label => label is "github" or "githubusercontent"))
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            return !IsPrivateOrLoopbackAddress(ip)
                && !IsTailscaleIpv4(ip);
        }

        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="address"/> is within the Tailscale CGNAT range (<c>100.64.0.0/10</c>).
    /// </summary>
    /// <param name="address">The IP address to inspect.</param>
    /// <returns><see langword="true"/> if it is a Tailscale IPv4 address (or IPv4-mapped IPv6 equivalent).</returns>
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
        return bytes[0] == 100 && (bytes[1] & 0xC0) == 64;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="address"/> is loopback, Tailscale CGNAT, RFC 1918 private IPv4,
    /// or IPv6 Unique Local (<c>fc00::/7</c>).
    /// </summary>
    /// <param name="address">The IP address to inspect.</param>
    /// <returns><see langword="true"/> if private or loopback.</returns>
    public static bool IsPrivateOrLoopbackAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(ip) || IsTailscaleIpv4(ip))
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
            return (b[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    /// <summary>
    /// Parses a single IP address or CIDR entry representing a loopback, private, Tailscale CGNAT, or IPv6 ULA network.
    /// Rejects catch-all, public, non-zero host-bit CIDRs, and IPv4-mapped IPv6 prefixes shorter than <c>/96</c>.
    /// </summary>
    /// <param name="raw">The raw IP or CIDR string.</param>
    /// <param name="network">The normalized <see cref="IPNetwork"/> when valid.</param>
    /// <returns><see langword="true"/> if valid and private/loopback; otherwise <see langword="false"/>.</returns>
    public static bool TryParsePrivateNetwork(string? raw, out IPNetwork network)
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
                // A mapped IPv6 prefix shorter than /96 spans beyond the IPv4 space.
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

    private static void ValidateRelayAndProxySettings(HostSettings settings, List<string> errors)
    {
        ValidatePrivateNetworkList(settings.ManagementAllowedPeers, nameof(HostSettings.ManagementAllowedPeers), errors);
        ValidatePrivateNetworkList(settings.TrustedControlProxies, nameof(HostSettings.TrustedControlProxies), errors);
    }

    private static void ValidatePrivateNetworkList(IReadOnlyCollection<string>? entries, string name, List<string> errors)
    {
        if (entries is null || entries.Count == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry) || !TryParsePrivateNetwork(entry, out _))
            {
                errors.Add(T(
                    $"{name} entries must be valid private, loopback, Tailscale CGNAT, or IPv6 ULA IP/CIDR values.",
                    $"Mỗi mục trong {Vi(name)} phải là địa chỉ IP/CIDR hợp lệ thuộc mạng riêng, cục bộ, Tailscale CGNAT hoặc IPv6 ULA."));
                return;
            }
        }
    }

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

    private static void ValidateHexColor(string? value, string labelEn, string labelVi, bool isVi, List<string> errors)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return;
        }

        if (trimmed.Length != 7 || trimmed[0] != '#' || !trimmed.Skip(1).All(Uri.IsHexDigit))
        {
            errors.Add(isVi
                ? $"{labelVi} phải là mã màu hex dạng #RRGGBB."
                : $"{labelEn} must be a 6-digit hex color like #RRGGBB.");
        }
    }

    private static void ValidateHttpsLink(string? value, string labelEn, string labelVi, bool isVi, List<string> errors)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return;
        }

        if (trimmed.Length > HostBrandSettings.MaxLinkLength
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c) || c == '\\' || c == '<' || c == '>' || c == '"' || c == '\'')
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            errors.Add(isVi
                ? $"{labelVi} phải là liên kết HTTPS bắt đầu bằng https:// và tối đa {HostBrandSettings.MaxLinkLength} ký tự."
                : $"{labelEn} must be an HTTPS address starting with https:// (max {HostBrandSettings.MaxLinkLength} characters).");
        }
    }
}
