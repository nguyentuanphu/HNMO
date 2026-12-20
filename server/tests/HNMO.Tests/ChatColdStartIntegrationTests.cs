// <copyright file="ChatColdStartIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.ChatServer;
using HNMO.DataModel.Configuration;
using HNMO.FriendServer;
using HNMO.GameServer.RemoteView.Messenger;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Focused tests for i303 integration paths: <see cref="HNMO.FriendServer.FriendServer"/> unavailable chat room guard,
/// <see cref="ChatServerContainer"/> override/initialization guards, <see cref="ChatRoomCreatedPlugIn"/> advertised
/// address parity, and <see cref="Program.MoveSecondaryRealmPortsAsync"/> multi-realm chat port shifting.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ChatColdStartIntegrationTests
{
    private static readonly IPAddress PublicRegistered = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress Fallback = ConfigurableIpResolver.FallbackAddress;
    private static readonly IPAddress VpcLocal = IPAddress.Parse("10.0.0.5");
    private static readonly IPAddress LanLocal = IPAddress.Parse("192.168.1.20");
    private static readonly IPAddress ContainerLocal = IPAddress.Parse("172.17.0.2");
    private static readonly IPAddress InternetClient = IPAddress.Parse("198.51.100.77");
    private static readonly IPAddress LanClient = IPAddress.Parse("192.168.1.33");

    /// <summary>
    /// Verifies that <see cref="HNMO.FriendServer.FriendServer.CreateChatRoomAsync"/> returns cleanly without registering
    /// clients or notifying game servers when the chat server returns the unavailable sentinel room id.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task FriendServerCreateChatRoomReturnsCleanlyWhenChatServerUnavailableAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var alice = context.CreateNew<HNMO.DataModel.Entities.Character>();
        alice.Name = "Alice";
        var bob = context.CreateNew<HNMO.DataModel.Entities.Character>();
        bob.Name = "Bob";

        var chatServer = new Mock<IChatServer>();
        chatServer.Setup(c => c.CreateChatRoomAsync()).ReturnsAsync(ushort.MaxValue);

        var notifier = new Mock<IFriendNotifier>();
        var friendServer = new HNMO.FriendServer.FriendServer(notifier.Object, chatServer.Object, persistence, NullLogger<HNMO.FriendServer.FriendServer>.Instance);

        await friendServer.PlayerEnteredGameAsync(1, alice.Id, alice.Name).ConfigureAwait(false);
        await friendServer.PlayerEnteredGameAsync(1, bob.Id, bob.Name).ConfigureAwait(false);
        await friendServer.FriendRequestAsync(alice.Name, bob.Name).ConfigureAwait(false);
        await friendServer.FriendResponseAsync(bob.Name, alice.Name, true).ConfigureAwait(false);

        Assert.DoesNotThrowAsync(async () => await friendServer.CreateChatRoomAsync(alice.Name, bob.Name).ConfigureAwait(false));
        chatServer.Verify(c => c.RegisterClientAsync(It.IsAny<ushort>(), It.IsAny<string>()), Times.Never);
        notifier.Verify(n => n.ChatRoomCreatedAsync(It.IsAny<int>(), It.IsAny<ChatServerAuthenticationInfo>(), It.IsAny<string>()), Times.Never);
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerContainer"/> respects <see cref="ChatServerContainer.ShouldStartGameServersOverride"/>
    /// in <c>StartListenersAsync</c> and skips starting uninitialized chat servers cleanly.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChatServerContainerGuardsOverrideAndUninitializedSettingsAndLogsBindFailureAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var setup = new SetupService(persistence, plugIns);
        var logger = new RecordingLogger<ChatServerContainer>();

        using var uninitChat = new ChatServer(new LoopbackIpResolver(), NullLoggerFactory.Instance, plugIns);
        var container = new ChatServerContainer(uninitChat, persistence, setup, logger)
        {
            ShouldStartGameServersOverride = () => false,
        };

        await container.RestartAllAsync(false).ConfigureAwait(false);
        Assert.That(uninitChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error), Is.False);

        // Now allow start with no definition in DB: StartListenersAsync must skip uninitialized ChatServer without error.
        container.ShouldStartGameServersOverride = () => true;
        await container.RestartAllAsync(false).ConfigureAwait(false);
        Assert.That(uninitChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error), Is.False);

        // Now seed a ChatServerDefinition on an already-bound port and verify StartInnerAsync logs an Error.
        using var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;
        using (var init = persistence.CreateNewContext())
        {
            var client = init.CreateNew<GameClientDefinition>();
            client.Season = 6;
            client.Episode = 3;
            var ep = init.CreateNew<HNMO.DataModel.Configuration.ChatServerEndpoint>();
            ep.NetworkPort = busyPort;
            ep.Client = client;
            var def = init.CreateNew<ChatServerDefinition>();
            def.ServerId = 0;
            def.Description = "Test Chat";
            def.Endpoints.Add(ep);
            await init.SaveChangesAsync().ConfigureAwait(false);
        }

        using var failingChat = new ChatServer(new LoopbackIpResolver(), NullLoggerFactory.Instance, plugIns);
        var failingLogger = new RecordingLogger<ChatServerContainer>();
        var failingContainer = new ChatServerContainer(failingChat, persistence, setup, failingLogger)
        {
            ShouldStartGameServersOverride = () => true,
        };

        await failingContainer.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(failingChat.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(failingLogger.Entries.Any(e => e.Level == LogLevel.Error), Is.True, "StartInnerAsync must log an error when ChatServer fails to reach Started state.");
    }

    /// <summary>
    /// Verifies <see cref="ChatRoomCreatedPlugIn.ResolveHostAddress"/> parity across loopback, gateway internet,
    /// gateway loopback/relay, gateway LAN, container mode, and gateway fallback address.
    /// </summary>
    [Test]
    public void ChatRoomCreatedPlugInResolveHostAddressMatchesPolicyAndNeverLeaksPrivateIp()
    {
        static bool FakeSameHost(IPAddress addr) => addr.Equals(Fallback) || IPAddress.IsLoopback(addr) || addr.Equals(LanLocal);

        Assert.Multiple(() =>
        {
            // Loopback mode
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), IPAddress.Loopback, IPAddress.Loopback, gatewayMode: false, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));

            // Gateway internet with real public IP
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(PublicRegistered.ToString()));

            // Gateway loopback / relay (public IP and fallback both echo 127.0.0.1)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), IPAddress.Loopback, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), IPAddress.Loopback, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo("127.0.0.1"));

            // Gateway LAN (public IP and fallback both echo LAN NIC IP)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), LanLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(LanLocal.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), LanLocal, LanClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.EqualTo(LanLocal.ToString()));

            // Container mode never echoes container-local address
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(PublicRegistered.ToString(), ContainerLocal, LanClient, gatewayMode: true, inContainer: true, FakeSameHost),
                Is.EqualTo(PublicRegistered.ToString()));
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), ContainerLocal, LanClient, gatewayMode: false, inContainer: true, FakeSameHost),
                Is.EqualTo(Fallback.ToString()));

            // Gateway fallback address refuses public internet client (no VPC IP or 127.127.127.127 leak)
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.Null);
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, InternetClient, gatewayMode: true, inContainer: true, FakeSameHost),
                Is.Null);
            Assert.That(
                ChatRoomCreatedPlugIn.ResolveHostAddress(Fallback.ToString(), VpcLocal, null, gatewayMode: true, inContainer: false, FakeSameHost),
                Is.Null);
        });
    }

    /// <summary>
    /// Verifies that <see cref="Program.MoveSecondaryRealmPortsAsync"/> shifts default chat port 45980 even when
    /// ConnectServerDefinition is already shifted off 44406, and never double-shifts already-shifted chat ports.
    /// </summary>
    /// <param name="offset">The realm port offset (100 s9, 200 arena, 300 classic).</param>
    /// <returns>The async task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonNinePortOffset)]
    [TestCase(HnmoSeasonInstance.ArenaPortOffset)]
    [TestCase(HnmoSeasonInstance.ClassicPortOffset)]
    public async Task MoveSecondaryRealmPortsShiftsChatPortIndependentlyWithoutDoubleShiftAsync(int offset)
    {
        var db = new FakeRealmPortsDb(connectPort: 44406 + offset, gamePort: 45901 + offset, chatPort: Program.DefaultChatServerPort);
        await using var conn = new FakeDbConnection(db);

        var first = await Program.MoveSecondaryRealmPortsAsync(conn, offset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(first.ShiftedConnectAndGame, Is.False);
            Assert.That(first.ShiftedChatEndpoints, Is.EqualTo(1));
            Assert.That(db.ConnectPort, Is.EqualTo(44406 + offset));
            Assert.That(db.GamePort, Is.EqualTo(45901 + offset));
            Assert.That(db.ChatPort, Is.EqualTo(Program.DefaultChatServerPort + offset));
            Assert.That(db.Commits, Is.EqualTo(1));
        });

        var second = await Program.MoveSecondaryRealmPortsAsync(conn, offset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(second.ShiftedConnectAndGame, Is.False);
            Assert.That(second.ShiftedChatEndpoints, Is.Zero);
            Assert.That(db.ChatPort, Is.EqualTo(Program.DefaultChatServerPort + offset), "Must never double-shift already-shifted chat port.");
            Assert.That(db.Commits, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Verifies that when ConnectServerDefinition is at 44406 and ChatServerEndpoint is already shifted,
    /// Connect/Game shift while ChatServerEndpoint is not double-shifted.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task MoveSecondaryRealmPortsDoesNotDoubleShiftChatWhenConnectIsDefaultAsync()
    {
        var db = new FakeRealmPortsDb(connectPort: 44406, gamePort: 45901, chatPort: 46080);
        await using var conn = new FakeDbConnection(db);

        var result = await Program.MoveSecondaryRealmPortsAsync(conn, HnmoSeasonInstance.SeasonNinePortOffset).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.ShiftedConnectAndGame, Is.True);
            Assert.That(result.ShiftedChatEndpoints, Is.Zero);
            Assert.That(db.ConnectPort, Is.EqualTo(44506));
            Assert.That(db.GamePort, Is.EqualTo(46001));
            Assert.That(db.ChatPort, Is.EqualTo(46080));
            Assert.That(db.Commits, Is.EqualTo(1));
        });
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class FakeRealmPortsDb(int connectPort, int gamePort, int chatPort)
    {
        public int ConnectPort { get; set; } = connectPort;

        public int GamePort { get; set; } = gamePort;

        public int ChatPort { get; set; } = chatPort;

        public int Commits { get; set; }
    }

    private sealed class FakeDbConnection(FakeRealmPortsDb db) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Open;

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "1.0";

        public override ConnectionState State => this._state;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => this._state = ConnectionState.Closed;

        public override void Open() => this._state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeDbTransaction(this, db);

        protected override DbCommand CreateDbCommand() => new FakeDbCommand(this, db);
    }

    private sealed class FakeDbTransaction(FakeDbConnection connection, FakeRealmPortsDb db) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => db.Commits++;

        public override void Rollback()
        {
        }
    }

    private sealed class FakeDbCommand(FakeDbConnection connection, FakeRealmPortsDb db) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout { get; set; }

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = connection;

        protected override DbParameterCollection DbParameterCollection => this._parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override int ExecuteNonQuery()
        {
            var offset = Convert.ToInt32(this.GetParam("offset"), System.Globalization.CultureInfo.InvariantCulture);
            if (this.CommandText.Contains("ConnectServerDefinition", StringComparison.Ordinal))
            {
                db.ConnectPort += offset;
                db.GamePort += offset;
                return 2;
            }

            if (this.CommandText.Contains("ChatServerEndpoint", StringComparison.Ordinal))
            {
                var chatPort = Convert.ToInt32(this.GetParam("chatPort"), System.Globalization.CultureInfo.InvariantCulture);
                if (db.ChatPort == chatPort)
                {
                    db.ChatPort += offset;
                    return 1;
                }

                return 0;
            }

            return 0;
        }

        public override object? ExecuteScalar()
        {
            var port = Convert.ToInt32(this.GetParam("port"), System.Globalization.CultureInfo.InvariantCulture);
            return db.ConnectPort == port ? 1L : 0L;
        }

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new FakeDbParameter();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();

        private object? GetParam(string name) =>
            this._parameters.Cast<DbParameter>().First(p => string.Equals(p.ParameterName, name, StringComparison.Ordinal)).Value;
    }

    private sealed class FakeDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }

        public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;

        public override bool IsNullable { get; set; }

        [AllowNull]
        public override string ParameterName { get; set; } = string.Empty;

        public override int Size { get; set; }

        [AllowNull]
        public override string SourceColumn { get; set; } = string.Empty;

        public override bool SourceColumnNullMapping { get; set; }

        public override object? Value { get; set; }

        public override void ResetDbType()
        {
        }
    }

    private sealed class FakeParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];

        public override int Count => this._items.Count;

        public override object SyncRoot => ((ICollection)this._items).SyncRoot;

        public override int Add(object value)
        {
            this._items.Add((DbParameter)value);
            return this._items.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (var v in values)
            {
                this.Add(v!);
            }
        }

        public override void Clear() => this._items.Clear();

        public override bool Contains(object value) => this._items.Contains((DbParameter)value);

        public override bool Contains(string value) => this.IndexOf(value) >= 0;

        public override void CopyTo(Array array, int index) => ((ICollection)this._items).CopyTo(array, index);

        public override IEnumerator GetEnumerator() => this._items.GetEnumerator();

        public override int IndexOf(object value) => this._items.IndexOf((DbParameter)value);

        public override int IndexOf(string parameterName) => this._items.FindIndex(p => p.ParameterName == parameterName);

        public override void Insert(int index, object value) => this._items.Insert(index, (DbParameter)value);

        public override void Remove(object value) => this._items.Remove((DbParameter)value);

        public override void RemoveAt(int index) => this._items.RemoveAt(index);

        public override void RemoveAt(string parameterName)
        {
            var idx = this.IndexOf(parameterName);
            if (idx >= 0)
            {
                this._items.RemoveAt(idx);
            }
        }

        protected override DbParameter GetParameter(int index) => this._items[index];

        protected override DbParameter GetParameter(string parameterName) => this._items[this.IndexOf(parameterName)];

        protected override void SetParameter(int index, DbParameter value) => this._items[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value) => this._items[this.IndexOf(parameterName)] = value;
    }
}
