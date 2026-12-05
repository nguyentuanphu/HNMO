// <copyright file="ListenerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests for <see cref="Listener"/>: one worker per start, retry with backoff, generations and ownership of sockets.
/// </summary>
[TestFixture]
public class ListenerTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// After accept errors (a connection reset) the listener still accepts the next clients (real sockets).
    /// </summary>
    /// <param name="failures">How many accepts fail before the first good one.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(4)]
    public async Task KeepsAcceptingAfterAcceptErrorAsync(int failures)
    {
        var listener = new FaultyListener(failures);
        var accepted = new TaskCompletionSource<Socket>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ClientAccepting += args =>
        {
            args.Cancel = true; // keep the test small: no connection object is needed.
            accepted.TrySetResult(args.AcceptingSocket);
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            var port = listener.BoundPort;

            // The first `failures` clients are lost by the simulated errors; the next one must still come through.
            for (var i = 0; i < failures; i++)
            {
                using var lost = new TcpClient();
                await lost.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                await WaitUntilAsync(() => listener.FailedCount > i).ConfigureAwait(false);
            }

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            await accepted.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(listener.FailedCount, Is.EqualTo(failures));
            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A stopped listener closes its port at once and does not re-arm itself.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopEndsAcceptingAsync()
    {
        var listener = new FaultyListener(0);
        listener.Start();
        var port = listener.BoundPort;
        listener.Stop();
        Assert.That(listener.IsBound, Is.False);
        await listener.WorkerStopped!.WaitAsync(Timeout).ConfigureAwait(false);
        using var client = new TcpClient();
        Assert.ThrowsAsync<SocketException>(async () => await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false));
    }

    /// <summary>
    /// Repeated errors slow down from the first one on, and the delay is capped.
    /// </summary>
    [Test]
    public void RetryDelayGrowsAndIsCapped()
    {
        var expected = new[] { 25, 50, 100, 200, 400, 800, 1000 };
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.That(ScriptedListener.Delay(i + 1), Is.EqualTo(TimeSpan.FromMilliseconds(expected[i])), $"failure {i + 1}");
        }

        Assert.That(ScriptedListener.Delay(0), Is.EqualTo(TimeSpan.FromMilliseconds(25)));
        Assert.That(ScriptedListener.Delay(500), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(ScriptedListener.Delay(int.MaxValue), Is.EqualTo(TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// Retries are sequential (no new accept during the backoff), use the backoff from the first failure, and a
    /// good accept resets the count.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RetryIsSequentialAndResetsAfterSuccessAsync()
    {
        var listener = new ScriptedListener();
        var dropped = Channel.CreateUnbounded<Socket>();
        listener.ClientAccepting += args =>
        {
            args.Cancel = true;
            dropped.Writer.TryWrite(args.AcceptingSocket);
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            var expected = new[] { 25, 50, 100, 200, 400, 800, 1000, 1000 };
            for (var i = 0; i < expected.Length; i++)
            {
                var accept = await listener.NextAcceptAsync().ConfigureAwait(false);
                Assert.That(listener.AcceptCalls, Is.EqualTo(i + 1), "a second accept was started during a backoff");
                accept.Fail(new SocketException((int)SocketError.ConnectionReset));
                var wait = await listener.NextWaitAsync().ConfigureAwait(false);
                Assert.That(wait.Delay, Is.EqualTo(TimeSpan.FromMilliseconds(expected[i])), $"failure {i + 1}");
                Assert.That(listener.AcceptCalls, Is.EqualTo(i + 1), "a second accept was started during a backoff");
                wait.Release();
            }

            // A good accept: the count starts again.
            var good = await listener.NextAcceptAsync().ConfigureAwait(false);
            var (server, client) = await CreatePairAsync().ConfigureAwait(false);
            using var clientToDispose = client;
            good.Complete(server);
            await dropped.Reader.ReadAsync(CancelAfter()).ConfigureAwait(false);

            var next = await listener.NextAcceptAsync().ConfigureAwait(false);
            next.Fail(new SocketException((int)SocketError.ConnectionAborted));
            var firstAgain = await listener.NextWaitAsync().ConfigureAwait(false);
            Assert.That(firstAgain.Delay, Is.EqualTo(TimeSpan.FromMilliseconds(25)));
            firstAgain.Release();
            await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(listener.MaxPendingPerGeneration, Is.EqualTo(1));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A socket which is accepted by an old generation after Stop and Start is closed and never dispatched.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Repeat(20)]
    public async Task LateAcceptOfOldGenerationIsClosedAndNeverDispatchedAsync()
    {
        var listener = new ScriptedListener();
        var dispatched = Channel.CreateUnbounded<Socket>();
        var count = 0;
        listener.ClientAccepting += args =>
        {
            Interlocked.Increment(ref count);
            args.Cancel = true;
            dispatched.Writer.TryWrite(args.AcceptingSocket);
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            var a = await listener.NextAcceptAsync().ConfigureAwait(false);
            listener.Stop();
            listener.Start();
            var b = await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(b.Listener, Is.Not.SameAs(a.Listener));

            var (oldServer, oldClient) = await CreatePairAsync().ConfigureAwait(false);
            using var oldClientToDispose = oldClient;
            a.Complete(oldServer);
            await AssertClosedAsync(oldClient).ConfigureAwait(false);
            Assert.That(Volatile.Read(ref count), Is.Zero, "the socket of the old generation was dispatched");

            // The new generation still works, and nothing was armed by the old one.
            var (newServer, newClient) = await CreatePairAsync().ConfigureAwait(false);
            using var newClientToDispose = newClient;
            b.Complete(newServer);
            var seen = await dispatched.Reader.ReadAsync(CancelAfter()).ConfigureAwait(false);
            Assert.That(seen, Is.SameAs(newServer));
            var b2 = await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(b2.Listener, Is.SameAs(b.Listener));
            Assert.That(listener.AcceptCalls, Is.EqualTo(3));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Stop during a backoff, then Start (B): releasing the delay of A leaves exactly one pending accept, for B.
    /// </summary>
    /// <param name="aSucceeds">Whether the accept of A completes with a socket (after Stop) or fails.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    [Repeat(20)]
    public async Task StopDuringBackoffThenStartLeavesOnePendingAcceptAsync(bool aSucceeds)
    {
        var listener = new ScriptedListener();
        var dispatched = 0;
        listener.ClientAccepting += args =>
        {
            Interlocked.Increment(ref dispatched);
            args.Cancel = true;
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            var stoppedA = listener.WorkerStopped!;
            var a = await listener.NextAcceptAsync().ConfigureAwait(false);
            ScriptedListener.PendingWait? delayA = null;
            TcpClient? lateClient = null;
            if (!aSucceeds)
            {
                a.Fail(new SocketException((int)SocketError.ConnectionReset));
                delayA = await listener.NextWaitAsync().ConfigureAwait(false);
            }

            listener.Stop();
            listener.Start();
            var b = await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(b.Listener, Is.Not.SameAs(a.Listener));

            if (aSucceeds)
            {
                var (server, client) = await CreatePairAsync().ConfigureAwait(false);
                lateClient = client;
                a.Complete(server);
            }
            else
            {
                delayA!.Release();
            }

            await stoppedA.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(listener.AcceptCalls, Is.EqualTo(2), "the old generation armed another accept");
            Assert.That(listener.PendingFor(b.Listener), Is.EqualTo(1));
            Assert.That(listener.PendingFor(a.Listener), Is.LessThanOrEqualTo(0));
            Assert.That(Volatile.Read(ref dispatched), Is.Zero);
            if (lateClient is not null)
            {
                using (lateClient)
                {
                    await AssertClosedAsync(lateClient).ConfigureAwait(false);
                }
            }

            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Stop while a subscriber of ClientAccepting is slow: the socket is not handed over, it is closed,
    /// and the admission is given back once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Repeat(20)]
    public async Task StopDuringSlowAdmissionDoesNotHandOffAndReturnsLeaseOnceAsync()
    {
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = 0;
        var releasedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepted = 0;
        listener.ClientAccepted += _ =>
        {
            Interlocked.Increment(ref accepted);
            return ValueTask.CompletedTask;
        };
        listener.ClientAccepting += async args =>
        {
            args.RegisterCleanup(() =>
            {
                Interlocked.Increment(ref released);
                releasedSignal.TrySetResult();
            });
            entered.TrySetResult();
            await gate.Task.ConfigureAwait(false);
        };

        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
        await entered.Task.WaitAsync(Timeout).ConfigureAwait(false);
        listener.Stop();
        gate.SetResult();
        await releasedSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await AssertClosedAsync(client).ConfigureAwait(false);
        Assert.That(Volatile.Read(ref accepted), Is.Zero);
        Assert.That(Volatile.Read(ref released), Is.EqualTo(1));
    }

    /// <summary>
    /// Stop can be called repeatedly, before Start and after it.
    /// </summary>
    [Test]
    public void RepeatedStopIsHarmless()
    {
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance);
        Assert.DoesNotThrow(() => listener.Stop());
        listener.Start();
        Assert.That(listener.IsBound, Is.True);
        Assert.DoesNotThrow(() => listener.Stop());
        Assert.DoesNotThrow(() => listener.Stop());
        Assert.That(listener.IsBound, Is.False);
        Assert.That(listener.BoundPort, Is.Zero);
    }

    /// <summary>
    /// A start while the listener is active is ignored, also when many threads start at the same time.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentStartBindsOnceAsync()
    {
        var listener = new ScriptedListener();
        try
        {
            using var barrier = new Barrier(16);
            var starts = Enumerable.Range(0, 16).Select(_ => Task.Factory.StartNew(
                () =>
                {
                    barrier.SignalAndWait(Timeout);
                    listener.Start();
                },
                TaskCreationOptions.LongRunning)).ToArray();
            await Task.WhenAll(starts).WaitAsync(Timeout).ConfigureAwait(false);
            var port = listener.BoundPort;
            listener.Start(); // idempotent while active.
            Assert.That(listener.BoundPort, Is.EqualTo(port));
            await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(listener.AcceptCalls, Is.EqualTo(1));
            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A failed bind leaves no state: the exception is thrown, and a later start works once the port is free.
    /// </summary>
    [Test]
    public void BindFailureLeavesNoStateAndStartWorksAfterRelease()
    {
        var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var port = ((IPEndPoint)blocker.LocalEndpoint).Port;
        var listener = new Listener(port, null, null, NullLoggerFactory.Instance);
        try
        {
            Assert.Throws<SocketException>(() => listener.Start());
            Assert.That(listener.IsBound, Is.False);
            Assert.That(listener.BoundPort, Is.Zero);

            blocker.Stop();
            Assert.DoesNotThrow(() => listener.Start());
            Assert.That(listener.IsBound, Is.True);
            Assert.That(listener.BoundPort, Is.EqualTo(port));
        }
        finally
        {
            blocker.Stop();
            listener.Stop();
        }
    }

    /// <summary>
    /// A failure of the begin part (thrown synchronously) is retried like a failure of the end part.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SynchronousBeginFailureIsRetriedAsync()
    {
        var listener = new ScriptedListener();
        listener.BeginFailure = _ => listener.AcceptCalls == 1 ? new SocketException((int)SocketError.NoBufferSpaceAvailable) : null;
        listener.Start();
        try
        {
            var wait = await listener.NextWaitAsync().ConfigureAwait(false);
            Assert.That(wait.Delay, Is.EqualTo(TimeSpan.FromMilliseconds(25)));
            Assert.That(listener.AcceptCalls, Is.EqualTo(1));
            wait.Release();
            await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(listener.AcceptCalls, Is.EqualTo(2));
            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A failure of the end part (thrown asynchronously) which is transient is retried; each transient code is.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <returns>The task.</returns>
    [TestCase(SocketError.ConnectionReset)]
    [TestCase(SocketError.ConnectionAborted)]
    [TestCase(SocketError.Interrupted)]
    [TestCase(SocketError.OperationAborted)]
    [TestCase(SocketError.NoBufferSpaceAvailable)]
    [TestCase(SocketError.TooManyOpenSockets)]
    public async Task AsynchronousEndFailureIsRetriedAsync(SocketError error)
    {
        var listener = new ScriptedListener();
        listener.Start();
        try
        {
            var first = await listener.NextAcceptAsync().ConfigureAwait(false);
            first.Fail(new SocketException((int)error));
            var wait = await listener.NextWaitAsync().ConfigureAwait(false);
            wait.Release();
            await listener.NextAcceptAsync().ConfigureAwait(false);
            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A terminal error ends the worker and closes the listener, so that IsBound is false and the port can be bound again.
    /// </summary>
    /// <param name="synchronous">Whether the error is thrown by the begin part.</param>
    /// <param name="disposed">Whether the error is an ObjectDisposedException (else NotSocket).</param>
    /// <returns>The task.</returns>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task TerminalErrorEndsWorkerAndFreesPortAsync(bool synchronous, bool disposed)
    {
        var listener = new ScriptedListener();
        Exception Error() => disposed ? new ObjectDisposedException("socket") : new SocketException((int)SocketError.NotSocket);
        if (synchronous)
        {
            listener.BeginFailure = _ => Error();
        }

        listener.Start();
        var port = listener.BoundPort;
        if (!synchronous)
        {
            var accept = await listener.NextAcceptAsync().ConfigureAwait(false);
            accept.Fail(Error());
        }

        await listener.WorkerStopped!.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(listener.IsBound, Is.False);
        Assert.That(listener.BoundPort, Is.Zero);
        Assert.That(listener.WaitCalls, Is.Zero, "a terminal error was retried");

        var again = new TcpListener(IPAddress.Any, port);
        again.Start();
        again.Stop();

        // The generation is gone: a new start is possible.
        listener.BeginFailure = null;
        listener.Start();
        Assert.That(listener.IsBound, Is.True);
        listener.Stop();
    }

    /// <summary>
    /// There is never more than one pending accept per generation, through failures, retries and good accepts.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AtMostOnePendingAcceptPerGenerationAsync()
    {
        var listener = new ScriptedListener();
        listener.ClientAccepting += args =>
        {
            args.Cancel = true;
            return ValueTask.CompletedTask;
        };

        for (var generation = 0; generation < 3; generation++)
        {
            listener.Start();
            for (var i = 0; i < 6; i++)
            {
                var accept = await listener.NextAcceptAsync().ConfigureAwait(false);
                if (i % 2 == 0)
                {
                    accept.Fail(new SocketException((int)SocketError.ConnectionReset));
                    (await listener.NextWaitAsync().ConfigureAwait(false)).Release();
                }
                else
                {
                    var (server, client) = await CreatePairAsync().ConfigureAwait(false);
                    using (client)
                    {
                        accept.Complete(server);
                        await AssertClosedAsync(client).ConfigureAwait(false);
                    }
                }
            }

            listener.Stop();
            await listener.NextAcceptAsync().ConfigureAwait(false); // the pending one of the ended generation.
        }

        Assert.That(listener.MaxPendingPerGeneration, Is.EqualTo(1));
    }

    /// <summary>
    /// 32 clients connect at once while one subscriber blocks: all are seen exactly once, the block does not stop the accepting.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Repeat(20)]
    public async Task ManyClientsAreSeenOnceWhileOneHandlerBlocksAsync()
    {
        const int Count = 32;
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance);
        var seen = new ConcurrentDictionary<int, int>();
        var blockedEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var othersDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = 0;
        listener.ClientAccepting += async args =>
        {
            var port = ((IPEndPoint)args.AcceptingSocket.RemoteEndPoint!).Port;
            args.Cancel = true;
            if (Interlocked.Exchange(ref first, 1) == 0)
            {
                blockedEntered.TrySetResult();
                await gate.Task.ConfigureAwait(false);
            }

            seen.AddOrUpdate(port, 1, (_, v) => v + 1);
            if (seen.Count >= Count - 1 && !gate.Task.IsCompleted)
            {
                othersDone.TrySetResult();
            }
        };

        listener.Start();
        var clients = new List<TcpClient>();
        try
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var connects = Enumerable.Range(0, Count).Select(_ => Task.Run(async () =>
            {
                var client = new TcpClient();
                lock (clients)
                {
                    clients.Add(client);
                }

                await start.Task.ConfigureAwait(false);
                await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
            })).ToArray();
            start.SetResult();
            await Task.WhenAll(connects).WaitAsync(Timeout).ConfigureAwait(false);
            await blockedEntered.Task.WaitAsync(Timeout).ConfigureAwait(false);

            // All others pass although the first handler is still blocked.
            await othersDone.Task.WaitAsync(Timeout).ConfigureAwait(false);
            gate.SetResult();
            await WaitUntilAsync(() => seen.Count == Count).ConfigureAwait(false);
            var local = clients.Select(c => ((IPEndPoint)c.Client.LocalEndPoint!).Port).OrderBy(p => p).ToArray();
            Assert.That(seen.Keys.OrderBy(p => p).ToArray(), Is.EqualTo(local));
            Assert.That(seen.Values, Has.All.EqualTo(1));
        }
        finally
        {
            gate.TrySetResult();
            listener.Stop();
            foreach (var client in clients)
            {
                client.Dispose();
            }
        }
    }

    /// <summary>
    /// The address of a relayed connection: the entry policy sees the raw address, the connection the relayed one.
    /// Only the bridge listener reads the line; a players' listener keeps the raw address whatever comes first.
    /// </summary>
    /// <param name="header">What the client sends first.</param>
    /// <param name="bridge">Whether it is the web bridge's listener.</param>
    /// <param name="expectedRelayed">The expected address of the connection; <c>null</c> for the raw one.</param>
    /// <returns>The task.</returns>
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n", true, "203.0.113.7:51234")]
    [TestCase("PROXY TCP4 203.0.113.7 127.0.0.1 51234 55901\r\n", false, null)]
    [TestCase("PROXY UNKNOWN\r\n", false, null)]
    [TestCase("PROXY TCP4 nope 127.0.0.1 1 2\r\n", false, null)]
    [TestCase("", false, null)]
    public async Task ProxyHeaderThroughListenerAsync(string header, bool bridge, string? expectedRelayed)
    {
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance, bridge);
        EndPoint? rawSeen = null;
        var connected = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ClientAccepting += args =>
        {
            rawSeen = args.AcceptingSocket.RemoteEndPoint;
            return ValueTask.CompletedTask;
        };
        listener.ClientAccepted += args =>
        {
            connected.TrySetResult(args.AcceptedConnection);
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
            if (header.Length > 0)
            {
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(header)).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            }

            var connection = await connected.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(((IPEndPoint)rawSeen!).Address, Is.EqualTo(IPAddress.Loopback));
            var expected = expectedRelayed ?? rawSeen!.ToString();
            Assert.That(connection.EndPoint!.ToString(), Is.EqualTo(expected));
            await connection.DisconnectAsync().ConfigureAwait(false);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Whatever goes wrong after the accept, the socket is closed, and the admission is given back once:
    /// cancel, a failing factory, a failing subscriber and no subscriber.
    /// </summary>
    /// <param name="scenario">What goes wrong.</param>
    /// <returns>The task.</returns>
    [TestCase("cancel")]
    [TestCase("factory throws")]
    [TestCase("handler throws")]
    [TestCase("no subscriber")]
    [TestCase("admission throws")]
    public async Task NoSocketLeaksWhenHandoffFailsAsync(string scenario)
    {
        var listener = new ThrowingFactoryListener(scenario == "factory throws");
        var released = 0;
        var releasedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ClientAccepting += args =>
        {
            args.RegisterCleanup(() =>
            {
                Interlocked.Increment(ref released);
                releasedSignal.TrySetResult();
            });
            args.Cancel = scenario == "cancel";
            if (scenario == "admission throws")
            {
                throw new InvalidOperationException("refused by the plug-in");
            }

            return ValueTask.CompletedTask;
        };
        if (scenario != "no subscriber")
        {
            listener.ClientAccepted += _ => scenario == "handler throws" ? throw new InvalidOperationException("handler failed") : ValueTask.CompletedTask;
        }

        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
            await AssertClosedAsync(client).ConfigureAwait(false);
            await releasedSignal.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(Volatile.Read(ref released), Is.EqualTo(1));

            // an error of one client never stops accepting.
            Assert.That(listener.IsBound, Is.True);
            using var next = new TcpClient();
            await next.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
            await AssertClosedAsync(next).ConfigureAwait(false);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A successful handoff keeps the admission until the connection is disconnected; then it is given back once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdmissionIsReturnedWhenTheConnectionDisconnectsAsync()
    {
        var listener = new Listener(0, null, null, NullLoggerFactory.Instance);
        var released = 0;
        var connected = new TaskCompletionSource<IConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.ClientAccepting += args =>
        {
            args.RegisterCleanup(() => Interlocked.Increment(ref released));
            return ValueTask.CompletedTask;
        };
        listener.ClientAccepted += args =>
        {
            connected.TrySetResult(args.AcceptedConnection);
            return ValueTask.CompletedTask;
        };

        listener.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.BoundPort).ConfigureAwait(false);
            var connection = await connected.Task.WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(Volatile.Read(ref released), Is.Zero);
            await connection.DisconnectAsync().ConfigureAwait(false);
            await connection.DisconnectAsync().ConfigureAwait(false);
            Assert.That(Volatile.Read(ref released), Is.EqualTo(1));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// The cleanups of an admission run once, each of them, in spite of failures; late registrations run at once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdmissionCleanupsRunOnceAsync()
    {
        var (server, client) = await CreatePairAsync().ConfigureAwait(false);
        using var clientToDispose = client;
        using var serverToDispose = server;
        var args = new ClientAcceptingEventArgs(server);
        var log = new List<string>();
        args.RegisterCleanup(() => log.Add("a"));
        args.RegisterCleanup(() => throw new InvalidOperationException("fails"));
        args.RegisterCleanup(() => log.Add("b"));
        args.Seal();
        args.Release();
        args.Release();
        Assert.That(log, Is.EqualTo(new[] { "a", "b" }));
        args.RegisterCleanup(() => log.Add("late"));
        Assert.That(log, Is.EqualTo(new[] { "a", "b", "late" }));
    }

    private static CancellationToken CancelAfter() => new CancellationTokenSource(Timeout).Token;

    private static async Task<(Socket Server, TcpClient Client)> CreatePairAsync()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var client = new TcpClient();
        var accepting = probe.AcceptSocketAsync();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)probe.LocalEndpoint).Port).ConfigureAwait(false);
        var server = await accepting.WaitAsync(Timeout).ConfigureAwait(false);
        return (server, client);
    }

    private static async Task AssertClosedAsync(TcpClient client)
    {
        var buffer = new byte[16];
        try
        {
            var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
            Assert.That(read, Is.Zero, "the socket is still open");
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            // closed with a reset: also closed.
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow.Add(Timeout);
        while (!condition() && DateTime.UtcNow < end)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class FaultyListener : ScriptedListenerBase
    {
        private readonly int _failures;
        private int _failed;

        public FaultyListener(int failures)
            : base(0)
        {
            this._failures = failures;
        }

        public int FailedCount => Volatile.Read(ref this._failed);

        protected override Socket EndAcceptSocket(TcpListener listener, IAsyncResult result)
        {
            var socket = base.EndAcceptSocket(listener, result);
            if (this._failed < this._failures)
            {
                socket.Dispose();
                Interlocked.Increment(ref this._failed);
                throw new SocketException((int)SocketError.ConnectionReset);
            }

            return socket;
        }
    }

    private class ScriptedListenerBase : Listener
    {
        public ScriptedListenerBase(int port)
            : base(port, null, null, NullLoggerFactory.Instance)
        {
        }

        public static TimeSpan Delay(int errors) => GetRetryDelay(errors);
    }

    private sealed class ThrowingFactoryListener : ScriptedListenerBase
    {
        private readonly bool _throws;

        public ThrowingFactoryListener(bool throws)
            : base(0)
        {
            this._throws = throws;
        }

        protected override IPipelinedDecryptor? CreateDecryptor(System.IO.Pipelines.PipeReader reader)
        {
            return this._throws ? throw new InvalidOperationException("no decryptor") : base.CreateDecryptor(reader);
        }
    }

    private sealed class ScriptedListener : ScriptedListenerBase
    {
        private readonly Channel<PendingAccept> _accepts = Channel.CreateUnbounded<PendingAccept>();
        private readonly Channel<PendingWait> _waits = Channel.CreateUnbounded<PendingWait>();
        private readonly ConcurrentDictionary<TcpListener, int> _pending = new();
        private int _acceptCalls;
        private int _waitCalls;
        private int _maxPending;

        public ScriptedListener()
            : base(0)
        {
        }

        public Func<TcpListener, Exception?>? BeginFailure { get; set; }

        public int AcceptCalls => Volatile.Read(ref this._acceptCalls);

        public int WaitCalls => Volatile.Read(ref this._waitCalls);

        public int MaxPendingPerGeneration => Volatile.Read(ref this._maxPending);

        public int PendingFor(TcpListener listener) => this._pending.GetValueOrDefault(listener);

        public async Task<PendingAccept> NextAcceptAsync() => await this._accepts.Reader.ReadAsync(CancelAfter()).ConfigureAwait(false);

        public async Task<PendingWait> NextWaitAsync() => await this._waits.Reader.ReadAsync(CancelAfter()).ConfigureAwait(false);

        protected override Task<Socket> AcceptOnceAsync(TcpListener listener)
        {
            Interlocked.Increment(ref this._acceptCalls);
            if (this.BeginFailure?.Invoke(listener) is { } failure)
            {
                throw failure;
            }

            var pending = this._pending.AddOrUpdate(listener, 1, (_, v) => v + 1);
            int max;
            while (pending > (max = Volatile.Read(ref this._maxPending)) && Interlocked.CompareExchange(ref this._maxPending, pending, max) != max)
            {
            }

            var accept = new PendingAccept(listener, () => this._pending.AddOrUpdate(listener, 0, (_, v) => v - 1));
            this._accepts.Writer.TryWrite(accept);
            return accept.Source.Task;
        }

        protected override Task WaitBeforeRetryAsync(TimeSpan delay)
        {
            Interlocked.Increment(ref this._waitCalls);
            var wait = new PendingWait(delay);
            this._waits.Writer.TryWrite(wait);
            return wait.Source.Task;
        }

        public sealed class PendingAccept
        {
            private readonly Action _completed;

            public PendingAccept(TcpListener listener, Action completed)
            {
                this.Listener = listener;
                this._completed = completed;
            }

            public TcpListener Listener { get; }

            public TaskCompletionSource<Socket> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Complete(Socket socket)
            {
                this._completed();
                this.Source.TrySetResult(socket);
            }

            public void Fail(Exception exception)
            {
                this._completed();
                this.Source.TrySetException(exception);
            }
        }

        public sealed class PendingWait
        {
            public PendingWait(TimeSpan delay)
            {
                this.Delay = delay;
            }

            public TimeSpan Delay { get; }

            public TaskCompletionSource Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Release() => this.Source.TrySetResult();
        }
    }
}
