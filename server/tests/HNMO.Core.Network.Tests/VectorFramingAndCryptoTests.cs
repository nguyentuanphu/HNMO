// <copyright file="VectorFramingAndCryptoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;

[TestFixture]
public sealed class VectorFramingAndCryptoTests
{
    [SetUp]
    public void SetUp()
    {
        ProtocolKeyStore.Configure(new SyntheticKeyProvider());
    }

    [TearDown]
    public void TearDown()
    {
        ProtocolKeyStore.Reset();
    }

    [Test]
    public void FramingAndHeadersVectorsPass()
    {
        using var doc = VectorLoader.Load("framing-and-headers.json");
        var root = doc.RootElement;

        foreach (var fmt in root.GetProperty("header_formats").EnumerateArray())
        {
            var prefix = Convert.ToByte(fmt.GetProperty("prefix").GetString()!, 16);
            Assert.That(prefix.GetPacketHeaderSize(), Is.EqualTo(fmt.GetProperty("header_size").GetInt32()));
            Assert.That(fmt.GetProperty("reader_default_max_bytes").GetInt32(), Is.EqualTo(PacketPipeReaderBase.DefaultMaxPacketSize));
        }

        foreach (var vec in root.GetProperty("header_parse_vectors").EnumerateArray())
        {
            var id = vec.GetProperty("id").GetString()!;
            var bytes = VectorLoader.Hex(vec.GetProperty("bytes").GetString()!);
            var expected = vec.GetProperty("expected");

            if (expected.TryGetProperty("valid", out var validProp) && validProp.ValueKind == JsonValueKind.String)
            {
                Assert.That(bytes.Length, Is.LessThanOrEqualTo(2), id);
                Assert.That(PacketPipeReaderBase.TryParseFrameHeader(bytes, PacketPipeReaderBase.DefaultMaxPacketSize, out _), Is.False, id);
                continue;
            }

            if (expected.TryGetProperty("valid_at_default_reader", out var defaultValid))
            {
                Assert.That(
                    PacketPipeReaderBase.TryParseFrameHeader(bytes, PacketPipeReaderBase.DefaultMaxPacketSize, out _),
                    Is.EqualTo(defaultValid.GetBoolean()),
                    id);
                Assert.That(
                    PacketPipeReaderBase.TryParseFrameHeader(bytes, ushort.MaxValue, out var fullLen),
                    Is.EqualTo(expected.GetProperty("valid_at_65535_reader").GetBoolean()),
                    id);
                Assert.That(fullLen, Is.EqualTo(expected.GetProperty("length").GetInt32()), id);
                continue;
            }

            if (expected.TryGetProperty("framing_valid", out var framingValid))
            {
                Assert.That(
                    PacketPipeReaderBase.TryParseFrameHeader(bytes, PacketPipeReaderBase.DefaultMaxPacketSize, out _),
                    Is.EqualTo(framingValid.GetBoolean()),
                    id);

                if (expected.TryGetProperty("sm_decrypt_valid", out var smValid) && !smValid.GetBoolean())
                {
                    var decKeys = SimpleModulusKeys.CreateDecryptionKeys(new SyntheticKeyProvider().SimpleModulusServerDecryptKey);
                    Assert.Throws<ArgumentException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(bytes, decKeys, new Counter()), id);
                }

                continue;
            }

            var isValid = expected.GetProperty("valid").GetBoolean();
            var parsed = PacketPipeReaderBase.TryParseFrameHeader(bytes, PacketPipeReaderBase.DefaultMaxPacketSize, out var length);
            Assert.That(parsed, Is.EqualTo(isValid), id);

            if (isValid)
            {
                Assert.That(bytes.GetPacketHeaderSize(), Is.EqualTo(expected.GetProperty("header_size").GetInt32()), id);
                Assert.That(length, Is.EqualTo(expected.GetProperty("length").GetInt32()), id);
                var expectedCode = Convert.ToByte(expected.GetProperty("code").GetString()!, 16);
                Assert.That(bytes.GetPacketType(), Is.EqualTo(expectedCode), id);

                if (expected.GetProperty("subcode").ValueKind == JsonValueKind.String)
                {
                    var expectedSub = Convert.ToByte(expected.GetProperty("subcode").GetString()!, 16);
                    Assert.That(bytes.GetPacketSubType(), Is.EqualTo(expectedSub), id);
                }
            }
        }

        foreach (var math in root.GetProperty("simple_modulus_length_math").EnumerateArray())
        {
            var variant = math.GetProperty("variant").GetString()!;
            if (variant == "Old")
            {
                // Variant.Old is retired per spec Q6.
                continue;
            }

            var header = Convert.ToByte(math.GetProperty("header").GetString()!, 16);
            var plaintextTotal = math.GetProperty("plaintext_total").GetInt32();
            var wireTotal = math.GetProperty("wire_total").GetInt32();
            var overflows = header == 0xC3
                ? math.GetProperty("overflows_c3_byte_length").GetBoolean()
                : math.GetProperty("overflows_c4_ushort_length").GetBoolean();

            if (overflows)
            {
                Assert.Throws<InvalidOperationException>(
                    () => PipelinedSimpleModulusEncryptor.GetEncryptedSize(header, plaintextTotal, hasCounter: true),
                    $"header=0x{header:X2}, plaintext={plaintextTotal}");
            }
            else
            {
                var actual = PipelinedSimpleModulusEncryptor.GetEncryptedSize(header, plaintextTotal, hasCounter: true);
                Assert.That(actual, Is.EqualTo(wireTotal), $"header=0x{header:X2}, plaintext={plaintextTotal}");
            }
        }

        var counter = new Counter(0, 255);
        Assert.That(counter.Count, Is.EqualTo(0));
        counter.Increase();
        Assert.That(counter.Count, Is.EqualTo(1));
        for (var i = 1; i < 254; i++)
        {
            counter.Increase();
        }

        Assert.That(counter.Count, Is.EqualTo(254));
        counter.Increase();
        Assert.That(counter.Count, Is.EqualTo(255));
        counter.Increase();
        Assert.That(counter.Count, Is.EqualTo(0));
        counter.Increase();
        counter.Reset();
        Assert.That(counter.Count, Is.EqualTo(0));
    }

    [Test]
    public void XorTransformsVectorsPass()
    {
        using var doc = VectorLoader.Load("xor-transforms.json");
        var root = doc.RootElement;

        var xor32 = root.GetProperty("xor32");
        var key32 = VectorLoader.Hex(xor32.GetProperty("synthetic_key_32_bytes").GetString()!);
        foreach (var vec in xor32.GetProperty("cases").EnumerateArray())
        {
            var id = vec.GetProperty("id").GetString()!;
            var plain = VectorLoader.Hex(vec.GetProperty("plaintext").GetString()!);
            var expectedCipher = VectorLoader.Hex(vec.GetProperty("ciphertext").GetString()!);

            var enc = (byte[])plain.Clone();
            PipelinedXor32Encryptor.EncryptInPlace(enc, key32);
            Assert.That(enc, Is.EqualTo(expectedCipher), $"{id} encrypt");

            var dec = (byte[])enc.Clone();
            PipelinedXor32Decryptor.DecryptInPlace(dec, key32);
            Assert.That(dec, Is.EqualTo(plain), $"{id} decrypt");
        }

        foreach (var invalid in xor32.GetProperty("invalid_key_cases").EnumerateArray())
        {
            var len = invalid.GetProperty("key_length").GetInt32();
            var badKey = new byte[len];
            var pipe = new Pipe();
            Assert.Throws<ArgumentException>(() => new PipelinedXor32Decryptor(pipe.Reader, badKey));
            Assert.Throws<ArgumentException>(() => new PipelinedXor32Encryptor(pipe.Writer, badKey));
        }

        var xor3 = root.GetProperty("xor3");
        var key3 = VectorLoader.Hex(xor3.GetProperty("synthetic_key_3_bytes").GetString()!);
        var enc3 = new Xor3Encryptor(key3);
        var dec3 = new Xor3Decryptor(key3);
        foreach (var vec in xor3.GetProperty("cases").EnumerateArray())
        {
            var id = vec.GetProperty("id").GetString()!;
            var offset = vec.GetProperty("start_offset").GetInt32();
            var plain = VectorLoader.Hex(vec.GetProperty("plaintext").GetString()!);
            var expectedCipher = VectorLoader.Hex(vec.GetProperty("ciphertext").GetString()!);

            var buf = (byte[])plain.Clone();
            enc3.Encrypt(buf, offset);
            Assert.That(buf, Is.EqualTo(expectedCipher), $"{id} encrypt");

            dec3.Decrypt(buf, offset);
            Assert.That(buf, Is.EqualTo(plain), $"{id} roundtrip");
        }

        // PR #742 Classic chat selection assertion with synthetic keys.
        var openSource = new OpenSourceClientNetworkEncryptionFactoryPlugIn();
        var preSeason6 = new PreSeason6NetworkEncryptionFactoryPlugIn();
        Assert.That(openSource.Key, Is.EqualTo(new ClientVersion(106, 3, ClientLanguage.English)));
        Assert.That(preSeason6.Key, Is.EqualTo(default(ClientVersion)));
    }

    [Test]
    public void SimpleModulusVectorsAndQ2Q3Q4Q6Q12Pass()
    {
        using var doc = VectorLoader.Load("simple-modulus.json");
        var root = doc.RootElement;

        var keysJson = root.GetProperty("synthetic_keys_new_variant");
        var mod = VectorLoader.ReadUInt32Array(keysJson.GetProperty("modulus"));
        var enc = VectorLoader.ReadUInt32Array(keysJson.GetProperty("encrypt"));
        var dec = VectorLoader.ReadUInt32Array(keysJson.GetProperty("decrypt"));
        var xor = VectorLoader.ReadUInt32Array(keysJson.GetProperty("xor"));
        for (var i = 0; i < 4; i++)
        {
            Assert.That(((ulong)enc[i] * dec[i]) % mod[i], Is.EqualTo(1UL));
        }

        var keys = new SimpleModulusKeys(mod, xor, enc, dec);

        // 18-bit pack/unpack vector.
        var packVec = root.GetProperty("bit_packing_18bit_vector");
        var packInputs = new uint[4];
        var idx = 0;
        foreach (var hex in packVec.GetProperty("values_hex").EnumerateArray())
        {
            packInputs[idx++] = Convert.ToUInt32(hex.GetString()!, 16);
        }

        var packed = new byte[11];
        PipelinedSimpleModulusBase.Pack18BitValues(packInputs, packed);
        Assert.That(packed[..9], Is.EqualTo(VectorLoader.Hex(packVec.GetProperty("packed_bytes_0_to_8").GetString()!)));
        var unpacked = new uint[4];
        PipelinedSimpleModulusBase.Unpack18BitValues(packed, unpacked);
        Assert.That(unpacked, Is.EqualTo(packInputs));

        // Q4: AcceptWrongBlockChecksum removed.
        Assert.That(typeof(PipelinedSimpleModulusDecryptor).GetProperty("AcceptWrongBlockChecksum"), Is.Null);

        foreach (var vec in root.GetProperty("cases").EnumerateArray())
        {
            var id = vec.GetProperty("id").GetString()!;
            switch (id)
            {
                case "new-c3-single-block-counter-0":
                case "new-c3-two-blocks-counter-1":
                {
                    var counterVal = vec.GetProperty("counter").GetInt32();
                    var plain = VectorLoader.Hex(vec.GetProperty("plaintext_packet").GetString()!);
                    var expectedWire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    var encCounter = new Counter(0, 255);
                    for (var s = 0; s < counterVal; s++)
                    {
                        encCounter.Increase();
                    }

                    var wire = PipelinedSimpleModulusEncryptor.EncryptPacket(plain, keys, encCounter);
                    Assert.That(wire, Is.EqualTo(expectedWire), id);
                    Assert.That(encCounter.Count, Is.EqualTo(vec.GetProperty("expected_counter_after").GetInt32()), id);

                    var decCounter = new Counter(0, 255);
                    for (var s = 0; s < counterVal; s++)
                    {
                        decCounter.Increase();
                    }

                    var decrypted = PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, decCounter);
                    Assert.That(decrypted, Is.EqualTo(plain), $"{id} decrypt");
                    Assert.That(decCounter.Count, Is.EqualTo(vec.GetProperty("expected_counter_after").GetInt32()), $"{id} counter");
                    break;
                }

                case "failure-wrong-checksum-strict":
                {
                    var wire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    var c = new Counter(0, 255);
                    Assert.Throws<InvalidBlockChecksumException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, c), id);
                    Assert.That(c.Count, Is.EqualTo(0), id);
                    break;
                }

                case "quirk-wrong-checksum-accepted":
                {
                    // Q4: Core always rejects bad checksums.
                    var wire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    Assert.Throws<InvalidBlockChecksumException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, new Counter()), id);
                    break;
                }

                case "failure-block-size-exceeds-8":
                {
                    var wire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    var c = new Counter(0, 255);
                    Assert.Throws<InvalidBlockSizeException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, c), id);
                    Assert.That(c.Count, Is.EqualTo(0), id);
                    break;
                }

                case "failure-counter-mismatch":
                {
                    var wire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    var c = new Counter(0, 255);
                    c.Increase(); // expects 1, wire carries 0
                    Assert.Throws<InvalidPacketCounterException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, c), id);
                    Assert.That(c.Count, Is.EqualTo(1), id);
                    break;
                }

                case "failure-non-multiple-content-size":
                {
                    var wire = VectorLoader.Hex(vec.GetProperty("wire_packet").GetString()!);
                    Assert.Throws<ArgumentException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(wire, keys, new Counter()), id);
                    break;
                }

                case "failure-key-file-bad-magic":
                case "failure-key-file-zero-or-misaligned-length":
                {
                    var bytes = VectorLoader.Hex(vec.GetProperty("file_bytes").GetString()!);
                    using var ms = new MemoryStream(bytes);
                    Assert.That(SimpleModulusKeySerializer.TryDeserialize(ms, out _), Is.False, id);
                    break;
                }
            }
        }

        // Valid .dat serialize + deserialize round-trip with synthetic mask.
        using (var ms = new MemoryStream())
        {
            var words = keys.GetEncryptionKeys();
            SimpleModulusKeySerializer.Serialize(ms, words);
            ms.Position = 0;
            Assert.That(SimpleModulusKeySerializer.TryDeserialize(ms, out var roundTripped), Is.True);
            Assert.That(roundTripped, Is.EqualTo(words));
        }

        // C3 length 255 OK, C3 186-byte plaintext (wire 266 > 255) throws InvalidOperationException (spec Q2).
        var c3Max = new byte[185];
        c3Max[0] = 0xC3;
        c3Max[2] = 0xAA;
        c3Max.SetPacketSize();
        var c3MaxWire = PipelinedSimpleModulusEncryptor.EncryptPacket(c3Max, keys, new Counter());
        Assert.That(c3MaxWire.Length, Is.EqualTo(255));
        Assert.That(c3MaxWire[1], Is.EqualTo(255));
        Assert.That(PipelinedSimpleModulusDecryptor.DecryptPacket(c3MaxWire, keys, new Counter()), Is.EqualTo(c3Max));

        var c3Overflow = new byte[186];
        c3Overflow[0] = 0xC3;
        c3Overflow[2] = 0xAA;
        c3Overflow.SetPacketSize();
        Assert.Throws<InvalidOperationException>(() => PipelinedSimpleModulusEncryptor.EncryptPacket(c3Overflow, keys, new Counter()));

        // Q3/Q6: DecryptKey.Length != 4 rejected as retired Variant.Old.
        var oldVariantKeys = new SimpleModulusKeys(new uint[16], new uint[16], new uint[16], new uint[16]);
        var dummyPipe = new Pipe();
        Assert.Throws<NotSupportedException>(() => new PipelinedSimpleModulusEncryptor(dummyPipe.Writer, oldVariantKeys));
        Assert.Throws<NotSupportedException>(() => new PipelinedSimpleModulusDecryptor(dummyPipe.Reader, oldVariantKeys));

        // Q12: blockSize == 0 on block 0 keeps sizeCounter == 0, so block 1 re-checks counter byte.
        var twoBlocks = new byte[2 + 22];
        twoBlocks[0] = 0xC3;
        twoBlocks[1] = (byte)twoBlocks.Length;
        PipelinedSimpleModulusEncryptor.EncryptBlock(ReadOnlySpan<byte>.Empty, keys, twoBlocks.AsSpan(2, 11));
        PipelinedSimpleModulusEncryptor.EncryptBlock([0x05, 0x11, 0x22], keys, twoBlocks.AsSpan(13, 11));
        var q12Counter = new Counter(0, 255); // expects 0, block 1 carries 5 -> InvalidPacketCounterException
        Assert.Throws<InvalidPacketCounterException>(() => PipelinedSimpleModulusDecryptor.DecryptPacket(twoBlocks, keys, q12Counter));
    }

    [Test]
    public void LegacyHelperQuirksAndKeyBundleWork()
    {
        // Q5 inverted legacy endian helper names.
        byte[] bytes = [0x01, 0x02, 0x03, 0x04];
        Assert.That(bytes.MakeDwordBigEndian(0), Is.EqualTo(0x04030201u));
        Assert.That(bytes.MakeDwordSmallEndian(0), Is.EqualTo(0x01020304u));
        Assert.That(bytes.MakeWordBigEndian(0), Is.EqualTo(0x0201));
        Assert.That(bytes.MakeWordSmallEndian(0), Is.EqualTo(0x0102));
        Assert.That(bytes.TryMakeWordBigEndian(3), Is.EqualTo(0));
        Assert.That(NumberConversionExtensions.MakeWord(0x34, 0x12), Is.EqualTo(0x1234));
        Assert.That(NumberConversionExtensions.MakeDword(0x78, 0x56, 0x34, 0x12), Is.EqualTo(0x12345678u));
        Assert.That(((ushort)0xABCD).GetHighByte(), Is.EqualTo(0xAB));
        Assert.That(((ushort)0xABCD).GetLowByte(), Is.EqualTo(0xCD));
        Assert.That(((short)-1).ToUnsigned(), Is.EqualTo(ushort.MaxValue));
        Assert.That(((ushort)0xFFFF).ToSigned(), Is.EqualTo((short)-1));
        Assert.That(0x12345678u.GetByte(2), Is.EqualTo(0x34));
        Assert.That(Encoding.ASCII.GetBytes("hi\0ignored").ExtractString(0, 10, Encoding.ASCII), Is.EqualTo("hi"));
        Assert.That(new byte[] { 0xC1, 0x03, 0xF1 }.AsString(), Is.EqualTo("C1 03 F1"));

        using (var ms = new MemoryStream([0x04, 0x03, 0x02, 0x01]))
        {
            Assert.That(ms.ReadInteger(), Is.EqualTo(0x01020304u));
        }

        using (var shortMs = new MemoryStream([0x01, 0x02]))
        {
            Assert.Throws<EndOfStreamException>(() => shortMs.ReadInteger());
        }

        // Q11 InvalidPacketHeaderException copies buffers and preserves Position.
        byte[] hdr = [0xDE, 0xAD, 0xBE];
        byte[] buf = [0xDE, 0xAD, 0xBE, 0xEF];
        var ex = new InvalidPacketHeaderException(hdr, buf, 42);
        hdr[0] = 0;
        buf[0] = 0;
        Assert.That(ex.Header[0], Is.EqualTo(0xDE));
        Assert.That(ex.BufferContent[0], Is.EqualTo(0xDE));
        Assert.That(ex.Position, Is.EqualTo(42));
        Assert.That(ex.Message, Does.Contain("DE AD BE").And.Contain("42"));

        // ProtocolKeyStore reset throws cleanly when unset, and binary bundle loads cleanly.
        ProtocolKeyStore.Reset();
        Assert.Throws<InvalidOperationException>(() => _ = DefaultKeys.Xor32Key);
        using (var bundle = new MemoryStream())
        {
            var provider = new SyntheticKeyProvider();
            bundle.Write("HNPK"u8);
            bundle.WriteByte(0x01);
            bundle.Write(provider.Xor3Keys);
            bundle.Write(provider.Xor32Key);
            bundle.Write(provider.PreSeason6Xor32Key);
            using var bw = new BinaryWriter(bundle, Encoding.UTF8, leaveOpen: true);
            foreach (var arr in new[]
                     {
                         provider.SimpleModulusServerDecryptKey,
                         provider.SimpleModulusClientDecryptKey,
                         provider.SimpleModulusServerEncryptKey,
                         provider.SimpleModulusClientEncryptKey,
                         provider.FileKeyMask,
                     })
            {
                foreach (var w in arr)
                {
                    bw.Write(w);
                }
            }

            bw.Flush();
            bundle.Position = 0;
            Assert.That(ProtocolKeyStore.TryLoadFromStream(bundle), Is.True);
            Assert.That(DefaultKeys.Xor3Keys, Is.EqualTo(SyntheticKeyProvider.StandardXor3));
            Assert.That(DefaultKeys.Xor32Key, Is.EqualTo(SyntheticKeyProvider.StandardXor32));
        }
    }
}
