// <copyright file="CoreNetworkReliabilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.SimpleModulus;
using HNMO.Persistence;

/// <summary>
/// Fail-first reliability and anti-DoS tests for Commit 1 core network fixes:
/// <see cref="PacketPipeReaderBase"/> partial-packet spin &amp; bounds,
/// <see cref="PipelinedSimpleModulusDecryptor"/> zero-block/empty-C4 bounds,
/// <see cref="Connection"/> concurrent disconnect/complete races,
/// <see cref="ObservableExtensions"/> / <see cref="ConnectionExtensions"/> slow-consumer deadlock,
/// and <see cref="ProxyHeader"/> buffered reads.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CoreNetworkReliabilityTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Verifies that a 1-byte partial packet does not trigger a tight 100% CPU <see cref="PipeReader.ReadAsync"/> spin
    /// and that <see cref="PacketPipeReaderBase.OnCompleteAsync"/> runs exactly once.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task PartialPacketDoesNotSpinAndCompletesOnceAsync()
    {
        var pipe = new Pipe();
        var countingReader = new CountingPipeReader(pipe.Reader);
        var reader = new CountingPacketReader(countingReader);
        var readTask = reader.RunAsync();

        // Feed a single byte (incomplete MU header) and flush so ReadBufferAsync sees buffer.Length == 1.
        await pipe.Writer.WriteAsync(new byte[] { 0xC1 }).ConfigureAwait(false);
        await Task.Delay(120).ConfigureAwait(false);

        Assert.That(reader.Packets.Count, Is.Zero);
        Assert.That(countingReader.ReadCalls, Is.LessThanOrEqualTo(3), "PipeReader must wait for new bytes instead of spinning 100% CPU.");

        // Complete the remaining two bytes of a 3-byte packet [0xC1, 0x03, 0x01].
        await pipe.Writer.WriteAsync(new byte[] { 0x03, 0x01 }).ConfigureAwait(false);
        await WaitUntilAsync(() => reader.Packets.Count == 1).ConfigureAwait(false);
        await pipe.Writer.CompleteAsync().ConfigureAwait(false);
        await readTask.WaitAsync(TestTimeout).ConfigureAwait(false);

        Assert.That(reader.Packets, Has.Count.EqualTo(1));
        Assert.That(reader.CompletedCount, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that 1-2 byte frames, 3-byte 0xC2/0xC4 frames, and oversized headers above
    /// <see cref="PacketPipeReaderBase.DefaultMaxPacketSize"/> are rejected immediately on header arrival
    /// and invoke <see cref="PacketPipeReaderBase.OnCompleteAsync"/> only once.
    /// </summary>
    /// <param name="headerBytes">The 3-byte frame prefix.</param>
    /// <returns>The async task.</returns>
    [TestCase(new byte[] { 0xC1, 0x01, 0x00 })]
    [TestCase(new byte[] { 0xC1, 0x02, 0x00 })]
    [TestCase(new byte[] { 0xC3, 0x02, 0x00 })]
    [TestCase(new byte[] { 0xC2, 0x00, 0x03 })]
    [TestCase(new byte[] { 0xC4, 0x00, 0x03 })]
    [TestCase(new byte[] { 0xC2, 0xFF, 0xFF })]
    [TestCase(new byte[] { 0xC4, 0x50, 0x00 })]
    public async Task InvalidOrOversizedHeaderRejectedImmediatelyAndCompletesOnceAsync(byte[] headerBytes)
    {
        var pipe = new Pipe();
        var reader = new CountingPacketReader(pipe.Reader);
        var readTask = reader.RunAsync();

        await pipe.Writer.WriteAsync(headerBytes).ConfigureAwait(false);
        await readTask.WaitAsync(TestTimeout).ConfigureAwait(false);

        Assert.That(reader.CompletedCount, Is.EqualTo(1));
        Assert.That(reader.LastException, Is.TypeOf<InvalidPacketHeaderException>());
    }

    /// <summary>
    /// Verifies that an encrypted 0xC3 packet whose decrypted block reports <c>blockSize == 0</c>
    /// or <c>blockSize == 1</c> (only counter, no opcode) fails with <see cref="InvalidBlockSizeException"/>
    /// rather than crashing with <see cref="IndexOutOfRangeException"/>.
    /// </summary>
    /// <param name="claimedBlockSize">The decrypted block size (0 or 1 with counter).</param>
    /// <returns>The async task.</returns>
    [TestCase((byte)0)]
    [TestCase((byte)1)]
    public async Task SimpleModulusDecryptorRejectsZeroPayloadDecryptedBlockCleanlyAsync(byte claimedBlockSize)
    {
        // In Variant.New, DecodeFinal computes checksum = BlockCheckSumXorKey ^ xor(8 decrypted bytes) and extracts
        // blockSize = blockSuffix[0] ^ blockSuffix[1] ^ BlockSizeXorKey. Using zero payload bytes ensures checksum
        // stays valid when forging blockSuffix[0] to encode claimedBlockSize.
        var zeroPlainEncryptPipe = new Pipe();
        var zeroEncryptor = new PipelinedSimpleModulusEncryptor(zeroPlainEncryptPipe.Writer, PipelinedSimpleModulusEncryptor.DefaultClientKey);
        await zeroEncryptor.Writer.WriteAsync(new byte[] { 0xC3, 0x09, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }).ConfigureAwait(false);
        await zeroEncryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var zeroRead = await zeroPlainEncryptPipe.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        var malicious = zeroRead.Buffer.ToArray();
        zeroPlainEncryptPipe.Reader.AdvanceTo(zeroRead.Buffer.End);

        // Original unpadded counter=0, rest=0 => checksum = 0xF8; forged blockSuffix[0] encodes claimedBlockSize.
        var checksum = malicious[^1];
        malicious[^2] = (byte)(claimedBlockSize ^ checksum ^ 0x3D);

        var decryptPipe = new Pipe();
        var decryptor = new PipelinedSimpleModulusDecryptor(decryptPipe.Reader, PipelinedSimpleModulusDecryptor.DefaultServerKey);
        await decryptPipe.Writer.WriteAsync(malicious).ConfigureAwait(false);

        Exception? captured = null;
        try
        {
            await decryptor.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        Assert.That(captured, Is.TypeOf<InvalidBlockSizeException>());
    }

    /// <summary>
    /// Verifies that an empty 0xC4 packet (<c>[0xC4, 0x00, 0x03]</c>) fed directly to <see cref="PipelinedSimpleModulusDecryptor"/>
    /// does not throw <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SimpleModulusDecryptorRejectsEmptyC4PacketCleanlyAsync()
    {
        var decryptPipe = new Pipe();
        var decryptor = new PipelinedSimpleModulusDecryptor(decryptPipe.Reader, PipelinedSimpleModulusDecryptor.DefaultServerKey);
        await decryptPipe.Writer.WriteAsync(new byte[] { 0xC4, 0x00, 0x03 }).ConfigureAwait(false);

        Exception? captured = null;
        try
        {
            await decryptor.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured, Is.Not.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(captured, Is.Not.TypeOf<IndexOutOfRangeException>());
    }

    /// <summary>
    /// Verifies that concurrent <see cref="Connection.DisconnectAsync"/>, <see cref="Connection.Dispose"/>, and
    /// <see cref="IConnection.Output"/> writes never throw <see cref="NullReferenceException"/> and raise
    /// <see cref="IConnection.Disconnected"/> at most once.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ConcurrentConnectionDisconnectIsIdempotentWithoutNullReferenceAsync()
    {
        for (var iteration = 0; iteration < 25; iteration++)
        {
            var duplexPipe = new DuplexPipe();
            var connection = new Connection(duplexPipe, null, null, NullLogger<Connection>.Instance);
            var disconnectedCount = 0;
            connection.Disconnected += () =>
            {
                Interlocked.Increment(ref disconnectedCount);
                return ValueTask.CompletedTask;
            };

            _ = connection.BeginReceiveAsync();

            var tasks = new List<Task>
            {
                Task.Run(async () => await connection.DisconnectAsync().ConfigureAwait(false)),
                Task.Run(async () => await connection.DisconnectAsync().ConfigureAwait(false)),
                Task.Run(() => duplexPipe.ReceivePipe.Writer.Complete()),
                Task.Run(() =>
                {
                    try
                    {
                        connection.Output.Write(new byte[] { 0xC1, 0x03, 0x01 });
                    }
                    catch (InvalidOperationException)
                    {
                        // Expected once writer is completed or disposed during teardown.
                    }
                }),
            };

            await Task.WhenAll(tasks).WaitAsync(TestTimeout).ConfigureAwait(false);
            connection.Dispose();
            Assert.That(disconnectedCount, Is.EqualTo(1));
        }
    }

    /// <summary>
    /// Verifies that <see cref="ObservableExtensions.ForEachObservingAsync{T}"/> snapshots observers and releases
    /// <see cref="IObservable.ObserverLock"/> before awaiting observer callbacks, so a slow observer cannot block
    /// <see cref="IObservable.ObserverLock"/> writer acquisition (logout/shutdown).
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ForEachObservingAsyncReleasesObserverLockBeforeAwaitingObserverActionAsync()
    {
        var observable = new TestObservable();
        var observer = new Mock<IWorldObserver>();
        await observable.AddObserverAsync(observer.Object).ConfigureAwait(false);

        var enteredAction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var notifyTask = observable.ForEachObservingAsync<IWorldObserver>(
            async _ =>
            {
                enteredAction.TrySetResult();
                await releaseAction.Task.ConfigureAwait(false);
            },
            includeThis: false).AsTask();

        await enteredAction.Task.WaitAsync(TestTimeout).ConfigureAwait(false);

        try
        {
            var acquireWriterTask = Task.Run(async () =>
            {
                using var writerLock = await observable.ObserverLock.WriterLockAsync().ConfigureAwait(false);
            });

            var completed = await Task.WhenAny(acquireWriterTask, Task.Delay(TimeSpan.FromMilliseconds(400))).ConfigureAwait(false);
            Assert.That(completed, Is.SameAs(acquireWriterTask), "ObserverLock WriterLockAsync was deadlocked while an observer send was in progress.");
        }
        finally
        {
            releaseAction.TrySetResult();
            await notifyTask.WaitAsync(TestTimeout).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that disconnecting a <see cref="RemotePlayer"/> whose outbound pipe is saturated (TCP ZeroWindow simulation)
    /// does not deadlock <see cref="Player.DisconnectAsync"/> when nearby observer broadcasts hit a full pipe.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SlowConsumerBroadcastAndRemotePlayerDisconnectDoNotDeadlockAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);

        // Tight pipe threshold simulates saturated TCP send buffer when client stops reading.
        var duplexPipe = new DuplexPipe(new PipeOptions(pauseWriterThreshold: 16, resumeWriterThreshold: 8));
        var connection = new Connection(duplexPipe, null, null, NullLogger<Connection>.Instance);
        var remotePlayer = new RemotePlayer(gameContext, connection, new ClientVersion(6, 3, ClientLanguage.English));
        await remotePlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        _ = connection.BeginReceiveAsync();

        // Ensure remotePlayer observes itself so ForEachObservingAsync enters action, simulating a slow observer TCP ZeroWindow.
        await remotePlayer.AddObserverAsync(remotePlayer).ConfigureAwait(false);
        var enteredSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedSendTask = remotePlayer.ForEachObservingAsync<IWorldObserver>(
            async _ =>
            {
                enteredSend.TrySetResult();
                await connection.SendAsync(() =>
                {
                    var span = connection.Output.GetSpan(64);
                    span[..64].Fill(0xAA);
                    return 64;
                }).ConfigureAwait(false);
            },
            includeThis: true).AsTask();

        await enteredSend.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);

        var disconnectTask = remotePlayer.DisconnectAsync().AsTask();
        var winner = await Task.WhenAny(disconnectTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        Assert.That(winner, Is.SameAs(disconnectTask), "RemotePlayer.DisconnectAsync deadlocked behind a stalled FlushAsync.");

        await Task.WhenAny(blockedSendTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        Assert.That(blockedSendTask.IsCompleted, Is.True, "Blocked SendAsync must unwind when the slow consumer disconnects or times out.");
        await remotePlayer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that <see cref="ConnectionExtensions.SendAsync"/> times out after <see cref="ConnectionExtensions.SendFlushTimeout"/>
    /// on a stalled outbound pipe and disconnects the slow consumer instead of hanging forever.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SlowConsumerSendFlushTimeoutKicksConnectionAndReleasesOutputLockAsync()
    {
        var previousTimeout = ConnectionExtensions.SendFlushTimeout;
        ConnectionExtensions.SendFlushTimeout = TimeSpan.FromMilliseconds(120);
        try
        {
            var duplexPipe = new DuplexPipe(new PipeOptions(pauseWriterThreshold: 16, resumeWriterThreshold: 8));
            using var connection = new Connection(duplexPipe, null, null, NullLogger<Connection>.Instance);
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.Disconnected += () =>
            {
                disconnected.TrySetResult();
                return ValueTask.CompletedTask;
            };
            _ = connection.BeginReceiveAsync();

            var sendTask = connection.SendAsync(() =>
            {
                var span = connection.Output.GetSpan(64);
                span[..64].Fill(0x55);
                return 64;
            }).AsTask();

            await sendTask.WaitAsync(TestTimeout).ConfigureAwait(false);
            await disconnected.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
            Assert.That(connection.Connected, Is.False);
        }
        finally
        {
            ConnectionExtensions.SendFlushTimeout = previousTimeout;
        }
    }

    /// <summary>
    /// Verifies that <see cref="ProxyHeader.ReadRequiredAsync"/> parses a buffered line cleanly even when
    /// <c>\r</c> and <c>\n</c> are split across writes and leaves trailing game bytes intact.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ProxyHeaderHandlesSplitCrLfAndTrailingBytesAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
        using var server = await listener.AcceptSocketAsync().ConfigureAwait(false);

        var readTask = ProxyHeader.ReadRequiredAsync(server, TestTimeout);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.7 127.0.0.1 51234 44405\r")).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        await client.GetStream().WriteAsync(new byte[] { (byte)'\n', 0xC1, 0x04, 0x00, 0x01 }).ConfigureAwait(false);

        var (source, failure) = await readTask.WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(failure, Is.EqualTo(ProxyHeader.Failure.None));
        Assert.That(source, Is.EqualTo(new IPEndPoint(IPAddress.Parse("203.0.113.7"), 51234)));

        var trailing = new byte[4];
        Assert.That(server.Receive(trailing), Is.EqualTo(4));
        Assert.That(trailing, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.Add(TestTimeout);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class CountingPipeReader(PipeReader inner) : PipeReader
    {
        private int _readCalls;

        public int ReadCalls => Volatile.Read(ref this._readCalls);

        public override void AdvanceTo(SequencePosition consumed) => inner.AdvanceTo(consumed);

        public override void AdvanceTo(SequencePosition consumed, SequencePosition examined) => inner.AdvanceTo(consumed, examined);

        public override void CancelPendingRead() => inner.CancelPendingRead();

        public override void Complete(Exception? exception = null) => inner.Complete(exception);

        public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref this._readCalls);
            return inner.ReadAsync(cancellationToken);
        }

        public override bool TryRead(out ReadResult result) => inner.TryRead(out result);
    }

    private sealed class CountingPacketReader : PacketPipeReaderBase
    {
        private int _invocationCount;
        private int _completedCount;

        public CountingPacketReader(PipeReader source)
        {
            this.Source = source;
        }

        public List<byte[]> Packets { get; } = new();

        public int InvocationCount => Volatile.Read(ref this._invocationCount);

        public int CompletedCount => Volatile.Read(ref this._completedCount);

        public Exception? LastException { get; private set; }

        public Task RunAsync() => this.ReadSourceAsync();

        protected override ValueTask<bool> ReadPacketAsync(ReadOnlySequence<byte> packet)
        {
            Interlocked.Increment(ref this._invocationCount);
            this.Packets.Add(packet.ToArray());
            return ValueTask.FromResult(true);
        }

        protected override ValueTask OnCompleteAsync(Exception? exception)
        {
            Interlocked.Increment(ref this._completedCount);
            this.LastException = exception;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestObservable : IObservable
    {
        private readonly HashSet<IWorldObserver> _observers = new();

        public ISet<IWorldObserver> Observers => this._observers;

        public Nito.AsyncEx.AsyncReaderWriterLock ObserverLock { get; } = new();

        public ValueTask AddObserverAsync(IWorldObserver observer)
        {
            this._observers.Add(observer);
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveObserverAsync(IWorldObserver observer)
        {
            this._observers.Remove(observer);
            return ValueTask.CompletedTask;
        }
    }
}
