// <copyright file="PacketEdgeCaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Packets.Tests;

using System;
using System.Text;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ChatServer;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ConnectServer;
using NUnit.Framework;

/// <summary>Boundary and framing edge-case tests for <see cref="ByteSpanExtensions"/> and generated packet wrappers.</summary>
[TestFixture]
public sealed class PacketEdgeCaseTests
{
    [Test]
    public void BitfieldHelpersPreserveNeighboringBitsAndMaskOverflowValues()
    {
        Span<byte> buf = [0b1010_0101];
        buf.SetBoolean(true, 1);
        buf.SetBoolean(false, 7);
        Assert.That(buf[0], Is.EqualTo(0b0010_0111));
        Assert.That(buf.GetBoolean(1), Is.True);
        Assert.That(((ReadOnlySpan<byte>)buf).GetBoolean(7), Is.False);

        // Write 3-bit value 0b11111 (masked to 0b111) into bits 2..4 without touching bits 0..1 or 5..7.
        buf.SetByteValue(0b11111, bitCount: 3, bitOffset: 2);
        Assert.That(buf[0], Is.EqualTo(0b0011_1111));
        Assert.That(buf.GetByteValue(bitCount: 3, bitOffset: 2), Is.EqualTo(0b111));
        Assert.That(((ReadOnlySpan<byte>)buf).GetByteValue(bitCount: 2, bitOffset: 0), Is.EqualTo(0b11));
    }

    [Test]
    public void StringAndHexHelpersHandleBoundaryInputsCleanly()
    {
        byte[] raw = Encoding.ASCII.GetBytes("Hi\0Ignored");
        Assert.That(raw.AsSpan().ExtractString(0, 10, Encoding.ASCII), Is.EqualTo("Hi"));
        Assert.That(raw.AsSpan().ExtractString(raw.Length, 4, Encoding.ASCII), Is.EqualTo(string.Empty));
        Assert.That(raw.AsSpan().ExtractString(0, 0, Encoding.ASCII), Is.EqualTo(string.Empty));
        Assert.That(Encoding.ASCII.GetBytes("ABCD").AsSpan().ExtractString(Encoding.ASCII), Is.EqualTo("ABCD"));
        Assert.Throws<ArgumentNullException>(() => raw.AsSpan().ExtractString(0, 2, null!));

        Span<byte> target = [0xFF, 0xFF, 0xFF, 0xFF];
        target.WriteString("A", Encoding.ASCII);
        Assert.That(target.ToArray(), Is.EqualTo(new byte[] { (byte)'A', 0x00, 0x00, 0x00 }));
        target.WriteString(null, Encoding.ASCII);
        Assert.That(target.ToArray(), Is.EqualTo(new byte[] { 0x00, 0x00, 0x00, 0x00 }));
        Assert.Throws<ArgumentNullException>(() =>
        {
            Span<byte> s = [0x01];
            s.WriteString("x", null!);
        });

        Assert.That(ReadOnlySpan<byte>.Empty.AsString(), Is.EqualTo(string.Empty));
        var large = new byte[200]; // charLength = 599 (> 512 stackalloc threshold -> heap branch).
        large[0] = 0x0A;
        large[^1] = 0xFE;
        var hex = large.AsSpan().AsString();
        Assert.That(hex.Length, Is.EqualTo(599));
        Assert.That(hex, Does.StartWith("0A 00 "));
        Assert.That(hex, Does.EndWith(" 00 FE"));
    }

    [Test]
    public void FramingHeadersAndTruncatedSpansBehaveConsistentlyAcrossC1ToC4()
    {
        // C1 ConnectServer Hello packet.
        var helloBytes = new byte[Hello.Length];
        _ = new Hello(helloBytes);
        Assert.That(helloBytes[0], Is.EqualTo(0xC1));
        Assert.That(helloBytes[1], Is.EqualTo(Hello.Length));

        // C2 ConnectServer ServerListResponse sizing with zero vs multiple entries.
        Assert.That(ServerListResponse.GetRequiredSize(0), Is.EqualTo(7));
        Assert.That(ServerListResponse.GetRequiredSize(2), Is.GreaterThan(7));
        var listBytes = new byte[ServerListResponse.GetRequiredSize(1)];
        var list = new ServerListResponse(listBytes) { ServerCount = 1 };
        Assert.That(listBytes[0], Is.EqualTo(0xC2));
        Assert.That(((listBytes[1] << 8) | listBytes[2]), Is.EqualTo(listBytes.Length));
        Assert.That(list.ServerCount, Is.EqualTo(1));

        // C3 ClientToServer Ping header bytes & round-trip.
        var pingBytes = new byte[Ping.Length];
        var ping = new Ping(pingBytes) { TickCount = 42, AttackSpeed = 10, MagicSpeed = 20 };
        Assert.That(pingBytes[0], Is.EqualTo(0xC3));
        Assert.That(pingBytes[1], Is.EqualTo(Ping.Length));
        Assert.That((ping.TickCount, ping.AttackSpeed, ping.MagicSpeed), Is.EqualTo((42u, (ushort)10, (ushort)20)));

        // C1 ChatServer ChatMessage length validation & empty message round-trip.
        var emptyChatSize = ChatMessage.GetRequiredSize(0);
        var chatBytes = new byte[emptyChatSize];
        var chat = new ChatMessage(chatBytes) { SenderIndex = 3, MessageLength = 0 };
        Assert.That(chatBytes[0], Is.EqualTo(0xC1));
        Assert.That(chat.SenderIndex, Is.EqualTo(3));

        // Truncated spans fail deterministically on fixed-size Ref wrappers.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<byte> shortSpan = stackalloc byte[2];
            PingRef r = shortSpan;
            _ = r.TickCount;
        });
    }
}
