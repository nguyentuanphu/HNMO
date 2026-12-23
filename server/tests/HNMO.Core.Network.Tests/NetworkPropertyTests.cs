// <copyright file="NetworkPropertyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using HNMO.Network;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;

[TestFixture]
public sealed class NetworkPropertyTests
{
    private const int Iterations = 100_000;

    [Test]
    public void FramingHeaderPropertyTest100k()
    {
        var rng = new Random(20261221);
        Span<byte> header = stackalloc byte[3];
        byte[] prefixes = [0xC1, 0xC2, 0xC3, 0xC4];

        for (var i = 0; i < Iterations; i++)
        {
            if (i % 5 == 0)
            {
                var unknown = (byte)rng.Next(0, 256);
                while (unknown is >= 0xC1 and <= 0xC4)
                {
                    unknown = (byte)rng.Next(0, 256);
                }

                header[0] = unknown;
                header[1] = (byte)rng.Next(0, 256);
                header[2] = (byte)rng.Next(0, 256);
                Assert.That(PacketPipeReaderBase.TryParseFrameHeader(header, ushort.MaxValue, out _), Is.False);
                continue;
            }

            var prefix = prefixes[rng.Next(prefixes.Length)];
            var isShort = prefix is 0xC1 or 0xC3;
            var size = isShort ? rng.Next(0, 256) : rng.Next(0, 65536);
            header[0] = prefix;
            if (isShort)
            {
                header[1] = (byte)size;
                header[2] = 0xAA;
            }
            else
            {
                header[1] = (byte)(size >> 8);
                header[2] = (byte)(size & 0xFF);
            }

            var minLen = isShort ? 3 : 4;
            var expectedDefault = size >= minLen && size <= PacketPipeReaderBase.DefaultMaxPacketSize;
            var actualDefault = PacketPipeReaderBase.TryParseFrameHeader(header, PacketPipeReaderBase.DefaultMaxPacketSize, out var parsed);
            Assert.That(actualDefault, Is.EqualTo(expectedDefault));
            if (actualDefault)
            {
                Assert.That(parsed, Is.EqualTo(size));
            }
        }
    }

    [Test]
    public void Xor32AndXor3PropertyTest100k()
    {
        var rng = new Random(20261222);
        var key32 = new byte[32];
        var key3 = new byte[3];
        byte[] prefixes = [0xC1, 0xC2, 0xC3, 0xC4];

        for (var i = 0; i < Iterations; i++)
        {
            rng.NextBytes(key32);
            var prefix = prefixes[i & 3];
            var headerSize = prefix.GetPacketHeaderSize();
            var len = headerSize + 1 + rng.Next(0, 96);
            var plain = new byte[len];
            rng.NextBytes(plain);
            plain[0] = prefix;
            plain.SetPacketSize();

            var buf = (byte[])plain.Clone();
            PipelinedXor32Encryptor.EncryptInPlace(buf, key32);
            if (buf[headerSize] != plain[headerSize])
            {
                Assert.Fail($"Xor32 mutated opcode byte at iteration {i}.");
            }

            PipelinedXor32Decryptor.DecryptInPlace(buf, key32);
            if (!buf.AsSpan().SequenceEqual(plain))
            {
                Assert.Fail($"Xor32 round-trip mismatch at iteration {i}.");
            }

            rng.NextBytes(key3);
            var offset = rng.Next(0, plain.Length);
            Xor3Encryptor.ApplyInPlace(buf, offset, key3);
            Xor3Encryptor.ApplyInPlace(buf, offset, key3);
            if (!buf.AsSpan().SequenceEqual(plain))
            {
                Assert.Fail($"Xor3 round-trip mismatch at iteration {i}.");
            }
        }
    }

    [Test]
    public void SimpleModulusNewVariantPropertyTest100k()
    {
        var rng = new Random(20261223);
        var keys = new SimpleModulusKeys(
            SyntheticKeyProvider.ToyModulus,
            SyntheticKeyProvider.ToyXor,
            SyntheticKeyProvider.ToyEncrypt,
            SyntheticKeyProvider.ToyDecrypt);

        var encCounter = new Counter(0, 255);
        var decCounter = new Counter(0, 255);

        for (var i = 0; i < Iterations; i++)
        {
            var payloadLen = 1 + rng.Next(0, 183); // max C3 plaintext without overflow
            var plain = new byte[2 + payloadLen];
            rng.NextBytes(plain);
            plain[0] = 0xC3;
            plain.SetPacketSize();

            var wire = PipelinedSimpleModulusEncryptor.EncryptPacket(plain, keys, encCounter);
            if (wire.Length > 255 || wire[1] != wire.Length)
            {
                Assert.Fail($"SimpleModulus wire length invariant failed at iteration {i}: len={wire.Length}, hdr={wire[1]}.");
            }

            var roundTripped = PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, decCounter);
            if (!roundTripped.AsSpan().SequenceEqual(plain))
            {
                Assert.Fail($"SimpleModulus round-trip mismatch at iteration {i}.");
            }

            if (i % 10 == 0)
            {
                var expectedAtTamper = new Counter(0, 255);
                for (var step = 0; step < (i & 255); step++)
                {
                    expectedAtTamper.Increase();
                }

                var before = expectedAtTamper.Count;
                wire[^1] ^= 0x01; // flip checksum byte
                try
                {
                    PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, expectedAtTamper);
                    Assert.Fail("Tampered checksum must fail.");
                }
                catch (InvalidBlockChecksumException)
                {
                    Assert.That(expectedAtTamper.Count, Is.EqualTo(before));
                }
                catch (InvalidBlockSizeException)
                {
                    Assert.That(expectedAtTamper.Count, Is.EqualTo(before));
                }
            }
        }
    }
}
