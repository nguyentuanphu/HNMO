// <copyright file="VideoGuideManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Models;

using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// Bilingual EN/VI text field inside a video guide manifest.
/// </summary>
public sealed record VideoGuideLocalizedText(
    [property: JsonPropertyName("en")] string En,
    [property: JsonPropertyName("vi")] string Vi);

/// <summary>
/// Bilingual EN/VI string list (keywords or numbered offline fallback steps).
/// </summary>
public sealed record VideoGuideLocalizedList(
    [property: JsonPropertyName("en")] IReadOnlyList<string> En,
    [property: JsonPropertyName("vi")] IReadOnlyList<string> Vi);

/// <summary>
/// Bilingual EN/VI caption URLs.
/// </summary>
public sealed record VideoGuideCaptions(
    [property: JsonPropertyName("en")] string? En,
    [property: JsonPropertyName("vi")] string? Vi);

/// <summary>
/// Single external video source (<c>cdn-mp4</c>, <c>cdn-webm</c>, or <c>youtube-unlisted</c>).
/// </summary>
public sealed record VideoGuideSource(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("webmFallbackUrl")] string? WebmFallbackUrl = null,
    [property: JsonPropertyName("posterUrl")] string? PosterUrl = null,
    [property: JsonPropertyName("sha256")] string? Sha256 = null);

/// <summary>
/// Bilingual EN/VI video sources for a single clip.
/// </summary>
public sealed record VideoGuideSources(
    [property: JsonPropertyName("en")] VideoGuideSource? En,
    [property: JsonPropertyName("vi")] VideoGuideSource? Vi);

/// <summary>
/// Category group in the 30-clip AdminPanel video guide library (6 groups x 5 clips).
/// </summary>
public sealed record VideoGuideCategory(
    [property: JsonPropertyName("categoryId")] string CategoryId,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("title")] VideoGuideLocalizedText Title);

/// <summary>
/// Single embedded video guide entry (<c>g01..g30</c>) with bundled offline EN/VI fallback steps.
/// </summary>
public sealed record VideoGuideEntry(
    [property: JsonPropertyName("guideId")] string GuideId,
    [property: JsonPropertyName("categoryId")] string CategoryId,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("durationSeconds")] int DurationSeconds,
    [property: JsonPropertyName("routes")] IReadOnlyList<string> Routes,
    [property: JsonPropertyName("title")] VideoGuideLocalizedText Title,
    [property: JsonPropertyName("summary")] VideoGuideLocalizedText Summary,
    [property: JsonPropertyName("keywords")] VideoGuideLocalizedList Keywords,
    [property: JsonPropertyName("videoSources")] VideoGuideSources? VideoSources,
    [property: JsonPropertyName("captions")] VideoGuideCaptions? Captions,
    [property: JsonPropertyName("fallbackSteps")] VideoGuideLocalizedList FallbackSteps);

/// <summary>
/// Hub manifest (<c>schemaVersion: 2</c>) for the 30-clip AdminPanel embedded video guides.
/// </summary>
public sealed record VideoGuideManifest(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("updatedAtUtc")] string UpdatedAtUtc,
    [property: JsonPropertyName("cdnBaseUrl")] string CdnBaseUrl,
    [property: JsonPropertyName("categories")] IReadOnlyList<VideoGuideCategory> Categories,
    [property: JsonPropertyName("guides")] IReadOnlyList<VideoGuideEntry> Guides);

/// <summary>
/// Fail-closed origin and hygiene validator for <see cref="VideoGuideManifest"/>.
/// Allows only <c>https://download.hnmo.au/guides/*</c> and <c>https://www.youtube-nocookie.com/embed/*</c>.
/// </summary>
public static class VideoGuideOriginValidator
{
    /// <summary>Supported manifest schema version.</summary>
    public const int SupportedSchemaVersion = 2;

    private static readonly Regex CdnGuideUrlRegex = new(
        @"^https://download\.hnmo\.au/guides/[A-Za-z0-9._~/-]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex YouTubeNoCookieEmbedRegex = new(
        @"^https://www\.youtube-nocookie\.com/embed/[A-Za-z0-9_-]{6,32}(\?[A-Za-z0-9_=&-]+)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex DisallowedHostOrSchemeRegex = new(
        @"(github\.com|github\.io|githubusercontent\.com|gist\.github\.com|github\.dev|git\.io|gitlab\.com|javascript:|data:)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Validates whether <paramref name="source"/> points exclusively to an allowed HTTPS origin.
    /// </summary>
    public static bool IsAllowedSource(VideoGuideSource? source)
    {
        if (source is null
            || string.IsNullOrWhiteSpace(source.Kind)
            || string.IsNullOrWhiteSpace(source.Url)
            || !IsAllowedText(source.Url))
        {
            return false;
        }

        var urlOk = source.Kind switch
        {
            "cdn-mp4" or "cdn-webm" => CdnGuideUrlRegex.IsMatch(source.Url),
            "youtube-unlisted" => YouTubeNoCookieEmbedRegex.IsMatch(source.Url),
            _ => false,
        };

        if (!urlOk)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(source.WebmFallbackUrl) && !CdnGuideUrlRegex.IsMatch(source.WebmFallbackUrl))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(source.PosterUrl) && !CdnGuideUrlRegex.IsMatch(source.PosterUrl))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validates that <paramref name="text"/> contains zero GitHub/GitLab URLs or script/data schemes.
    /// </summary>
    public static bool IsAllowedText(string? text)
    {
        return string.IsNullOrEmpty(text) || !DisallowedHostOrSchemeRegex.IsMatch(text);
    }

    /// <summary>
    /// Validates a <see cref="VideoGuideManifest"/> against schema version, 6x5 structure, and origin allowlist.
    /// </summary>
    public static bool IsValidManifest(VideoGuideManifest? manifest)
    {
        if (manifest is null
            || manifest.SchemaVersion != SupportedSchemaVersion
            || string.IsNullOrWhiteSpace(manifest.CdnBaseUrl)
            || !manifest.CdnBaseUrl.StartsWith("https://download.hnmo.au/guides/", StringComparison.OrdinalIgnoreCase)
            || manifest.Categories is not { Count: 6 }
            || manifest.Guides is not { Count: 29 or 30 })
        {
            return false;
        }

        var categoryIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cat in manifest.Categories)
        {
            if (string.IsNullOrWhiteSpace(cat.CategoryId)
                || !categoryIds.Add(cat.CategoryId)
                || cat.Title is null
                || !IsAllowedText(cat.Title.En)
                || !IsAllowedText(cat.Title.Vi))
            {
                return false;
            }
        }

        var guideIds = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var g in manifest.Guides)
        {
            if (string.IsNullOrWhiteSpace(g.GuideId)
                || !guideIds.Add(g.GuideId)
                || !categoryIds.Contains(g.CategoryId)
                || g.Order is < 1 or > 30
                || !orders.Add(g.Order)
                || g.Title is null
                || g.Summary is null
                || g.FallbackSteps is not { En.Count: > 0, Vi.Count: > 0 }
                || !IsAllowedText(g.Title.En)
                || !IsAllowedText(g.Title.Vi)
                || !IsAllowedText(g.Summary.En)
                || !IsAllowedText(g.Summary.Vi))
            {
                return false;
            }

            if (g.VideoSources?.En is not null && !IsAllowedSource(g.VideoSources.En))
            {
                return false;
            }

            if (g.VideoSources?.Vi is not null && !IsAllowedSource(g.VideoSources.Vi))
            {
                return false;
            }
        }

        return true;
    }
}
