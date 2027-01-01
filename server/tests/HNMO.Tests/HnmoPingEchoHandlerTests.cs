// <copyright file="HnmoPingEchoHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers.Binary;
using HNMO.GameServer.MessageHandler;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HnmoPingEchoHandlerPlugIn"/> packet length and header validation.
/// </summary>
[TestFixture]
public sealed class HnmoPingEchoHandlerTests
{
    private static byte[] MakePacket(int bufferLength, ushort headerLength, byte type = 0xC2, byte group = 0xF5, byte subCode = 0x86)
    {
        var bytes = new byte[bufferLength];
        if (bufferLength > 0)
        {
            bytes[0] = type;
        }

        if (bufferLength >= 3)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(1, 2), headerLength);
        }

        if (bufferLength >= 4)
        {
            bytes[3] = group;
        }

        if (bufferLength >= 5)
        {
            bytes[4] = subCode;
        }

        return bytes;
    }

    [Test]
    public void Valid13BytePacket_IsAccepted()
    {
        var packet = MakePacket(13, 13);
        Assert.That(HnmoPingEchoHandlerPlugIn.IsValidPingPacket(packet), Is.True);
    }

    [Test]
    public void Packet12Bytes_IsRejected()
    {
        var packet = MakePacket(12, 12);
        Assert.That(HnmoPingEchoHandlerPlugIn.IsValidPingPacket(packet), Is.False);
    }

    [Test]
    public void Packet14Bytes_IsRejected()
    {
        var packet = MakePacket(14, 14);
        Assert.That(HnmoPingEchoHandlerPlugIn.IsValidPingPacket(packet), Is.False);
    }

    [TestCase((ushort)0)]
    [TestCase((ushort)12)]
    [TestCase((ushort)14)]
    [TestCase((ushort)256)]
    public void LyingC2HeaderLength_IsRejected(ushort headerLength)
    {
        var packet = MakePacket(13, headerLength);
        Assert.That(HnmoPingEchoHandlerPlugIn.IsValidPingPacket(packet), Is.False);
    }
}
