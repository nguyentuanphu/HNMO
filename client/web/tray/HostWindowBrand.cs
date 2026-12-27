// <copyright file="HostWindowBrand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Resolved colours for both the Windows and Linux host windows: host brand colours (via <see cref="LauncherBrandPalette"/>
/// with >= 4.5:1 contrast) first, falling back to HNMO's green. Red and amber status/alert colours never change.
/// </summary>
internal sealed record HostWindowTheme(
    BrandRgb BgWindow,
    BrandRgb BgCard,
    BrandRgb BgInner,
    BrandRgb BorderLine,
    BrandRgb TextOnWindow,
    BrandRgb TextPrimary,
    BrandRgb TextMuted,
    BrandRgb Accent,
    BrandRgb AccentHover,
    BrandRgb AccentInk,
    BrandRgb AccentOnPanel,
    BrandRgb ButtonBack,
    BrandRgb ButtonBorder,
    BrandRgb ButtonFore,
    BrandRgb DisabledBorder,
    bool IsBranded)
{
    public static readonly BrandRgb Green = new(0x9E, 0xD6, 0xAE);
    public static readonly BrandRgb GreenBack = new(0x24, 0x37, 0x2B);
    public static readonly BrandRgb Amber = new(0xF1, 0xC6, 0x7E);
    public static readonly BrandRgb AmberBack = new(0x3A, 0x2F, 0x21);
    public static readonly BrandRgb Red = new(0xF5, 0xA6, 0x8F);
    public static readonly BrandRgb RedBack = new(0x3C, 0x29, 0x23);
    public static readonly BrandRgb DangerBorder = new(0xB5, 0x70, 0x5C);
    public static readonly BrandRgb NoticeBg = new(0x29, 0x25, 0x1E);
    public static readonly BrandRgb NoticeBorder = new(0x59, 0x4A, 0x33);
    public static readonly BrandRgb NoticeText = new(0xF3, 0xD9, 0xA9);
    public static readonly BrandRgb NeutralBack = new(0x29, 0x31, 0x2B);

    /// <summary>Gets HNMO's default green host window theme.</summary>
    public static HostWindowTheme Default { get; } = new(
        BgWindow: new(0x11, 0x16, 0x13),
        BgCard: new(0x19, 0x1F, 0x1B),
        BgInner: new(0x1D, 0x25, 0x1F),
        BorderLine: new(0x30, 0x3B, 0x32),
        TextOnWindow: new(0xED, 0xF1, 0xE9),
        TextPrimary: new(0xED, 0xF1, 0xE9),
        TextMuted: new(0xA3, 0xB1, 0xA6),
        Accent: new(0x9E, 0xD6, 0xAE),
        AccentHover: new(0xB0, 0xE0, 0xBE),
        AccentInk: new(0x18, 0x20, 0x19),
        AccentOnPanel: new(0x9E, 0xD6, 0xAE),
        ButtonBack: new(0x37, 0x48, 0x3C),
        ButtonBorder: new(0x6F, 0x8A, 0x77),
        ButtonFore: new(0xED, 0xF1, 0xE9),
        DisabledBorder: new(0x46, 0x59, 0x4B),
        IsBranded: false);

    /// <summary>
    /// Resolves the host window theme from optional host brand hex strings.
    /// Falls back to <see cref="Default"/> (HNMO green) when no valid brand colour is set.
    /// </summary>
    public static HostWindowTheme Resolve(
        string? accentColor,
        string? backgroundColor,
        string? panelColor,
        string? textColor)
    {
        var hasAny = LauncherBrandPalette.TryParseHexColor(accentColor, out _)
            || LauncherBrandPalette.TryParseHexColor(backgroundColor, out _)
            || LauncherBrandPalette.TryParseHexColor(panelColor, out _)
            || LauncherBrandPalette.TryParseHexColor(textColor, out _);
        if (!hasAny)
        {
            return Default;
        }

        var p = LauncherBrandPalette.FromBrand(accentColor, backgroundColor, panelColor, textColor);
        return new HostWindowTheme(
            BgWindow: p.BgWindow,
            BgCard: p.BgCard,
            BgInner: p.BgInner,
            BorderLine: p.BorderMuted,
            TextOnWindow: p.TextOnWindow,
            TextPrimary: p.TextPrimary,
            TextMuted: p.TextMuted,
            Accent: p.Accent,
            AccentHover: p.AccentHover,
            AccentInk: p.AccentInk,
            AccentOnPanel: p.AccentOnPanel,
            ButtonBack: p.BgButton,
            ButtonBorder: p.BorderMuted,
            ButtonFore: p.TextPrimary,
            DisabledBorder: p.BorderMuted,
            IsBranded: true);
    }

    /// <summary>One built-in theme preset shown in the server launcher Options/Settings tab.</summary>
    public sealed record PresetOption(
        string Key,
        string EnglishName,
        string VietnameseName,
        string? AccentHex,
        string? BackgroundHex,
        string? PanelHex,
        string? TextHex);

    /// <summary>The five theme presets shared between HVR and both host windows (<c>green</c> through <c>violet</c>).</summary>
    public static IReadOnlyList<PresetOption> Presets { get; } =
    [
        new("green", "Green", "Xanh lá", null, null, null, null),
        new("blue", "Blue", "Xanh dương", "#7dd3fc", "#070b12", "#0e1624", "#f1f5f9"),
        new("gold", "Gold", "Vàng", "#fef08a", "#15130f", "#1e1b15", "#f4efe6"),
        new("red", "Red", "Đỏ", "#f49bb4", "#161111", "#201818", "#f4eceb"),
        new("violet", "Violet", "Tím", "#c4b5fd", "#121018", "#1a1724", "#f0edf7"),
    ];

    /// <summary>Returns the canonical theme key (<c>green</c> when missing or unknown).</summary>
    public static string NormalizePresetKey(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            var trimmed = key.Trim().ToLowerInvariant();
            foreach (var preset in Presets)
            {
                if (string.Equals(preset.Key, trimmed, StringComparison.Ordinal))
                {
                    return preset.Key;
                }
            }
        }

        return "green";
    }

    /// <summary>Resolves the <see cref="HostWindowTheme"/> for one of the five built-in preset keys.</summary>
    public static HostWindowTheme ForPreset(string? key)
    {
        var normalized = NormalizePresetKey(key);
        foreach (var preset in Presets)
        {
            if (string.Equals(preset.Key, normalized, StringComparison.Ordinal))
            {
                return Resolve(preset.AccentHex, preset.BackgroundHex, preset.PanelHex, preset.TextHex);
            }
        }

        return Default;
    }
}

/// <summary>
/// Theme role assigned to a control when created so re-theming never depends on comparing against the previous colour.
/// </summary>
internal enum ThemeRole
{
    Window,
    Card,
    Inner,
    TextOnWindow,
    TextPrimary,
    TextMuted,
    ButtonPrimary,
    ButtonNormal,
    ButtonDanger,
    GreenCard,
    RedCard,
    NoticeCard,
    Fixed,
}

/// <summary>
/// Small local cache for the host's brand logo (<c>save/cache/host-logo.bin</c>) so the host window never blocks waiting
/// on the network, supports relative <c>/...</c> paths on the local bridge, refreshes when a new picture is uploaded at
/// the same URL, and falls back cleanly to HNMO's own logo when missing or unreadable.
/// </summary>
internal static class HostBrandLogoCache
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(5);

    public static string? ResolveLogoUrl(string? logoUrl, int webPort = 8080)
    {
        if (string.IsNullOrWhiteSpace(logoUrl))
        {
            return null;
        }

        var trimmed = logoUrl.Trim();
        if (trimmed.StartsWith("/", StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            var port = webPort > 0 ? webPort : 8080;
            return Uri.TryCreate($"http://127.0.0.1:{port}{trimmed}", UriKind.Absolute, out var localUri)
                ? localUri.AbsoluteUri
                : null;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri
            : null;
    }

    public static bool IsAllowedLogoUrl(string? logoUrl, int webPort = 8080)
        => ResolveLogoUrl(logoUrl, webPort) is not null;

    public static byte[]? TryGetCachedBytes(string? rootDir, string? logoUrl, int webPort = 8080)
    {
        var resolved = ResolveLogoUrl(logoUrl, webPort);
        if (string.IsNullOrWhiteSpace(rootDir) || resolved is null)
        {
            return null;
        }

        try
        {
            var (binPath, urlPath, _) = Paths(rootDir);
            if (!File.Exists(binPath) || !File.Exists(urlPath))
            {
                return null;
            }

            var cachedUrl = File.ReadAllText(urlPath).Trim();
            if (!string.Equals(cachedUrl, resolved, StringComparison.Ordinal))
            {
                return null;
            }

            var info = new FileInfo(binPath);
            if (info.Length <= 0 || info.Length > MaxBytes)
            {
                return null;
            }

            return File.ReadAllBytes(binPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static async Task<byte[]?> FetchAndCacheAsync(
        string? rootDir,
        string? logoUrl,
        CancellationToken cancellationToken = default,
        HttpClient? httpClient = null,
        int webPort = 8080)
    {
        var resolved = ResolveLogoUrl(logoUrl, webPort);
        if (resolved is null)
        {
            return null;
        }

        var existing = TryGetCachedBytes(rootDir, resolved, webPort);
        try
        {
            using var ownClient = httpClient is null ? new HttpClient { Timeout = DownloadTimeout } : null;
            var client = httpClient ?? ownClient!;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(DownloadTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, resolved);
            if (existing is not null && TryReadETag(rootDir, out var etag))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            }

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified && existing is not null)
            {
                return existing;
            }

            if (!response.IsSuccessStatusCode)
            {
                return existing;
            }

            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                return existing;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > MaxBytes)
                {
                    return existing;
                }

                ms.Write(buffer, 0, read);
            }

            var bytes = ms.ToArray();
            if (bytes.Length == 0)
            {
                return existing;
            }

            var newEtag = response.Headers.ETag?.ToString();
            TryWriteCache(rootDir, resolved, bytes, newEtag);
            return bytes;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return existing;
        }
    }

    private static (string BinPath, string UrlPath, string EtagPath) Paths(string rootDir)
    {
        var dir = Path.Combine(rootDir, "save", "cache");
        return (Path.Combine(dir, "host-logo.bin"), Path.Combine(dir, "host-logo.url"), Path.Combine(dir, "host-logo.etag"));
    }

    private static bool TryReadETag(string? rootDir, out string etag)
    {
        etag = string.Empty;
        if (string.IsNullOrWhiteSpace(rootDir))
        {
            return false;
        }

        try
        {
            var (_, _, etagPath) = Paths(rootDir);
            if (!File.Exists(etagPath))
            {
                return false;
            }

            etag = File.ReadAllText(etagPath).Trim();
            return !string.IsNullOrWhiteSpace(etag);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryWriteCache(string? rootDir, string resolvedUrl, byte[] bytes, string? etag)
    {
        if (string.IsNullOrWhiteSpace(rootDir))
        {
            return;
        }

        try
        {
            var (binPath, urlPath, etagPath) = Paths(rootDir);
            Directory.CreateDirectory(Path.GetDirectoryName(binPath)!);
            File.WriteAllBytes(binPath, bytes);
            File.WriteAllText(urlPath, resolvedUrl);
            if (!string.IsNullOrWhiteSpace(etag))
            {
                File.WriteAllText(etagPath, etag);
            }
            else if (File.Exists(etagPath))
            {
                File.Delete(etagPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache failure must never break the window.
        }
    }
}
