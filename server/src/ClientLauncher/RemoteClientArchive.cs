// <copyright file="RemoteClientArchive.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Reads single files out of the release's <c>HNMO-client.zip</c> on the download site, by HTTP ranges, so that an update
/// fetches only the files which changed. What a file must be is told by the signed list of the client's files inside the
/// archive; what the site sends is never trusted without it.
/// </summary>
internal sealed class RemoteClientArchive
{
    private const string RootFolder = "HNMO-client/";
    private const string IntegrityPath = "Data/hnmo.client.integrity.json";
    private const string IntegritySignaturePath = IntegrityPath + ".sig";
    private const int EndRecordSize = 22;
    private const int MaxCommentSize = ushort.MaxValue;
    private const int DirectoryRecordSize = 46;
    private const int LocalHeaderSize = 30;
    private const int MaxDirectoryBytes = 4 * 1024 * 1024;
    private const int MaxListBytes = 4 * 1024 * 1024;
    private const int MaxAttempts = 3;
    private const int BufferSize = 81920;

    private readonly HttpClient _http;
    private readonly string _url;
    private readonly long _size;
    private readonly IReadOnlyDictionary<string, Entry> _entries;
    private readonly string? _entityTag;

    private RemoteClientArchive(HttpClient http, string url, long size, IReadOnlyDictionary<string, Entry> entries, string? entityTag, IReadOnlyList<ClientManifestFile> files)
    {
        this._http = http;
        this._url = url;
        this._size = size;
        this._entries = entries;
        this._entityTag = entityTag;
        this.Files = files;
    }

    /// <summary>Gets every file of the release with the hash and size it must have.</summary>
    public IReadOnlyList<ClientManifestFile> Files { get; }

    /// <summary>
    /// Opens the archive, or returns <c>null</c> if single files cannot be taken from it with the same safety as the whole
    /// archive: the site sends no ranges, the archive has no signed list, the list is of another release, or the archive
    /// has a file which the list doesn't name. The caller then downloads the whole archive, whose hash is signed.
    /// </summary>
    /// <param name="http">The HTTP client.</param>
    /// <param name="url">The address of the archive.</param>
    /// <param name="manifest">The verified manifest of the archive.</param>
    /// <param name="trustedPublicKeysPem">The trusted keys, or <c>null</c> for the built-in one.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The archive, or <c>null</c>.</returns>
    public static async Task<RemoteClientArchive?> TryOpenAsync(
        HttpClient http,
        string url,
        ClientArchiveManifest manifest,
        IReadOnlyList<byte[]>? trustedPublicKeysPem,
        CancellationToken cancellationToken)
    {
        try
        {
            var tailSize = (int)Math.Min(manifest.Size - 1, EndRecordSize + MaxCommentSize);
            if (tailSize < EndRecordSize)
            {
                return null;
            }

            var (tail, entityTag) = await ReadRangeAsync(http, url, manifest.Size, manifest.Size - tailSize, tailSize, null, cancellationToken).ConfigureAwait(false);
            if (FindDirectory(tail, manifest.Size) is not { } directory)
            {
                return null;
            }

            var tailStart = manifest.Size - tailSize;
            var directoryBytes = directory.Offset >= tailStart
                ? tail.AsSpan((int)(directory.Offset - tailStart), directory.Size).ToArray()
                : (await ReadRangeAsync(http, url, manifest.Size, directory.Offset, directory.Size, entityTag, cancellationToken).ConfigureAwait(false)).Bytes;
            var entries = ReadDirectory(directoryBytes, directory.Count, directory.Offset);
            if (!entries.TryGetValue(IntegrityPath, out var listEntry) || !entries.TryGetValue(IntegritySignaturePath, out var signatureEntry))
            {
                return null;
            }

            var archive = new RemoteClientArchive(http, url, manifest.Size, entries, entityTag, []);
            var list = await archive.ReadSmallFileAsync(listEntry, cancellationToken).ConfigureAwait(false);
            var signature = await archive.ReadSmallFileAsync(signatureEntry, cancellationToken).ConfigureAwait(false);
            if (!ClientHostUpdater.VerifyDetachedEd25519(list, signature, trustedPublicKeysPem, out _, PakRepairAndUpdater.ClientIntegritySignDomain)
                || PakRepairAndUpdater.TryReadClientIntegrity(list, out _) is not { } integrity
                || !string.Equals(integrity.Version?.Trim(), manifest.Version.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var files = new List<ClientManifestFile>();
            foreach (var (path, entry) in entries)
            {
                if (path is IntegrityPath or IntegritySignaturePath || ClientHostUpdater.IsVersionStampRelativePath(path))
                {
                    continue;
                }

                // Only the hash of the whole archive vouches for a file which the list doesn't name.
                if (!integrity.Files.TryGetValue(path, out var sha256) || !ClientHostUpdater.IsValidSha256Hex(sha256))
                {
                    return null;
                }

                files.Add(new ClientManifestFile(path, sha256, entry.Size));
            }

            if (integrity.Files.Keys.Any(path => !entries.ContainsKey(path)))
            {
                return null;
            }

            files.Add(new ClientManifestFile(IntegrityPath, Convert.ToHexString(SHA256.HashData(list)), list.Length));
            files.Add(new ClientManifestFile(IntegritySignaturePath, Convert.ToHexString(SHA256.HashData(signature)), signature.Length));
            return new RemoteClientArchive(http, url, manifest.Size, entries, entityTag, files);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or ArgumentException
            || (exception is HttpRequestException { StatusCode: { } status } && !ClientHostUpdater.IsTransientStatus(status)))
        {
            Trace.TraceWarning($"Single files cannot be read from '{url}' ({exception.Message}); the whole archive is downloaded.");
            return null;
        }
    }

    /// <summary>Gets how much is downloaded for the files.</summary>
    /// <param name="files">Some of <see cref="Files"/>.</param>
    /// <returns>The number of bytes.</returns>
    public long DownloadSizeOf(IEnumerable<ClientManifestFile> files) => files.Sum(file => this._entries[file.Path].CompressedSize);

    /// <summary>
    /// Downloads a file, unpacks it to <paramref name="stagedPath"/> and checks its hash. What arrived of a broken download
    /// stays in <paramref name="cacheDir"/>, and the next attempt goes on from there.
    /// </summary>
    /// <param name="file">One of <see cref="Files"/>.</param>
    /// <param name="stagedPath">Where the file is written.</param>
    /// <param name="cacheDir">The folder for unfinished downloads.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task DownloadAsync(ClientManifestFile file, string stagedPath, string cacheDir, CancellationToken cancellationToken)
    {
        var entry = this._entries[file.Path];
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
        var part = Path.Combine(cacheDir, file.Sha256.ToLowerInvariant() + ".zip.resume");
        if (!await ReadsAsync().ConfigureAwait(false))
        {
            // Left by another archive or damaged on the disk: once more from the beginning.
            ClientUpdateTransactionStore.TryDeleteFile(part);
            if (!await ReadsAsync().ConfigureAwait(false))
            {
                ClientUpdateTransactionStore.TryDeleteFile(part);
                throw new InvalidDataException($"SHA-256 mismatch for '{file.Path}'.");
            }
        }

        ClientUpdateTransactionStore.TryDeleteFile(part);

        async Task<bool> ReadsAsync()
        {
            if (File.Exists(part) && new FileInfo(part).Length > entry.CompressedSize)
            {
                ClientUpdateTransactionStore.TryDeleteFile(part);
            }

            await this.DownloadCompressedAsync(entry, part, cancellationToken).ConfigureAwait(false);
            return await UnpackAsync(entry, part, stagedPath, file.Sha256, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> UnpackAsync(Entry entry, string part, string stagedPath, string expectedSha256, CancellationToken cancellationToken)
    {
        try
        {
            await using var source = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
            await using Stream plain = entry.Deflated ? new DeflateStream(source, CompressionMode.Decompress) : source;
            await using var target = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[BufferSize];
            long total = 0;
            int read;
            while ((read = await plain.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > entry.Size)
                {
                    return false;
                }

                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return total == entry.Size
                && string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expectedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Finds the directory of the archive in its last bytes.</summary>
    private static (long Offset, int Size, int Count)? FindDirectory(byte[] tail, long archiveSize)
    {
        for (var i = tail.Length - EndRecordSize; i >= 0; i--)
        {
            var record = tail.AsSpan(i);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x06054b50
                || BinaryPrimitives.ReadUInt16LittleEndian(record[20..]) != record.Length - EndRecordSize)
            {
                continue;
            }

            var count = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
            var end = archiveSize - record.Length;

            // An archive above 4 GB has its numbers elsewhere; the client is far from that.
            return count is 0 or ushort.MaxValue || size is 0 or > MaxDirectoryBytes || offset == 0 || offset + (long)size != end
                ? null
                : (offset, (int)size, count);
        }

        return null;
    }

    private static Dictionary<string, Entry> ReadDirectory(byte[] bytes, int count, long directoryOffset)
    {
        var all = new List<(string Name, Entry Entry)>(count);
        var position = 0;
        for (var i = 0; i < count; i++)
        {
            if (position + DirectoryRecordSize > bytes.Length || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(position)) != 0x02014b50)
            {
                throw new InvalidDataException("The directory of the client archive is damaged.");
            }

            var record = bytes.AsSpan(position);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(record[20..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(record[24..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(record[28..]);
            var next = position + DirectoryRecordSize + nameLength
                + BinaryPrimitives.ReadUInt16LittleEndian(record[30..])
                + BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
            var headerOffset = BinaryPrimitives.ReadUInt32LittleEndian(record[42..]);
            if (next > bytes.Length)
            {
                throw new InvalidDataException("The directory of the client archive is damaged.");
            }

            var name = Encoding.UTF8.GetString(record.Slice(DirectoryRecordSize, nameLength));
            position = next;
            if (name.EndsWith('/'))
            {
                continue;
            }

            if ((flags & 1) != 0
                || method is not (0 or 8)
                || (method == 0 && size != compressedSize)
                || size == uint.MaxValue
                || headerOffset + (long)LocalHeaderSize + compressedSize > directoryOffset)
            {
                throw new InvalidDataException($"The client archive holds '{name}' in a way which is not supported.");
            }

            all.Add((name, new Entry(headerOffset, compressedSize, size, method == 8)));
        }

        var prefix = all.All(entry => entry.Name.StartsWith(RootFolder, StringComparison.Ordinal)) ? RootFolder.Length : 0;
        var entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entry) in all)
        {
            var path = name[prefix..];
            if (!ClientHostUpdater.IsSafeRelativePath(path)
                || path.Contains('\\')
                || ClientUpdateTransactionStore.IsProtectedMetadataPath(path)
                || !entries.TryAdd(path, entry))
            {
                throw new InvalidDataException($"Unsafe or duplicate path in the client archive: '{name}'.");
            }
        }

        return entries;
    }

    private static async Task<(byte[] Bytes, string? EntityTag)> ReadRangeAsync(
        HttpClient http,
        string url,
        long archiveSize,
        long offset,
        int length,
        string? entityTag,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                idle.CancelAfter(ClientHostUpdater.ChunkIdleTimeoutForTests);
                using var response = await SendRangeAsync(http, url, archiveSize, offset, length, entityTag, idle.Token).ConfigureAwait(false);
                await using var stream = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                var bytes = new byte[length];
                await stream.ReadExactlyAsync(bytes, idle.Token).ConfigureAwait(false);
                return (bytes, response.Headers.ETag?.ToString());
            }
            catch (Exception exception) when (attempt < MaxAttempts && IsBrokenConnection(exception, cancellationToken))
            {
                // Once more.
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Timed out reading '{url}'.", exception);
            }
        }
    }

    /// <summary>Asks for a part of the archive and makes sure that the answer is this part of this archive.</summary>
    private static async Task<HttpResponseMessage> SendRangeAsync(
        HttpClient http,
        string url,
        long archiveSize,
        long offset,
        long length,
        string? entityTag,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        try
        {
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.RequestedRangeNotSatisfiable))
            {
                response.EnsureSuccessStatusCode();
            }

            var range = response.Content.Headers.ContentRange;
            if (response.StatusCode != HttpStatusCode.PartialContent
                || range is null
                || range.From != offset
                || range.To != offset + length - 1
                || range.Length != archiveSize
                || (entityTag is not null && response.Headers.ETag?.ToString() is { } actualTag && actualTag != entityTag))
            {
                throw new InvalidDataException("The download site doesn't send the asked part of the archive.");
            }

            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static bool IsBrokenConnection(Exception exception, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested
        && (exception is OperationCanceledException or HttpIOException or EndOfStreamException
            || exception is HttpRequestException { StatusCode: null } or IOException { InnerException: SocketException }
            || (exception is HttpRequestException { StatusCode: { } status } && ClientHostUpdater.IsTransientStatus(status)));

    private async Task<byte[]> ReadSmallFileAsync(Entry entry, CancellationToken cancellationToken)
    {
        if (entry.Size > MaxListBytes || entry.CompressedSize is 0 or > MaxListBytes)
        {
            throw new InvalidDataException("The list of the client's files is too large.");
        }

        var (bytes, _) = await ReadRangeAsync(
            this._http,
            this._url,
            this._size,
            await this.FindDataAsync(entry, cancellationToken).ConfigureAwait(false),
            (int)entry.CompressedSize,
            this._entityTag,
            cancellationToken).ConfigureAwait(false);
        if (!entry.Deflated)
        {
            return bytes;
        }

        await using var plain = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
        var result = new byte[entry.Size];
        try
        {
            plain.ReadExactly(result);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The list of the client's files is incomplete.", exception);
        }

        return result;
    }

    /// <summary>Reads where the content begins: the names before it can have another length than in the directory.</summary>
    private async Task<long> FindDataAsync(Entry entry, CancellationToken cancellationToken)
    {
        // Byte 0 is left out: a request from 0 is answered with the whole archive by some sites.
        var skipped = entry.HeaderOffset == 0 ? 4 : 0;
        var (header, _) = await ReadRangeAsync(
            this._http,
            this._url,
            this._size,
            entry.HeaderOffset + skipped,
            LocalHeaderSize - skipped,
            this._entityTag,
            cancellationToken).ConfigureAwait(false);
        if (skipped == 0 && BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x04034b50)
        {
            throw new InvalidDataException("The client archive is damaged.");
        }

        var offset = entry.HeaderOffset + LocalHeaderSize
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26 - skipped))
            + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28 - skipped));
        return offset + entry.CompressedSize <= this._size ? offset : throw new InvalidDataException("The client archive is damaged.");
    }

    private async Task DownloadCompressedAsync(Entry entry, string part, CancellationToken cancellationToken)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have == entry.CompressedSize && File.Exists(part))
        {
            return;
        }

        if (entry.CompressedSize == 0)
        {
            await File.WriteAllBytesAsync(part, [], cancellationToken).ConfigureAwait(false);
            return;
        }

        var data = await this.FindDataAsync(entry, cancellationToken).ConfigureAwait(false);
        var buffer = new byte[BufferSize];
        for (var attempt = 1; ; attempt++)
        {
            var before = have;
            try
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                idle.CancelAfter(ClientHostUpdater.ChunkIdleTimeoutForTests);
                using var response = await SendRangeAsync(this._http, this._url, this._size, data + have, entry.CompressedSize - have, this._entityTag, idle.Token).ConfigureAwait(false);
                await using var network = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                await using var file = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
                while (have < entry.CompressedSize)
                {
                    idle.CancelAfter(ClientHostUpdater.ChunkIdleTimeoutForTests);
                    var read = await network.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("The connection ended before the file was complete.");
                    }

                    read = (int)Math.Min(read, entry.CompressedSize - have);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    have += read;
                }

                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (IsBrokenConnection(exception, cancellationToken))
            {
                // What the disk has counts: a buffer may not have been written.
                have = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (have > before)
                {
                    attempt = 0;
                }

                if (attempt >= MaxAttempts)
                {
                    throw exception is HttpRequestException
                        ? exception
                        : new TimeoutException(string.Create(CultureInfo.InvariantCulture, $"The download stopped after {have} of {entry.CompressedSize} bytes."), exception);
                }
            }
        }
    }

    private sealed record Entry(long HeaderOffset, long CompressedSize, long Size, bool Deflated);
}
