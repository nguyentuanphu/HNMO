// <copyright file="TestDoubles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Pipelines;
using System.Net;
using HNMO.Network;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

internal sealed class AdjustableClock : TimeProvider
{
    private DateTimeOffset _currentUtc;

    public AdjustableClock(DateTimeOffset initialUtc)
    {
        this._currentUtc = initialUtc;
    }

    public override DateTimeOffset GetUtcNow() => this._currentUtc;

    public void Advance(TimeSpan delta) => this._currentUtc = this._currentUtc.Add(delta);

    public void SetUtc(DateTimeOffset instant) => this._currentUtc = instant;
}

internal sealed record CapturedLogRecord(string Category, LogLevel Level, string FormattedMessage);

internal sealed class CapturingLoggerFactory : ILoggerFactory
{
    public ConcurrentQueue<CapturedLogRecord> Entries { get; } = new();

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this.Entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLogRecord> sink) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var text = formatter(state, exception);
            if (exception is not null)
            {
                text = $"{text} | {exception.Message}";
            }

            sink.Enqueue(new CapturedLogRecord(category, logLevel, text));
        }

        private sealed class NullScope : IDisposable
        {
            public static NullScope Instance { get; } = new();

            public void Dispose()
            {
            }
        }
    }
}

internal sealed class InMemoryPacketPipeConnection : IConnection
{
    private readonly Pipe _outboundPipe = new();
    private readonly List<byte[]> _sentFrames = [];
    private readonly object _sentLock = new();
    private bool _connected = true;

    public InMemoryPacketPipeConnection(EndPoint? remoteEndPoint = null, EndPoint? localEndPoint = null)
    {
        this.EndPoint = remoteEndPoint ?? new IPEndPoint(IPAddress.Parse("198.51.100.25"), 51000);
        this.LocalEndPoint = localEndPoint ?? new IPEndPoint(IPAddress.Parse("198.51.100.5"), 44405);
    }

    public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived;

    public event AsyncEventHandler? Disconnected;

    public Guid Id { get; } = Guid.NewGuid();

    public bool Connected => this._connected;

    public EndPoint? EndPoint { get; }

    public EndPoint? LocalEndPoint { get; }

    public PipeWriter Output => this._outboundPipe.Writer;

    public AsyncLock OutputLock { get; } = new();

    public int DisconnectCallCount { get; private set; }

    public Task BeginReceiveAsync() => Task.CompletedTask;

    public async ValueTask DisconnectAsync()
    {
        if (!this._connected)
        {
            return;
        }

        this._connected = false;
        this.DisconnectCallCount++;
        if (this.Disconnected is { } handler)
        {
            await handler.SafeInvokeAsync().ConfigureAwait(false);
        }
    }

    public void AddCaptureSink(IPacketCaptureSink sink)
    {
    }

    public void RemoveCaptureSink(IPacketCaptureSink sink)
    {
    }

    public void Dispose()
    {
        this._connected = false;
    }

    public async ValueTask PushInboundBytesAsync(byte[] bytes)
    {
        if (this.PacketReceived is { } handler)
        {
            await handler.SafeInvokeAsync(new ReadOnlySequence<byte>(bytes)).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<byte[]>> DrainSentPacketsAsync()
    {
        while (this._outboundPipe.Reader.TryRead(out var result))
        {
            var buffer = result.Buffer;
            while (buffer.Length >= 2)
            {
                var rawBytes = buffer.ToArray();
                var packetLen = rawBytes.GetPacketSize();
                if (packetLen <= 0 || packetLen > buffer.Length)
                {
                    var remaining = buffer.ToArray();
                    lock (this._sentLock)
                    {
                        this._sentFrames.Add(remaining);
                    }

                    buffer = buffer.Slice(buffer.Length);
                    break;
                }

                var frame = buffer.Slice(0, packetLen).ToArray();
                lock (this._sentLock)
                {
                    this._sentFrames.Add(frame);
                }

                buffer = buffer.Slice(packetLen);
            }

            this._outboundPipe.Reader.AdvanceTo(buffer.Start, buffer.End);
            if (buffer.Length > 0)
            {
                break;
            }
        }

        await Task.CompletedTask;
        lock (this._sentLock)
        {
            return [.. this._sentFrames];
        }
    }
}

internal static class HexPacketUtility
{
    public static byte[] ParseHex(string spacedHex)
    {
        if (string.IsNullOrWhiteSpace(spacedHex))
        {
            return [];
        }

        var parts = spacedHex.Split([' ', '-', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var bytes = new byte[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            bytes[i] = byte.Parse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }

    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        return BitConverter.ToString(bytes.ToArray()).Replace('-', ' ');
    }
}
