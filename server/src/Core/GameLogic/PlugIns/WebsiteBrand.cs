// <copyright file="WebsiteBrand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Text.RegularExpressions;

/// <summary>Sanitized public website brand metadata derived from <see cref="GameNameConfiguration"/>.</summary>
/// <param name="LogoUrl">The sanitized logo URL (single-leading-slash relative path or <c>https://</c> URI).</param>
/// <param name="AccentColor">The sanitized accent color (<c>#RRGGBB</c> or empty).</param>
/// <param name="BackgroundColor">The sanitized background color (<c>#RRGGBB</c> or empty).</param>
/// <param name="PanelColor">The sanitized panel color (<c>#RRGGBB</c> or empty).</param>
/// <param name="TextColor">The sanitized foreground text color (<c>#RRGGBB</c> or empty).</param>
/// <param name="ShortDescription">The sanitized short description.</param>
/// <param name="WebsiteLink">The sanitized public website <c>https://</c> URL.</param>
/// <param name="DiscordLink">The sanitized Discord invite <c>https://</c> URL.</param>
public sealed partial record WebsiteBrand(
    string? LogoUrl,
    string? AccentColor,
    string? BackgroundColor,
    string? PanelColor,
    string? TextColor,
    string? ShortDescription = null,
    string? WebsiteLink = null,
    string? DiscordLink = null)
{
    /// <summary>The fallback game title when none is configured.</summary>
    public const string DefaultName = "HenryN Mu Online";

    /// <summary>The maximum length for the server name.</summary>
    public const int MaxNameLength = 60;

    /// <summary>The maximum length for the short description.</summary>
    public const int MaxShortDescriptionLength = 200;

    /// <summary>The maximum length for external links such as website and Discord.</summary>
    public const int MaxExternalLinkLength = 200;

    /// <summary>The maximum length for the logo URL or path.</summary>
    public const int MaxLogoUrlLength = 500;

    /// <summary>Initializes a new instance of the <see cref="WebsiteBrand"/> class with default empty values.</summary>
    public WebsiteBrand()
        : this(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)
    {
    }

    /// <summary>Gets the sanitized game server name.</summary>
    public string Name { get; init; } = DefaultName;

    /// <summary>Gets the sanitized Zalo <c>https://</c> URL.</summary>
    public string ZaloLink { get; init; } = string.Empty;

    /// <summary>Gets the sanitized Facebook <c>https://</c> URL.</summary>
    public string FacebookLink { get; init; } = string.Empty;

    /// <summary>Builds a sanitized <see cref="WebsiteBrand"/> from raw persisted configuration.</summary>
    /// <param name="configuration">The raw configuration, or <c>null</c>.</param>
    /// <returns>The sanitized brand object.</returns>
    public static WebsiteBrand FromConfiguration(GameNameConfiguration? configuration)
    {
        if (configuration is null)
        {
            return new WebsiteBrand();
        }

        return new WebsiteBrand(
            LogoUrl: SanitizeLogoUrl(configuration.LogoUrl),
            AccentColor: SanitizeHexColor(configuration.AccentColor),
            BackgroundColor: SanitizeHexColor(configuration.BackgroundColor),
            PanelColor: SanitizeHexColor(configuration.PanelColor),
            TextColor: SanitizeHexColor(configuration.TextColor),
            ShortDescription: SanitizeText(configuration.ShortDescription, MaxShortDescriptionLength, string.Empty),
            WebsiteLink: SanitizeHttpsUrl(configuration.WebsiteLink, MaxExternalLinkLength),
            DiscordLink: SanitizeHttpsUrl(configuration.DiscordLink, MaxExternalLinkLength))
        {
            Name = SanitizeText(configuration.Name, MaxNameLength, DefaultName),
            ZaloLink = SanitizeHttpsUrl(configuration.ZaloLink, MaxExternalLinkLength),
            FacebookLink = SanitizeHttpsUrl(configuration.FacebookLink, MaxExternalLinkLength),
        };
    }

    /// <summary>Determines whether <paramref name="value"/> is a valid external <c>https://</c> URL within length limits.</summary>
    /// <param name="value">The candidate URL.</param>
    /// <param name="maxLength">The maximum allowed length.</param>
    /// <returns><c>true</c> if acceptable.</returns>
    public static bool IsValidExternalHttpsUrl(string? value, int maxLength = MaxExternalLinkLength)
        => string.IsNullOrWhiteSpace(value) || SanitizeHttpsUrl(value, maxLength).Length > 0;

    /// <summary>Determines whether <paramref name="value"/> is a valid logo URL or single-slash relative path.</summary>
    /// <param name="value">The candidate logo path or URL.</param>
    /// <returns><c>true</c> if acceptable.</returns>
    public static bool IsValidLogoUrl(string? value)
        => string.IsNullOrWhiteSpace(value) || SanitizeLogoUrl(value).Length > 0;

    /// <summary>Determines whether <paramref name="value"/> is empty or a strict 7-character <c>#RRGGBB</c> hex color.</summary>
    /// <param name="value">The candidate color.</param>
    /// <returns><c>true</c> if acceptable.</returns>
    public static bool IsValidHexColor(string? value)
        => string.IsNullOrWhiteSpace(value) || SanitizeHexColor(value).Length > 0;

    private static string SanitizeText(string? raw, int maxLength, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string SanitizeHttpsUrl(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var candidate = raw.Trim();
        if (candidate.Length > maxLength || HasUnsafeUriChars(candidate))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrEmpty(uri.Host))
        {
            return string.Empty;
        }

        return candidate;
    }

    private static string SanitizeLogoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var candidate = raw.Trim();
        if (candidate.Length > MaxLogoUrlLength || HasUnsafeUriChars(candidate))
        {
            return string.Empty;
        }

        if (SingleLeadingSlashRegex().IsMatch(candidate))
        {
            return candidate;
        }

        return SanitizeHttpsUrl(candidate, MaxLogoUrlLength);
    }

    private static string SanitizeHexColor(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var candidate = raw.Trim();
        return HexColorRegex().IsMatch(candidate) ? candidate : string.Empty;
    }

    private static bool HasUnsafeUriChars(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch == '\\')
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("^/(?!/)", RegexOptions.CultureInvariant)]
    private static partial Regex SingleLeadingSlashRegex();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();
}
