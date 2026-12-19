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
using HNMO.Network.Xor;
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
    /// Verifies <see cref="SimpleModulusKeySerializer.TryDeserialize"/> rejects single-byte-corrupt headers,
    /// truncated files, lengths past remaining stream bytes, non-multiple lengths, zero/negative lengths, and
    /// oversized key counts exceeding the static XOR key table without throwing.
    /// </summary>
    [Test]
    public void SimpleModulusKeySerializer_TryDeserialize_RejectsMalformedHeadersAndOutOfBoundsLengths()
    {
        var serializer = new SimpleModulusKeySerializer();
        var tempDir = System.IO.Directory.CreateTempSubdirectory("hnmo-sm-keys-");
        try
        {
            string WriteTemp(string name, byte[] bytes)
            {
                var path = System.IO.Path.Combine(tempDir.FullName, name);
                System.IO.File.WriteAllBytes(path, bytes);
                return path;
            }

            // Valid 4-key round-trip (positive control).
            var mod = new uint[] { 10, 20, 30, 40 };
            var key = new uint[] { 100, 200, 300, 400 };
            var xor = new uint[] { 1000, 2000, 3000, 4000 };
            var validPath = System.IO.Path.Combine(tempDir.FullName, "valid.dat");
            serializer.Serialize(validPath, mod, key, xor);
            Assert.That(serializer.TryDeserialize(validPath, out var rMod, out var rKey, out var rXor), Is.True);
            Assert.That(rMod, Is.EqualTo(mod));
            Assert.That(rKey, Is.EqualTo(key));
            Assert.That(rXor, Is.EqualTo(xor));

            // 1. Half-matching headers must be rejected (0x12,0x00 and 0x00,0x11 previously slipped past &&).
            var validBytes = System.IO.File.ReadAllBytes(validPath);
            var badSecond = (byte[])validBytes.Clone();
            badSecond[1] = 0x00;
            Assert.That(serializer.TryDeserialize(WriteTemp("bad2.dat", badSecond), out _, out _, out _), Is.False);

            var badFirst = (byte[])validBytes.Clone();
            badFirst[0] = 0x00;
            Assert.That(serializer.TryDeserialize(WriteTemp("bad1.dat", badFirst), out _, out _, out _), Is.False);

            // 2. Truncated length header.
            Assert.That(serializer.TryDeserialize(WriteTemp("trunc.dat", [0x12, 0x11, 0x01]), out _, out _, out _), Is.False);

            // 3. Declared length > remainingBytes even though <= fileLength + position (6 extra bytes off).
            var offByPosition = new byte[12];
            offByPosition[0] = 0x12;
            offByPosition[1] = 0x11;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(offByPosition.AsSpan(2, 4), 12);
            Assert.That(serializer.TryDeserialize(WriteTemp("oob_pos.dat", offByPosition), out _, out _, out _), Is.False);

            // 4. Non-multiple length and zero/negative length.
            var nonMultiple = new byte[6 + 13];
            nonMultiple[0] = 0x12;
            nonMultiple[1] = 0x11;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(nonMultiple.AsSpan(2, 4), 13);
            Assert.That(serializer.TryDeserialize(WriteTemp("nonmult.dat", nonMultiple), out _, out _, out _), Is.False);

            var zeroLen = new byte[] { 0x12, 0x11, 0, 0, 0, 0 };
            Assert.That(serializer.TryDeserialize(WriteTemp("zero.dat", zeroLen), out _, out _, out _), Is.False);

            var negLen = new byte[] { 0x12, 0x11, 0xF4, 0xFF, 0xFF, 0xFF };
            Assert.That(serializer.TryDeserialize(WriteTemp("neg.dat", negLen), out _, out _, out _), Is.False);

            // 5. KeyCount = 17 (> 16 static XOR keys) with full payload bytes present.
            var tooManyKeys = new byte[6 + (17 * 12)];
            tooManyKeys[0] = 0x12;
            tooManyKeys[1] = 0x11;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(tooManyKeys.AsSpan(2, 4), 17 * 12);
            Assert.That(serializer.TryDeserialize(WriteTemp("keys17.dat", tooManyKeys), out _, out _, out _), Is.False);
        }
        finally
        {
            try
            {
                tempDir.Delete(true);
            }
            catch (System.IO.IOException)
            {
                // Ignore temp cleanup contention.
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="PipelinedSimpleModulusDecryptor"/> rejects mismatched sequence vs declared packet lengths
    /// cleanly with <see cref="InvalidBlockSizeException"/> rather than throwing buffer slice/copy exceptions.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SimpleModulusDecryptorRejectsDeclaredVsActualLengthMismatchCleanlyAsync()
    {
        var encPipe = new Pipe();
        var encryptor = new PipelinedSimpleModulusEncryptor(encPipe.Writer, PipelinedSimpleModulusEncryptor.DefaultClientKey);
        await encryptor.Writer.WriteAsync(new byte[] { 0xC3, 0x0A, 0x00, 0xF3, 0x01, 2, 3, 4, 5, 6 }).ConfigureAwait(false);
        await encryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var encRead = await encPipe.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        var validBlock = encRead.Buffer.ToArray(); // 24 bytes: [0xC3, 0x18, 22 encrypted bytes] (or 13 bytes: 2 header + 11 encrypted)
        encPipe.Reader.AdvanceTo(encRead.Buffer.End);

        // Forge a 2-block sequence while forging the header length down to 1 block (declared=header+11, actual=header+22).
        var blockPayload = validBlock.AsSpan(2, 11).ToArray();
        var headerLen = (byte)(2 + 11);
        var forged = new byte[2 + 22];
        forged[0] = 0xC3;
        forged[1] = headerLen;
        blockPayload.CopyTo(forged.AsSpan(2));
        blockPayload.CopyTo(forged.AsSpan(13));

        var pipe = new Pipe();
        var decryptor = new ExposedSimpleModulusDecryptor(pipe.Reader);

        Exception? captured = null;
        try
        {
            await decryptor.InvokeReadPacketAsync(new ReadOnlySequence<byte>(forged)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            captured = ex;
        }
        finally
        {
            await pipe.Writer.CompleteAsync().ConfigureAwait(false);
        }

        Assert.That(captured, Is.TypeOf<InvalidBlockSizeException>());
    }

    /// <summary>
    /// Verifies that <see cref="PipelinedSimpleModulusDecryptor"/> rejects 1–2 byte <c>0xC1</c>/<c>0xC3</c> frames
    /// and empty <c>0xC4</c> frames cleanly without <see cref="ArgumentOutOfRangeException"/> even when invoked directly.
    /// </summary>
    /// <param name="rawFrame">The malformed frame bytes.</param>
    /// <returns>The async task.</returns>
    [TestCase(new byte[] { 0xC1 })]
    [TestCase(new byte[] { 0xC1, 0x02 })]
    [TestCase(new byte[] { 0xC3 })]
    [TestCase(new byte[] { 0xC3, 0x02 })]
    [TestCase(new byte[] { 0xC3, 0x02, 0x00 })]
    [TestCase(new byte[] { 0xC4, 0x00, 0x03 })]
    public async Task SimpleModulusDecryptor_DirectReadPacket_RejectsShortAndEmptyFramesCleanlyAsync(byte[] rawFrame)
    {
        var pipe = new Pipe();
        var decryptor = new ExposedSimpleModulusDecryptor(pipe.Reader);

        Exception? captured = null;
        try
        {
            await decryptor.InvokeReadPacketAsync(new ReadOnlySequence<byte>(rawFrame)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            captured = ex;
        }
        finally
        {
            await pipe.Writer.CompleteAsync().ConfigureAwait(false);
        }

        Assert.That(captured, Is.TypeOf<InvalidBlockSizeException>());
    }

    /// <summary>
    /// Verifies that a <see cref="Connection"/> wrapped in <see cref="PipelinedDecryptor"/> closes only the offending
    /// connection gracefully on a forged <c>Variant.New</c> <c>blockSize == 0</c> (<c>0xC3</c> or <c>0xC4</c>) frame
    /// without affecting a sibling connection.
    /// </summary>
    /// <param name="packetType">The encrypted packet header (<c>0xC3</c> or <c>0xC4</c>).</param>
    /// <returns>The async task.</returns>
    [TestCase((byte)0xC3)]
    [TestCase((byte)0xC4)]
    public async Task SimpleModulusDecryptor_ConnectionWithPipelinedDecryptor_ClosesSingleConnectionOnZeroBlockSizeWithoutAffectingSiblingAsync(byte packetType)
    {
        var plainPipe = new Pipe();
        var encryptor = new PipelinedSimpleModulusEncryptor(plainPipe.Writer, PipelinedSimpleModulusEncryptor.DefaultClientKey);
        byte[] sourcePacket = packetType == 0xC4
            ? [0xC4, 0x00, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]
            : [0xC3, 0x09, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        await encryptor.Writer.WriteAsync(sourcePacket).ConfigureAwait(false);
        await encryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var forged = await ReadAllBytesAsync(plainPipe.Reader).WaitAsync(TestTimeout).ConfigureAwait(false);
        var checksum = forged[^1];
        forged[^2] = (byte)(0x00 ^ checksum ^ 0x3D);

        var attackerDuplex = new DuplexPipe();
        using var attackerConn = new Connection(
            attackerDuplex,
            new PipelinedDecryptor(attackerDuplex.ReceivePipe.Reader),
            null,
            NullLogger<Connection>.Instance);
        Exception? malformedException = null;
        attackerConn.MalformedPacketReceived += ex => malformedException = ex;
        var attackerTask = attackerConn.BeginReceiveAsync();

        var cleanDuplex = new DuplexPipe();
        using var cleanConn = new Connection(
            cleanDuplex,
            new PipelinedDecryptor(cleanDuplex.ReceivePipe.Reader),
            null,
            NullLogger<Connection>.Instance);
        var cleanReceived = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        cleanConn.PacketReceived += seq =>
        {
            cleanReceived.TrySetResult(seq.ToArray());
            return ValueTask.CompletedTask;
        };
        var cleanTask = cleanConn.BeginReceiveAsync();

        try
        {
            await attackerDuplex.ReceivePipe.Writer.WriteAsync(forged).ConfigureAwait(false);
            await WaitUntilAsync(() => !attackerConn.Connected).ConfigureAwait(false);
            await attackerTask.WaitAsync(TestTimeout).ConfigureAwait(false);

            Assert.That(attackerConn.Connected, Is.False);
            Assert.That(malformedException, Is.TypeOf<InvalidBlockSizeException>());

            var cleanClientOut = new Pipe();
            var cleanEncryptor = new PipelinedXor32Encryptor(new PipelinedSimpleModulusEncryptor(cleanClientOut.Writer, PipelinedSimpleModulusEncryptor.DefaultClientKey).Writer);
            var validPacket = new byte[] { 0xC3, 0x06, 0x11, 0x01, 0x02, 0x03 };
            await cleanEncryptor.Writer.WriteAsync(validPacket).ConfigureAwait(false);
            await cleanEncryptor.Writer.CompleteAsync().ConfigureAwait(false);
            var wireBytes = await ReadAllBytesAsync(cleanClientOut.Reader).WaitAsync(TestTimeout).ConfigureAwait(false);
            await cleanDuplex.ReceivePipe.Writer.WriteAsync(wireBytes).ConfigureAwait(false);

            var delivered = await cleanReceived.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
            Assert.That(delivered, Is.EqualTo(validPacket));
            Assert.That(cleanConn.Connected, Is.True);
        }
        finally
        {
            await cleanDuplex.ReceivePipe.Writer.CompleteAsync().ConfigureAwait(false);
            await cleanConn.DisconnectAsync().ConfigureAwait(false);
            await cleanTask.WaitAsync(TestTimeout).ConfigureAwait(false);
        }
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

    /// <summary>
    /// Verifies that outgoing encryptors (<see cref="PipelinedEncryptor"/>, <see cref="PipelinedSimpleModulusEncryptor"/>,
    /// <see cref="PipelinedXor32Encryptor"/>) and <see cref="CapturedPacketReader"/> allow legitimate outbound packets
    /// larger than <see cref="PacketPipeReaderBase.DefaultMaxPacketSize"/> (16 KB), while inbound decryptors still
    /// enforce the 16 KB inbound cap.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task OutgoingPacketsAbove16KbAllowedWhileInboundCappedAsync()
    {
        const int outboundLength = 20 * 1024;

        // 1. Outgoing 0xC2 (e.g. large vault/shop/quest list) through PipelinedEncryptor passes through intact.
        var c2Payload = new byte[outboundLength];
        c2Payload[0] = 0xC2;
        c2Payload[1] = (byte)(outboundLength >> 8);
        c2Payload[2] = (byte)(outboundLength & 0xFF);
        c2Payload[3] = 0x31;

        var c2Pipe = new Pipe();
        var c2Encryptor = new PipelinedEncryptor(c2Pipe.Writer);
        await c2Encryptor.Writer.WriteAsync(c2Payload).ConfigureAwait(false);
        await c2Encryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var c2Read = await c2Pipe.Reader.ReadAtLeastAsync(outboundLength).AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(c2Read.Buffer.Length, Is.EqualTo(outboundLength), "0xC2 >16KB outbound packet should not be rejected by encryptor");
        c2Pipe.Reader.AdvanceTo(c2Read.Buffer.End);

        // 2. Outgoing 0xC4 (>16KB) through PipelinedSimpleModulusEncryptor encrypts without rejecting >16KB plaintext.
        var c4Payload = new byte[outboundLength];
        c4Payload[0] = 0xC4;
        c4Payload[1] = (byte)(outboundLength >> 8);
        c4Payload[2] = (byte)(outboundLength & 0xFF);
        c4Payload[3] = 0xF3;

        var c4Pipe = new Pipe();
        var c4Encryptor = new PipelinedSimpleModulusEncryptor(c4Pipe.Writer);
        await c4Encryptor.Writer.WriteAsync(c4Payload).ConfigureAwait(false);
        await c4Encryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var c4Encrypted = await ReadAllBytesAsync(c4Pipe.Reader).WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(c4Encrypted.Length, Is.GreaterThan(outboundLength), "0xC4 >16KB outbound packet should encrypt cleanly");

        // 3. Outgoing 0xC2 (>16KB) through PipelinedXor32Encryptor succeeds.
        var xorPipe = new Pipe();
        var xorEncryptor = new PipelinedXor32Encryptor(xorPipe.Writer);
        await xorEncryptor.Writer.WriteAsync(c2Payload).ConfigureAwait(false);
        await xorEncryptor.Writer.CompleteAsync().ConfigureAwait(false);
        var xorEncrypted = await ReadAllBytesAsync(xorPipe.Reader).WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(xorEncrypted.Length, Is.EqualTo(outboundLength), "Xor32 >16KB outbound packet should encrypt cleanly");

        // 4. Outgoing packet capture reader handles >16KB outbound packets.
        var captured = new List<byte[]>();
        var captureCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var captureReader = new CapturedPacketReader(p => captured.Add(p.ToArray()), () => captureCompleted.TrySetResult(), NullLogger.Instance);
        captureReader.Start();
        await captureReader.Writer.WriteAsync(c2Payload).ConfigureAwait(false);
        captureReader.Stop();
        await captureCompleted.Task.WaitAsync(TestTimeout).ConfigureAwait(false);
        Assert.That(captured, Has.Count.EqualTo(1));
        Assert.That(captured[0].Length, Is.EqualTo(outboundLength));

        // 5. Inbound decryptors still reject >16KB packets with InvalidPacketHeaderException.
        var inboundXorPipe = new Pipe();
        var inboundXorDecryptor = new PipelinedXor32Decryptor(inboundXorPipe.Reader);
        await inboundXorPipe.Writer.WriteAsync(xorEncrypted).ConfigureAwait(false);
        Exception? xorInboundError = null;
        try
        {
            await inboundXorDecryptor.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            xorInboundError = ex;
        }

        Assert.That(xorInboundError, Is.TypeOf<InvalidPacketHeaderException>());

        var inboundModulusPipe = new Pipe();
        var inboundModulusDecryptor = new PipelinedSimpleModulusDecryptor(inboundModulusPipe.Reader, PipelinedSimpleModulusDecryptor.DefaultClientKey);
        await inboundModulusPipe.Writer.WriteAsync(c4Encrypted).ConfigureAwait(false);
        Exception? modulusInboundError = null;
        try
        {
            await inboundModulusDecryptor.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            modulusInboundError = ex;
        }

        Assert.That(modulusInboundError, Is.TypeOf<InvalidPacketHeaderException>());
    }

    private static async Task<byte[]> ReadAllBytesAsync(PipeReader reader)
    {
        using var ms = new System.IO.MemoryStream();
        while (true)
        {
            var result = await reader.ReadAsync().ConfigureAwait(false);
            foreach (var segment in result.Buffer)
            {
                ms.Write(segment.Span);
            }

            reader.AdvanceTo(result.Buffer.End);
            if (result.IsCompleted)
            {
                break;
            }
        }

        return ms.ToArray();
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

    private sealed class ExposedSimpleModulusDecryptor(PipeReader source)
        : PipelinedSimpleModulusDecryptor(source, DefaultServerKey)
    {
        public ValueTask<bool> InvokeReadPacketAsync(ReadOnlySequence<byte> packet) => this.ReadPacketAsync(packet);
    }
}
