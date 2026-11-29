// <copyright file="ListenerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Tests;

using System.Net;
using System.Net.Sockets;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests for <see cref="Listener"/>: a failed accept must not stop the port.
/// </summary>
[TestFixture]
public class ListenerTest
{
    /// <summary>
    /// After accept errors (a connection reset) the listener still accepts the next clients.
    /// </summary>
    /// <param name="failures">How many accepts fail before the first good one.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(4)]
    public async Task KeepsAcceptingAfterAcceptErrorAsync(int failures)
    {
        var port = GetFreePort();
        var listener = new FaultyListener(port, failures);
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
            // The first `failures` clients are lost by the simulated errors; the next one must still come through.
            for (var i = 0; i < failures; i++)
            {
                using var lost = new TcpClient();
                await lost.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
                await WaitUntilAsync(() => listener.FailedCount > i).ConfigureAwait(false);
            }

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            var winner = await Task.WhenAny(accepted.Task, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
            Assert.That(winner, Is.SameAs(accepted.Task), "the listener stopped accepting after an error");
            Assert.That(listener.FailedCount, Is.EqualTo(failures));
            Assert.That(listener.IsBound, Is.True);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// A stopped listener does not re-arm itself.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopEndsAcceptingAsync()
    {
        var port = GetFreePort();
        var listener = new FaultyListener(port, 0);
        listener.Start();
        listener.Stop();
        await Task.Delay(200).ConfigureAwait(false);
        using var client = new TcpClient();
        Assert.ThrowsAsync<SocketException>(async () => await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false));
    }

    /// <summary>
    /// Repeated errors slow down, the first one retries at once.
    /// </summary>
    [Test]
    public void RetryDelayGrowsAndIsCapped()
    {
        Assert.That(FaultyListener.Delay(1), Is.EqualTo(TimeSpan.Zero));
        Assert.That(FaultyListener.Delay(2), Is.GreaterThan(TimeSpan.Zero));
        Assert.That(FaultyListener.Delay(3), Is.GreaterThan(FaultyListener.Delay(2)));
        Assert.That(FaultyListener.Delay(500), Is.EqualTo(TimeSpan.FromSeconds(1)));
    }

    private static int GetFreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < end)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class FaultyListener : Listener
    {
        private readonly int _failures;
        private int _failed;

        public FaultyListener(int port, int failures)
            : base(port, null, null, NullLoggerFactory.Instance)
        {
            this._failures = failures;
        }

        public int FailedCount => Volatile.Read(ref this._failed);

        public static TimeSpan Delay(int errors) => GetRetryDelay(errors);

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
}
