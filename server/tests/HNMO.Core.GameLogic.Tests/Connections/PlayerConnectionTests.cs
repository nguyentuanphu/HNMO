// <copyright file="PlayerConnectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Connections;

using System.Buffers;
using System.IO.Pipelines;
using System.Threading;
using HNMO.Core.Network.Tests;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests that a player and the connection of its client end together, also if the client doesn't answer.</summary>
[TestFixture]
internal class PlayerConnectionTests
{
    // Shorter than the time of a send, so that the real time can't end it.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    private ManualTimerProvider _time = null!;
    private PlayerWorld _world = null!;
    private DuplexPipe _pipe = null!;
    private Connection _connection = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;
    private PlayerConnection _link = null!;
    private TaskCompletionSource _left = null!;
    private int _closings;

    /// <summary>Lets a player with a client into the world. The client takes 8 bytes without reading.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._time = new();
        this._world = new();
        this._pipe = new(new PipeOptions(pauseWriterThreshold: 8, resumeWriterThreshold: 4, useSynchronizationContext: false));
        this._connection = new(this._pipe, null, null, NullLogger<Connection>.Instance, idleTimeout: TimeSpan.FromSeconds(120), timeProvider: this._time);
        (this._player, this._views) = await this._world.EnterAsync().ConfigureAwait(false);
        this._link = new(this._player, this._connection);
        this._left = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._closings = 0;
        this._player.PlayerDisconnected += _ =>
        {
            this._left.TrySetResult();
            return default;
        };
        this._connection.Disconnected += () =>
        {
            Interlocked.Increment(ref this._closings);
            return default;
        };
    }

    /// <summary>Closes what is left.</summary>
    [TearDown]
    public async Task TearDownAsync() => await this._link.DisposeAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);

    /// <summary>A client which has gone silent loses its place in the world.</summary>
    [Test]
    public async Task SilentAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        var lastSign = this._player.LastSignOfLife;
        this.Advance(60);
        Assert.That(await this.ReadAsync().ConfigureAwait(false), Is.EqualTo(new byte[] { 0xC1, 0x03, 0x71 }));
        Assert.That((this._player.CurrentMap, this._connection.Connected), Is.EqualTo((this._world.FirstMap, true)));
        this.Advance(60);
        await this.ExpectLeftAsync().ConfigureAwait(false);
        Assert.That(this._player.LastSignOfLife, Is.EqualTo(lastSign));
    }

    /// <summary>A client which answers stays, and its answer is a sign of life.</summary>
    [Test]
    public async Task AnswerAsync()
    {
        this._connection.PacketReceived += async _ => await this._player.HandlePacketExclusiveAsync(() => new PingAction().PingAsync(this._player, 0, 0)).ConfigureAwait(false);
        _ = this._connection.BeginReceiveAsync();
        for (var i = 0; i < 3; i++)
        {
            this.Advance(100);
            await this.ReadAsync().ConfigureAwait(false);
            await this._pipe.ReceivePipe.Writer.WriteAsync(new byte[] { 0xC1, 0x03, 0x71 }).ConfigureAwait(false);
            Assert.That(() => this._player.LastSignOfLife, Is.EqualTo(this._world.Clock.UtcNow).After(10_000, 5));
        }

        Assert.That((this._connection.Connected, this._left.Task.IsCompleted), Is.EqualTo((true, false)));
    }

    /// <summary>A packet which waits for the view of a client that doesn't read holds the turn of the player, but not forever.</summary>
    [Test]
    public async Task WaitingViewAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        this._views.OnMessage = () => this._connection.SendAsync(() =>
        {
            this._connection.Output.GetSpan(8)[0] = 0xC1;
            return 8;
        });
        var packet = this._player.HandlePacketExclusiveAsync(() => this._views.ShowMessageAsync("Hello", default)).AsTask();
        var second = this._player.HandlePacketExclusiveAsync(() => this._views.ShowMessageAsync("Hello", default)).AsTask();
        this.Advance(4.9);
        Assert.That((packet.IsCompleted, second.IsCompleted, this._connection.Connected), Is.EqualTo((false, false, true)));
        this.Advance(0.1);
        await Task.WhenAll(packet, second).WaitAsync(Patience).ConfigureAwait(false);
        await this.ExpectLeftAsync().ConfigureAwait(false);
    }

    /// <summary>When the client hangs up while a packet waits for it, the player leaves at once.</summary>
    [Test]
    public async Task HangUpWhileWaitingAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        var packet = this._player.HandlePacketExclusiveAsync(() => this._connection.SendAsync(() =>
        {
            this._connection.Output.GetSpan(8)[0] = 0xC1;
            return 8;
        })).AsTask();
        Assert.That(packet.IsCompleted, Is.False);
        await this._pipe.ReceivePipe.Writer.CompleteAsync().ConfigureAwait(false);
        await packet.WaitAsync(Patience).ConfigureAwait(false);
        await this.ExpectLeftAsync().ConfigureAwait(false);
    }

    /// <summary>The connection closes when the game takes the player out, also from inside of a packet.</summary>
    /// <param name="isInsidePacket">Whether a packet does it.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GameEndsItAsync(bool isInsidePacket)
    {
        _ = this._connection.BeginReceiveAsync();
        var leaving = isInsidePacket ? this._player.HandlePacketExclusiveAsync(this._player.DisconnectAsync) : this._player.DisconnectAsync();
        await leaving.AsTask().WaitAsync(Patience).ConfigureAwait(false);
        await this.ExpectLeftAsync().ConfigureAwait(false);
    }

    /// <summary>Both can end at the same time without waiting for each other.</summary>
    [Test]
    public async Task BothAtOnceAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        await Task.WhenAll(Task.Run(this._connection.DisconnectAsync), Task.Run(() => this._player.DisconnectAsync().AsTask()), Task.Run(() => this._link.DisposeAsync().AsTask()))
            .WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(() => (this._player.CurrentMap, this._connection.Connected), Is.EqualTo(((GameMap?)null, false)).After(10_000, 5));
    }

    /// <summary>The end closes the connection, and the player leaves.</summary>
    [Test]
    public async Task DisposeAsync()
    {
        await this._link.DisposeAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        await this.ExpectLeftAsync().ConfigureAwait(false);
        Assert.That(this._time.RunningTimers, Is.Zero);
    }

    /// <summary>The end doesn't wait for a client which doesn't read.</summary>
    [Test]
    public async Task DisposeWhileWaitingAsync()
    {
        var packet = this._player.HandlePacketExclusiveAsync(() => this._connection.SendAsync(() =>
        {
            this._connection.Output.GetSpan(8)[0] = 0xC1;
            return 8;
        })).AsTask();
        await this._link.DisposeAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);

        // The packet gives its turn to the last save a moment before its task ends.
        Assert.That(() => packet.IsCompleted, Is.True.After(10_000, 5));
        await this.ExpectLeftAsync().ConfigureAwait(false);
    }

    /// <summary>The end takes the player out, even if the connection was closed before both were joined.</summary>
    [Test]
    public async Task ClosedBeforeAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        using var connection = new Connection(new DuplexPipe(), null, null, NullLogger<Connection>.Instance);
        await connection.DisconnectAsync().ConfigureAwait(false);
        await new PlayerConnection(player, connection).DisposeAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.Null);
    }

    private async Task ExpectLeftAsync()
    {
        await this._left.Task.WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(() => (this._player.CurrentMap, this._connection.Connected, this._closings), Is.EqualTo(((GameMap?)null, false, 1)).After(10_000, 5));
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).After(10_000, 5));
    }

    private async Task<byte[]> ReadAsync()
    {
        var result = await this._pipe.SendPipe.Reader.ReadAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        var bytes = result.Buffer.ToArray();
        this._pipe.SendPipe.Reader.AdvanceTo(result.Buffer.End);
        return bytes;
    }

    private void Advance(double seconds)
    {
        this._world.Clock.Advance(seconds * 1000);
        this._time.Advance(seconds);
    }
}
