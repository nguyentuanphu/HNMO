// <copyright file="NetworkObservationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.IO;
using System.Net;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Analyzer.Archive;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <see cref="NetworkObservationHandler"/> and <see cref="NetworkObservationExtensions"/>.</summary>
[TestFixture]
internal sealed class NetworkObservationTests : GameServerTestBase
{
    private static readonly IPEndPoint Address = new(IPAddress.Parse("192.0.2.7"), 4000);

    private string _folder = null!;

    /// <summary>Chooses a folder.</summary>
    [SetUp]
    public void SetUpFolder() => this._folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "captures-" + Guid.NewGuid());

    /// <summary>Deletes the folder.</summary>
    [TearDown]
    public void TearDownFolder()
    {
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    /// <summary>From the login until the end, the packets of a player are written.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArchiveAsync()
    {
        var archive = this.CreateArchive(true);
        var (server, player, connection) = await this.ConnectAsync(archive).ConfigureAwait(false);
        await using (server.ConfigureAwait(false))
        {
            Assert.That(connection.Sinks, Is.Empty);
            Assert.That(archive.GetSessions(), Is.Empty);

            await LogInAsync(player).ConfigureAwait(false);
            connection.Sinks.Single().PacketCaptured([0xC1, 3, 0], true);
            var session = archive.GetSessions().Single();
            Assert.That(session.IsRunning);
            Assert.That((session.Metadata.AccountName, session.Metadata.ServerId, session.Metadata.RemoteEndPoint, session.Metadata.ClientVersion), Is.EqualTo(("login", 7, "192.0.2.7:4000", "6.3")));
            player.ClientVersion = new(106, 3, ClientLanguage.English);
            Assert.That(archive.GetSessions().Single().Metadata.ClientVersion, Is.EqualTo("106.3"));

            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            var character = this.World.Character();
            character.Name = "Hero";
            Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false));
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(archive.GetSessions().Single().Metadata.CharacterNames, Is.EqualTo(new[] { "Hero" }));
            Assert.That(connection.Sinks, Has.Count.EqualTo(1));

            await server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
            Assert.That(connection.Sinks, Is.Empty);
            session = archive.GetSessions().Single();
            Assert.That(session.IsRunning, Is.False);
            Assert.That(session.Metadata.PacketCount, Is.EqualTo(1));
        }
    }

    /// <summary>The server ends only when the packets are written.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndWaitsForTheArchiveAsync()
    {
        Directory.CreateDirectory(this._folder);
        var scheduler = new WaitingScheduler();
        var writer = new ArchivedSessionWriter(this._folder, new() { StartTimestamp = DateTime.UtcNow }, 1000, scheduler: scheduler);
        var (server, player, _) = await this.ConnectAsync(new SlowArchive(writer)).ConfigureAwait(false);
        await using (server.ConfigureAwait(false))
        {
            await LogInAsync(player).ConfigureAwait(false);
            var end = server.ShutdownAsync().AsTask();
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(end.IsCompleted, Is.False);
            Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopping));
            scheduler.Run();
            await end.WaitAsync(Limit).ConfigureAwait(false);
            Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        }
    }

    /// <summary>When a server starts, the sessions which it left open end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAfterACrashAsync()
    {
        var before = this.CreateArchive(true);
        var (crashed, other) = (before.BeginSession("crashed", 7, null)!, before.BeginSession("other", 8, null)!);
        await using (crashed.ConfigureAwait(false))
        {
            await using (other.ConfigureAwait(false))
            {
                var archive = this.CreateArchive(true);
                var server = this.CreateServer(this.CreateDefinition(7), archive);
                await using (server.ConfigureAwait(false))
                {
                    Assert.That(archive.GetSessions().Select(x => x.IsRunning), Is.All.True);
                    await server.StartAsync().ConfigureAwait(false);
                    Assert.That(archive.GetSessions().Where(x => x.IsRunning).Select(x => x.Metadata.AccountName), Is.EqualTo(new[] { "other" }));
                }
            }
        }
    }

    /// <summary>If the archive is off, nothing is written.</summary>
    /// <param name="hasArchive">Whether there is an archive.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArchiveIsOffAsync([Values] bool hasArchive)
    {
        var (server, player, connection) = await this.ConnectAsync(hasArchive ? this.CreateArchive(false) : null).ConfigureAwait(false);
        await using (server.ConfigureAwait(false))
        {
            await LogInAsync(player).ConfigureAwait(false);
            Assert.That(connection.Sinks, Is.Empty);
            Assert.That(Directory.Exists(this._folder), Is.False);
        }
    }

    /// <summary>The server knows its connections, and gives their packets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectionsAsync()
    {
        var (server, player, connection) = await this.ConnectAsync(null).ConfigureAwait(false);
        await using (server.ConfigureAwait(false))
        {
            var info = server.GetConnections().Single();
            Assert.That((info.Id, info.RemoteEndPoint, info.AccountName, info.CharacterName, info.ServerId, info.IsConnected), Is.EqualTo((connection.Id, Address, (string?)null, (string?)null, 7, true)));
            Assert.That(info.ClientVersion, Is.EqualTo(((byte)6, (byte)3)));
            await LogInAsync(player).ConfigureAwait(false);
            Assert.That(info.AccountName, Is.EqualTo("login"));

            var service = new PacketCaptureService([server], new(), new InMemoryPersistenceContextProvider(), NullLogger<PacketCaptureService>.Instance);
            var capture = service.StartCapture(connection.Id)!;
            Assert.That(connection.Sinks, Is.EqualTo(new[] { capture }));
            Assert.That(capture.Name, Is.EqualTo("login"));
            service.StopCapture(connection.Id);
            Assert.That(connection.Sinks, Is.Empty);
            Assert.That(service.StartCapture(Guid.NewGuid()), Is.Null);

            await connection.DisconnectAsync().ConfigureAwait(false);
            Assert.That(server.GetConnections(), Is.Empty);
            Assert.That(server.AttachCaptureSink(connection.Id, capture), Is.False);
            Assert.DoesNotThrow(() => server.DetachCaptureSink(connection.Id, capture));
        }
    }

    /// <summary>A connection which ends before anybody watches it isn't kept.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EarlyEndAsync()
    {
        var connection = new TestConnection(Address);
        var player = new RemotePlayer(this.Server.Context, connection, new(6, 3, ClientLanguage.English));
        var handler = new NetworkObservationHandler(1, null, NullLogger.Instance);
        await using (player.ConfigureAwait(false))
        {
            var other = new TestConnection(Address);
            var second = new RemotePlayer(this.Server.Context, other, new(6, 3, ClientLanguage.English));
            await using (second.ConfigureAwait(false))
            {
                handler.Watch(second);
                Assert.That(handler.GetConnections().Select(x => x.Id), Is.EqualTo(new[] { other.Id }));
                await other.DisconnectAsync().ConfigureAwait(false);
                Assert.That(handler.GetConnections(), Is.Empty);
                handler.Watch(second);
                Assert.That(handler.GetConnections(), Is.Empty);
            }
        }
    }

    /// <summary>The settings come from their section, and everything is there once.</summary>
    [Test]
    public void Services()
    {
        var configuration = new ConfigurationManager { ["NetworkObservation:ArchiveEnabled"] = "true", ["NetworkObservation:ArchivePath"] = "here", ["NetworkObservation:RetentionDays"] = "4" };
        using var services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider())
            .AddNetworkObservation(configuration)
            .BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<NetworkObservationOptions>>().Value;
        Assert.That((options.ArchiveEnabled, options.ArchivePath, options.MaximumSessionSizeMb, options.RetentionDays), Is.EqualTo((true, "here", 50, 4)));
        Assert.That(services.GetRequiredService<IPacketArchive>(), Is.TypeOf<PacketArchive>().And.SameAs(services.GetRequiredService<IPacketArchive>()));
        Assert.That(services.GetRequiredService<IPacketArchive>().IsEnabled);
        Assert.That(services.GetRequiredService<IPacketCaptureService>(), Is.TypeOf<PacketCaptureService>().And.SameAs(services.GetRequiredService<IPacketCaptureService>()));
        Assert.That(services.GetRequiredService<PacketAnalyzerProvider>(), Is.SameAs(services.GetRequiredService<PacketAnalyzerProvider>()));
    }

    private static async Task LogInAsync(Player player)
    {
        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login", LanguageIsoCode = "en" };
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false));
    }

    private PacketArchive CreateArchive(bool isEnabled) => new(Options.Create(new NetworkObservationOptions { ArchiveEnabled = isEnabled, ArchivePath = this._folder }), NullLogger<PacketArchive>.Instance);

    private async Task<(GameServer Server, RemotePlayer Player, TestConnection Connection)> ConnectAsync(IPacketArchive? archive)
    {
        var server = this.CreateServer(this.CreateDefinition(7), archive);
        var listener = new FakeListener([]);
        server.AddListener(listener);
        await server.StartAsync().ConfigureAwait(false);
        var connection = new TestConnection(Address);
        var player = new RemotePlayer(server.Context, connection, new(6, 3, ClientLanguage.English));
        await listener.ConnectAsync(player).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        return (server, player, connection);
    }

    private sealed class SlowArchive(ArchivedSessionWriter writer) : IPacketArchive
    {
        public bool IsEnabled => true;

        public void EndInterruptedSessions(int serverId) => throw new InvalidOperationException("The server starts nevertheless.");

        public ArchivedSessionWriter BeginSession(string accountName, int serverId, EndPoint? remoteEndPoint) => writer;

        public IReadOnlyList<ArchivedSessionInfo> GetSessions(string? accountFilter = null) => [];

        public ArchivedSessionInfo? GetSession(string sessionId) => null;

        public void RunHousekeeping()
        {
        }
    }

    private sealed class WaitingScheduler : TaskScheduler
    {
        private readonly List<Task> _tasks = [];

        public void Run() => this._tasks.ForEach(x => this.TryExecuteTask(x));

        protected override IEnumerable<Task> GetScheduledTasks() => this._tasks;

        protected override void QueueTask(Task task) => this._tasks.Add(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
    }
}
