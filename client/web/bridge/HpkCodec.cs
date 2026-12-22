// <copyright file="HpkCodec.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Packaging;

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using ZstdSharp;
using ZstdSharp.Unsafe;

/// <summary>
/// Supported HPK archive container formats.
/// </summary>
internal enum HpkFormat : uint
{
    /// <summary>Unknown or unsupported archive format.</summary>
    Unknown = 0,

    /// <summary>Legacy HPK version 1 (uncompressed, per-pack file table).</summary>
    Hpk1 = 1,

    /// <summary>HPK version 2 (content-addressed blob table, optional Zstd compression, external CAS references).</summary>
    Hpk2 = 2,
}

/// <summary>
/// Compression algorithm applied to an HPK blob payload.
/// </summary>
internal enum HpkCompression : byte
{
    /// <summary>Payload is stored uncompressed.</summary>
    None = 0,

    /// <summary>Payload is compressed with Zstandard.</summary>
    Zstd = 1,
}

/// <summary>
/// Flags attached to an HPK2 blob descriptor.
/// </summary>
[Flags]
internal enum HpkBlobFlags : byte
{
    /// <summary>Blob bytes are stored locally inside this archive file.</summary>
    None = 0,

    /// <summary>Blob bytes live in an external pack (for example cas.hpk or base Data/packs).</summary>
    External = 1,
}

/// <summary>
/// Immutable 32-byte SHA-256 value usable as a hash-map key without heap allocations.
/// </summary>
internal readonly record struct HpkSha256 : IEquatable<HpkSha256>
{
    private readonly ulong _p0;
    private readonly ulong _p1;
    private readonly ulong _p2;
    private readonly ulong _p3;

    private HpkSha256(ulong p0, ulong p1, ulong p2, ulong p3)
    {
        this._p0 = p0;
        this._p1 = p1;
        this._p2 = p2;
        this._p3 = p3;
    }

    /// <summary>
    /// Computes the SHA-256 digest of <paramref name="data"/>.
    /// </summary>
    /// <param name="data">The input bytes to hash.</param>
    /// <returns>The computed <see cref="HpkSha256"/> digest.</returns>
    public static HpkSha256 Compute(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return FromBytes(hash);
    }

    /// <summary>
    /// Constructs an <see cref="HpkSha256"/> from an exact 32-byte span.
    /// </summary>
    /// <param name="bytes">A 32-byte SHA-256 digest.</param>
    /// <returns>The parsed <see cref="HpkSha256"/> value.</returns>
    public static HpkSha256 FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 32)
        {
            throw new ArgumentException("SHA-256 digest must be exactly 32 bytes.", nameof(bytes));
        }

        return new HpkSha256(
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[..8]),
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..16]),
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[16..24]),
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..32]));
    }

    /// <summary>
    /// Writes the 32 digest bytes into <paramref name="destination"/>.
    /// </summary>
    /// <param name="destination">Destination span of at least 32 bytes.</param>
    public void CopyTo(Span<byte> destination)
    {
        if (destination.Length < 32)
        {
            throw new ArgumentException("Destination span must be at least 32 bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt64LittleEndian(destination[..8], this._p0);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..16], this._p1);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..24], this._p2);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[24..32], this._p3);
    }

    /// <summary>
    /// Returns a newly allocated 32-byte array containing the digest.
    /// </summary>
    /// <returns>A 32-byte array.</returns>
    public byte[] ToArray()
    {
        var buffer = new byte[32];
        this.CopyTo(buffer);
        return buffer;
    }

    /// <summary>
    /// Formats the first <paramref name="byteCount"/> bytes as lowercase hexadecimal.
    /// </summary>
    /// <param name="byteCount">Number of leading bytes to format (1 to 32).</param>
    /// <returns>Lowercase hex prefix string.</returns>
    public string ToHexPrefix(int byteCount)
    {
        if (byteCount <= 0 || byteCount > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(byteCount), "Byte count must be between 1 and 32.");
        }

        Span<byte> all = stackalloc byte[32];
        this.CopyTo(all);
        return Convert.ToHexString(all[..byteCount]).ToLowerInvariant();
    }

    /// <summary>
    /// Returns the full 64-character lowercase hexadecimal representation.
    /// </summary>
    /// <returns>Lowercase hex digest string.</returns>
    public string ToHexString() => this.ToHexPrefix(32);
}

/// <summary>
/// Options controlling HPK packing behavior.
/// </summary>
internal sealed class HpkPackOptions
{
    /// <summary>Gets the target archive format version (1 or 2).</summary>
    public uint FormatVersion { get; init; } = HpkCodec.FormatVersion2;

    /// <summary>Gets the Zstandard compression level used for HPK2 compressible blobs.</summary>
    public int ZstdLevel { get; init; } = HpkCodec.DefaultZstdLevel;

    /// <summary>Gets an optional base packs directory (for example Data/packs when packing Data/packs/s9) for cross-season CAS deduplication.</summary>
    public string? BasePacksDirectory { get; init; }

    /// <summary>Gets a value indicating whether redundant source texture pairs (.ozj/.ozt/.ozp/.jpg/.jpeg/.tga/.png) are omitted when a companion .ktx2 exists.</summary>
    public bool StripKtx2Sources { get; init; }

    /// <summary>Gets a value indicating whether identical blobs across multiple packs in the same root are factored into cas.hpk.</summary>
    public bool DeduplicateCrossPack { get; init; } = true;
}

/// <summary>
/// Parsed HPK2 60-byte blob descriptor record.
/// </summary>
internal readonly record struct HpkBlobSpec(
    HpkSha256 ContentHash,
    long Offset,
    long CompressedLength,
    long UncompressedLength,
    HpkCompression Compression,
    HpkBlobFlags Flags,
    ushort Reserved);

/// <summary>
/// Parsed archive entry metadata for both HPK1 and HPK2 archives.
/// </summary>
internal readonly record struct HpkParsedEntry(
    string LowerPath,
    string OriginalPath,
    int BlobIndex,
    byte ContentTypeCode,
    string ContentType,
    long Offset,
    long CompressedLength,
    long UncompressedLength,
    HpkCompression Compression,
    HpkBlobFlags Flags,
    HpkSha256 ContentHash,
    string ETag,
    string CompressedETag);

/// <summary>
/// Full parsed header, blob table, and entry index for a single .hpk file.
/// </summary>
internal sealed record HpkParsedPack(
    HpkFormat Format,
    string FilePath,
    string FileHashPrefix,
    IReadOnlyList<HpkBlobSpec> Blobs,
    IReadOnlyList<HpkParsedEntry> Entries,
    long PayloadStart,
    long FileLength);

/// <summary>
/// Blob descriptor and payload used when writing an HPK2 archive.
/// </summary>
internal sealed class HpkWriteBlobSpec
{
    /// <summary>Initializes a new instance of the <see cref="HpkWriteBlobSpec"/> class.</summary>
    /// <param name="contentHash">SHA-256 digest of the uncompressed payload.</param>
    /// <param name="storedPayload">Bytes written to the archive (empty when <paramref name="flags"/> has <see cref="HpkBlobFlags.External"/>).</param>
    /// <param name="uncompressedLength">Byte length of the uncompressed payload.</param>
    /// <param name="compression">Compression algorithm used for <paramref name="storedPayload"/>.</param>
    /// <param name="flags">Blob storage flags.</param>
    public HpkWriteBlobSpec(
        HpkSha256 contentHash,
        byte[] storedPayload,
        long uncompressedLength,
        HpkCompression compression,
        HpkBlobFlags flags)
    {
        this.ContentHash = contentHash;
        this.StoredPayload = storedPayload;
        this.UncompressedLength = uncompressedLength;
        this.Compression = compression;
        this.Flags = flags;
    }

    /// <summary>Gets the SHA-256 digest of the uncompressed payload.</summary>
    public HpkSha256 ContentHash { get; }

    /// <summary>Gets the bytes stored locally inside the archive (empty when external).</summary>
    public byte[] StoredPayload { get; }

    /// <summary>Gets the uncompressed payload length in bytes.</summary>
    public long UncompressedLength { get; }

    /// <summary>Gets the blob compression method.</summary>
    public HpkCompression Compression { get; }

    /// <summary>Gets the blob flags.</summary>
    public HpkBlobFlags Flags { get; }
}

/// <summary>
/// Index entry used when writing an HPK2 archive.
/// </summary>
internal readonly record struct HpkWriteEntrySpec(
    string LowerPath,
    string OriginalPath,
    int BlobIndex,
    byte ContentTypeCode);

/// <summary>
/// Raw entry descriptor used when writing a legacy HPK1 archive.
/// </summary>
internal readonly record struct Hpk1WriteEntrySpec(
    string LowerPath,
    string OriginalPath,
    byte ContentTypeCode,
    byte[] RawPayload);

/// <summary>
/// Bounded thread-safe pool of reusable Zstandard decompressors.
/// </summary>
internal sealed class HpkDecompressorPool : IDisposable
{
    private readonly ConcurrentBag<Decompressor> _pool = new();
    private readonly int _maxCached;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="HpkDecompressorPool"/> class.</summary>
    public HpkDecompressorPool()
    {
        this._maxCached = Math.Clamp(Environment.ProcessorCount * 2, 4, 32);
    }

    /// <summary>
    /// Borrows a <see cref="Decompressor"/> instance (caller should return it via <see cref="Return"/>).
    /// </summary>
    /// <returns>A reusable <see cref="Decompressor"/> instance.</returns>
    public Decompressor Rent()
    {
        if (Volatile.Read(ref this._disposed) == 0 && this._pool.TryTake(out var decompressor))
        {
            return decompressor;
        }

        return new Decompressor();
    }

    /// <summary>
    /// Returns a borrowed <see cref="Decompressor"/> to the pool or disposes it if the pool is full/disposed.
    /// </summary>
    /// <param name="decompressor">The instance previously rented from <see cref="Rent"/>.</param>
    public void Return(Decompressor decompressor)
    {
        if (Volatile.Read(ref this._disposed) == 0 && this._pool.Count < this._maxCached)
        {
            this._pool.Add(decompressor);
            return;
        }

        decompressor.Dispose();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        while (this._pool.TryTake(out var decompressor))
        {
            decompressor.Dispose();
        }
    }
}

/// <summary>
/// Shared binary codec, Zstandard compression utilities, and packaging exclusion guards for HPK1 and HPK2 archives.
/// </summary>
internal static partial class HpkCodec
{
    /// <summary>Header length in bytes for both HPK1 and HPK2.</summary>
    public const int HeaderSize = 48;

    /// <summary>HPK2 blob descriptor table record length in bytes.</summary>
    public const int BlobRecordSize = 60;

    /// <summary>Legacy HPK1 format version.</summary>
    public const uint FormatVersion1 = 1;

    /// <summary>Content-addressed Zstd HPK2 format version.</summary>
    public const uint FormatVersion2 = 2;

    /// <summary>Default Zstandard compression level.</summary>
    public const int DefaultZstdLevel = 9;

    /// <summary>Minimum byte length below which Zstd compression is skipped.</summary>
    private const int MinCompressibleBytes = 64;

    private static readonly byte[] MagicBytes1 = "HPK1"u8.ToArray();
    private static readonly byte[] MagicBytes2 = "HPK2"u8.ToArray();

    private static readonly HashSet<string> ExcludedEditorFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        "Thumbs.db",
        "desktop.ini",
        "descript.ion",
    };

    private static readonly HashSet<string> ExcludedEditorExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".psd",
        ".attbak",
        ".bak",
        ".tmp",
        ".xcf",
        ".pdn",
        ".orig",
    };

    private static readonly HashSet<string> PrecompressedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ktx2",
        ".opus",
        ".ogg",
        ".mp3",
        ".m4a",
        ".png",
        ".webp",
        ".zip",
        ".woff2",
        ".flac",
        ".aac",
    };

    private static readonly HashSet<string> PrecompressedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/ktx2",
        "image/png",
        "image/webp",
        "audio/ogg",
        "audio/mpeg",
        "audio/mp4",
        "audio/flac",
        "audio/aac",
        "application/zip",
        "font/woff2",
    };

    private static readonly HashSet<string> Ktx2ProtectedTopFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "interface",
        "local",
        "logo",
        "ingameshopscript",
        "fonts",
    };

    private static readonly HashSet<string> Ktx2SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ozj",
        ".ozt",
        ".ozp",
        ".jpg",
        ".jpeg",
        ".tga",
        ".png",
    };

    /// <summary>
    /// Normalizes a relative asset path to forward slashes without leading slashes.
    /// </summary>
    /// <param name="relativePath">The relative path to normalize.</param>
    /// <returns>Normalized path using forward slashes.</returns>
    public static string NormalizeRelativePath(string relativePath)
    {
        return relativePath.Replace('\\', '/').TrimStart('/');
    }

    /// <summary>
    /// Returns true if <paramref name="relativePath"/> is an editor source or OS junk file that must never be packed.
    /// </summary>
    /// <param name="relativePath">Relative path within the data directory.</param>
    /// <returns><see langword="true"/> when the file must be excluded.</returns>
    public static bool IsExcludedEditorFile(string relativePath)
    {
        var normalized = NormalizeRelativePath(relativePath);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        var fileName = Path.GetFileName(normalized);
        if (ExcludedEditorFileNames.Contains(fileName))
        {
            return true;
        }

        var ext = Path.GetExtension(fileName);
        return ExcludedEditorExtensions.Contains(ext);
    }

    /// <summary>
    /// Returns true when <paramref name="relativePath"/> is a raw/uncompressed texture pair covered by a companion .ktx2 asset
    /// outside protected UI, localization, font, and terrain-tile directories.
    /// </summary>
    /// <param name="relativePath">Relative path within the data directory.</param>
    /// <param name="existsLowerPath">Predicate returning true when a lowercased normalized relative path exists in the asset set.</param>
    /// <returns><see langword="true"/> when stripping the raw source pair is safe.</returns>
    public static bool ShouldStripKtx2Source(string relativePath, Func<string, bool> existsLowerPath)
    {
        var normalized = NormalizeRelativePath(relativePath);
        var ext = Path.GetExtension(normalized);
        if (string.IsNullOrEmpty(ext) || !Ktx2SourceExtensions.Contains(ext))
        {
            return false;
        }

        var slash = normalized.IndexOf('/');
        if (slash > 0 && Ktx2ProtectedTopFolders.Contains(normalized[..slash]))
        {
            return false;
        }

        if (NonKtx2WorldAssetRegex().IsMatch(normalized))
        {
            return false;
        }

        var ktx2Lower = string.Concat(normalized.AsSpan(0, normalized.Length - ext.Length), ".ktx2").ToLowerInvariant();
        return existsLowerPath(ktx2Lower);
    }

    /// <summary>
    /// Encodes a MIME content type string to its compact HPK byte code.
    /// </summary>
    /// <param name="contentType">The MIME content type.</param>
    /// <returns>Compact HPK content type byte.</returns>
    public static byte EncodeContentType(string contentType) => contentType switch
    {
        "image/jpeg" => 1,
        "image/tga" or "image/x-tga" => 2,
        "application/json; charset=utf-8" => 3,
        "image/png" => 4,
        "audio/ogg" => 5,
        "audio/wav" => 6,
        "audio/mpeg" => 7,
        "image/ktx2" => 8,
        "audio/mp4" => 9,
        _ => 0,
    };

    /// <summary>
    /// Decodes a compact HPK content type byte back to its MIME content type string.
    /// </summary>
    /// <param name="code">Encoded content type byte.</param>
    /// <param name="origPath">Original relative file path used as extension fallback when <paramref name="code"/> is 0.</param>
    /// <returns>The resolved MIME content type.</returns>
    public static string DecodeContentType(byte code, string origPath) => code switch
    {
        1 => "image/jpeg",
        2 => "image/x-tga",
        3 => "application/json; charset=utf-8",
        4 => "image/png",
        5 => "audio/ogg",
        6 => "audio/wav",
        7 => "audio/mpeg",
        8 => "image/ktx2",
        9 => "audio/mp4",
        _ => Path.GetExtension(origPath).ToLowerInvariant() switch
        {
            ".opus" => "audio/ogg",
            ".wav" => "audio/wav",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            ".ktx2" => "image/ktx2",
            _ => "application/octet-stream",
        },
    };

    /// <summary>
    /// Returns true if Zstd compression should be skipped for <paramref name="relativePath"/> / <paramref name="contentType"/>.
    /// </summary>
    /// <param name="relativePath">Relative path or filename.</param>
    /// <param name="contentType">Resolved MIME content type.</param>
    /// <returns><see langword="true"/> when already compressed or seekable raw format (e.g. .ktx2, .opus, .m4a).</returns>
    public static bool ShouldSkipCompression(string relativePath, string contentType)
    {
        var ext = Path.GetExtension(relativePath);
        if (!string.IsNullOrEmpty(ext) && PrecompressedExtensions.Contains(ext))
        {
            return true;
        }

        return PrecompressedContentTypes.Contains(contentType);
    }

    /// <summary>
    /// Creates a configured Zstandard compressor with frame checksums enabled.
    /// </summary>
    /// <param name="zstdLevel">Compression level (1..22).</param>
    /// <returns>A configured <see cref="Compressor"/> instance.</returns>
    public static Compressor CreateCompressor(int zstdLevel = DefaultZstdLevel)
    {
        var level = Math.Clamp(zstdLevel, 1, 22);
        var compressor = new Compressor(level);
        compressor.SetParameter(ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
        return compressor;
    }

    /// <summary>
    /// Compresses <paramref name="rawPayload"/> with Zstandard if beneficial (smaller than 98% of original length and not precompressed).
    /// </summary>
    /// <param name="rawPayload">The unwrapped uncompressed payload bytes.</param>
    /// <param name="relativePath">Entry relative path.</param>
    /// <param name="contentType">Entry MIME content type.</param>
    /// <param name="zstdLevel">Target Zstd level.</param>
    /// <param name="compressor">Optional reusable compressor.</param>
    /// <returns>The bytes to write and the resulting <see cref="HpkCompression"/> method.</returns>
    public static (byte[] StoredPayload, HpkCompression Compression) CompressPayload(
        byte[] rawPayload,
        string relativePath,
        string contentType,
        int zstdLevel = DefaultZstdLevel,
        Compressor? compressor = null)
    {
        if (rawPayload.Length < MinCompressibleBytes || ShouldSkipCompression(relativePath, contentType))
        {
            return (rawPayload, HpkCompression.None);
        }

        Compressor? owned = null;
        try
        {
            var active = compressor;
            if (active is null)
            {
                owned = CreateCompressor(zstdLevel);
                active = owned;
            }

            var bound = Compressor.GetCompressBound(rawPayload.Length);
            var rented = ArrayPool<byte>.Shared.Rent(bound);
            try
            {
                if (!active.TryWrap(rawPayload, 0, rawPayload.Length, rented, 0, bound, out var written))
                {
                    return (rawPayload, HpkCompression.None);
                }

                // Only persist Zstd output when it yields at least a 2% saving after framing overhead.
                if (written > 0 && written < rawPayload.Length && written <= (long)(rawPayload.Length * 0.98))
                {
                    var compressed = new byte[written];
                    Buffer.BlockCopy(rented, 0, compressed, 0, written);
                    return (compressed, HpkCompression.Zstd);
                }

                return (rawPayload, HpkCompression.None);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>
    /// Decompresses a Zstandard blob payload and verifies exact uncompressed length.
    /// </summary>
    /// <param name="compressedPayload">Compressed input buffer.</param>
    /// <param name="compressedLength">Valid byte count in <paramref name="compressedPayload"/>.</param>
    /// <param name="uncompressedLength">Expected exact uncompressed byte length.</param>
    /// <param name="decompressor">Optional reusable decompressor.</param>
    /// <returns>The exact uncompressed payload bytes.</returns>
    public static byte[] DecompressPayload(
        byte[] compressedPayload,
        int compressedLength,
        int uncompressedLength,
        Decompressor? decompressor = null)
    {
        if (uncompressedLength < 0)
        {
            throw new InvalidDataException($"Invalid negative uncompressed length: {uncompressedLength}.");
        }

        if (uncompressedLength == 0)
        {
            return Array.Empty<byte>();
        }

        var output = new byte[uncompressedLength];
        Decompressor? owned = null;
        try
        {
            var active = decompressor;
            if (active is null)
            {
                owned = new Decompressor();
                active = owned;
            }

            int written;
            try
            {
                if (!active.TryUnwrap(compressedPayload, 0, compressedLength, output, 0, uncompressedLength, out written))
                {
                    throw new InvalidDataException("Failed to decompress Zstd HPK2 blob.");
                }
            }
            catch (ZstdException ex)
            {
                throw new InvalidDataException($"Corrupt Zstd HPK2 blob: {ex.Message}", ex);
            }

            if (written != uncompressedLength)
            {
                throw new InvalidDataException($"Zstd HPK2 blob length mismatch: expected {uncompressedLength}, decoded {written}.");
            }

            return output;
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>
    /// Reads and validates an HPK1 or HPK2 pack file header, blob table, and entry index.
    /// </summary>
    /// <param name="packFilePath">Full path to the .hpk archive file.</param>
    /// <param name="verifyBodyHash">Whether to recompute and verify the SHA-256 of bytes [48..EOF].</param>
    /// <returns>Parsed archive header, blob records, and entries.</returns>
    public static HpkParsedPack ReadPack(string packFilePath, bool verifyBodyHash = false)
    {
        using var stream = new FileStream(packFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
        var fileLength = stream.Length;
        if (fileLength < HeaderSize)
        {
            throw new InvalidDataException($"Invalid pack file '{packFilePath}': size {fileLength} is smaller than {HeaderSize}-byte header.");
        }

        var header = new byte[HeaderSize];
        stream.ReadExactly(header);

        HpkFormat format;
        if (header.AsSpan(0, 4).SequenceEqual(MagicBytes1))
        {
            format = HpkFormat.Hpk1;
        }
        else if (header.AsSpan(0, 4).SequenceEqual(MagicBytes2))
        {
            format = HpkFormat.Hpk2;
        }
        else
        {
            throw new InvalidDataException($"Invalid pack magic in '{packFilePath}'.");
        }

        var version = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (version != (uint)format)
        {
            throw new InvalidDataException($"Mismatched pack format/version ({format}/{version}) in '{packFilePath}'.");
        }

        var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));
        var blobCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4));
        var fileHashPrefix = Convert.ToHexString(header.AsSpan(16, 8)).ToLowerInvariant();

        if (verifyBodyHash)
        {
            stream.Position = HeaderSize;
            var actualBodyHash = SHA256.HashData(stream);
            if (!CryptographicOperations.FixedTimeEquals(actualBodyHash, header.AsSpan(16, 32)))
            {
                throw new InvalidDataException($"Archive body SHA-256 mismatch in '{packFilePath}'.");
            }

            stream.Position = HeaderSize;
        }

        return format == HpkFormat.Hpk1
            ? ReadHpk1Body(stream, packFilePath, fileHashPrefix, entryCount, fileLength)
            : ReadHpk2Body(stream, packFilePath, fileHashPrefix, entryCount, blobCount, fileLength);
    }

    /// <summary>
    /// Reads and optionally verifies the uncompressed payload bytes for a local HPK blob.
    /// </summary>
    /// <param name="handle">Open random-access handle for the archive containing the local blob.</param>
    /// <param name="offset">Byte offset within the file.</param>
    /// <param name="compressedLength">Stored byte length.</param>
    /// <param name="uncompressedLength">Uncompressed byte length.</param>
    /// <param name="compression">Compression method.</param>
    /// <param name="expectedHash">Optional expected SHA-256 of the uncompressed payload.</param>
    /// <param name="verifyContentHash">Whether to verify SHA-256 on uncompressed bytes (when <paramref name="expectedHash"/> is provided).</param>
    /// <param name="decompressor">Optional reusable decompressor.</param>
    /// <returns>Exact uncompressed payload bytes.</returns>
    public static byte[] ReadLocalBlobPayload(
        SafeFileHandle handle,
        long offset,
        long compressedLength,
        long uncompressedLength,
        HpkCompression compression,
        HpkSha256? expectedHash,
        bool verifyContentHash = true,
        Decompressor? decompressor = null)
    {
        if (offset < HeaderSize || compressedLength < 0 || uncompressedLength < 0)
        {
            throw new InvalidDataException("Invalid negative or out-of-range blob offset/length.");
        }

        if (compressedLength > int.MaxValue || uncompressedLength > int.MaxValue)
        {
            throw new InvalidDataException("Blob exceeds maximum supported in-memory byte array size.");
        }

        byte[] rawBytes;
        if (compression == HpkCompression.None)
        {
            if (compressedLength != uncompressedLength)
            {
                throw new InvalidDataException($"Uncompressed blob length mismatch: stored={compressedLength}, declared={uncompressedLength}.");
            }

            if (uncompressedLength == 0)
            {
                rawBytes = Array.Empty<byte>();
            }
            else
            {
                rawBytes = new byte[(int)uncompressedLength];
                ReadExact(handle, rawBytes, offset);
            }
        }
        else if (compression == HpkCompression.Zstd)
        {
            var rented = ArrayPool<byte>.Shared.Rent((int)compressedLength);
            try
            {
                ReadExact(handle, rented.AsSpan(0, (int)compressedLength), offset);
                rawBytes = DecompressPayload(rented, (int)compressedLength, (int)uncompressedLength, decompressor);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
        else
        {
            throw new InvalidDataException($"Unsupported HPK compression method {(byte)compression}.");
        }

        if (verifyContentHash && expectedHash.HasValue)
        {
            var actual = HpkSha256.Compute(rawBytes);
            if (!actual.Equals(expectedHash.Value))
            {
                throw new InvalidDataException($"HPK2 blob SHA-256 verification failed: expected {expectedHash.Value.ToHexString()}, got {actual.ToHexString()}.");
            }
        }

        return rawBytes;
    }

    /// <summary>
    /// Reads raw compressed bytes directly from a local archive handle without decompressing.
    /// </summary>
    /// <param name="handle">Open random-access handle.</param>
    /// <param name="offset">Byte offset within the file.</param>
    /// <param name="length">Exact byte count to read.</param>
    /// <param name="destination">Destination span of length <paramref name="length"/>.</param>
    public static void ReadExact(SafeFileHandle handle, Span<byte> destination, long offset)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = RandomAccess.Read(handle, destination[total..], offset + total);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of HPK archive payload.");
            }

            total += read;
        }
    }

    /// <summary>
    /// Writes a legacy HPK1 archive to <paramref name="packPath"/>.
    /// </summary>
    /// <param name="packPath">Destination file path.</param>
    /// <param name="entries">Ordered list of entries to pack.</param>
    public static void WriteHpk1(string packPath, IReadOnlyList<Hpk1WriteEntrySpec> entries)
    {
        var encodedEntries = new List<(byte[] LowerBytes, byte[] OrigBytes, long PayloadLength, byte ContentTypeCode, byte[] Payload)>(entries.Count);
        long indexSize = 0;

        foreach (var entry in entries)
        {
            var lowerBytes = Encoding.UTF8.GetBytes(entry.LowerPath);
            var origBytes = Encoding.UTF8.GetBytes(entry.OriginalPath);
            if (lowerBytes.Length > ushort.MaxValue || origBytes.Length > ushort.MaxValue)
            {
                throw new InvalidDataException($"Entry path exceeds {ushort.MaxValue} UTF-8 bytes: '{entry.OriginalPath}'.");
            }

            encodedEntries.Add((lowerBytes, origBytes, entry.RawPayload.LongLength, entry.ContentTypeCode, entry.RawPayload));
            indexSize += 2 + lowerBytes.Length + 2 + origBytes.Length + 8 + 8 + 1;
        }

        var payloadStart = HeaderSize + indexSize;
        using var stream = new FileStream(packPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize: 65536);
        stream.Write(new byte[HeaderSize]);

        var currentOffset = payloadStart;
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var entry in encodedEntries)
            {
                writer.Write((ushort)entry.LowerBytes.Length);
                writer.Write(entry.LowerBytes);
                writer.Write((ushort)entry.OrigBytes.Length);
                writer.Write(entry.OrigBytes);
                writer.Write(currentOffset);
                writer.Write(entry.PayloadLength);
                writer.Write(entry.ContentTypeCode);
                currentOffset += entry.PayloadLength;
            }
        }

        foreach (var entry in encodedEntries)
        {
            stream.Write(entry.Payload);
        }

        WriteHeader(stream, MagicBytes1, FormatVersion1, (uint)encodedEntries.Count, 0);
    }

    /// <summary>
    /// Writes a content-addressed HPK2 archive to <paramref name="packPath"/>.
    /// </summary>
    /// <param name="packPath">Destination file path.</param>
    /// <param name="blobs">Blob list referenced by <paramref name="entries"/>.</param>
    /// <param name="entries">Entry table pointing into <paramref name="blobs"/>.</param>
    public static void WriteHpk2(
        string packPath,
        IReadOnlyList<HpkWriteBlobSpec> blobs,
        IReadOnlyList<HpkWriteEntrySpec> entries)
    {
        var encodedEntries = new List<(byte[] LowerBytes, byte[] OrigBytes, uint BlobIndex, byte ContentTypeCode)>(entries.Count);
        long entryIndexSize = 0;

        foreach (var entry in entries)
        {
            if (entry.BlobIndex < 0 || entry.BlobIndex >= blobs.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(entries), $"BlobIndex {entry.BlobIndex} is out of range [0, {blobs.Count}).");
            }

            var lowerBytes = Encoding.UTF8.GetBytes(entry.LowerPath);
            var origBytes = Encoding.UTF8.GetBytes(entry.OriginalPath);
            if (lowerBytes.Length > ushort.MaxValue || origBytes.Length > ushort.MaxValue)
            {
                throw new InvalidDataException($"Entry path exceeds {ushort.MaxValue} UTF-8 bytes: '{entry.OriginalPath}'.");
            }

            encodedEntries.Add((lowerBytes, origBytes, (uint)entry.BlobIndex, entry.ContentTypeCode));
            entryIndexSize += 2 + lowerBytes.Length + 2 + origBytes.Length + 4 + 1;
        }

        var blobTableSize = (long)blobs.Count * BlobRecordSize;
        var payloadStart = HeaderSize + blobTableSize + entryIndexSize;

        using var stream = new FileStream(packPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize: 65536);
        stream.Write(new byte[HeaderSize]);

        var currentOffset = payloadStart;
        var blobRecord = new byte[BlobRecordSize];
        foreach (var blob in blobs)
        {
            var isExternal = blob.Flags.HasFlag(HpkBlobFlags.External);
            long offset;
            long compressedLength;
            if (isExternal)
            {
                offset = -1;
                compressedLength = 0;
            }
            else
            {
                offset = currentOffset;
                compressedLength = blob.StoredPayload.LongLength;
                currentOffset += compressedLength;
            }

            blob.ContentHash.CopyTo(blobRecord.AsSpan(0, 32));
            BinaryPrimitives.WriteInt64LittleEndian(blobRecord.AsSpan(32, 8), offset);
            BinaryPrimitives.WriteInt64LittleEndian(blobRecord.AsSpan(40, 8), compressedLength);
            BinaryPrimitives.WriteInt64LittleEndian(blobRecord.AsSpan(48, 8), blob.UncompressedLength);
            blobRecord[56] = (byte)blob.Compression;
            blobRecord[57] = (byte)blob.Flags;
            BinaryPrimitives.WriteUInt16LittleEndian(blobRecord.AsSpan(58, 2), 0);
            stream.Write(blobRecord);
        }

        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var entry in encodedEntries)
            {
                writer.Write((ushort)entry.LowerBytes.Length);
                writer.Write(entry.LowerBytes);
                writer.Write((ushort)entry.OrigBytes.Length);
                writer.Write(entry.OrigBytes);
                writer.Write(entry.BlobIndex);
                writer.Write(entry.ContentTypeCode);
            }
        }

        foreach (var blob in blobs)
        {
            if (!blob.Flags.HasFlag(HpkBlobFlags.External) && blob.StoredPayload.Length > 0)
            {
                stream.Write(blob.StoredPayload);
            }
        }

        WriteHeader(stream, MagicBytes2, FormatVersion2, (uint)encodedEntries.Count, (uint)blobs.Count);
    }

    /// <summary>
    /// Verifies archive integrity (header, body SHA-256, Zstd frames, and every local blob content SHA-256).
    /// </summary>
    /// <param name="packFilePath">Archive file to verify.</param>
    public static void VerifyPackIntegrity(string packFilePath)
    {
        var parsed = ReadPack(packFilePath, verifyBodyHash: true);
        if (parsed.Format != HpkFormat.Hpk2)
        {
            return;
        }

        using var handle = File.OpenHandle(packFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        using var decompressor = new Decompressor();
        foreach (var blob in parsed.Blobs)
        {
            if (blob.Flags.HasFlag(HpkBlobFlags.External))
            {
                continue;
            }

            _ = ReadLocalBlobPayload(
                handle,
                blob.Offset,
                blob.CompressedLength,
                blob.UncompressedLength,
                blob.Compression,
                blob.ContentHash,
                verifyContentHash: true,
                decompressor: decompressor);
        }
    }

    private static HpkParsedPack ReadHpk1Body(
        FileStream stream,
        string packFilePath,
        string fileHashPrefix,
        uint entryCount,
        long fileLength)
    {
        var minRemaining = (long)entryCount * 21;
        if (HeaderSize + minRemaining > fileLength)
        {
            throw new InvalidDataException($"Corrupt HPK1 entry count {entryCount} in '{packFilePath}'.");
        }

        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var entries = new List<HpkParsedEntry>((int)entryCount);

        for (uint i = 0; i < entryCount; i++)
        {
            var lowerPath = ReadLengthPrefixedUtf8(reader, packFilePath, fileLength);
            var origPath = ReadLengthPrefixedUtf8(reader, packFilePath, fileLength);
            EnsureReadable(stream, 17, packFilePath, fileLength);
            var offset = reader.ReadInt64();
            var length = reader.ReadInt64();
            var contentTypeCode = reader.ReadByte();

            var contentType = DecodeContentType(contentTypeCode, origPath);
            var etag = string.Create(CultureInfo.InvariantCulture, $"\"{fileHashPrefix}-{i}\"");
            entries.Add(new HpkParsedEntry(
                lowerPath,
                origPath,
                BlobIndex: -1,
                contentTypeCode,
                contentType,
                offset,
                CompressedLength: length,
                UncompressedLength: length,
                HpkCompression.None,
                HpkBlobFlags.None,
                default,
                etag,
                etag));
        }

        var payloadStart = stream.Position;
        foreach (var entry in entries)
        {
            if (entry.UncompressedLength < 0 || entry.Offset < payloadStart || entry.Offset + entry.UncompressedLength > fileLength)
            {
                throw new InvalidDataException(
                    $"Invalid HPK1 entry bounds in '{packFilePath}' for '{entry.OriginalPath}' (offset={entry.Offset}, len={entry.UncompressedLength}, payloadStart={payloadStart}, fileLen={fileLength}).");
            }
        }

        return new HpkParsedPack(
            HpkFormat.Hpk1,
            packFilePath,
            fileHashPrefix,
            Array.Empty<HpkBlobSpec>(),
            entries,
            payloadStart,
            fileLength);
    }

    private static HpkParsedPack ReadHpk2Body(
        FileStream stream,
        string packFilePath,
        string fileHashPrefix,
        uint entryCount,
        uint blobCount,
        long fileLength)
    {
        var blobTableSize = (long)blobCount * BlobRecordSize;
        var minIndexSize = (long)entryCount * 9;
        if (HeaderSize + blobTableSize > fileLength || HeaderSize + blobTableSize + minIndexSize > fileLength)
        {
            throw new InvalidDataException($"Corrupt HPK2 header table sizes (blobs={blobCount}, entries={entryCount}) in '{packFilePath}'.");
        }

        var blobs = new HpkBlobSpec[blobCount];
        var record = new byte[BlobRecordSize];
        for (uint i = 0; i < blobCount; i++)
        {
            stream.ReadExactly(record);
            var hash = HpkSha256.FromBytes(record.AsSpan(0, 32));
            var offset = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(32, 8));
            var compressedLength = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(40, 8));
            var uncompressedLength = BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(48, 8));
            var compression = (HpkCompression)record[56];
            var flags = (HpkBlobFlags)record[57];
            var reserved = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(58, 2));

            if (compression is not (HpkCompression.None or HpkCompression.Zstd))
            {
                throw new InvalidDataException($"Unsupported HPK2 compression method {record[56]} in '{packFilePath}'.");
            }

            if ((byte)flags > (byte)HpkBlobFlags.External || reserved != 0)
            {
                throw new InvalidDataException($"Invalid HPK2 blob flags/reserved ({record[57]}/{reserved}) in '{packFilePath}'.");
            }

            if (uncompressedLength < 0 || compressedLength < 0)
            {
                throw new InvalidDataException($"Negative HPK2 blob length in '{packFilePath}'.");
            }

            if (flags.HasFlag(HpkBlobFlags.External))
            {
                if (offset != -1)
                {
                    throw new InvalidDataException($"External HPK2 blob {i} must have offset -1 in '{packFilePath}'.");
                }
            }
            else if (compression == HpkCompression.None && compressedLength != uncompressedLength)
            {
                throw new InvalidDataException($"Uncompressed HPK2 blob {i} length mismatch in '{packFilePath}'.");
            }

            blobs[i] = new HpkBlobSpec(hash, offset, compressedLength, uncompressedLength, compression, flags, reserved);
        }

        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var entries = new List<HpkParsedEntry>((int)entryCount);

        for (uint i = 0; i < entryCount; i++)
        {
            var lowerPath = ReadLengthPrefixedUtf8(reader, packFilePath, fileLength);
            var origPath = ReadLengthPrefixedUtf8(reader, packFilePath, fileLength);
            EnsureReadable(stream, 5, packFilePath, fileLength);
            var blobIndex = reader.ReadUInt32();
            var contentTypeCode = reader.ReadByte();

            if (blobIndex >= blobCount)
            {
                throw new InvalidDataException($"HPK2 entry '{origPath}' references out-of-range blob index {blobIndex} (blobCount={blobCount}) in '{packFilePath}'.");
            }

            var blob = blobs[blobIndex];
            var contentType = DecodeContentType(contentTypeCode, origPath);
            var hashPrefix16 = blob.ContentHash.ToHexPrefix(16);
            var etag = $"\"sha256-{hashPrefix16}\"";
            var compressedEtag = blob.Compression == HpkCompression.Zstd
                ? $"\"sha256-{hashPrefix16}-z\""
                : etag;

            entries.Add(new HpkParsedEntry(
                lowerPath,
                origPath,
                (int)blobIndex,
                contentTypeCode,
                contentType,
                blob.Offset,
                blob.CompressedLength,
                blob.UncompressedLength,
                blob.Compression,
                blob.Flags,
                blob.ContentHash,
                etag,
                compressedEtag));
        }

        var payloadStart = stream.Position;
        foreach (var blob in blobs)
        {
            if (blob.Flags.HasFlag(HpkBlobFlags.External))
            {
                continue;
            }

            if (blob.Offset < payloadStart || blob.Offset + blob.CompressedLength > fileLength)
            {
                throw new InvalidDataException(
                    $"Invalid HPK2 local blob bounds in '{packFilePath}' (offset={blob.Offset}, len={blob.CompressedLength}, payloadStart={payloadStart}, fileLen={fileLength}).");
            }
        }

        return new HpkParsedPack(
            HpkFormat.Hpk2,
            packFilePath,
            fileHashPrefix,
            blobs,
            entries,
            payloadStart,
            fileLength);
    }

    private static string ReadLengthPrefixedUtf8(BinaryReader reader, string packFilePath, long fileLength)
    {
        EnsureReadable(reader.BaseStream, 2, packFilePath, fileLength);
        var byteCount = reader.ReadUInt16();
        EnsureReadable(reader.BaseStream, byteCount, packFilePath, fileLength);
        if (byteCount == 0)
        {
            return string.Empty;
        }

        var bytes = reader.ReadBytes(byteCount);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void EnsureReadable(Stream stream, int neededBytes, string packFilePath, long fileLength)
    {
        if (stream.Position + neededBytes > fileLength)
        {
            throw new InvalidDataException($"Unexpected end of HPK index in '{packFilePath}'.");
        }
    }

    private static void WriteHeader(
        FileStream stream,
        ReadOnlySpan<byte> magicBytes,
        uint version,
        uint entryCount,
        uint blobCount)
    {
        stream.Flush();
        stream.Position = HeaderSize;
        var hash = SHA256.HashData(stream);

        Span<byte> header = stackalloc byte[HeaderSize];
        magicBytes.CopyTo(header[..4]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], version);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..12], entryCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..16], blobCount);
        hash.CopyTo(header[16..48]);

        stream.Position = 0;
        stream.Write(header);
    }

    // Terrain tiles and minimap textures (World*/mini_map.ozt|.tga loaded directly by the UI via loadImage with no KTX2 fallback) must stay unstripped.
    [GeneratedRegex(@"^world\d+/(?:tile|exttile|terrain|mini_map(?:\.|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NonKtx2WorldAssetRegex();
}
