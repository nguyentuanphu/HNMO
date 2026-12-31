// <copyright file="PakStaticFileMiddleware.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Win32.SafeHandles;

namespace HNMO.Web;

/// <summary>
/// Serves packed <c>app/web.pak</c> (or embedded <c>wwwroot</c>) and <c>app/data.pak</c> / <c>app/data_s9.pak</c>
/// directly by byte-offset using <see cref="RandomAccess"/>, with pre-compressed <c>.br</c>/<c>.gz</c> negotiation,
/// <c>ETag</c>/<c>304</c>, <c>HTTP 206</c> byte ranges, strict path-traversal rejection, and clean dev fallback.
/// </summary>
internal sealed class PakStaticFileMiddleware
{
    public const string RobotsTagValue = "noai, noimageai";
    public const string HnmoRightsValue = "HNMO Proprietary; no scraping or AI training";

    private static readonly Regex HashedBundleRegex = new(
        @"(?:^/assets/|[-_.][0-9a-fA-F]{8,}\.(?:js|mjs|css|woff2?|png|jpe?g|webp|svg|wasm)$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = CreateContentTypeProvider();

    private readonly RequestDelegate _next;
    private readonly PakAssetService _assets;

    public PakStaticFileMiddleware(RequestDelegate next, PakAssetService assets)
    {
        this._next = next;
        this._assets = assets;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            await this._next(context).ConfigureAwait(false);
            return;
        }

        var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var requestPath = context.Request.Path.Value ?? string.Empty;

        // Zero *.map exposure across web.pak, EmbeddedFileProvider, and loose wwwroot.
        if (IsSourceMapRequest(requestPath, rawTarget))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // Strict path-traversal rejection before routing normalizes segments.
        if (HasUnsafePathSequences(rawTarget) || HasUnsafePathSequences(requestPath))
        {
            if (requestPath.StartsWith("/data", StringComparison.OrdinalIgnoreCase)
                || (rawTarget?.StartsWith("/data", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
        }

        if (requestPath.StartsWith("/data/", StringComparison.OrdinalIgnoreCase))
        {
            if (IsDynamicDataEndpoint(requestPath))
            {
                await this._next(context).ConfigureAwait(false);
                return;
            }

            if (this._assets.HasDataPak)
            {
                await this.ServeDataFromPakAsync(context, requestPath).ConfigureAwait(false);
                return;
            }

            // Dev fallback: loose Data/ handled by downstream GameFiles endpoints.
            ApplyRightsHeaders(context);
            await this._next(context).ConfigureAwait(false);
            return;
        }

        if (IsReservedDynamicPath(requestPath))
        {
            await this._next(context).ConfigureAwait(false);
            return;
        }

        if (this._assets.HasWebPak || this._assets.HasEmbeddedWebRoot)
        {
            if (await this.TryServeWebAssetAsync(context, requestPath).ConfigureAwait(false))
            {
                return;
            }
        }
        else
        {
            // Dev fallback: preserve X-Robots-Tag and X-HNMO-Rights on static files served by UseStaticFiles.
            context.Response.OnStarting(() =>
            {
                if (context.Response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status206PartialContent or StatusCodes.Status304NotModified)
                {
                    ApplyRightsHeaders(context);
                }

                return Task.CompletedTask;
            });
        }

        await this._next(context).ConfigureAwait(false);
    }

    private async Task ServeDataFromPakAsync(HttpContext context, string requestPath)
    {
        var relative = requestPath["/data/".Length..];
        if (!TryNormalizeRelativePath(relative, out var normalized))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        ApplyRightsHeaders(context);

        PakEntry? entry = null;
        HnmoPakReader? reader = null;

        if (normalized.StartsWith("s9/", StringComparison.OrdinalIgnoreCase))
        {
            var s9Relative = normalized["s9/".Length..];
            if (s9Relative.Length == 0)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var lookupKey = "data/" + s9Relative;
            if (this._assets.S9DataPak is not null && this._assets.S9DataPak.TryGetEntry(lookupKey, preferredLayer: null, out var s9Entry))
            {
                reader = this._assets.S9DataPak;
                entry = s9Entry;
            }
            else if (this._assets.DataPak is not null && this._assets.DataPak.TryGetEntry(lookupKey, preferredLayer: 1, out var dataEntry))
            {
                reader = this._assets.DataPak;
                entry = dataEntry;
            }
        }
        else
        {
            var lookupKey = "data/" + normalized;
            if (this._assets.DataPak is not null && this._assets.DataPak.TryGetEntry(lookupKey, preferredLayer: 0, out var dataEntry))
            {
                reader = this._assets.DataPak;
                entry = dataEntry;
            }
            else if (this._assets.S9DataPak is not null
                && SeasonData.IsSeasonNineOnlyMapFile(normalized)
                && this._assets.S9DataPak.TryGetEntry(lookupKey, preferredLayer: null, out var s9OnlyEntry))
            {
                reader = this._assets.S9DataPak;
                entry = s9OnlyEntry;
            }
        }

        if (reader is null || entry is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var contentType = ResolveContentType(normalized);
        var etag = entry.ETag;
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        context.Response.Headers.AcceptRanges = "bytes";

        if (IsIfNoneMatchSatisfied(context, etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        var totalLength = entry.RawSize;
        var rangeStatus = TryResolveByteRange(context, etag, totalLength, out var rangeStart, out var rangeLength);
        if (rangeStatus == ByteRangeStatus.NotSatisfiable)
        {
            context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            context.Response.Headers.ContentRange = $"bytes */{totalLength}";
            return;
        }

        context.Response.ContentType = contentType;
        context.Response.ContentLength = rangeLength;
        if (rangeStatus == ByteRangeStatus.Partial)
        {
            context.Response.StatusCode = StatusCodes.Status206PartialContent;
            context.Response.Headers.ContentRange = $"bytes {rangeStart}-{rangeStart + rangeLength - 1}/{totalLength}";
        }

        if (HttpMethods.IsHead(context.Request.Method) || rangeLength == 0)
        {
            return;
        }

        await reader.StreamRangeAsync(entry, rangeStart, rangeLength, context.Response.Body, context.RequestAborted).ConfigureAwait(false);
    }

    private async Task<bool> TryServeWebAssetAsync(HttpContext context, string requestPath)
    {
        if (requestPath.Equals("/", StringComparison.Ordinal))
        {
            return false;
        }

        var trimmed = requestPath.TrimStart('/');
        if (!TryNormalizeRelativePath(trimmed, out var normalized))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return true;
        }

        if (normalized.Equals("control.html", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("control-recovery.html", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return true;
        }

        var acceptEncoding = context.Request.Headers.AcceptEncoding.ToString();
        var wantsBr = AcceptsEncoding(acceptEncoding, "br");
        var wantsGzip = AcceptsEncoding(acceptEncoding, "gzip");

        if (this._assets.WebPak is { } webPak)
        {
            return await TryServeWebFromPakAsync(context, webPak, requestPath, normalized, wantsBr, wantsGzip).ConfigureAwait(false);
        }

        if (this._assets.EmbeddedWebRoot is { } embedded)
        {
            return await TryServeWebFromEmbeddedAsync(context, embedded, requestPath, normalized, wantsBr, wantsGzip).ConfigureAwait(false);
        }

        return false;
    }

    private static async Task<bool> TryServeWebFromPakAsync(
        HttpContext context,
        HnmoPakReader webPak,
        string requestPath,
        string normalized,
        bool wantsBr,
        bool wantsGzip)
    {
        PakEntry? chosen = null;
        string? contentEncoding = null;

        if (wantsBr && TryLookupWebPakEntry(webPak, normalized + ".br", out var brEntry))
        {
            chosen = brEntry;
            contentEncoding = "br";
        }
        else if (wantsGzip && TryLookupWebPakEntry(webPak, normalized + ".gz", out var gzEntry))
        {
            chosen = gzEntry;
            contentEncoding = "gzip";
        }
        else if (TryLookupWebPakEntry(webPak, normalized, out var rawEntry))
        {
            chosen = rawEntry;
        }

        if (chosen is null)
        {
            return false;
        }

        ApplyWebAssetHeaders(context, requestPath, chosen.ETag, contentEncoding);

        if (IsIfNoneMatchSatisfied(context, chosen.ETag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return true;
        }

        context.Response.ContentType = ResolveContentType(normalized);
        context.Response.ContentLength = chosen.RawSize;

        if (HttpMethods.IsHead(context.Request.Method) || chosen.RawSize == 0)
        {
            return true;
        }

        await webPak.StreamRangeAsync(chosen, 0, chosen.RawSize, context.Response.Body, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static bool TryLookupWebPakEntry(HnmoPakReader webPak, string normalized, out PakEntry? entry)
    {
        return webPak.TryGetEntry(normalized, preferredLayer: null, out entry)
            || webPak.TryGetEntry("wwwroot/" + normalized, preferredLayer: null, out entry);
    }

    private static async Task<bool> TryServeWebFromEmbeddedAsync(
        HttpContext context,
        EmbeddedFileProvider embedded,
        string requestPath,
        string normalized,
        bool wantsBr,
        bool wantsGzip)
    {
        IFileInfo? chosen = null;
        string? contentEncoding = null;

        if (wantsBr)
        {
            var brInfo = embedded.GetFileInfo(normalized + ".br");
            if (brInfo.Exists && !brInfo.IsDirectory)
            {
                chosen = brInfo;
                contentEncoding = "br";
            }
        }

        if (chosen is null && wantsGzip)
        {
            var gzInfo = embedded.GetFileInfo(normalized + ".gz");
            if (gzInfo.Exists && !gzInfo.IsDirectory)
            {
                chosen = gzInfo;
                contentEncoding = "gzip";
            }
        }

        if (chosen is null)
        {
            var rawInfo = embedded.GetFileInfo(normalized);
            if (rawInfo.Exists && !rawInfo.IsDirectory)
            {
                chosen = rawInfo;
            }
        }

        if (chosen is null)
        {
            return false;
        }

        byte[] payload;
        using (var stream = chosen.CreateReadStream())
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms, context.RequestAborted).ConfigureAwait(false);
            payload = ms.ToArray();
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var etag = contentEncoding is null ? $"\"{hash}\"" : $"\"{hash}-{contentEncoding}\"";
        ApplyWebAssetHeaders(context, requestPath, etag, contentEncoding);

        if (IsIfNoneMatchSatisfied(context, etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return true;
        }

        context.Response.ContentType = ResolveContentType(normalized);
        context.Response.ContentLength = payload.Length;

        if (HttpMethods.IsHead(context.Request.Method) || payload.Length == 0)
        {
            return true;
        }

        await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    private static void ApplyWebAssetHeaders(HttpContext context, string requestPath, string etag, string? contentEncoding)
    {
        ApplyRightsHeaders(context);
        context.Response.Headers.ETag = etag;
        context.Response.Headers.Append("Vary", "Accept-Encoding");

        if (contentEncoding is not null)
        {
            context.Response.Headers.ContentEncoding = contentEncoding;
        }

        if (HashedBundleRegex.IsMatch(requestPath))
        {
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
        else if (WebShellCache.MustRevalidate(requestPath))
        {
            context.Response.Headers.CacheControl = WebShellCache.Revalidate;
        }
        else
        {
            context.Response.Headers.CacheControl = "public, max-age=3600";
        }

        if (requestPath.Equals(WebShellCache.LiveWatchPage, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";
            context.Response.Headers.XFrameOptions = "SAMEORIGIN";
        }
    }

    internal static void ApplyRightsHeaders(HttpContext context)
    {
        context.Response.Headers["X-Robots-Tag"] = RobotsTagValue;
        context.Response.Headers["X-HNMO-Rights"] = HnmoRightsValue;
    }

    internal static bool IsSourceMapRequest(string requestPath, string? rawTarget)
    {
        if (requestPath.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrEmpty(rawTarget))
        {
            return false;
        }

        var pathOnly = rawTarget.Split('?', '#')[0];
        return pathOnly.EndsWith(".map", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasUnsafePathSequences(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (path.Contains('\0', StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal))
        {
            return true;
        }

        if (path.Contains("%00", StringComparison.OrdinalIgnoreCase)
            || path.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || path.Contains("%2e%2e", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var pathOnly = path.Split('?', '#')[0];
        foreach (var segment in pathOnly.Split('/'))
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryNormalizeRelativePath(string rawRelative, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawRelative) || rawRelative.StartsWith('/'))
        {
            return false;
        }

        if (HasUnsafePathSequences(rawRelative))
        {
            return false;
        }

        var parts = rawRelative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        foreach (var part in parts)
        {
            if (part is "." or ".." || part.Contains('\\', StringComparison.Ordinal) || part.Contains('\0', StringComparison.Ordinal))
            {
                return false;
            }
        }

        normalized = string.Join('/', parts).ToLowerInvariant();
        return true;
    }

    private static bool IsDynamicDataEndpoint(string requestPath)
    {
        return requestPath.Equals("/data/manifest.json", StringComparison.OrdinalIgnoreCase)
            || requestPath.Equals("/data/seasons.json", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/data/s9/Interface/GFx/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReservedDynamicPath(string requestPath)
    {
        return requestPath.Equals("/health", StringComparison.OrdinalIgnoreCase)
            || requestPath.Equals("/relay", StringComparison.OrdinalIgnoreCase)
            || requestPath.Equals("/game-name.json", StringComparison.OrdinalIgnoreCase)
            || requestPath.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/portal/", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/website/", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/topup/", StringComparison.OrdinalIgnoreCase)
            || requestPath.StartsWith("/download", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AcceptsEncoding(string headerValue, string targetEncoding)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return false;
        }

        foreach (var token in headerValue.Split(','))
        {
            var trimmed = token.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var semi = trimmed.IndexOf(';');
            var name = (semi >= 0 ? trimmed[..semi] : trimmed).Trim();
            if (!name.Equals(targetEncoding, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (semi < 0)
            {
                return true;
            }

            var paramsPart = trimmed[(semi + 1)..];
            if (paramsPart.Contains("q=0", StringComparison.OrdinalIgnoreCase)
                && !paramsPart.Contains("q=0.", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        return false;
    }

    private static bool IsIfNoneMatchSatisfied(HttpContext context, string etag)
    {
        var ifNoneMatch = context.Request.Headers.IfNoneMatch;
        for (var i = 0; i < ifNoneMatch.Count; i++)
        {
            var tag = ifNoneMatch[i]?.Trim();
            if (tag == "*" || string.Equals(tag, etag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private enum ByteRangeStatus
    {
        Full,
        Partial,
        NotSatisfiable,
    }

    private static ByteRangeStatus TryResolveByteRange(
        HttpContext context,
        string etag,
        long totalLength,
        out long rangeStart,
        out long rangeLength)
    {
        rangeStart = 0L;
        rangeLength = totalLength;

        var rawRange = context.Request.Headers.Range.ToString();
        if (string.IsNullOrWhiteSpace(rawRange))
        {
            return ByteRangeStatus.Full;
        }

        var ifRange = context.Request.Headers.IfRange.ToString().Trim();
        var ifRangeMatches = string.IsNullOrEmpty(ifRange) || string.Equals(ifRange, etag, StringComparison.Ordinal);
        if (!ifRangeMatches)
        {
            return ByteRangeStatus.Full;
        }

        var rangeHeader = context.Request.GetTypedHeaders().Range;
        if (rangeHeader is not { Unit.Value: "bytes", Ranges.Count: 1 })
        {
            return ByteRangeStatus.NotSatisfiable;
        }

        var range = rangeHeader.Ranges.First();
        if (totalLength == 0 || (!range.From.HasValue && !range.To.HasValue))
        {
            return ByteRangeStatus.NotSatisfiable;
        }

        if (range.From.HasValue)
        {
            rangeStart = range.From.Value;
            var end = range.To.HasValue ? Math.Min(range.To.Value, totalLength - 1) : totalLength - 1;
            if (rangeStart < 0 || rangeStart >= totalLength || end < rangeStart)
            {
                return ByteRangeStatus.NotSatisfiable;
            }

            rangeLength = end - rangeStart + 1;
        }
        else if (range.To.HasValue)
        {
            var suffix = range.To.Value;
            if (suffix <= 0)
            {
                return ByteRangeStatus.NotSatisfiable;
            }

            rangeLength = Math.Min(suffix, totalLength);
            rangeStart = totalLength - rangeLength;
        }

        return ByteRangeStatus.Partial;
    }

    private static string ResolveContentType(string path)
    {
        return ContentTypeProvider.TryGetContentType(path, out var contentType)
            ? contentType
            : "application/octet-stream";
    }

    private static FileExtensionContentTypeProvider CreateContentTypeProvider()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".opus"] = "audio/ogg";
        provider.Mappings[".ogg"] = "audio/ogg";
        provider.Mappings[".m4a"] = "audio/mp4";
        provider.Mappings[".ktx2"] = "image/ktx2";
        provider.Mappings[".wasm"] = "application/wasm";
        provider.Mappings[".mjs"] = "text/javascript; charset=utf-8";
        provider.Mappings[".tga"] = "image/x-tga";
        provider.Mappings[".bmd"] = "application/octet-stream";
        return provider;
    }
}

/// <summary>Holds opened <c>HNMOPAK1</c> readers and embedded <c>version.json</c> metadata for <see cref="PakStaticFileMiddleware"/>.</summary>
internal sealed class PakAssetService : IDisposable
{
    private PakAssetService(
        HnmoPakReader? webPak,
        HnmoPakReader? dataPak,
        HnmoPakReader? s9DataPak,
        EmbeddedFileProvider? embeddedWebRoot,
        string? embeddedVersionJson)
    {
        this.WebPak = webPak;
        this.DataPak = dataPak;
        this.S9DataPak = s9DataPak;
        this.EmbeddedWebRoot = embeddedWebRoot;
        this.EmbeddedVersionJson = embeddedVersionJson;
    }

    public HnmoPakReader? WebPak { get; }

    public HnmoPakReader? DataPak { get; }

    public HnmoPakReader? S9DataPak { get; }

    public EmbeddedFileProvider? EmbeddedWebRoot { get; }

    public string? EmbeddedVersionJson { get; }

    public bool HasWebPak => this.WebPak is not null;

    public bool HasDataPak => this.DataPak is not null;

    public bool HasEmbeddedWebRoot => this.EmbeddedWebRoot is not null;

    public static PakAssetService Initialize(
        IConfiguration configuration,
        string contentRoot,
        bool s9Enabled,
        ILogger? logger = null)
    {
        var assembly = typeof(PakAssetService).Assembly;
        var versionJson = ReadEmbeddedVersionJson(assembly, contentRoot);

        var webPakPath = ResolvePakPath(configuration["HNMO:WebPakPath"], contentRoot, "web.pak");
        var dataPakPath = ResolvePakPath(configuration["HNMO:DataPakPath"], contentRoot, "data.pak");
        var s9PakPath = ResolvePakPath(configuration["HNMO:S9DataPakPath"], contentRoot, "data_s9.pak");

        var webPak = webPakPath is not null ? HnmoPakReader.TryOpen(webPakPath, logger) : null;
        var dataPak = dataPakPath is not null ? HnmoPakReader.TryOpen(dataPakPath, logger) : null;
        var s9DataPak = s9Enabled && s9PakPath is not null ? HnmoPakReader.TryOpen(s9PakPath, logger) : null;

        EmbeddedFileProvider? embeddedWebRoot = null;
        if (webPak is null && HasEmbeddedWebResources(assembly))
        {
            embeddedWebRoot = new EmbeddedFileProvider(assembly, "wwwroot");
        }

        if (dataPak is null)
        {
            logger?.LogInformation("app/data.pak not found; falling back to loose Data/ directory for /data/*. ");
        }

        return new PakAssetService(webPak, dataPak, s9DataPak, embeddedWebRoot, versionJson);
    }

    /// <summary>Reads embedded <c>version.json</c> from the assembly manifest, falling back to dev checkout files.</summary>
    public static string? ReadEmbeddedVersionJson(Assembly assembly, string? contentRoot)
    {
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.Equals("version.json", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith(".version.json", StringComparison.OrdinalIgnoreCase));
        if (resourceName is not null)
        {
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
        }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(contentRoot))
        {
            candidates.Add(Path.Combine(contentRoot, "version.json"));
            candidates.Add(Path.Combine(contentRoot, "app", "version.json"));
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "version.json"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "..", "version.json"));

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full))
            {
                try
                {
                    return File.ReadAllText(full, Encoding.UTF8);
                }
                catch (IOException)
                {
                }
            }
        }

        // Dev checkout fallback: synthesize minimal version JSON from VERSION file if present.
        var dir = string.IsNullOrWhiteSpace(contentRoot) ? AppContext.BaseDirectory : contentRoot;
        var current = new DirectoryInfo(Path.GetFullPath(dir));
        while (current is not null)
        {
            var versionFile = Path.Combine(current.FullName, "VERSION");
            if (File.Exists(versionFile))
            {
                try
                {
                    var ver = File.ReadAllText(versionFile, Encoding.UTF8).Trim();
                    return JsonSerializer.Serialize(new { version = ver, build = "dev" });
                }
                catch (IOException)
                {
                    break;
                }
            }

            current = current.Parent;
        }

        return null;
    }

    private static bool HasEmbeddedWebResources(Assembly assembly)
    {
        return assembly.GetManifestResourceNames()
            .Any(n => n.StartsWith("wwwroot.", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("wwwroot/", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ResolvePakPath(string? configuredPath, string contentRoot, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var full = Path.GetFullPath(Path.IsPathRooted(configuredPath) ? configuredPath : Path.Combine(contentRoot, configuredPath));
            return File.Exists(full) ? full : null;
        }

        var candidates = new[]
        {
            Path.Combine(contentRoot, "app", fileName),
            Path.Combine(AppContext.BaseDirectory, "app", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
        };

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    public void Dispose()
    {
        this.WebPak?.Dispose();
        this.DataPak?.Dispose();
        this.S9DataPak?.Dispose();
    }
}

internal sealed record PakEntry(
    byte Layer,
    byte Flags,
    long Offset,
    long CompressedSize,
    long RawSize,
    string ETag,
    string NormalizedPath)
{
    public bool IsCompressed => (this.Flags & 1) != 0;
}

/// <summary>
/// Reads <c>HNMOPAK1</c> archives (<c>pack-client-data.py</c>) using <see cref="RandomAccess"/> without loading the archive into RAM.
/// </summary>
internal sealed class HnmoPakReader : IDisposable
{
    private const int HeaderSize = 24;
    private const int EntryPrefixSize = 60;
    private const uint ExpectedVersion = 1;
    private static readonly byte[] MagicBytes = "HNMOPAK1"u8.ToArray();

    private readonly SafeFileHandle _handle;
    private readonly Dictionary<string, PakEntry> _layer0;
    private readonly Dictionary<string, PakEntry> _layer1;

    private HnmoPakReader(SafeFileHandle handle, Dictionary<string, PakEntry> layer0, Dictionary<string, PakEntry> layer1)
    {
        this._handle = handle;
        this._layer0 = layer0;
        this._layer1 = layer1;
    }

    public int EntryCount => this._layer0.Count + this._layer1.Count;

    public static HnmoPakReader? TryOpen(string pakPath, ILogger? logger = null)
    {
        SafeFileHandle? handle = null;
        try
        {
            handle = File.OpenHandle(pakPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            var fileLength = RandomAccess.GetLength(handle);
            if (fileLength < HeaderSize)
            {
                handle.Dispose();
                return null;
            }

            Span<byte> header = stackalloc byte[HeaderSize];
            if (RandomAccess.Read(handle, header, 0) != HeaderSize)
            {
                handle.Dispose();
                return null;
            }

            if (!header[..8].SequenceEqual(MagicBytes))
            {
                handle.Dispose();
                return null;
            }

            var version = BinaryPrimitives.ReadUInt32LittleEndian(header[8..12]);
            var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(header[12..16]);
            var indexOffset = BinaryPrimitives.ReadUInt64LittleEndian(header[16..24]);
            if (version != ExpectedVersion || indexOffset < HeaderSize || indexOffset > (ulong)fileLength)
            {
                handle.Dispose();
                return null;
            }

            var indexSizeLong = fileLength - (long)indexOffset;
            if (indexSizeLong < 0 || indexSizeLong > 256L * 1024 * 1024)
            {
                handle.Dispose();
                return null;
            }

            var indexBytes = new byte[indexSizeLong];
            var totalRead = 0;
            while (totalRead < indexBytes.Length)
            {
                var read = RandomAccess.Read(handle, indexBytes.AsSpan(totalRead), (long)indexOffset + totalRead);
                if (read == 0)
                {
                    handle.Dispose();
                    return null;
                }

                totalRead += read;
            }

            var layer0 = new Dictionary<string, PakEntry>(StringComparer.OrdinalIgnoreCase);
            var layer1 = new Dictionary<string, PakEntry>(StringComparer.OrdinalIgnoreCase);
            var pos = 0;
            for (uint i = 0; i < entryCount; i++)
            {
                if (pos + EntryPrefixSize > indexBytes.Length)
                {
                    handle.Dispose();
                    return null;
                }

                var span = indexBytes.AsSpan(pos, EntryPrefixSize);
                pos += EntryPrefixSize;

                var layer = span[0];
                var flags = span[1];
                var pathLen = BinaryPrimitives.ReadUInt16LittleEndian(span[2..4]);
                var offset = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(span[4..12]));
                var compSize = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(span[12..20]));
                var rawSize = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(span[20..28]));
                var sha256Hex = Convert.ToHexStringLower(span[28..60]);

                if (pos + pathLen > indexBytes.Length)
                {
                    handle.Dispose();
                    return null;
                }

                var path = Encoding.UTF8.GetString(indexBytes, pos, pathLen).ToLowerInvariant();
                pos += pathLen;

                if (offset < HeaderSize || compSize < 0 || offset + compSize > (long)indexOffset)
                {
                    handle.Dispose();
                    return null;
                }

                var entry = new PakEntry(layer, flags, offset, compSize, rawSize, $"\"{sha256Hex}\"", path);
                if (layer >= 1)
                {
                    layer1[path] = entry;
                }
                else
                {
                    layer0[path] = entry;
                }
            }

            return new HnmoPakReader(handle, layer0, layer1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
        {
            handle?.Dispose();
            logger?.LogWarning(ex, "Failed to open pak archive {PakPath}.", pakPath);
            return null;
        }
    }

    public bool TryGetEntry(string normalizedPath, byte? preferredLayer, out PakEntry? entry)
    {
        if (preferredLayer == 1)
        {
            if (this._layer1.TryGetValue(normalizedPath, out entry) || this._layer0.TryGetValue(normalizedPath, out entry))
            {
                return true;
            }
        }
        else if (preferredLayer == 0)
        {
            if (this._layer0.TryGetValue(normalizedPath, out entry))
            {
                return true;
            }
        }
        else
        {
            if (this._layer1.TryGetValue(normalizedPath, out entry) || this._layer0.TryGetValue(normalizedPath, out entry))
            {
                return true;
            }
        }

        entry = null;
        return false;
    }

    public async Task StreamRangeAsync(
        PakEntry entry,
        long rangeStart,
        long rangeLength,
        Stream destination,
        CancellationToken cancellationToken)
    {
        if (rangeLength <= 0)
        {
            return;
        }

        if (!entry.IsCompressed)
        {
            const int chunkSize = 65536;
            var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(chunkSize, rangeLength));
            try
            {
                var remaining = rangeLength;
                var fileOffset = entry.Offset + rangeStart;
                while (remaining > 0)
                {
                    var toRead = (int)Math.Min(buffer.Length, remaining);
                    var read = await RandomAccess.ReadAsync(
                        this._handle,
                        buffer.AsMemory(0, toRead),
                        fileOffset,
                        cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    fileOffset += read;
                    remaining -= read;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            return;
        }

        // Compressed entry: read only this entry's compressed bytes via RandomAccess, decompress, and slice.
        var compBuffer = ArrayPool<byte>.Shared.Rent((int)entry.CompressedSize);
        try
        {
            var compLen = (int)entry.CompressedSize;
            var totalRead = 0;
            while (totalRead < compLen)
            {
                var read = await RandomAccess.ReadAsync(
                    this._handle,
                    compBuffer.AsMemory(totalRead, compLen - totalRead),
                    entry.Offset + totalRead,
                    cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("Unexpected end of compressed pak entry.");
                }

                totalRead += read;
            }

            using var compStream = new MemoryStream(compBuffer, 0, compLen, writable: false);
            using var zlib = new ZLibStream(compStream, CompressionMode.Decompress);
            using var rawStream = new MemoryStream((int)Math.Min(entry.RawSize, int.MaxValue));
            await zlib.CopyToAsync(rawStream, cancellationToken).ConfigureAwait(false);

            if (!rawStream.TryGetBuffer(out var rawSegment))
            {
                rawSegment = new ArraySegment<byte>(rawStream.ToArray());
            }

            await destination.WriteAsync(
                rawSegment.AsMemory((int)rangeStart, (int)rangeLength),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(compBuffer);
        }
    }

    public void Dispose()
    {
        this._handle.Dispose();
    }
}
