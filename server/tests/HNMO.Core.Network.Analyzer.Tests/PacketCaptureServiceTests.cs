// <copyright file="PacketCaptureServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Tests;

using System.Net;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="PacketCaptureService"/> and <see cref="LiveCapturedConnection"/>.</summary>
[TestFixture]
internal class PacketCaptureServiceTests
{
    [Test]
    public void ViewersShareACapture()
    {
        var (source, connection) = (new Source(), new Connection { CharacterName = "Hero" });
        source.Connections.Add(connection);
        var service = Create(new Source(), source);
        var first = service.StartCapture(connection.Id);
        Assert.That(first?.Name, Is.EqualTo("Hero"));
        Assert.That(first!.Id, Is.EqualTo(connection.Id));
        Assert.That(service.StartCapture(connection.Id), Is.SameAs(first));
        Assert.That(source.Sinks, Is.EqualTo(new[] { first }));
        service.StopCapture(connection.Id);
        Assert.That(service.IsCapturing(connection.Id));
        Assert.That(source.Sinks, Has.Count.EqualTo(1));
        service.StopCapture(connection.Id);
        Assert.That(service.IsCapturing(connection.Id), Is.False);
        Assert.That(source.Sinks, Is.Empty);
        service.StopCapture(connection.Id);
        Assert.That(service.StartCapture(connection.Id), Is.Not.SameAs(first));
    }

    [Test]
    public void UnknownConnection()
    {
        var service = Create(new Source());
        var id = Guid.NewGuid();
        Assert.That(service.StartCapture(id), Is.Null);
        Assert.That(service.IsCapturing(id), Is.False);
    }

    [Test]
    public void ConnectionWhichEndsMeanwhile()
    {
        var source = new Source { CanAttach = false };
        source.Connections.Add(new());
        var service = Create(source);
        Assert.That(service.StartCapture(source.Connections[0].Id), Is.Null);
        Assert.That(service.IsCapturing(source.Connections[0].Id), Is.False);
    }

    [Test]
    public void DisconnectedCapturesAreForgotten([Values] bool isGone)
    {
        var source = new Source();
        source.Connections.AddRange([new(), new()]);
        var (ended, other) = (source.Connections[0], source.Connections[1]);
        var service = Create(source);
        var capture = service.StartCapture(ended.Id)!;
        service.StartCapture(other.Id);
        var changes = new List<string?>();
        capture.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        ended.IsConnected = false;
        if (isGone)
        {
            source.Connections.Remove(ended);
        }

        Assert.That(service.GetConnections(), Has.Count.EqualTo(isGone ? 1 : 2));
        Assert.That(service.IsCapturing(ended.Id), Is.False);
        Assert.That(service.IsCapturing(other.Id));
        Assert.That(source.Sinks, Has.Count.EqualTo(1));
        Assert.That(changes, Is.EqualTo(new[] { "Timestamp", "PacketCount" }));
    }

    [Test]
    public void OrderOfConnections()
    {
        var (first, second) = (new Source(), new Source());
        first.Connections.AddRange([new() { ServerId = 1 }, new() { AccountName = "b", CharacterName = "a" }, new() { AccountName = "a", CharacterName = "b" }]);
        second.Connections.AddRange([new() { AccountName = "a", CharacterName = "a", Id = new Guid(2, 0, 0, new byte[8]) }, new() { AccountName = "a", CharacterName = "a", Id = new Guid(1, 0, 0, new byte[8]) }]);
        Assert.That(
            Create(first, second).GetConnections(),
            Is.EqualTo(new[] { second.Connections[1], second.Connections[0], first.Connections[2], first.Connections[1], first.Connections[0] }));
    }

    [TestCase(null, 5000)]
    [TestCase(0, 5000)]
    [TestCase(-1, 5000)]
    [TestCase(1, 1)]
    [TestCase(70, 70)]
    public async Task NumberOfPacketsAsync(int? setting, int expected)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (setting is { } value)
        {
            using var context = provider.CreateNewContext();
            context.CreateNew<SystemConfiguration>().NetworkAnalyzerLiveBufferSize = value;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(StartCapture(provider).MaximumPacketCount, Is.EqualTo(expected));
    }

    [Test]
    public void NumberOfPacketsWithoutStorage() => Assert.That(StartCapture(null!).MaximumPacketCount, Is.EqualTo(5000));

    [Test]
    public void VersionOfTheClient()
    {
        var source = new Source();
        source.Connections.AddRange([new() { ClientVersion = (0, 75) }, new()]);
        var service = Create(source);
        byte[] login = [0xC3, 0x31, 0xF1, 1, .. new byte[0x2D]];
        var names = source.Connections.Select(x =>
        {
            var capture = service.StartCapture(x.Id)!;
            capture.PacketCaptured(login, false);
            return capture.GetPackets()[0].Name;
        }).ToList();
        Assert.That(names[0], Is.EqualTo("Login075"));
        Assert.That(names[1], Is.Not.EqualTo("Login075"));
    }

    [Test]
    public void OldPacketsGo()
    {
        var connection = new LiveCapturedConnection(Guid.NewGuid(), "Test", null, 2);
        var data = new byte[] { 0xC1, 4, 0, 1 };
        for (byte i = 1; i <= 3; i++)
        {
            data[3] = i;
            connection.PacketCaptured(data, true);
        }

        Assert.That(connection.PacketList.Select(x => x.SubCode), Is.EqualTo(new[] { 2, 3 }));
        Assert.That(connection.GetPackets(), Is.EqualTo(connection.PacketList));
        Assert.That(connection.PacketCount, Is.EqualTo(2));
        Assert.That(connection.TotalPacketsCaptured, Is.EqualTo(3));
        Assert.That(connection.PacketList[0].Timestamp, Is.GreaterThanOrEqualTo(TimeSpan.Zero).And.LessThan(TimeSpan.FromMinutes(1)));
        Assert.That(connection.StartTimestamp.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public void ContextOfTheViewer()
    {
        var context = new WaitingContext();
        var connection = new LiveCapturedConnection(Guid.NewGuid(), "Test", null, 0, context);
        Assert.That(connection.MaximumPacketCount, Is.EqualTo(5000));
        connection.PacketCaptured([0xC1, 3, 0], true);
        Assert.That(connection.PacketList, Is.Empty);
        context.Run();
        Assert.That(connection.PacketList, Has.Count.EqualTo(1));
    }

    private static PacketCaptureService Create(params Source[] sources) => new(sources, new(), new InMemoryPersistenceContextProvider(), NullLogger<PacketCaptureService>.Instance);

    private static ILiveCapturedConnection StartCapture(IPersistenceContextProvider provider)
    {
        var source = new Source();
        source.Connections.Add(new());
        return new PacketCaptureService([source], new(), provider, NullLogger<PacketCaptureService>.Instance).StartCapture(source.Connections[0].Id)!;
    }

    private sealed class Connection : ICapturedConnectionInfo
    {
        public Guid Id { get; init; } = Guid.NewGuid();

        public EndPoint? RemoteEndPoint => null;

        public string? AccountName { get; init; }

        public string? CharacterName { get; init; }

        public int ServerId { get; init; }

        public (byte Season, byte Episode)? ClientVersion { get; init; }

        public bool IsConnected { get; set; } = true;
    }

    private sealed class Source : IConnectionSource
    {
        public List<Connection> Connections { get; } = [];

        public List<IPacketCaptureSink> Sinks { get; } = [];

        public bool CanAttach { get; init; } = true;

        public IEnumerable<ICapturedConnectionInfo> GetConnections() => this.Connections;

        public bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
        {
            if (this.CanAttach)
            {
                this.Sinks.Add(sink);
            }

            return this.CanAttach;
        }

        public void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink) => this.Sinks.Remove(sink);
    }

    private sealed class WaitingContext : SynchronizationContext
    {
        private readonly List<Action> _actions = [];

        public override void Post(SendOrPostCallback d, object? state) => this._actions.Add(() => d(state));

        public void Run() => this._actions.ForEach(x => x());
    }
}
