// <copyright file="VideoGuideCatalogClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Web.AdminPanel.Models;

/// <summary>
/// Client for the 30-clip AdminPanel embedded video guide catalog with 24-hour ETag caching,
/// fail-closed origin allowlist, and bundled offline EN/VI fallback cards.
/// </summary>
public interface IVideoGuideCatalogClient
{
    /// <summary>Returns the 6 canonical guide categories.</summary>
    IReadOnlyList<VideoGuideCategory> GetCategories();

    /// <summary>Returns the current 30 guide entries (Hub-verified when cached, otherwise bundled offline fallback).</summary>
    IReadOnlyList<VideoGuideEntry> GetGuides();

    /// <summary>Searches guides using Vietnamese diacritic-insensitive matching (<c>đ/Đ -> d</c> + NFD).</summary>
    IReadOnlyList<VideoGuideEntry> Search(string? query, string? categoryId = null);

    /// <summary>Resolves all enabled guides mapped to <paramref name="route"/>.</summary>
    IReadOnlyList<VideoGuideEntry> ResolveForRoute(string? route);

    /// <summary>Finds a single guide by <paramref name="guideId"/>.</summary>
    VideoGuideEntry? FindById(string? guideId);

    /// <summary>
    /// Refreshes the manifest once on user interaction using ETag caching (24h TTL, zero background polling).
    /// Respects <c>HNMO_DEVELOPER_HUB=off</c> and fails closed to bundled offline guides.
    /// </summary>
    Task<bool> RefreshOnUserInteractionAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class VideoGuideCatalogClient : IVideoGuideCatalogClient
{
    /// <summary>24-hour manifest cache duration.</summary>
    public static readonly TimeSpan CacheTtl = TimeSpan.FromHours(24);

    /// <summary>Default Hub manifest URL.</summary>
    public const string DefaultManifestUrl = "https://hnmo.au/api/guides-manifest";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    private readonly HttpMessageHandler? _handlerOverride;
    private readonly Func<DateTime>? _utcNow;
    private readonly string _manifestUrl;
    private readonly object _gate = new();

    private VideoGuideManifest? _cachedManifest;
    private string? _etag;
    private DateTime _lastCheckedUtc;

    /// <summary>Initializes a new instance of the <see cref="VideoGuideCatalogClient"/> class.</summary>
    public VideoGuideCatalogClient()
        : this(DefaultManifestUrl, handlerOverride: null, utcNow: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="VideoGuideCatalogClient"/> class for testing.</summary>
    public VideoGuideCatalogClient(
        string manifestUrl,
        HttpMessageHandler? handlerOverride = null,
        Func<DateTime>? utcNow = null)
    {
        this._manifestUrl = manifestUrl;
        this._handlerOverride = handlerOverride;
        this._utcNow = utcNow;
    }

    /// <summary>
    /// Folds Unicode diacritics (including Vietnamese <c>đ</c>/<c>Đ</c> -> <c>d</c>) for search matching.
    /// </summary>
    public static string NormalizeSearchText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var normalized = input.Trim().Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <inheritdoc />
    public IReadOnlyList<VideoGuideCategory> GetCategories()
    {
        lock (this._gate)
        {
            return (this._cachedManifest?.Categories ?? VideoGuideBundledCatalog.Categories)
                .OrderBy(c => c.Order)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<VideoGuideEntry> GetGuides()
    {
        lock (this._gate)
        {
            return (this._cachedManifest?.Guides ?? VideoGuideBundledCatalog.Guides)
                .Where(g => g.Enabled)
                .OrderBy(g => g.Order)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<VideoGuideEntry> Search(string? query, string? categoryId = null)
    {
        var guides = this.GetGuides();
        if (!string.IsNullOrWhiteSpace(categoryId) && !string.Equals(categoryId, "all", StringComparison.OrdinalIgnoreCase))
        {
            guides = guides.Where(g => string.Equals(g.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        var normQuery = NormalizeSearchText(query);
        if (string.IsNullOrEmpty(normQuery))
        {
            return guides;
        }

        var terms = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return guides.Where(g => MatchesAllTerms(g, terms)).ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<VideoGuideEntry> ResolveForRoute(string? route)
    {
        var normalized = NormalizeRoute(route);
        return this.GetGuides()
            .Where(g => g.Routes.Any(r => string.Equals(NormalizeRoute(r), normalized, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    /// <inheritdoc />
    public VideoGuideEntry? FindById(string? guideId)
    {
        if (string.IsNullOrWhiteSpace(guideId))
        {
            return null;
        }

        return this.GetGuides().FirstOrDefault(g => string.Equals(g.GuideId, guideId, StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public async Task<bool> RefreshOnUserInteractionAsync(CancellationToken cancellationToken = default)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB"), "off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var now = (this._utcNow ?? (() => DateTime.UtcNow))();
        string? knownEtag;
        lock (this._gate)
        {
            if (this._cachedManifest is not null && now - this._lastCheckedUtc < CacheTtl)
            {
                return true;
            }

            knownEtag = this._etag;
        }

        try
        {
            using var http = this._handlerOverride is null
                ? new HttpClient { Timeout = TimeSpan.FromSeconds(5) }
                : new HttpClient(this._handlerOverride, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(5) };

            using var req = new HttpRequestMessage(HttpMethod.Get, this._manifestUrl);
            if (!string.IsNullOrWhiteSpace(knownEtag))
            {
                req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(knownEtag));
            }

            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                lock (this._gate)
                {
                    this._lastCheckedUtc = now;
                }

                return this._cachedManifest is not null;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return false;
            }

            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize<VideoGuideManifest>(json, JsonOptions);
            if (!VideoGuideOriginValidator.IsValidManifest(parsed))
            {
                return false;
            }

            // Public Hub manifests omit admin-only g21; keep it from the bundled catalog for signed-in hosts.
            var merged = parsed!;
            if (!merged.Guides.Any(g => string.Equals(g.GuideId, "g21-ai-player-bots", StringComparison.Ordinal)))
            {
                var bundledG21 = VideoGuideBundledCatalog.Guides.FirstOrDefault(
                    g => string.Equals(g.GuideId, "g21-ai-player-bots", StringComparison.Ordinal));
                if (bundledG21 is not null)
                {
                    var guides = merged.Guides.ToList();
                    guides.Add(bundledG21);
                    merged = merged with { Guides = guides };
                }
            }

            lock (this._gate)
            {
                this._cachedManifest = merged;
                this._etag = resp.Headers.ETag?.Tag ?? knownEtag;
                this._lastCheckedUtc = now;
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool MatchesAllTerms(VideoGuideEntry g, string[] terms)
    {
        var haystack = NormalizeSearchText(string.Join(
            ' ',
            g.GuideId,
            g.Title.En,
            g.Title.Vi,
            g.Summary.En,
            g.Summary.Vi,
            string.Join(' ', g.Keywords.En),
            string.Join(' ', g.Keywords.Vi),
            string.Join(' ', g.Routes)));

        return terms.All(t => haystack.Contains(t, StringComparison.Ordinal));
    }

    private static string NormalizeRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return "/";
        }

        var trimmed = route.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(trimmed))
        {
            return "/";
        }

        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }
}
