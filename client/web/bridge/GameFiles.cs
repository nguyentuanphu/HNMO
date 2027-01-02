// Serves the game's data files to the browser, as web/server.mjs does in development.
//
// The data files keep their names and folders. Two things are adapted on the fly:
//  - names are matched case-insensitively, as on Windows, because models and maps
//    reference their files with whatever case the original authors used;
//  - .OZJ and .OZT are unwrapped to the JPEG and TGA they contain, and a request for
//    "x.jpg" / "x.tga" falls back to "x.OZJ" / "x.OZT", the names models refer to.

using System.Buffers;
using System.Collections.Concurrent;
using HNMO.Packaging;

internal sealed class GameFiles : IDisposable
{
    private const int OzjPrefixBytes = 24;
    private const int OztPrefixBytes = 4;
    private const int OzpPrefixBytes = 4;

    private static readonly string[] SourceTextureExtensions = [".ozj", ".ozt", ".ozp", ".jpg", ".jpeg", ".png", ".tga"];

    private static readonly Dictionary<string, string> FallbackExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ".ozj",
        [".jpeg"] = ".ozj",
        [".tga"] = ".ozt",
        [".png"] = ".ozp",
    };

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".json"] = "application/json; charset=utf-8",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".ktx2"] = "image/ktx2",
        [".opus"] = "audio/ogg",
        [".ogg"] = "audio/ogg",
        [".m4a"] = "audio/mp4",
        [".wav"] = "audio/wav",
        [".mp3"] = "audio/mpeg",
    };

    private readonly string _root;
    private readonly ILogger? _logger;
    private readonly DataPackArchive? _packs;
    private readonly bool _enumerateLoose;
    private readonly bool _allowLooseFallback;
    private readonly GameFiles? _fallback;
    private string? _overlayRoot;
    private readonly ConcurrentDictionary<string, Dictionary<string, string>?> _directories = new();

    /// <summary>Sets an optional per-season world editor overlay directory checked before packed archives.</summary>
    internal void SetOverlayRoot(string? overlayRoot)
    {
        this._overlayRoot = string.IsNullOrWhiteSpace(overlayRoot) ? null : Path.GetFullPath(overlayRoot);
    }

    private string? ResolveOverlayFile(string relativePath) =>
        ResolveOverlayFileFromRoot(this._overlayRoot, relativePath);

    /// <summary>
    /// Serves a file from an explicit per-season World Editor overlay folder only (no pack handles opened),
    /// returning <c>false</c> when no overlay override exists so callers can fall through to the shared base route.
    /// </summary>
    internal static async Task<bool> TryServeOverlayOnlyAsync(HttpContext context, string? overlayRoot, string relativePath)
    {
        if (ResolveOverlayFileFromRoot(overlayRoot, relativePath) is not { } overlayFile)
        {
            return false;
        }

        var overlayExt = Path.GetExtension(overlayFile);
        var overlayMime = overlayExt.Equals(".tga", StringComparison.OrdinalIgnoreCase)
            ? "image/x-tga"
            : ContentTypes.GetValueOrDefault(overlayExt, "application/octet-stream");
        await ServeLocalFileAsync(context, overlayFile, overlayMime).ConfigureAwait(false);
        return true;
    }

    private static string? ResolveOverlayFileFromRoot(string? overlay, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(overlay) || !Directory.Exists(overlay))
        {
            return null;
        }

        var normalizedOverlay = Path.GetFullPath(overlay);
        if (NormalizeRelativePath(relativePath) is not { } normalized)
        {
            return null;
        }

        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".."))
        {
            return null;
        }

        var candidate = Path.GetFullPath(Path.Combine(normalizedOverlay, Path.Combine(parts)));
        if (!candidate.StartsWith(normalizedOverlay + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        if (File.Exists(candidate))
        {
            return candidate;
        }

        // Case-insensitive match on Linux for mixed-case legacy world asset requests.
        var lowerParts = parts.Select(p => p.ToLowerInvariant()).ToArray();
        var lowerCandidate = Path.GetFullPath(Path.Combine(normalizedOverlay, Path.Combine(lowerParts)));
        if (lowerCandidate.StartsWith(normalizedOverlay + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(lowerCandidate))
        {
            return lowerCandidate;
        }

        return null;
    }

    // The web game asks for files that are often not there on purpose: an interface document in the theme's folder
    // before the shared one, a texture beside its model before the Effect folder, optional files such as
    // Audio/Opus.json. Each such 404 is normal, so it is noted once per path at Debug level, not as a warning
    // per request (thousands of lines in the launcher log per play session).
    /// <summary>The most missing paths remembered (and logged); the requested paths come from any visitor.</summary>
    internal const int MaximumReportedMissing = 10_000;

    private readonly ConcurrentDictionary<string, byte> _reportedMissing = new(StringComparer.OrdinalIgnoreCase);

    internal DataPackArchive? Packs => this._packs;

    public GameFiles(string root, ILogger? logger = null, GameFiles? baseFiles = null)
        : this(root, Path.Combine(Path.GetFullPath(root), "packs"), logger, baseFiles, enumerateLoose: true, allowLooseFallback: false)
    {
    }

    public GameFiles(string root, string? packsDirectory, ILogger? logger = null, GameFiles? baseFiles = null)
        : this(root, string.IsNullOrWhiteSpace(packsDirectory) ? Path.Combine(Path.GetFullPath(root), "packs") : Path.GetFullPath(packsDirectory), logger, baseFiles, enumerateLoose: true, allowLooseFallback: false)
    {
    }

    private GameFiles(
        string root,
        string packsDirectory,
        ILogger? logger,
        GameFiles? baseFiles,
        bool enumerateLoose,
        bool allowLooseFallback,
        GameFiles? fallback = null,
        bool skipUnreadablePacks = false)
    {
        this._root = Path.GetFullPath(root);
        this._logger = logger;
        this._packs = DataPackArchive.TryLoad(
            packsDirectory,
            baseFiles?._packs,
            skipUnreadablePacks: skipUnreadablePacks,
            logger: logger);
        this._enumerateLoose = enumerateLoose;
        this._allowLooseFallback = allowLooseFallback;
        this._fallback = fallback;
    }

    /// <summary>Loads packed assets directly from <paramref name="packsPath"/> (for example <c>Data/packs/s9</c>), optionally falling back to <paramref name="looseRoot"/> (for example <c>Data/s9</c>) for migrated custom loose files and an optional <paramref name="fallback"/> overlay (for example an un-migrated <c>Data_S9</c> folder).</summary>
    public static GameFiles FromPacksDirectory(
        string packsPath,
        ILogger? logger = null,
        GameFiles? baseFiles = null,
        string? looseRoot = null,
        GameFiles? fallback = null,
        bool skipUnreadablePacks = false)
    {
        var fullPacksPath = Path.GetFullPath(packsPath);
        var hasLooseRoot = !string.IsNullOrWhiteSpace(looseRoot);
        var root = hasLooseRoot ? Path.GetFullPath(looseRoot!) : fullPacksPath;
        return new GameFiles(root, fullPacksPath, logger, baseFiles, enumerateLoose: hasLooseRoot, allowLooseFallback: hasLooseRoot, fallback: fallback, skipUnreadablePacks: skipUnreadablePacks);
    }

    public string Root => this._root;

    public bool UsingPacks => this._packs is not null || (this._fallback?.UsingPacks ?? false);

    public int PackCount => this._packs?.PackCount ?? 0;

    public int PackedEntryCount => this._packs?.EntryCount ?? 0;

    /// <summary>The paths answered with 404 so far (each once), for tests and diagnostics.</summary>
    internal IReadOnlyCollection<string> ReportedMissing => (IReadOnlyCollection<string>)this._reportedMissing.Keys;

    public void Dispose()
    {
        this._packs?.Dispose();
        this._fallback?.Dispose();
    }

    private void ReportMissing(string relativePath)
    {
        // The paths come from any visitor: past a limit nothing more is remembered, so the set can't grow without end.
        if (this._reportedMissing.Count < MaximumReportedMissing && this._reportedMissing.TryAdd(relativePath, 0))
        {
            this._logger?.LogDebug("Data file not in the packs (the game may look elsewhere next): {Path}", relativePath);
        }
    }

    public async Task ServeAsync(HttpContext context, string relativePath)
    {
        if (await this.TryServeAsync(context, relativePath).ConfigureAwait(false))
        {
            return;
        }

        if (this._packs is not null)
        {
            this.ReportMissing(relativePath);
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    /// <summary>
    /// Serves a file if this folder has it. A season's own data folder is asked first with this, and the
    /// base game data answers what the season's folder doesn't have.
    /// </summary>
    public async Task<bool> TryServeAsync(HttpContext context, string relativePath)
    {
        // Always serve per-season World Editor overlay files BEFORE the locked .hpk pack so edits arrive live with zero restart.
        if (this.ResolveOverlayFile(relativePath) is { } overlayFile)
        {
            var overlayExt = Path.GetExtension(overlayFile);
            var overlayMime = overlayExt.Equals(".tga", StringComparison.OrdinalIgnoreCase)
                ? "image/x-tga"
                : ContentTypes.GetValueOrDefault(overlayExt, "application/octet-stream");
            await ServeLocalFileAsync(context, overlayFile, overlayMime).ConfigureAwait(false);
            return true;
        }

        if (this._packs is not null)
        {
            if (NormalizeRelativePath(relativePath) is { } normalized && TryResolveInPack(this._packs, normalized, out _))
            {
                await this.ServeFromPackAsync(context, this._packs, relativePath).ConfigureAwait(false);
                return true;
            }

            if (!this._allowLooseFallback)
            {
                return this._fallback is not null
                    && await this._fallback.TryServeAsync(context, relativePath).ConfigureAwait(false);
            }
        }

        var file = this.Resolve(relativePath);
        if (file is null)
        {
            return this._fallback is not null
                && await this._fallback.TryServeAsync(context, relativePath).ConfigureAwait(false);
        }

        var ext = Path.GetExtension(file);
        if (ext.Equals(".ozj", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ozt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ozp", StringComparison.OrdinalIgnoreCase))
        {
            var info = new FileInfo(file);
            var etag = $"\"{info.LastWriteTimeUtc.Ticks:x}-{info.Length:x}\"";
            context.Response.Headers.ETag = etag;
            context.Response.Headers.CacheControl = "public, no-cache, must-revalidate";

            var ifNoneMatch = context.Request.Headers.IfNoneMatch;
            for (var i = 0; i < ifNoneMatch.Count; i++)
            {
                var tag = ifNoneMatch[i]?.Trim();
                if (tag == "*" || string.Equals(tag, etag, StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status304NotModified;
                    return true;
                }
            }

            var bytes = await File.ReadAllBytesAsync(file, context.RequestAborted).ConfigureAwait(false);
            var (offset, contentType) = Unwrap(file, bytes);
            context.Response.ContentType = contentType;
            context.Response.ContentLength = bytes.Length - offset;
            if (!HttpMethods.IsHead(context.Request.Method))
            {
                await context.Response.Body.WriteAsync(bytes.AsMemory(offset), context.RequestAborted).ConfigureAwait(false);
            }

            return true;
        }

        var plainType = ext.Equals(".tga", StringComparison.OrdinalIgnoreCase)
            ? "image/x-tga"
            : ContentTypes.GetValueOrDefault(ext, "application/octet-stream");
        await ServeLocalFileAsync(context, file, plainType).ConfigureAwait(false);
        return true;
    }

    private enum ByteRangeStatus
    {
        Full,
        Partial,
        NotSatisfiable,
    }

    /// <summary>
    /// Serves a plain local file with ETag, 304 revalidation, Accept-Ranges: bytes, 206 Partial Content,
    /// 416 Range Not Satisfiable, and HEAD support (Safari audio streaming relies on byte-range responses).
    /// </summary>
    internal static async Task ServeLocalFileAsync(HttpContext context, string filePath, string contentType)
    {
        var info = new FileInfo(filePath);
        var etag = $"\"{info.LastWriteTimeUtc.Ticks:x}-{info.Length:x}\"";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = "public, no-cache, must-revalidate";
        context.Response.Headers.AcceptRanges = "bytes";

        var ifNoneMatch = context.Request.Headers.IfNoneMatch;
        for (var i = 0; i < ifNoneMatch.Count; i++)
        {
            var tag = ifNoneMatch[i]?.Trim();
            if (tag == "*" || string.Equals(tag, etag, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }
        }

        var rangeStatus = TryResolveByteRange(context, etag, info.Length, out var rangeStart, out var rangeLength);
        if (rangeStatus == ByteRangeStatus.NotSatisfiable)
        {
            context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            context.Response.Headers.ContentRange = $"bytes */{info.Length}";
            return;
        }

        context.Response.ContentType = contentType;
        context.Response.ContentLength = rangeLength;
        if (rangeStatus == ByteRangeStatus.Partial)
        {
            context.Response.StatusCode = StatusCodes.Status206PartialContent;
            context.Response.Headers.ContentRange = $"bytes {rangeStart}-{rangeStart + rangeLength - 1}/{info.Length}";
        }

        if (HttpMethods.IsHead(context.Request.Method) || rangeLength == 0)
        {
            return;
        }

        await context.Response.SendFileAsync(filePath, rangeStart, rangeLength, context.RequestAborted).ConfigureAwait(false);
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

        var rangeHeader = context.Request.GetTypedHeaders().Range;
        var ifRange = context.Request.Headers.IfRange.ToString().Trim();
        var ifRangeMatches = string.IsNullOrEmpty(ifRange) || string.Equals(ifRange, etag, StringComparison.Ordinal);

        if (!ifRangeMatches || rangeHeader is not { Unit.Value: "bytes", Ranges.Count: 1 })
        {
            return ByteRangeStatus.Full;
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
            if (rangeStart >= totalLength || end < rangeStart)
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

    private async Task ServeFromPackAsync(HttpContext context, DataPackArchive packs, string relativePath)
    {
        var normalized = NormalizeRelativePath(relativePath);
        if (normalized is null || !TryResolveInPack(packs, normalized, out var entry))
        {
            this.ReportMissing(relativePath);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await ServePackEntryAsync(context, packs, entry, entry.ContentType).ConfigureAwait(false);
    }

    /// <summary>Answers with a file of a pack: ETag, 304, byte ranges, HEAD, and Zstd for a browser which takes it.</summary>
    /// <param name="context">The request.</param>
    /// <param name="packs">The archive.</param>
    /// <param name="entry">The file.</param>
    /// <param name="contentType">Its content type.</param>
    /// <param name="cacheControl">The Cache-Control header. The browser asks again each time by default, so an update is seen at once.</param>
    internal static async Task ServePackEntryAsync(
        HttpContext context,
        DataPackArchive packs,
        PackEntry entry,
        string contentType,
        string? cacheControl = "public, no-cache, must-revalidate")
    {
        context.Response.Headers.CacheControl = cacheControl;
        if (entry.Compression == HpkCompression.Zstd)
        {
            context.Response.Headers.Append("Vary", "Accept-Encoding");
        }

        var hasRangeHeader = !string.IsNullOrEmpty(context.Request.Headers.Range);
        var serveCompressed = entry.Compression == HpkCompression.Zstd
            && !hasRangeHeader
            && AcceptsZstd(context.Request.Headers.AcceptEncoding);

        var etag = serveCompressed ? entry.EffectiveCompressedETag : entry.ETag;
        context.Response.Headers.ETag = etag;
        if (!serveCompressed)
        {
            context.Response.Headers.AcceptRanges = "bytes";
        }

        var ifNoneMatch = context.Request.Headers.IfNoneMatch;
        for (var i = 0; i < ifNoneMatch.Count; i++)
        {
            var tag = ifNoneMatch[i]?.Trim();
            if (tag == "*" || string.Equals(tag, etag, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }
        }

        if (serveCompressed)
        {
            var compressedLength = entry.EffectiveCompressedLength;
            context.Response.ContentType = contentType;
            context.Response.Headers.ContentEncoding = "zstd";
            context.Response.ContentLength = compressedLength;

            if (HttpMethods.IsHead(context.Request.Method) || compressedLength == 0)
            {
                return;
            }

            await StreamRawRangeAsync(context, entry, 0, compressedLength).ConfigureAwait(false);
            return;
        }

        var totalLength = entry.Length;
        var rangeStatus = TryResolveByteRange(context, etag, totalLength, out var rangeStart, out var rangeLength);
        if (rangeStatus == ByteRangeStatus.NotSatisfiable)
        {
            context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            context.Response.Headers.ContentRange = $"bytes */{totalLength}";
            return;
        }

        var isPartial = rangeStatus == ByteRangeStatus.Partial;

        context.Response.ContentType = contentType;
        context.Response.ContentLength = rangeLength;
        if (isPartial)
        {
            context.Response.StatusCode = StatusCodes.Status206PartialContent;
            context.Response.Headers.ContentRange = $"bytes {rangeStart}-{rangeStart + rangeLength - 1}/{totalLength}";
        }

        if (HttpMethods.IsHead(context.Request.Method) || rangeLength == 0)
        {
            return;
        }

        if (entry.Compression == HpkCompression.None)
        {
            await StreamRawRangeAsync(context, entry, rangeStart, rangeLength).ConfigureAwait(false);
            return;
        }

        var uncompressed = packs.ReadCachedDecompressedPayload(entry);
        await context.Response.Body.WriteAsync(
            uncompressed.Slice((int)rangeStart, (int)rangeLength),
            context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task StreamRawRangeAsync(HttpContext context, PackEntry entry, long rangeStart, long rangeLength)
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
                var read = await RandomAccess.ReadAsync(entry.Handle, buffer.AsMemory(0, toRead), fileOffset, context.RequestAborted).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
                fileOffset += read;
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static bool AcceptsZstd(Microsoft.Extensions.Primitives.StringValues acceptEncodingValues)
    {
        var explicitZstdSeen = false;
        var explicitZstdAccepted = false;
        var wildcardAccepted = false;

        for (var i = 0; i < acceptEncodingValues.Count; i++)
        {
            var header = acceptEncodingValues[i];
            if (string.IsNullOrWhiteSpace(header))
            {
                continue;
            }

            foreach (var rawPart in header.Split(','))
            {
                var part = rawPart.Trim();
                if (part.Length == 0)
                {
                    continue;
                }

                var semi = part.IndexOf(';');
                var coding = (semi < 0 ? part : part[..semi]).Trim();
                if (!coding.Equals("zstd", StringComparison.OrdinalIgnoreCase) && coding != "*")
                {
                    continue;
                }

                var q = 1.0;
                if (semi >= 0)
                {
                    foreach (var rawParam in part[(semi + 1)..].Split(';'))
                    {
                        var param = rawParam.Trim();
                        if (param.StartsWith("q=", StringComparison.OrdinalIgnoreCase) &&
                            double.TryParse(param[2..], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var parsedQ))
                        {
                            q = parsedQ;
                            break;
                        }
                    }
                }

                if (coding.Equals("zstd", StringComparison.OrdinalIgnoreCase))
                {
                    explicitZstdSeen = true;
                    explicitZstdAccepted = explicitZstdAccepted || q > 0;
                }
                else if (coding == "*")
                {
                    wildcardAccepted = wildcardAccepted || q > 0;
                }
            }
        }

        return explicitZstdSeen ? explicitZstdAccepted : wildcardAccepted;
    }

    private static bool TryResolveInPack(DataPackArchive packs, string lowerPath, out PackEntry entry)
    {
        if (packs.TryGetEntry(lowerPath, out entry))
        {
            return true;
        }

        var extension = Path.GetExtension(lowerPath);
        return FallbackExtensions.TryGetValue(extension, out var fallback)
            && packs.TryGetEntry(lowerPath[..^extension.Length] + fallback, out entry);
    }

    private static string? NormalizeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\\'))
        {
            return null;
        }

        var parts = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        foreach (var part in parts)
        {
            if (part is "." or "..")
            {
                return null;
            }
        }

        return string.Join('/', parts).ToLowerInvariant();
    }

    internal static (int Offset, string ContentType) Unwrap(string file, byte[] bytes)
    {
        var extension = Path.GetExtension(file);
        if (extension.Equals(".ozj", StringComparison.OrdinalIgnoreCase))
        {
            var wrapped = bytes.Length > OzjPrefixBytes + 1 && bytes[OzjPrefixBytes] == 0xFF && bytes[OzjPrefixBytes + 1] == 0xD8;
            return (wrapped ? OzjPrefixBytes : 0, "image/jpeg");
        }

        if (extension.Equals(".ozt", StringComparison.OrdinalIgnoreCase))
        {
            return (Math.Min(OztPrefixBytes, bytes.Length), "image/x-tga");
        }

        if (extension.Equals(".ozp", StringComparison.OrdinalIgnoreCase))
        {
            var wrapped = bytes.Length > OzpPrefixBytes + 4
                && bytes[OzpPrefixBytes] == 0x89 && bytes[OzpPrefixBytes + 1] == 0x50
                && bytes[OzpPrefixBytes + 2] == 0x4E && bytes[OzpPrefixBytes + 3] == 0x47;
            return (wrapped ? OzpPrefixBytes : 0, "image/png");
        }

        if (extension.Equals(".tga", StringComparison.OrdinalIgnoreCase))
        {
            return (0, "image/x-tga");
        }

        return (0, ContentTypes.GetValueOrDefault(extension, "application/octet-stream"));
    }

    /// <summary>Gets the uncompressed size in bytes of an existing asset, if present.</summary>
    public bool TryGetSize(string relativePath, out long size)
    {
        if (this._packs is not null)
        {
            if (NormalizeRelativePath(relativePath) is { } normalized && TryResolveInPack(this._packs, normalized, out var entry))
            {
                size = entry.Length;
                return true;
            }

            if (!this._allowLooseFallback)
            {
                if (this._fallback is not null)
                {
                    return this._fallback.TryGetSize(relativePath, out size);
                }

                size = 0;
                return false;
            }
        }

        var file = this.Resolve(relativePath);
        if (file is null)
        {
            if (this._fallback is not null)
            {
                return this._fallback.TryGetSize(relativePath, out size);
            }

            size = 0;
            return false;
        }

        size = new FileInfo(file).Length;
        return true;
    }

    /// <summary>
    /// True when a <c>.ktx2</c> path has a source texture (<c>.ozj</c>, <c>.ozt</c>, <c>.jpg</c>, <c>.jpeg</c>, <c>.png</c>, <c>.tga</c>)
    /// in this asset root, so a season overlay route never falls back to a base-season <c>.ktx2</c> of the same name.
    /// </summary>
    public bool HasSourceTextureForKtx2(string relativePath)
    {
        if (!relativePath.EndsWith(".ktx2", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var stem = relativePath[..^5];
        foreach (var ext in SourceTextureExtensions)
        {
            if (this.TryGetSize(stem + ext, out _))
            {
                return true;
            }
        }

        return false;
    }

    private string? Resolve(string relativePath)
    {
        var direct = this.ResolveIgnoringCase(relativePath);
        if (direct is not null)
        {
            return direct;
        }

        var extension = Path.GetExtension(relativePath);
        return FallbackExtensions.TryGetValue(extension, out var fallback)
            ? this.ResolveIgnoringCase(relativePath[..^extension.Length] + fallback)
            : null;
    }

    // Walks the path one folder at a time, ignoring case; refuses anything that would leave the root.
    private string? ResolveIgnoringCase(string relativePath)
    {
        var current = this._root;
        var isFirstPart = true;
        foreach (var part in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or ".." || part.Contains('\\'))
            {
                return null;
            }

            if (isFirstPart && !this._allowLooseFallback
                && (part.Equals("packs", StringComparison.OrdinalIgnoreCase)
                    || part.Equals("s9", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            isFirstPart = false;

            if (this._directories.Count > 4096)
            {
                this._directories.Clear();
            }

            var entries = this._directories.GetOrAdd(current, ListDirectory);
            if (entries is null || !entries.TryGetValue(part, out var realName))
            {
                return null;
            }

            current = Path.Combine(current, realName);
        }

        return File.Exists(current) ? current : null;
    }

    public IReadOnlyList<string> ListRelativePaths()
    {
        IEnumerable<string> paths = Array.Empty<string>();
        if (this._enumerateLoose && Directory.Exists(this._root))
        {
            paths = Directory.EnumerateFiles(this._root, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(this._root, p).Replace('\\', '/').ToLowerInvariant())
                .Where(p => !p.StartsWith("packs/", StringComparison.Ordinal) && !p.StartsWith("s9/", StringComparison.Ordinal));
        }

        if (this._packs is not null)
        {
            paths = paths.Concat(this._packs.EntryPaths);
        }

        if (this._fallback is not null)
        {
            paths = paths.Concat(this._fallback.ListRelativePaths());
        }

        return paths
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
    }

    private static Dictionary<string, string>? ListDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            entries.TryAdd(Path.GetFileName(entry), Path.GetFileName(entry));
        }

        return entries;
    }
}
