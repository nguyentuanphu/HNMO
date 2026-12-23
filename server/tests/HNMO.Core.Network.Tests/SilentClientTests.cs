// <copyright file="SilentClientTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.IO.Pipelines;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests that a client which sends or reads nothing loses its connection, and that nobody waits for it any more.</summary>
[TestFixture]
internal class SilentClientTests
{
    // Shorter than the time of a send, so that the real time can't end it.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);
    private static readonly byte[] Packet = [0xC1, 0x04, 0x71, 0x00];

    private ManualTimerProvider _time = null!;
    private DuplexPipe _pipe = null!;
    private Connection _connection = null!;
    private TaskCompletionSource _closed = null!;
    private SemaphoreSlim _received = null!;
    private SemaphoreSlim _asked = null!;
    private int _closings;

    /// <summary>Makes a connection with 120 seconds, whose client takes 8 bytes without reading.</summary>
    [SetUp]
    public void SetUp()
    {
        this._time = new();
        this._pipe = new(new PipeOptions(pauseWriterThreshold: 8, resumeWriterThreshold: 4, useSynchronizationContext: false));
        this._connection = new(this._pipe, null, null, NullLogger<Connection>.Instance, idleTimeout: TimeSpan.FromSeconds(120), timeProvider: this._time);
        this._closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._received = new(0);
        this._asked = new(0);
        this._closings = 0;
        this._connection.IdleProbeRequested += () => this._asked.Release();
        this._connection.PacketReceived += _ =>
        {
            this._received.Release();
            return default;
        };
        this._connection.Disconnected += () =>
        {
            Interlocked.Increment(ref this._closings);
            this._closed.TrySetResult();
            return default;
        };
    }

    /// <summary>Closes what is left.</summary>
    [TearDown]
    public void TearDown()
    {
        this._connection.Dispose();
        this._received.Dispose();
        this._asked.Dispose();
    }

    /// <summary>A silent client is asked once after the half of the time, and closed after the whole.</summary>
    [Test]
    public async Task SilentAsync()
    {
        var receiving = this._connection.BeginReceiveAsync();
        this._time.Advance(59.9);
        Assert.That(await this._asked.WaitAsync(50).ConfigureAwait(false), Is.False);
        this._time.Advance(0.1);
        Assert.That(await this._asked.WaitAsync(Patience).ConfigureAwait(false), Is.True);
        this._time.Advance(59.9);
        Assert.That(await this._asked.WaitAsync(50).ConfigureAwait(false), Is.False);
        Assert.That(this._connection.Connected, Is.True);
        this._time.Advance(0.1);
        await this._closed.Task.WaitAsync(Patience).ConfigureAwait(false);
        await receiving.WaitAsync(Patience).ConfigureAwait(false);
        Assert.That((this._connection.Connected, this._closings, this._time.RunningTimers), Is.EqualTo((false, 1, 0)));
    }

    /// <summary>Each packet begins the time anew, and the client can be asked again.</summary>
    [Test]
    public async Task AnswerAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        for (var i = 0; i < 3; i++)
        {
            this._time.Advance(118);
            Assert.That(await this._asked.WaitAsync(Patience).ConfigureAwait(false), Is.True);
            await this.AnswerOnceAsync().ConfigureAwait(false);
        }

        this._time.Advance(118);
        Assert.That((this._connection.Connected, this._closings), Is.EqualTo((true, 0)));
        this._time.Advance(2);
        await this._closed.Task.WaitAsync(Patience).ConfigureAwait(false);
    }

    /// <summary>What waits for a client which doesn't read ends after five seconds, also what waits for its turn. Later it's a no-op.</summary>
    [Test]
    public async Task NotReadingAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        var first = this.SendAsync(8);
        var others = Enumerable.Range(0, 5).Select(_ => this.SendAsync(4)).ToArray();
        this._time.Advance(4.9);
        await this.AnswerOnceAsync().ConfigureAwait(false);
        Assert.That((first.IsCompleted, others.Any(x => x.IsCompleted), this._connection.Connected), Is.EqualTo((false, false, true)));
        this._time.Advance(0.1);
        await Task.WhenAll([first, .. others]).WaitAsync(Patience).ConfigureAwait(false);
        await this._closed.Task.WaitAsync(Patience).ConfigureAwait(false);
        var isBuilt = false;
        await this._connection.SendAsync(() =>
        {
            isBuilt = true;
            return 0;
        }).AsTask().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That((isBuilt, this._closings), Is.EqualTo((false, 1)));
    }

    /// <summary>One send alone is enough to close the connection of a client which doesn't read.</summary>
    [Test]
    public async Task NotReadingOneSendAsync()
    {
        var sending = this.SendAsync(8);
        this._time.Advance(5);
        await sending.WaitAsync(Patience).ConfigureAwait(false);
        await this._closed.Task.WaitAsync(Patience).ConfigureAwait(false);
    }

    /// <summary>Waiting for the turn to send ends after five seconds too.</summary>
    [Test]
    public async Task WaitingForTurnAsync()
    {
        using var turn = await this._connection.OutputLock.LockAsync().ConfigureAwait(false);
        var sending = this.SendAsync(4);
        this._time.Advance(4.9);
        Assert.That(sending.IsCompleted, Is.False);
        this._time.Advance(0.1);
        await sending.WaitAsync(Patience).ConfigureAwait(false);
        await this._closed.Task.WaitAsync(Patience).ConfigureAwait(false);
    }

    /// <summary>When the connection closes for another reason, waiting for the client ends at once.</summary>
    [Test]
    public async Task CloseEndsWaitingAsync()
    {
        _ = this._connection.BeginReceiveAsync();
        var sends = Enumerable.Range(0, 5).Select(_ => this.SendAsync(8)).ToArray();
        await this._connection.DisconnectAsync().WaitAsync(Patience).ConfigureAwait(false);
        await Task.WhenAll(sends).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That((this._closings, this._time.GetTimestamp()), Is.EqualTo((1, 0L)));
    }

    /// <summary>A client which reads in time keeps its connection, and no timer is left.</summary>
    [Test]
    public async Task ReadingLateAsync()
    {
        var sending = this.SendAsync(8);
        this._time.Advance(4.9);
        var read = await this._pipe.SendPipe.Reader.ReadAsync().ConfigureAwait(false);
        this._pipe.SendPipe.Reader.AdvanceTo(read.Buffer.End);
        await sending.WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(this._time.RunningTimers, Is.Zero);
        this._time.Advance(10);
        Assert.That((this._connection.Connected, this._closings), Is.EqualTo((true, 0)));
    }

    private async Task AnswerOnceAsync()
    {
        await this._pipe.ReceivePipe.Writer.WriteAsync(Packet).ConfigureAwait(false);
        Assert.That(await this._received.WaitAsync(Patience).ConfigureAwait(false), Is.True);
    }

    private Task SendAsync(int length) => this._connection.SendAsync(() =>
    {
        this._connection.Output.GetSpan(length)[0] = 0xC1;
        return length;
    }).AsTask();
}
