using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using HNMO.Packaging;
using Microsoft.Win32.SafeHandles;
using ZstdSharp;

internal sealed class DataPackArchive : IDisposable
{
    public const int HeaderSize = HpkCodec.HeaderSize;
    public const uint FormatVersion = HpkCodec.FormatVersion2;

    private static readonly HashSet<string> ManifestFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Audio", "Buffs", "Effects", "Grading", "Items", "Maps", "Models", "Monsters", "Render",
    };

    internal const long DefaultMaxDecompressedCacheBytes = 64L * 1024 * 1024;
    internal const long DefaultMaxDecompressedEntryBytes = 4L * 1024 * 1024;

    private readonly List<SafeFileHandle> _handles;
    private readonly Dictionary<string, PackEntry> _entries;
    private readonly Dictionary<HpkSha256, LocalBlobLocation> _localBlobs;
    private readonly HpkDecompressorPool _decompressorPool = new();
    private readonly object _decompressedCacheLock = new();
    private readonly Dictionary<HpkSha256, LinkedListNode<CachedDecompressedEntry>> _decompressedCacheMap = new();
    private readonly LinkedList<CachedDecompressedEntry> _decompressedCacheLru = new();
    private readonly long _maxDecompressedCacheBytes;
    private readonly long _maxDecompressedEntryBytes;
    private long _decompressedCacheBytes;
    private long _decompressedCacheHits;
    private long _decompressedCacheMisses;

    private DataPackArchive(
        List<SafeFileHandle> handles,
        Dictionary<string, PackEntry> entries,
        Dictionary<HpkSha256, LocalBlobLocation> localBlobs,
        long maxDecompressedCacheBytes,
        long maxDecompressedEntryBytes)
    {
        this._handles = handles;
        this._entries = entries;
        this._localBlobs = localBlobs;
        this._maxDecompressedCacheBytes = Math.Max(0, maxDecompressedCacheBytes);
        this._maxDecompressedEntryBytes = Math.Max(0, maxDecompressedEntryBytes);
    }

    private sealed record CachedDecompressedEntry(HpkSha256 Hash, byte[] Payload);

    internal readonly record struct LocalBlobLocation(
        SafeFileHandle Handle,
        long Offset,
        long CompressedLength,
        long UncompressedLength,
        HpkCompression Compression);

    public int PackCount => this._handles.Count;

    public int EntryCount => this._entries.Count;

    internal int LocalBlobCount => this._localBlobs.Count;

    internal long DecompressedCacheHits
    {
        get
        {
            lock (this._decompressedCacheLock)
            {
                return this._decompressedCacheHits;
            }
        }
    }

    internal long DecompressedCacheMisses
    {
        get
        {
            lock (this._decompressedCacheLock)
            {
                return this._decompressedCacheMisses;
            }
        }
    }

    internal long DecompressedCacheBytes
    {
        get
        {
            lock (this._decompressedCacheLock)
            {
                return this._decompressedCacheBytes;
            }
        }
    }

    internal int DecompressedCacheEntryCount
    {
        get
        {
            lock (this._decompressedCacheLock)
            {
                return this._decompressedCacheMap.Count;
            }
        }
    }

    public IEnumerable<string> EntryPaths => this._entries.Keys;

    public bool TryGetEntry(string lowerRelativePath, out PackEntry entry) =>
        this._entries.TryGetValue(lowerRelativePath, out entry);

    /// <summary>
    /// Reads and verifies an entry's decompressed payload, reusing a bounded LRU cache for Zstd entries
    /// so repeated non-zstd and byte-range HTTP requests do not re-decompress and re-allocate on every hit.
    /// </summary>
    public ReadOnlyMemory<byte> ReadCachedDecompressedPayload(in PackEntry entry)
    {
        if (entry.Compression != HpkCompression.Zstd
            || !entry.HasContentHash
            || entry.Length <= 0
            || entry.Length > this._maxDecompressedEntryBytes
            || this._maxDecompressedCacheBytes <= 0)
        {
            return this.ReadEntryBytes(entry, verifyContentHash: true);
        }

        lock (this._decompressedCacheLock)
        {
            if (this._decompressedCacheMap.TryGetValue(entry.ContentHash, out var existing))
            {
                this._decompressedCacheLru.Remove(existing);
                this._decompressedCacheLru.AddFirst(existing);
                this._decompressedCacheHits++;
                return existing.Value.Payload;
            }

            this._decompressedCacheMisses++;
        }

        var payload = this.ReadEntryBytes(entry, verifyContentHash: true);
        if (payload.Length > this._maxDecompressedCacheBytes || payload.Length > this._maxDecompressedEntryBytes)
        {
            return payload;
        }

        lock (this._decompressedCacheLock)
        {
            if (this._decompressedCacheMap.TryGetValue(entry.ContentHash, out var raceWinner))
            {
                this._decompressedCacheLru.Remove(raceWinner);
                this._decompressedCacheLru.AddFirst(raceWinner);
                return raceWinner.Value.Payload;
            }

            while (this._decompressedCacheBytes + payload.Length > this._maxDecompressedCacheBytes
                   && this._decompressedCacheLru.Last is { } oldest)
            {
                this._decompressedCacheLru.RemoveLast();
                this._decompressedCacheMap.Remove(oldest.Value.Hash);
                this._decompressedCacheBytes -= oldest.Value.Payload.Length;
            }

            var node = this._decompressedCacheLru.AddFirst(new CachedDecompressedEntry(entry.ContentHash, payload));
            this._decompressedCacheMap[entry.ContentHash] = node;
            this._decompressedCacheBytes += payload.Length;
        }

        return payload;
    }

    public byte[] ReadEntryBytes(in PackEntry entry, bool verifyContentHash = true)
    {
        Decompressor? decompressor = null;
        try
        {
            if (entry.Compression == HpkCompression.Zstd)
            {
                decompressor = this._decompressorPool.Rent();
            }

            return HpkCodec.ReadLocalBlobPayload(
                entry.Handle,
                entry.Offset,
                entry.EffectiveCompressedLength,
                entry.Length,
                entry.Compression,
                entry.HasContentHash ? entry.ContentHash : null,
                verifyContentHash,
                decompressor);
        }
        finally
        {
            if (decompressor is not null)
            {
                this._decompressorPool.Return(decompressor);
            }
        }
    }

    public void ReadRawSlice(in PackEntry entry, byte[] buffer, long sliceOffset, int count)
    {
        if (count == 0)
        {
            return;
        }

        HpkCodec.ReadExact(entry.Handle, buffer.AsSpan(0, count), entry.Offset + sliceOffset);
    }

    public void Dispose()
    {
        lock (this._decompressedCacheLock)
        {
            this._decompressedCacheMap.Clear();
            this._decompressedCacheLru.Clear();
            this._decompressedCacheBytes = 0;
        }

        this._decompressorPool.Dispose();
        foreach (var handle in this._handles)
        {
            handle.Dispose();
        }
    }

    public static DataPackArchive? TryLoad(
        string packsDirectory,
        DataPackArchive? fallbackCas = null,
        long maxDecompressedCacheBytes = DefaultMaxDecompressedCacheBytes,
        long maxDecompressedEntryBytes = DefaultMaxDecompressedEntryBytes,
        bool skipUnreadablePacks = false,
        ILogger? logger = null)
    {
        if (!Directory.Exists(packsDirectory))
        {
            return null;
        }

        var packFiles = Directory.GetFiles(packsDirectory, "*.hpk", SearchOption.TopDirectoryOnly);
        if (packFiles.Length == 0)
        {
            return null;
        }

        return LoadFiles(packFiles, packsDirectory, fallbackCas, maxDecompressedCacheBytes, maxDecompressedEntryBytes, skipUnreadablePacks, logger);
    }

    /// <summary>Loads one single pack file, whatever its name and wherever it is (for example <c>web.pak</c>).</summary>
    /// <param name="packFile">The pack file.</param>
    /// <returns>The archive, or <see langword="null"/> when it can't be read.</returns>
    public static DataPackArchive? TryLoadFile(string packFile) =>
        LoadFiles([packFile], Path.GetDirectoryName(Path.GetFullPath(packFile))!, null, DefaultMaxDecompressedCacheBytes, DefaultMaxDecompressedEntryBytes, skipUnreadablePacks: false, logger: null);

    private static DataPackArchive? LoadFiles(
        string[] packFiles,
        string packsDirectory,
        DataPackArchive? fallbackCas,
        long maxDecompressedCacheBytes,
        long maxDecompressedEntryBytes,
        bool skipUnreadablePacks,
        ILogger? logger)
    {
        Array.Sort(packFiles, StringComparer.OrdinalIgnoreCase);
        var handles = new List<SafeFileHandle>(packFiles.Length);
        var entries = new Dictionary<string, PackEntry>(StringComparer.Ordinal);
        var localBlobs = new Dictionary<HpkSha256, LocalBlobLocation>();
        var parsedPacks = new List<(HpkParsedPack Parsed, SafeFileHandle Handle)>(packFiles.Length);

        try
        {
            foreach (var packFile in packFiles)
            {
                SafeFileHandle? handle = null;
                try
                {
                    var parsed = HpkCodec.ReadPack(packFile, verifyBodyHash: false);
                    handle = File.OpenHandle(packFile, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                    handles.Add(handle);
                    parsedPacks.Add((parsed, handle));

                    if (parsed.Format == HpkFormat.Hpk2)
                    {
                        foreach (var blob in parsed.Blobs)
                        {
                            if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                            {
                                localBlobs.TryAdd(
                                    blob.ContentHash,
                                    new LocalBlobLocation(
                                        handle,
                                        blob.Offset,
                                        blob.CompressedLength,
                                        blob.UncompressedLength,
                                        blob.Compression));
                            }
                        }
                    }
                }
                catch (Exception ex) when (skipUnreadablePacks && ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    if (handle is not null)
                    {
                        handles.Remove(handle);
                        handle.Dispose();
                    }

                    var skipMessage =
                        $"Skipping unreadable or corrupt Season 9 data pack '{packFile}': {ex.Message}. / Bỏ qua gói dữ liệu Season 9 bị lỗi hoặc không đọc được '{packFile}': {ex.Message}.";
                    logger?.LogWarning(ex, "{Message}", skipMessage);
                }
            }

            if (parsedPacks.Count == 0)
            {
                return null;
            }

            Dictionary<HpkSha256, LocalBlobLocation>? siblingBlobs = null;
            var siblingLoaded = false;

            foreach (var (parsed, handle) in parsedPacks)
            {
                var packEntries = new List<(string LowerPath, PackEntry Entry)>(parsed.Entries.Count);
                var skipPack = false;

                foreach (var entry in parsed.Entries)
                {
                    var resolvedHandle = handle;
                    var offset = entry.Offset;
                    var compressedLength = entry.CompressedLength;
                    var uncompressedLength = entry.UncompressedLength;
                    var compression = entry.Compression;

                    if (parsed.Format == HpkFormat.Hpk2 && entry.Flags.HasFlag(HpkBlobFlags.External))
                    {
                        if (!TryResolveExternalBlob(
                            entry.ContentHash,
                            localBlobs,
                            fallbackCas,
                            packsDirectory,
                            handles,
                            ref siblingBlobs,
                            ref siblingLoaded,
                            out var loc))
                        {
                            var missingMessage =
                                $"Missing external CAS blob {entry.ContentHash.ToHexString()} referenced by '{entry.OriginalPath}' in '{parsed.FilePath}'.";
                            if (!skipUnreadablePacks)
                            {
                                throw new InvalidDataException(missingMessage);
                            }

                            var skipMessage =
                                $"Skipping unreadable or corrupt Season 9 data pack '{parsed.FilePath}': {missingMessage}. / Bỏ qua gói dữ liệu Season 9 bị lỗi hoặc không đọc được '{parsed.FilePath}': {missingMessage}.";
                            logger?.LogWarning("{Message}", skipMessage);
                            skipPack = true;
                            break;
                        }

                        resolvedHandle = loc.Handle;
                        offset = loc.Offset;
                        compressedLength = loc.CompressedLength;
                        uncompressedLength = loc.UncompressedLength;
                        compression = loc.Compression;
                    }

                    var compressedETag = parsed.Format == HpkFormat.Hpk2 && compression == HpkCompression.Zstd
                        ? $"\"sha256-{entry.ContentHash.ToHexPrefix(16)}-z\""
                        : entry.ETag;

                    packEntries.Add((
                        entry.LowerPath,
                        new PackEntry(
                            resolvedHandle,
                            offset,
                            uncompressedLength,
                            entry.OriginalPath,
                            entry.ETag,
                            entry.ContentType,
                            compressedLength,
                            compression,
                            entry.ContentHash,
                            parsed.Format == HpkFormat.Hpk2,
                            compressedETag)));
                }

                if (skipPack)
                {
                    continue;
                }

                foreach (var (lowerPath, packEntry) in packEntries)
                {
                    entries[lowerPath] = packEntry;
                }
            }

            if (entries.Count == 0 && skipUnreadablePacks)
            {
                foreach (var handle in handles)
                {
                    handle.Dispose();
                }

                return null;
            }

            return new DataPackArchive(
                handles,
                entries,
                localBlobs,
                maxDecompressedCacheBytes,
                maxDecompressedEntryBytes);
        }
        catch
        {
            foreach (var handle in handles)
            {
                handle.Dispose();
            }

            throw;
        }
    }

    public static void BuildPacks(string dataRoot, string outputPacksDirectory, string? allowlistPath) =>
        BuildPacks(dataRoot, outputPacksDirectory, allowlistPath, options: null);

    public static void BuildPacks(
        string dataRoot,
        string outputPacksDirectory,
        string? allowlistPath,
        HpkPackOptions? options)
    {
        var resolvedOptions = options ?? new HpkPackOptions();
        if (resolvedOptions.FormatVersion is not (HpkCodec.FormatVersion1 or HpkCodec.FormatVersion2))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"Unsupported pack format version {resolvedOptions.FormatVersion}. Supported versions are 1 and 2.");
        }

        var fullDataRoot = Path.GetFullPath(dataRoot);
        HashSet<string>? allowlist = null;
        if (!string.IsNullOrWhiteSpace(allowlistPath))
        {
            allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawLine in File.ReadAllLines(allowlistPath))
            {
                var line = rawLine.Trim().Replace('\\', '/').TrimStart('/');
                if (line.Length > 0 && !line.StartsWith('#'))
                {
                    allowlist.Add(line);
                }
            }
        }

        if (Directory.Exists(outputPacksDirectory))
        {
            Directory.Delete(outputPacksDirectory, recursive: true);
        }

        Directory.CreateDirectory(outputPacksDirectory);

        var candidates = new List<(string FullPath, string RelPath)>();
        var allLowerPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(fullDataRoot, "*", SearchOption.AllDirectories))
        {
            var relPath = Path.GetRelativePath(fullDataRoot, file).Replace('\\', '/');
            if (relPath.StartsWith("packs/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (HpkCodec.IsExcludedEditorFile(relPath))
            {
                continue;
            }

            if (allowlist is not null && !allowlist.Contains(relPath))
            {
                continue;
            }

            candidates.Add((file, relPath));
            allLowerPaths.Add(relPath.ToLowerInvariant());
        }

        var groups = new Dictionary<string, List<(string FullPath, string RelPath)>>(StringComparer.OrdinalIgnoreCase);
        long sourceBytes = 0;
        int sourceFiles = 0;
        int strippedKtx2Pairs = 0;

        foreach (var candidate in candidates)
        {
            if (resolvedOptions.StripKtx2Sources &&
                HpkCodec.ShouldStripKtx2Source(candidate.RelPath, p => allLowerPaths.Contains(p)))
            {
                strippedKtx2Pairs++;
                continue;
            }

            sourceFiles++;
            sourceBytes += new FileInfo(candidate.FullPath).Length;
            var groupName = GetPackGroupName(candidate.RelPath);
            if (!groups.TryGetValue(groupName, out var list))
            {
                list = [];
                groups[groupName] = list;
            }

            list.Add(candidate);
        }

        if (resolvedOptions.FormatVersion == HpkCodec.FormatVersion1)
        {
            BuildHpk1Packs(groups, outputPacksDirectory, sourceFiles, sourceBytes);
            return;
        }

        BuildHpk2Packs(
            groups,
            outputPacksDirectory,
            resolvedOptions,
            sourceFiles,
            sourceBytes,
            strippedKtx2Pairs);
    }

    public static void BuildItemIconsZip(string itemsDirectory, string outputZipPath)
    {
        if (!Directory.Exists(itemsDirectory))
        {
            return;
        }

        var files = Directory.GetFiles(itemsDirectory, "*.png", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        if (File.Exists(outputZipPath))
        {
            File.Delete(outputZipPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputZipPath))!);
        long sourceBytes = 0;
        using (var zip = ZipFile.Open(outputZipPath, ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                sourceBytes += new FileInfo(file).Length;
                zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.NoCompression);
            }
        }

        var zipBytes = new FileInfo(outputZipPath).Length;
        Console.WriteLine($"Packed {files.Length} item icons ({sourceBytes / (1024.0 * 1024.0):F2} MB) into {outputZipPath} ({zipBytes / (1024.0 * 1024.0):F2} MB)");
    }

    private static bool TryResolveExternalBlob(
        HpkSha256 hash,
        Dictionary<HpkSha256, LocalBlobLocation> localBlobs,
        DataPackArchive? fallbackCas,
        string packsDirectory,
        List<SafeFileHandle> handles,
        ref Dictionary<HpkSha256, LocalBlobLocation>? siblingBlobs,
        ref bool siblingLoaded,
        out LocalBlobLocation location)
    {
        if (localBlobs.TryGetValue(hash, out location))
        {
            return true;
        }

        if (fallbackCas is not null && fallbackCas._localBlobs.TryGetValue(hash, out location))
        {
            return true;
        }

        if (fallbackCas is null && !siblingLoaded)
        {
            siblingLoaded = true;
            siblingBlobs = LoadSiblingDataPackBlobs(packsDirectory, handles);
        }

        if (siblingBlobs is not null && siblingBlobs.TryGetValue(hash, out location))
        {
            return true;
        }

        location = default;
        return false;
    }

    private static Dictionary<HpkSha256, LocalBlobLocation>? LoadSiblingDataPackBlobs(
        string packsDirectory,
        List<SafeFileHandle> handles)
    {
        var fullPacksDir = Path.GetFullPath(packsDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parentDir = Path.GetDirectoryName(fullPacksDir);
        if (parentDir is null)
        {
            return null;
        }

        string siblingPacksDir;
        if (string.Equals(Path.GetFileName(parentDir), "packs", StringComparison.OrdinalIgnoreCase))
        {
            // Single-host layout: Data/packs/s9 -> parent Data/packs.
            siblingPacksDir = Path.GetFullPath(parentDir);
        }
        else
        {
            // Legacy standalone layout: Data_S9/packs -> ../Data/packs.
            var rootFolder = Path.GetDirectoryName(parentDir);
            if (rootFolder is null)
            {
                return null;
            }

            siblingPacksDir = Path.GetFullPath(Path.Combine(rootFolder, "Data", "packs"));
        }

        if (string.Equals(siblingPacksDir, fullPacksDir, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(siblingPacksDir))
        {
            return null;
        }

        var siblingFiles = Directory.GetFiles(siblingPacksDir, "*.hpk", SearchOption.TopDirectoryOnly);
        if (siblingFiles.Length == 0)
        {
            return null;
        }

        Array.Sort(siblingFiles, StringComparer.OrdinalIgnoreCase);
        var blobs = new Dictionary<HpkSha256, LocalBlobLocation>();
        foreach (var file in siblingFiles)
        {
            var parsed = HpkCodec.ReadPack(file, verifyBodyHash: false);
            if (parsed.Format != HpkFormat.Hpk2)
            {
                continue;
            }

            var hasLocalBlobs = false;
            foreach (var blob in parsed.Blobs)
            {
                if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                {
                    hasLocalBlobs = true;
                    break;
                }
            }

            if (!hasLocalBlobs)
            {
                continue;
            }

            var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            handles.Add(handle);
            foreach (var blob in parsed.Blobs)
            {
                if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                {
                    blobs.TryAdd(
                        blob.ContentHash,
                        new LocalBlobLocation(
                            handle,
                            blob.Offset,
                            blob.CompressedLength,
                            blob.UncompressedLength,
                            blob.Compression));
                }
            }
        }

        return blobs;
    }

    private static void BuildHpk1Packs(
        Dictionary<string, List<(string FullPath, string RelPath)>> groups,
        string outputPacksDirectory,
        int sourceFiles,
        long sourceBytes)
    {
        long packedBytes = 0;
        foreach (var (groupName, files) in groups.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            files.Sort((a, b) => string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase));
            var entries = new List<Hpk1WriteEntrySpec>(files.Count);
            foreach (var (fullPath, relPath) in files)
            {
                var raw = File.ReadAllBytes(fullPath);
                var (offset, contentType) = GameFiles.Unwrap(fullPath, raw);
                var payload = offset == 0 ? raw : raw[offset..];
                var code = HpkCodec.EncodeContentType(contentType);
                entries.Add(new Hpk1WriteEntrySpec(relPath.ToLowerInvariant(), relPath, code, payload));
            }

            var outPath = Path.Combine(outputPacksDirectory, $"{groupName}.hpk");
            HpkCodec.WriteHpk1(outPath, entries);
            packedBytes += new FileInfo(outPath).Length;
        }

        Console.WriteLine(
            $"Packed {sourceFiles} files ({sourceBytes / (1024.0 * 1024.0):F2} MB) into {groups.Count} HPK1 packs ({packedBytes / (1024.0 * 1024.0):F2} MB) at {outputPacksDirectory}");
    }

    private static void BuildHpk2Packs(
        Dictionary<string, List<(string FullPath, string RelPath)>> groups,
        string outputPacksDirectory,
        HpkPackOptions options,
        int sourceFiles,
        long sourceBytes,
        int strippedKtx2Pairs)
    {
        var baseHashes = LoadBasePackHashes(options.BasePacksDirectory);
        var orderedGroups = groups.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

        var groupEntries = new Dictionary<string, List<ScannedEntry>>(orderedGroups.Count, StringComparer.Ordinal);
        var uniqueLocalBlobs = new Dictionary<HpkSha256, ScannedBlobSource>();

        // Pass 1: unwrap and hash entries without retaining uncompressed file payloads in RAM.
        foreach (var (groupName, files) in orderedGroups)
        {
            files.Sort((a, b) => string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase));
            var scannedList = new List<ScannedEntry>(files.Count);

            foreach (var (fullPath, relPath) in files)
            {
                var raw = File.ReadAllBytes(fullPath);
                var (unwrapOffset, contentType) = GameFiles.Unwrap(fullPath, raw);
                var payload = raw.AsSpan(unwrapOffset);
                var hash = HpkSha256.Compute(payload);
                var code = HpkCodec.EncodeContentType(contentType);

                scannedList.Add(new ScannedEntry(
                    fullPath,
                    relPath.ToLowerInvariant(),
                    relPath,
                    unwrapOffset,
                    payload.Length,
                    code,
                    contentType,
                    hash));

                if (!baseHashes.Contains(hash))
                {
                    if (!uniqueLocalBlobs.TryGetValue(hash, out var blobSource))
                    {
                        blobSource = new ScannedBlobSource(
                            hash,
                            fullPath,
                            relPath,
                            unwrapOffset,
                            payload.Length,
                            contentType);
                        uniqueLocalBlobs[hash] = blobSource;
                    }

                    blobSource.Groups.Add(groupName);
                }
            }

            groupEntries[groupName] = scannedList;
        }

        // Blobs used by >=2 pack groups within this root live in cas.hpk; groups reference them as External.
        var casHashes = new HashSet<HpkSha256>();
        if (options.DeduplicateCrossPack)
        {
            foreach (var (hash, blobSource) in uniqueLocalBlobs)
            {
                if (blobSource.Groups.Count >= 2)
                {
                    casHashes.Add(hash);
                }
            }
        }

        long packedBytes = 0;
        var writtenPacks = 0;
        var zstdBlobCount = 0;
        var rawBlobCount = 0;
        var externalRefCount = 0;

        if (casHashes.Count > 0)
        {
            var sortedCas = casHashes
                .Select(h => uniqueLocalBlobs[h])
                .OrderBy(b => b.Hash.ToHexString(), StringComparer.Ordinal)
                .ToArray();

            var casWriteBlobs = CompressBlobsParallel(sortedCas, options.ZstdLevel, ref zstdBlobCount, ref rawBlobCount);
            var casPath = Path.Combine(outputPacksDirectory, "cas.hpk");
            HpkCodec.WriteHpk2(casPath, casWriteBlobs, Array.Empty<HpkWriteEntrySpec>());
            packedBytes += new FileInfo(casPath).Length;
            writtenPacks++;
        }

        // Pass 2: emit each group pack with local single-group blobs + External refs to cas.hpk / basePacks.
        foreach (var (groupName, _) in orderedGroups)
        {
            var entries = groupEntries[groupName];
            var packBlobIndexByHash = new Dictionary<HpkSha256, int>();
            var orderedLocalSources = new List<ScannedBlobSource>();
            var rawWriteBlobs = new List<HpkWriteBlobSpec>();
            var blobSlots = new List<(HpkSha256 Hash, long UncompressedLength, bool IsExternal, int LocalCompressSlot)>();

            foreach (var entry in entries)
            {
                if (packBlobIndexByHash.ContainsKey(entry.ContentHash))
                {
                    continue;
                }

                var isExternal = baseHashes.Contains(entry.ContentHash) || casHashes.Contains(entry.ContentHash);
                var slotIndex = blobSlots.Count;
                packBlobIndexByHash[entry.ContentHash] = slotIndex;

                if (isExternal)
                {
                    externalRefCount++;
                    blobSlots.Add((entry.ContentHash, entry.UncompressedLength, IsExternal: true, LocalCompressSlot: -1));
                }
                else
                {
                    var localSlot = orderedLocalSources.Count;
                    orderedLocalSources.Add(uniqueLocalBlobs[entry.ContentHash]);
                    blobSlots.Add((entry.ContentHash, entry.UncompressedLength, IsExternal: false, LocalCompressSlot: localSlot));
                }
            }

            var compressedLocals = orderedLocalSources.Count > 0
                ? CompressBlobsParallel(orderedLocalSources.ToArray(), options.ZstdLevel, ref zstdBlobCount, ref rawBlobCount)
                : Array.Empty<HpkWriteBlobSpec>();

            foreach (var slot in blobSlots)
            {
                if (slot.IsExternal)
                {
                    rawWriteBlobs.Add(new HpkWriteBlobSpec(
                        slot.Hash,
                        Array.Empty<byte>(),
                        slot.UncompressedLength,
                        HpkCompression.None,
                        HpkBlobFlags.External));
                }
                else
                {
                    rawWriteBlobs.Add(compressedLocals[slot.LocalCompressSlot]);
                }
            }

            var writeEntries = new List<HpkWriteEntrySpec>(entries.Count);
            foreach (var entry in entries)
            {
                writeEntries.Add(new HpkWriteEntrySpec(
                    entry.LowerPath,
                    entry.OriginalPath,
                    packBlobIndexByHash[entry.ContentHash],
                    entry.ContentTypeCode));
            }

            var outPath = Path.Combine(outputPacksDirectory, $"{groupName}.hpk");
            HpkCodec.WriteHpk2(outPath, rawWriteBlobs, writeEntries);
            packedBytes += new FileInfo(outPath).Length;
            writtenPacks++;
        }

        var ratio = sourceBytes > 0 ? (packedBytes * 100.0) / sourceBytes : 100.0;
        var extra = strippedKtx2Pairs > 0 ? $", strippedKtx2Sources={strippedKtx2Pairs}" : string.Empty;
        Console.WriteLine(
            $"Packed {sourceFiles} files ({sourceBytes / (1024.0 * 1024.0):F2} MB) into {writtenPacks} HPK2 packs ({packedBytes / (1024.0 * 1024.0):F2} MB, {ratio:F1}% of source, zstd={zstdBlobCount}, raw={rawBlobCount}, cas/ext={externalRefCount}{extra}) at {outputPacksDirectory}");
    }

    private static HpkWriteBlobSpec[] CompressBlobsParallel(
        ScannedBlobSource[] sources,
        int zstdLevel,
        ref int zstdBlobCount,
        ref int rawBlobCount)
    {
        var results = new HpkWriteBlobSpec[sources.Length];
        var compressorPool = new ConcurrentBag<Compressor>();
        var localZstd = 0;
        var localRaw = 0;

        try
        {
            Parallel.For(0, sources.Length, i =>
            {
                var source = sources[i];
                if (!compressorPool.TryTake(out var compressor))
                {
                    compressor = HpkCodec.CreateCompressor(zstdLevel);
                }

                try
                {
                    var raw = File.ReadAllBytes(source.FullPath);
                    var payload = source.UnwrapOffset == 0 ? raw : raw[source.UnwrapOffset..];
                    var (stored, compression) = HpkCodec.CompressPayload(
                        payload,
                        source.RelativePath,
                        source.ContentType,
                        zstdLevel,
                        compressor);

                    if (compression == HpkCompression.Zstd)
                    {
                        Interlocked.Increment(ref localZstd);
                    }
                    else
                    {
                        Interlocked.Increment(ref localRaw);
                    }

                    results[i] = new HpkWriteBlobSpec(
                        source.Hash,
                        stored,
                        payload.LongLength,
                        compression,
                        HpkBlobFlags.None);
                }
                finally
                {
                    compressorPool.Add(compressor);
                }
            });
        }
        finally
        {
            while (compressorPool.TryTake(out var comp))
            {
                comp.Dispose();
            }
        }

        zstdBlobCount += localZstd;
        rawBlobCount += localRaw;
        return results;
    }

    private static HashSet<HpkSha256> LoadBasePackHashes(string? basePacksDirectory)
    {
        var hashes = new HashSet<HpkSha256>();
        if (string.IsNullOrWhiteSpace(basePacksDirectory) || !Directory.Exists(basePacksDirectory))
        {
            return hashes;
        }

        var baseFiles = Directory.GetFiles(basePacksDirectory, "*.hpk", SearchOption.TopDirectoryOnly);
        Array.Sort(baseFiles, StringComparer.OrdinalIgnoreCase);

        foreach (var file in baseFiles)
        {
            var parsed = HpkCodec.ReadPack(file, verifyBodyHash: false);
            if (parsed.Format == HpkFormat.Hpk2)
            {
                foreach (var blob in parsed.Blobs)
                {
                    if (!blob.Flags.HasFlag(HpkBlobFlags.External))
                    {
                        hashes.Add(blob.ContentHash);
                    }
                }
            }
            else if (parsed.Format == HpkFormat.Hpk1)
            {
                using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
                foreach (var entry in parsed.Entries)
                {
                    var payload = HpkCodec.ReadLocalBlobPayload(
                        handle,
                        entry.Offset,
                        entry.CompressedLength,
                        entry.UncompressedLength,
                        HpkCompression.None,
                        expectedHash: null,
                        verifyContentHash: false);
                    hashes.Add(HpkSha256.Compute(payload));
                }
            }
        }

        return hashes;
    }

    private static string GetPackGroupName(string relPath)
    {
        var slash = relPath.IndexOf('/');
        if (slash < 0)
        {
            return "root";
        }

        var top = relPath[..slash];
        if (ManifestFolders.Contains(top))
        {
            return "manifests";
        }

        if (top.StartsWith("World", StringComparison.OrdinalIgnoreCase) && int.TryParse(top[5..], out var worldNum))
        {
            return $"world{worldNum}";
        }

        if (top.StartsWith("Object", StringComparison.OrdinalIgnoreCase) && int.TryParse(top[6..], out var objNum))
        {
            return $"world{objNum}";
        }

        return top.ToLowerInvariant();
    }

    private sealed record ScannedEntry(
        string FullPath,
        string LowerPath,
        string OriginalPath,
        int UnwrapOffset,
        long UncompressedLength,
        byte ContentTypeCode,
        string ContentType,
        HpkSha256 ContentHash);

    private sealed class ScannedBlobSource(
        HpkSha256 hash,
        string fullPath,
        string relativePath,
        int unwrapOffset,
        long uncompressedLength,
        string contentType)
    {
        public HpkSha256 Hash { get; } = hash;

        public string FullPath { get; } = fullPath;

        public string RelativePath { get; } = relativePath;

        public int UnwrapOffset { get; } = unwrapOffset;

        public long UncompressedLength { get; } = uncompressedLength;

        public string ContentType { get; } = contentType;

        public HashSet<string> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

internal readonly record struct PackEntry(
    SafeFileHandle Handle,
    long Offset,
    long Length,
    string OriginalPath,
    string ETag,
    string ContentType,
    long CompressedLength = 0,
    HpkCompression Compression = HpkCompression.None,
    HpkSha256 ContentHash = default,
    bool HasContentHash = false,
    string? CompressedETag = null)
{
    public string EffectiveCompressedETag => this.CompressedETag ?? this.ETag;

    public long EffectiveCompressedLength => this.Compression == HpkCompression.None ? this.Length : this.CompressedLength;
}
