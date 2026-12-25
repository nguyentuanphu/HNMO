// <copyright file="ArchivedSessionWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Writes the packets of a session into files. The connection never waits for it.</summary>
public sealed class ArchivedSessionWriter : IPacketCaptureSink, IAsyncDisposable
{
    /// <summary>The number of packets which can wait to be written.</summary>
    public const int QueueCapacity = 10000;

    private readonly Channel<QueuedPacket> _queue = Channel.CreateBounded<QueuedPacket>(new BoundedChannelOptions(QueueCapacity) { SingleReader = true });
    private readonly Lock _syncRoot = new();
    private readonly ArchivedSessionMetadata _metadata;
    private readonly long _maximumPartSize;
    private readonly ILogger _logger;
    private readonly Action<ArchivedSessionWriter>? _completed;
    private readonly Task _writing;
    private long _sequence;
    private long _droppedPacketCount;
    private StreamWriter? _part;
    private long _partSize;
    private Task? _completion;

    /// <summary>Initializes a new instance of the <see cref="ArchivedSessionWriter"/> class.</summary>
    /// <param name="directoryPath">The folder of the session, which exists.</param>
    /// <param name="metadata">What is known about the session.</param>
    /// <param name="maximumPartSize">The size in bytes at which a new file starts.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="completed">Is called when everything is written.</param>
    /// <param name="scheduler">Where it starts to write; <c>null</c> for the usual one.</param>
    public ArchivedSessionWriter(string directoryPath, ArchivedSessionMetadata metadata, long maximumPartSize, ILogger? logger = null, Action<ArchivedSessionWriter>? completed = null, TaskScheduler? scheduler = null)
    {
        this.DirectoryPath = directoryPath;
        this._metadata = metadata;
        this._maximumPartSize = maximumPartSize;
        this._logger = logger ?? NullLogger.Instance;
        this._completed = completed;
        SessionFiles.WriteMetadata(directoryPath, metadata);
        this._writing = Task.Factory.StartNew(this.WriteQueueAsync, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler ?? TaskScheduler.Default).Unwrap();
    }

    /// <summary>Gets the folder of the session.</summary>
    public string DirectoryPath { get; }

    /// <summary>Gets a copy of what is known about the session now.</summary>
    /// <returns>The copy.</returns>
    public ArchivedSessionMetadata GetMetadata()
    {
        lock (this._syncRoot)
        {
            return new()
            {
                SessionId = this._metadata.SessionId,
                AccountName = this._metadata.AccountName,
                CharacterNames = [.. this._metadata.CharacterNames],
                ServerId = this._metadata.ServerId,
                RunId = this._metadata.RunId,
                RemoteEndPoint = this._metadata.RemoteEndPoint,
                ClientVersion = this._metadata.ClientVersion,
                StartTimestamp = this._metadata.StartTimestamp,
                EndTimestamp = this._metadata.EndTimestamp,
                PacketCount = this._metadata.PacketCount,
                DroppedPacketCount = Interlocked.Read(ref this._droppedPacketCount),
                TotalBytes = this._metadata.TotalBytes,
                Parts = [.. this._metadata.Parts],
            };
        }
    }

    /// <summary>Notes that a character entered the game.</summary>
    /// <param name="characterName">The name of the character.</param>
    public void AddCharacterName(string characterName)
    {
        lock (this._syncRoot)
        {
            if (!this._metadata.CharacterNames.Contains(characterName))
            {
                this._metadata.CharacterNames.Add(characterName);
            }
        }
    }

    /// <summary>Notes the version of the client.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    public void SetClientVersion(byte season, byte episode)
    {
        lock (this._syncRoot)
        {
            this._metadata.ClientVersion = string.Create(CultureInfo.InvariantCulture, $"{season}.{episode}");
        }
    }

    /// <inheritdoc />
    public void PacketCaptured(ReadOnlySpan<byte> packet, bool sent)
    {
        // A packet which doesn't fit keeps its number, so that the gap can be seen.
        var sequence = Interlocked.Increment(ref this._sequence);
        if (!this._queue.Writer.TryWrite(new(DateTime.UtcNow, !sent, packet.ToArray(), sequence)))
        {
            Interlocked.Increment(ref this._droppedPacketCount);
        }
    }

    /// <summary>Writes what is left, and ends the session.</summary>
    /// <returns>A task.</returns>
    public ValueTask CompleteAsync()
    {
        lock (this._syncRoot)
        {
            return new(this._completion ??= this.CompleteCoreAsync());
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => this.CompleteAsync();

    private async Task CompleteCoreAsync()
    {
        this._queue.Writer.TryComplete();
#pragma warning disable VSTHRD003 // It runs in the background and doesn't need the caller. What follows must run outside of the caller's lock.
        await this._writing.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
#pragma warning restore VSTHRD003
        lock (this._syncRoot)
        {
            this._metadata.EndTimestamp = DateTime.UtcNow;
        }

        this.SaveMetadata();
        this._completed?.Invoke(this);
    }

    private async Task WriteQueueAsync()
    {
        try
        {
            while (await this._queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (this._queue.Reader.TryRead(out var packet))
                {
                    await this.WriteAsync(packet).ConfigureAwait(false);
                }

                await this._part!.FlushAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "The packets of the session {session} can't be written any more.", this._metadata.SessionId);
            this._queue.Writer.TryComplete();
            while (this._queue.Reader.TryRead(out _))
            {
                Interlocked.Increment(ref this._droppedPacketCount);
            }
        }

        try
        {
            await (this._part?.DisposeAsync() ?? ValueTask.CompletedTask).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            this._logger.LogError(ex, "The last packets of the session {session} can't be written.", this._metadata.SessionId);
        }
    }

    private async ValueTask WriteAsync(QueuedPacket packet)
    {
        if (this._part is null || this._partSize >= this._maximumPartSize)
        {
            await this.StartPartAsync().ConfigureAwait(false);
        }

        var ticks = Math.Max(0, (packet.Timestamp - this._metadata.StartTimestamp).Ticks);
        var line = string.Create(CultureInfo.InvariantCulture, $"{ticks};{packet.ToServer};{packet.Data.Length};{Packet.ToText(packet.Data)};{packet.Sequence}");
        await this._part!.WriteLineAsync(line).ConfigureAwait(false);
        this._partSize += line.Length + Environment.NewLine.Length;
        lock (this._syncRoot)
        {
            this._metadata.PacketCount++;
            this._metadata.TotalBytes += packet.Data.Length;
        }
    }

    private async ValueTask StartPartAsync()
    {
        if (this._part is { } last)
        {
            await last.DisposeAsync().ConfigureAwait(false);
        }

        var name = SessionFiles.GetPartName(this._metadata.Parts.Count);
        this._part = new(new FileStream(Path.Combine(this.DirectoryPath, name), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
        this._partSize = 0;
        await this._part.WriteLineAsync(SessionFiles.GetHeader(this._metadata.StartTimestamp)).ConfigureAwait(false);
        lock (this._syncRoot)
        {
            this._metadata.Parts.Add(name);
        }

        this.SaveMetadata();
    }

    private void SaveMetadata()
    {
        try
        {
            SessionFiles.WriteMetadata(this.DirectoryPath, this.GetMetadata());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogError(ex, "The information about the session {session} can't be written.", this._metadata.SessionId);
        }
    }

    private readonly record struct QueuedPacket(DateTime Timestamp, bool ToServer, byte[] Data, long Sequence);
}
