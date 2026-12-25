// <copyright file="PacketCaptureService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <inheritdoc cref="IPacketCaptureService" />
public sealed class PacketCaptureService : IPacketCaptureService
{
    private readonly Dictionary<Guid, RunningCapture> _captures = [];
    private readonly Lock _syncRoot = new();
    private readonly IEnumerable<IConnectionSource> _sources;
    private readonly PacketAnalyzerProvider _analyzers;
    private readonly ILogger<PacketCaptureService> _logger;
    private readonly Lazy<int> _maximumPacketCount;

    /// <summary>Initializes a new instance of the <see cref="PacketCaptureService"/> class.</summary>
    /// <param name="sources">The servers. They are looked up each time, because servers can come and go.</param>
    /// <param name="analyzers">Know the packets.</param>
    /// <param name="contextProvider">Gives the setting for the number of packets.</param>
    /// <param name="logger">The logger.</param>
    public PacketCaptureService(IEnumerable<IConnectionSource> sources, PacketAnalyzerProvider analyzers, IPersistenceContextProvider contextProvider, ILogger<PacketCaptureService> logger)
    {
        this._sources = sources;
        this._analyzers = analyzers;
        this._logger = logger;
        this._maximumPacketCount = new(() => this.ReadMaximumPacketCount(contextProvider));
    }

    /// <inheritdoc />
    public IReadOnlyList<ICapturedConnectionInfo> GetConnections()
    {
        List<ICapturedConnectionInfo> connections;
        lock (this._syncRoot)
        {
            connections = [.. this._sources.SelectMany(x => x.GetConnections())];
            this.RemoveDisconnected(connections);
        }

        return [.. connections.OrderBy(x => x.ServerId).ThenBy(x => x.AccountName, StringComparer.Ordinal).ThenBy(x => x.CharacterName, StringComparer.Ordinal).ThenBy(x => x.Id)];
    }

    /// <inheritdoc />
    public ILiveCapturedConnection? StartCapture(Guid connectionId)
    {
        var maximumPacketCount = this._maximumPacketCount.Value;
        lock (this._syncRoot)
        {
            if (this._captures.TryGetValue(connectionId, out var running))
            {
                running.Viewers++;
                return running.Connection;
            }

            foreach (var source in this._sources)
            {
                if (source.GetConnections().FirstOrDefault(x => x.Id == connectionId) is not { } info)
                {
                    continue;
                }

                var version = info.ClientVersion is { } value ? PacketAnalyzer.GetVersionValue(value.Season, value.Episode) : (int?)null;
                var name = info.CharacterName ?? info.AccountName ?? info.RemoteEndPoint?.ToString() ?? connectionId.ToString();
                var connection = new LiveCapturedConnection(connectionId, name, this._analyzers.GetAnalyzer(info.ServerId), maximumPacketCount, clientVersion: version);
                if (source.AttachCaptureSink(connectionId, connection))
                {
                    this._captures.Add(connectionId, new(source, connection));
                    return connection;
                }
            }

            return null;
        }
    }

    /// <inheritdoc />
    public void StopCapture(Guid connectionId)
    {
        lock (this._syncRoot)
        {
            if (this._captures.TryGetValue(connectionId, out var running) && --running.Viewers == 0)
            {
                this._captures.Remove(connectionId);
                running.Source.DetachCaptureSink(connectionId, running.Connection);
            }
        }
    }

    /// <inheritdoc />
    public bool IsCapturing(Guid connectionId)
    {
        lock (this._syncRoot)
        {
            return this._captures.ContainsKey(connectionId);
        }
    }

    /// <summary>Lets go of the packets of connections which have ended, also if nobody stopped the capture.</summary>
    private void RemoveDisconnected(List<ICapturedConnectionInfo> connections)
    {
        if (this._captures.Count == 0)
        {
            return;
        }

        var connected = connections.Where(x => x.IsConnected).Select(x => x.Id).ToHashSet();
        foreach (var (id, running) in this._captures.Where(x => !connected.Contains(x.Key)).ToList())
        {
            this._captures.Remove(id);
            running.Source.DetachCaptureSink(id, running.Connection);
            running.Connection.OnDisconnected();
        }
    }

    private int ReadMaximumPacketCount(IPersistenceContextProvider contextProvider)
    {
        try
        {
#pragma warning disable VSTHRD002 // It's read once, and off this thread, so that it can't wait for itself.
            var result = Task.Run(async () =>
            {
                using var context = contextProvider.CreateNewTypedContext(typeof(SystemConfiguration), false);
                return (await context.GetAsync<SystemConfiguration>().ConfigureAwait(false)).FirstOrDefault()?.NetworkAnalyzerLiveBufferSize;
            }).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            return result is > 0 and var count ? count : LiveCapturedConnection.DefaultMaximumPacketCount;
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "The setting for the number of captured packets can't be read. {count} are kept.", LiveCapturedConnection.DefaultMaximumPacketCount);
            return LiveCapturedConnection.DefaultMaximumPacketCount;
        }
    }

    private sealed class RunningCapture(IConnectionSource source, LiveCapturedConnection connection)
    {
        public IConnectionSource Source => source;

        public LiveCapturedConnection Connection => connection;

        public int Viewers { get; set; } = 1;
    }
}
