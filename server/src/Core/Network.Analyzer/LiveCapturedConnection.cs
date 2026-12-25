// <copyright file="LiveCapturedConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.ComponentModel;
using System.Threading;

/// <inheritdoc cref="ILiveCapturedConnection" />
public sealed class LiveCapturedConnection : ILiveCapturedConnection
{
    /// <summary>The usual number of packets which are kept.</summary>
    public const int DefaultMaximumPacketCount = 5000;

    private readonly Lock _syncRoot = new();
    private readonly PacketAnalyzer? _analyzer;
    private readonly SynchronizationContext? _uiContext;
    private readonly int? _clientVersion;
    private long _totalPacketsCaptured;

    /// <summary>Initializes a new instance of the <see cref="LiveCapturedConnection"/> class.</summary>
    /// <param name="id">The identifier of the connection.</param>
    /// <param name="name">The name to show.</param>
    /// <param name="analyzer">Knows the packets.</param>
    /// <param name="maximumPacketCount">The number of packets which are kept; if it isn't positive, <see cref="DefaultMaximumPacketCount"/>.</param>
    /// <param name="uiContext">Where the list is changed; <c>null</c> to change it directly.</param>
    /// <param name="clientVersion">The version of the client as one number, if it's known.</param>
    public LiveCapturedConnection(Guid id, string name, PacketAnalyzer? analyzer, int maximumPacketCount = DefaultMaximumPacketCount, SynchronizationContext? uiContext = null, int? clientVersion = null)
    {
        this.Id = id;
        this.Name = name;
        this.MaximumPacketCount = maximumPacketCount > 0 ? maximumPacketCount : DefaultMaximumPacketCount;
        this.StartTimestamp = DateTime.UtcNow;
        this.Timestamp = this.StartTimestamp;
        this._analyzer = analyzer;
        this._uiContext = uiContext;
        this._clientVersion = clientVersion;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public Guid Id { get; }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public BindingList<Packet> PacketList { get; } = [];

    /// <inheritdoc />
    public DateTime StartTimestamp { get; }

    /// <inheritdoc />
    public DateTime Timestamp { get; private set; }

    /// <inheritdoc />
    public int MaximumPacketCount { get; }

    /// <inheritdoc />
    public int PacketCount => this.PacketList.Count;

    /// <inheritdoc />
    public long TotalPacketsCaptured => Interlocked.Read(ref this._totalPacketsCaptured);

    /// <inheritdoc />
    public void PacketCaptured(ReadOnlySpan<byte> packet, bool sent)
    {
        var now = DateTime.UtcNow;
        var captured = new Packet(now - this.StartTimestamp, packet.ToArray(), !sent, this._analyzer, this._clientVersion);
        this.Run(() => this.Add(captured, now));
    }

    /// <inheritdoc />
    public IReadOnlyList<Packet> GetPackets()
    {
        lock (this._syncRoot)
        {
            return [.. this.PacketList];
        }
    }

    /// <summary>Tells the viewers that the connection has ended.</summary>
    public void OnDisconnected() => this.Run(() => this.RaiseChanges(DateTime.UtcNow));

    private void Run(Action action)
    {
        if (this._uiContext is { } context)
        {
#pragma warning disable VSTHRD001 // The viewer gives the context, and nobody waits for it.
            context.Post(_ => action(), null);
#pragma warning restore VSTHRD001
        }
        else
        {
            action();
        }
    }

    private void Add(Packet packet, DateTime time)
    {
        lock (this._syncRoot)
        {
            while (this.PacketList.Count >= this.MaximumPacketCount)
            {
                this.PacketList.RemoveAt(0);
            }

            this.PacketList.Add(packet);
            Interlocked.Increment(ref this._totalPacketsCaptured);
        }

        this.RaiseChanges(time);
    }

    private void RaiseChanges(DateTime time)
    {
        this.Timestamp = time;
        this.PropertyChanged?.Invoke(this, new(nameof(this.Timestamp)));
        this.PropertyChanged?.Invoke(this, new(nameof(this.PacketCount)));
    }
}
