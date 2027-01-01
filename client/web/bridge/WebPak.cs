// <copyright file="WebPak.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Packaging;
using Microsoft.AspNetCore.StaticFiles;

namespace HNMO.Web;

/// <summary>
/// The web game's own files (<c>wwwroot</c>) in one file, <c>web.pak</c>. It is an ordinary HPK2 pack, the format of
/// <c>Data/packs</c>, so <see cref="DataPackArchive"/> reads it and <see cref="GameFiles"/> answers with it: content
/// hashes as ETags, 304, byte ranges, HEAD and Zstd. The game's data stays in <c>Data/packs</c>.
/// Without the file, the loose <c>wwwroot</c> / <c>public</c> folder is used as before.
/// </summary>
internal sealed class WebPak : IDisposable
{
    /// <summary>The file's name.</summary>
    public const string FileName = "web.pak";

    /// <summary>The build stamp in the web folder. Like every file with a leading dot it is never sent to a browser.</summary>
    public const string BuildStampName = ".hnmo-build";

    private const string DataFolder = "data/";

    private static readonly string[] SourceMapEndings = [".js.map", ".mjs.map", ".cjs.map", ".ts.map", ".css.map"];

    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypes();

    private readonly DataPackArchive _archive;

    private WebPak(DataPackArchive archive) => this._archive = archive;

    /// <summary>Gets the number of files.</summary>
    public int EntryCount => this._archive.EntryCount;

    /// <summary>
    /// Opens the configured file (<c>HNMO:WebPakPath</c>, relative to the web program's folder), otherwise <c>web.pak</c>
    /// beside the web program.
    /// </summary>
    /// <param name="configuredPath">The configured path, if any.</param>
    /// <param name="contentRoot">The web program's folder.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The pack, or <see langword="null"/> when there is none or it can't be read.</returns>
    public static WebPak? TryOpen(string? configuredPath, string contentRoot, ILogger? logger = null)
    {
        var path = Path.GetFullPath(Path.Combine(contentRoot, string.IsNullOrWhiteSpace(configuredPath) ? FileName : configuredPath));
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (DataPackArchive.TryLoadFile(path) is { } archive)
            {
                return new WebPak(archive);
            }

            logger?.LogError("{Message}", UnreadableMessage(path));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            logger?.LogError(ex, "{Message}", UnreadableMessage(path));
        }

        return null;
    }

    /// <summary>Packs a web folder. Source maps and editors' leftovers stay out.</summary>
    /// <param name="webFolder">The web folder (<c>wwwroot</c>).</param>
    /// <param name="outputPath">The file to write.</param>
    /// <returns>The number of files.</returns>
    public static int Build(string webFolder, string outputPath)
    {
        var root = Path.GetFullPath(webFolder);
        var output = Path.GetFullPath(outputPath);
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            throw new FileNotFoundException($"'{root}' is not the web game's folder: it has no index.html.");
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => !string.Equals(file, output, StringComparison.Ordinal))
            .Select(file => (FullPath: file, RelativePath: HpkCodec.NormalizeRelativePath(Path.GetRelativePath(root, file))))
            .Where(file => !IsSourceMap(file.RelativePath) && !HpkCodec.IsExcludedEditorFile(file.RelativePath))
            .OrderBy(file => file.RelativePath, StringComparer.Ordinal)
            .ToList();

        var blobs = new List<HpkWriteBlobSpec>();
        var blobIndexes = new Dictionary<HpkSha256, int>();
        var entries = new Dictionary<string, HpkWriteEntrySpec>(StringComparer.Ordinal);
        using var compressor = HpkCodec.CreateCompressor(19);
        foreach (var (fullPath, relativePath) in files)
        {
            var payload = File.ReadAllBytes(fullPath);
            var hash = HpkSha256.Compute(payload);
            var contentType = ContentTypeFor(relativePath) ?? "application/octet-stream";
            if (!blobIndexes.TryGetValue(hash, out var index))
            {
                var (stored, compression) = HpkCodec.CompressPayload(payload, relativePath, contentType, compressor: compressor);
                index = blobs.Count;
                blobs.Add(new HpkWriteBlobSpec(hash, stored, payload.LongLength, compression, HpkBlobFlags.None));
                blobIndexes.Add(hash, index);
            }

            var lowerPath = relativePath.ToLowerInvariant();
            if (!entries.TryAdd(lowerPath, new HpkWriteEntrySpec(lowerPath, relativePath, index, HpkCodec.EncodeContentType(contentType))))
            {
                throw new InvalidDataException($"Two web files differ only in upper and lower case: '{entries[lowerPath].OriginalPath}' and '{relativePath}'.");
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        HpkCodec.WriteHpk2(output, blobs, [.. entries.Values]);
        HpkCodec.VerifyPackIntegrity(output);
        return entries.Count;
    }

    /// <summary>
    /// Whether a path asks for a source map, which is never sent. The worlds of the game are <c>.map</c> files too
    /// (<c>EncTerrain1.map</c>), so only the map of a script or a style sheet counts.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns><see langword="true"/> for a source map.</returns>
    public static bool IsSourceMap(string? path) => path is not null
        && SourceMapEndings.Any(ending => path.EndsWith(ending, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads a text file of the pack, for the program itself.</summary>
    /// <param name="relativePath">The path.</param>
    /// <returns>The text, or <see langword="null"/> when the pack hasn't got the file.</returns>
    public string? ReadText(string relativePath) =>
        this._archive.TryGetEntry(relativePath.ToLowerInvariant(), out var entry)
            ? System.Text.Encoding.UTF8.GetString(this._archive.ReadEntryBytes(entry))
            : null;

    /// <summary>
    /// Answers with a page, script or picture of the web game, as the static files of the loose folder do: only GET and HEAD,
    /// no unknown file types and no file with a leading dot. (<c>/</c> has its own route, to the website.)
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns><see langword="true"/> when it is answered.</returns>
    public async Task<bool> TryServePageAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.RequestDelegate is not null
            || !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            return false;
        }

        if (!this.TryFind((context.Request.Path.Value ?? string.Empty).TrimStart('/'), out var entry)
            || ContentTypeFor(entry.OriginalPath) is not { } contentType)
        {
            return false;
        }

        WebShellCache.Apply(context);
        await GameFiles.ServePackEntryAsync(context, this._archive, entry, contentType, context.Response.Headers.CacheControl).ConfigureAwait(false);
        return true;
    }

    /// <summary>Answers with one of the web game's own data files (<c>data/…</c>), which come before the game's data of the same path.</summary>
    /// <param name="context">The request.</param>
    /// <param name="path">The path under <c>/data/</c>.</param>
    /// <returns><see langword="true"/> when it is answered.</returns>
    public async Task<bool> TryServeDataAsync(HttpContext context, string path)
    {
        if (!this.TryFind(DataFolder + path, out var entry))
        {
            return false;
        }

        // The game asks for types which no browser knows, too (.rml).
        await GameFiles.ServePackEntryAsync(context, this._archive, entry, ContentTypeFor(entry.OriginalPath) ?? "application/octet-stream").ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => this._archive.Dispose();

    private static string UnreadableMessage(string path) =>
        $"The web game's file '{path}' can't be read. Repair HNMO or install it again. / Không đọc được tệp web game '{path}'. Hãy sửa chữa hoặc cài lại HNMO.";

    private static string? ContentTypeFor(string path) => ContentTypes.TryGetContentType(path, out var type) ? type : null;

    private static FileExtensionContentTypeProvider CreateContentTypes()
    {
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".opus"] = "audio/ogg";
        types.Mappings[".ogg"] = "audio/ogg";
        types.Mappings[".m4a"] = "audio/mp4";
        return types;
    }

    // The names are looked up in the pack's own list, so a path can't leave it.
    private bool TryFind(string relativePath, out PackEntry entry)
    {
        entry = default;
        return !relativePath.Split('/').Any(part => part.StartsWith('.'))
            && this._archive.TryGetEntry(relativePath.ToLowerInvariant(), out entry);
    }
}
