// <copyright file="PacketArchive.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <inheritdoc cref="IPacketArchive" />
public sealed class PacketArchive : IPacketArchive
{
    private const string UnknownAccount = "unknown";
    private const int UsualSessionSizeMb = 50;
    private const long BytesPerMb = 1048576;

    /// <summary>What isn't allowed in names on any system, so that an archive can be moved.</summary>
    private static readonly SearchValues<char> InvalidCharacters = SearchValues.Create([.. Path.GetInvalidFileNameChars(), .. "/\\:*?\"<>|.", .. Enumerable.Range(0, 32).Select(x => (char)x)]);

    private readonly ConcurrentDictionary<string, ArchivedSessionWriter> _writers = new();
    private readonly Lock _syncRoot = new();
    private readonly Guid _runId = Guid.NewGuid();
    private readonly NetworkObservationOptions _options;
    private readonly ILogger<PacketArchive> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the <see cref="PacketArchive"/> class.</summary>
    /// <param name="options">The settings.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock; <c>null</c> for the usual one.</param>
    public PacketArchive(IOptions<NetworkObservationOptions> options, ILogger<PacketArchive> logger, TimeProvider? timeProvider = null)
    {
        this._options = options.Value;
        this._logger = logger;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public bool IsEnabled => this._options.ArchiveEnabled;

    private string Root => Path.GetFullPath(this._options.ArchivePath);

    /// <inheritdoc />
    public ArchivedSessionWriter? BeginSession(string accountName, int serverId, EndPoint? remoteEndPoint)
    {
        if (!this.IsEnabled)
        {
            return null;
        }

        var start = this._timeProvider.GetUtcNow().UtcDateTime;
        var id = $"{GetFolderName(accountName)}/{SessionFiles.GetTimeText(start)}_{serverId}";
        try
        {
            lock (this._syncRoot)
            {
                id = this.GetFreeId(id);
                var directory = Path.Combine(this.Root, id);
                Directory.CreateDirectory(directory);
                var metadata = new ArchivedSessionMetadata
                {
                    SessionId = id,
                    AccountName = string.IsNullOrWhiteSpace(accountName) ? UnknownAccount : accountName,
                    ServerId = serverId,
                    RunId = this._runId,
                    RemoteEndPoint = remoteEndPoint?.ToString(),
                    StartTimestamp = start,
                };
                var maximumSize = (this._options.MaximumSessionSizeMb > 0 ? this._options.MaximumSessionSizeMb : UsualSessionSizeMb) * BytesPerMb;
                return this._writers[id] = new(directory, metadata, maximumSize, this._logger, _ => this.OnCompleted(id));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogError(ex, "The packets of the session {session} aren't archived.", id);
            return null;
        }
    }

    /// <inheritdoc />
    public void EndInterruptedSessions(int serverId)
    {
        lock (this._syncRoot)
        {
            var open = this.ReadSessions().Where(x => x.IsRunning && x.Metadata.ServerId == serverId && x.Metadata.RunId != this._runId).ToList();
            foreach (var session in open)
            {
                try
                {
                    SessionFiles.EndInterrupted(session);
                    this._logger.LogWarning("The session {session} was interrupted. It ended at {end} UTC.", session.Metadata.SessionId, session.Metadata.EndTimestamp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    this._logger.LogError(ex, "The interrupted session {session} can't be ended.", session.Metadata.SessionId);
                }
            }

            if (open.Count > 0)
            {
                this.RunHousekeeping();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ArchivedSessionInfo> GetSessions(string? accountFilter = null)
    {
        lock (this._syncRoot)
        {
            return [.. this.ReadSessions()
                .Where(x => string.IsNullOrWhiteSpace(accountFilter) || x.Metadata.AccountName.Contains(accountFilter, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Metadata.StartTimestamp)];
        }
    }

    /// <inheritdoc />
    public ArchivedSessionInfo? GetSession(string sessionId)
    {
        if (sessionId.Contains('\0'))
        {
            return null;
        }

        var root = this.Root;
        root = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, sessionId));
        return path.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            && File.Exists(Path.Combine(path, SessionFiles.Metadata))
            ? this.ReadSession(path)
            : null;
    }

    /// <inheritdoc />
    public void RunHousekeeping()
    {
        lock (this._syncRoot)
        {
            var sessions = this.ReadSessions().OrderBy(x => x.Metadata.StartTimestamp).ToList();
            var finished = sessions.Where(x => !x.IsRunning && !this._writers.ContainsKey(x.Metadata.SessionId)).ToList();
            if (this._options.RetentionDays > 0)
            {
                var oldest = this._timeProvider.GetUtcNow().UtcDateTime.AddDays(-this._options.RetentionDays);
                foreach (var session in finished.Where(x => x.Metadata.StartTimestamp < oldest).ToList())
                {
                    if (this.Delete(session))
                    {
                        sessions.Remove(session);
                    }

                    finished.Remove(session);
                }
            }

            if (this._options.MaximumTotalSizeMb <= 0)
            {
                return;
            }

            var size = sessions.Sum(GetSize);
            foreach (var session in finished)
            {
                if (size <= this._options.MaximumTotalSizeMb * BytesPerMb)
                {
                    break;
                }

                var sessionSize = GetSize(session);
                size -= this.Delete(session) ? sessionSize : 0;
            }
        }
    }

    private static string GetFolderName(string accountName)
        => string.IsNullOrWhiteSpace(accountName) || accountName.All(x => x == '.') ? UnknownAccount
            : string.Concat(accountName.Select(x => InvalidCharacters.Contains(x) ? '_' : x));

    private static long GetSize(ArchivedSessionInfo session)
    {
        try
        {
            return new DirectoryInfo(session.DirectoryPath).EnumerateFiles().Sum(x => x.Length);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>Two sessions of an account can start in the same second.</summary>
    private string GetFreeId(string id)
    {
        var result = id;
        for (var i = 2; Directory.Exists(Path.Combine(this.Root, result)); i++)
        {
            result = $"{id}-{i}";
        }

        return result;
    }

    private void OnCompleted(string id)
    {
        this._writers.TryRemove(id, out _);
        this.RunHousekeeping();
    }

    private IEnumerable<ArchivedSessionInfo> ReadSessions()
        => Directory.Exists(this.Root)
            ? Directory.EnumerateDirectories(this.Root).SelectMany(Directory.EnumerateDirectories).Select(this.ReadSession).OfType<ArchivedSessionInfo>()
            : [];

    private ArchivedSessionInfo? ReadSession(string directory)
    {
        var id = Path.GetRelativePath(this.Root, directory).Replace(Path.DirectorySeparatorChar, '/');
        return (this._writers.GetValueOrDefault(id)?.GetMetadata() ?? SessionFiles.ReadMetadata(directory)) is { } metadata ? new(directory, metadata) : null;
    }

    private bool Delete(ArchivedSessionInfo session)
    {
        try
        {
            Directory.Delete(session.DirectoryPath, true);
            if (Path.GetDirectoryName(session.DirectoryPath) is { } account && !Directory.EnumerateFileSystemEntries(account).Any())
            {
                Directory.Delete(account);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "The session {session} can't be deleted.", session.Metadata.SessionId);
            return false;
        }
    }
}
