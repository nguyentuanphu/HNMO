// <copyright file="PacketReplayRunnerTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Tests;

using HNMO.CoreParityHarness.Replay;
using NUnit.Framework;

[TestFixture]
public sealed class PacketReplayRunnerTests
{
    private static readonly RealmId[] AllRealms = [RealmId.S6, RealmId.S9, RealmId.Arena, RealmId.Classic];

    [Test]
    public void CollectingPacketCaptureSink_MapsSentFlagToDirection()
    {
        var sink = new CollectingPacketCaptureSink("conn-1", "sess-1", () => TimeSpan.FromMilliseconds(42));
        sink.PacketCaptured([0xC1, 0x04, 0x0E, 0x01], sent: false);
        sink.PacketCaptured([0xC1, 0x05, 0xF1, 0x00, 0x01], sent: true);

        Assert.That(sink.Frames, Has.Count.EqualTo(2));
        Assert.That(sink.Frames[0].Direction, Is.EqualTo(PacketDirection.C2S));
        Assert.That(sink.Frames[1].Direction, Is.EqualTo(PacketDirection.S2C));
        Assert.That(PacketFrameReader.ExtractC2SFrames(sink.Frames), Has.Count.EqualTo(1));
        Assert.That(PacketFrameReader.ExtractS2CFrames(sink.Frames), Has.Count.EqualTo(1));
    }

    [Test]
    public void ReadRawStream_SplitsC1C2C3C4FramesMatchingCapturedPacketReaderRules()
    {
        var c1 = new byte[] { 0xC1, 0x04, 0x00, 0xAA };
        var c2 = new byte[260];
        c2[0] = 0xC2;
        c2[1] = (byte)(c2.Length >> 8);
        c2[2] = (byte)(c2.Length & 0xFF);
        c2[3] = 0x12;
        c2[4] = 0x34;
        var c3 = new byte[] { 0xC3, 0x05, 0xF1, 0x00, 0x09 };
        var c4 = new byte[] { 0xC4, 0x00, 0x05, 0xF3, 0x03 };

        var combined = c1.Concat(c2).Concat(c3).Concat(c4).ToArray();
        var frames = PacketFrameReader.ReadRawStream(combined, PacketDirection.S2C);

        Assert.That(frames, Has.Count.EqualTo(4));
        Assert.That(frames[0].Payload, Is.EqualTo(c1));
        Assert.That(frames[1].Payload.Length, Is.EqualTo(260));
        Assert.That(frames[1].Code, Is.EqualTo((byte)0x12));
        Assert.That(frames[1].SubCode, Is.EqualTo((byte)0x34));
        Assert.That(frames[2].Payload, Is.EqualTo(c3));
        Assert.That(frames[3].Payload, Is.EqualTo(c4));
    }

    [Test]
    public void ReadRawStream_InvalidPrefixOrTruncation_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => PacketFrameReader.ReadRawStream([0xD1, 0x04, 0x00, 0x00], PacketDirection.S2C));
        Assert.Throws<FormatException>(() => PacketFrameReader.ReadRawStream([0xC1, 0x02, 0x00], PacketDirection.S2C));
        Assert.Throws<FormatException>(() => PacketFrameReader.ReadRawStream([0xC2, 0x00, 0x03, 0x00], PacketDirection.S2C));
        Assert.Throws<FormatException>(() => PacketFrameReader.ReadRawStream([0xC1, 0x05, 0x00, 0x01], PacketDirection.S2C));
        Assert.Throws<FormatException>(() => PacketFrameReader.ReadRawStream([0xC1, 0x03], PacketDirection.S2C));
    }

    [Test]
    public void ReadCaptureCsv_ParsesArchivedSessionFormatIncludingOptionalSequence()
    {
        const string csv = """
            2026-12-21T00:00:00Z
            100;True;4;C1 04 0E 01;1
            200;False;5;C1 05 F1 00 7F;2
            """;

        var frames = PacketFrameReader.ReadCaptureCsv(csv);
        Assert.That(frames, Has.Count.EqualTo(2));
        Assert.That(frames[0].Direction, Is.EqualTo(PacketDirection.C2S));
        Assert.That(frames[0].Timestamp, Is.EqualTo(TimeSpan.FromTicks(100)));
        Assert.That(frames[1].Direction, Is.EqualTo(PacketDirection.S2C));
        Assert.That(frames[1].Code, Is.EqualTo((byte)0xF1));
        Assert.That(frames[1].SubCode, Is.EqualTo((byte)0x00));
    }

    [Test]
    public void CompareFrames_AllFourRealms_MatchingStreamsPassAndIgnoreMetadataAndC2S()
    {
        var runner = new PacketReplayRunner(PacketNormalizationPolicy.Default, _ => "off");
        var oldFrames = new[]
        {
            new PacketFrame(PacketDirection.C2S, [0xC1, 0x04, 0x0E, 0x01], TimeSpan.FromSeconds(1), "conn-old", "sess-old"),
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x06, 0xF1, 0x00, 0x01, 0x02], TimeSpan.FromSeconds(2), "conn-old", "sess-old"),
        };
        var newFrames = new[]
        {
            new PacketFrame(PacketDirection.C2S, [0xC1, 0x04, 0x0E, 0xFF], TimeSpan.FromSeconds(9), "conn-new", "sess-new"),
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x06, 0xF1, 0x00, 0x01, 0x02], TimeSpan.FromSeconds(10), "conn-new", "sess-new"),
        };

        foreach (var realm in AllRealms)
        {
            var report = runner.CompareFrames("login", realm, oldFrames, newFrames);
            Assert.That(report.Success, Is.True, $"Expected pass for realm {realm}");
            Assert.That(report.ComparedByteCount, Is.EqualTo(6));
        }
    }

    [Test]
    public void CompareFrames_StrictPolicy_DetectsTimestampConnectionIdAndSessionId()
    {
        var runner = new PacketReplayRunner(PacketNormalizationPolicy.None, _ => "off");
        var oldFrames = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x04, 0xF1, 0x00], TimeSpan.FromTicks(1), "conn-a", "sess-a"),
        };
        var newFrames = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x04, 0xF1, 0x00], TimeSpan.FromTicks(2), "conn-b", "sess-b"),
        };

        var report = runner.CompareFrames("strict", RealmId.S6, oldFrames, newFrames);
        Assert.That(report.Success, Is.False);
        Assert.That(report.Mismatches, Has.Count.EqualTo(3));
    }

    [TestCase(RealmId.S6, "s6")]
    [TestCase(RealmId.S9, "s9")]
    [TestCase(RealmId.Arena, "arena")]
    [TestCase(RealmId.Classic, "classic")]
    public void CompareRawS2CStreams_SingleByteMismatch_ReportsExactOffsetAndBytes(RealmId realm, string realmKey)
    {
        var runner = new PacketReplayRunner(PacketNormalizationPolicy.Default, _ => "off");
        byte[] oldStream = [0xC1, 0x05, 0xF1, 0x00, 0x42];
        byte[] newStream = [0xC1, 0x05, 0xF1, 0x00, 0x43];

        var report = runner.CompareRawS2CStreams("welcome", realm, oldStream, newStream);
        Assert.That(report.Success, Is.False);
        Assert.That(report.Mismatches, Has.Count.EqualTo(1));
        Assert.That(report.Mismatches[0].ToString(), Is.EqualTo($"welcome / {realmKey} / frame #0 offset 4 (0xF1-0x00) -> expected 0x42 vs actual 0x43 (byte mismatch at frame offset 4, stream offset 4)"));
    }

    [Test]
    public void CompareFrames_ByteMaskRule_NormalizesOnlyAllowlistedBytes()
    {
        var policy = PacketNormalizationPolicy.WithByteRules(
            new PacketByteMaskRule
            {
                Name = "s2c-ephemeral-session-id",
                Reason = "Server assigns a random 2-byte connection ID on welcome packet",
                PacketCode = 0xF1,
                PacketSubCode = 0x00,
                Offset = 4,
                Length = 2,
            },
            new PacketByteMaskRule
            {
                Name = "s2c-server-timestamp",
                Reason = "4-byte wall-clock timestamp in keepalive echo",
                PacketCode = 0xF1,
                PacketSubCode = 0x00,
                Offset = 6,
                Length = 4,
            });

        var runner = new PacketReplayRunner(policy, _ => "off");
        var oldFrames = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x0B, 0xF1, 0x00, 0x11, 0x22, 0xAA, 0xBB, 0xCC, 0xDD, 0x55]),
        };
        var matchingNew = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x0B, 0xF1, 0x00, 0x99, 0x88, 0x01, 0x02, 0x03, 0x04, 0x55]),
        };
        Assert.That(runner.CompareFrames("welcome", RealmId.S6, oldFrames, matchingNew).Success, Is.True);

        // Adjacent un-allowlisted byte (offset 10) must still fail!
        var badPayloadByte = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x0B, 0xF1, 0x00, 0x99, 0x88, 0x01, 0x02, 0x03, 0x04, 0x56]),
        };
        var mismatchReport = runner.CompareFrames("welcome", RealmId.S6, oldFrames, badPayloadByte);
        Assert.That(mismatchReport.Success, Is.False);
        Assert.That(mismatchReport.Mismatches.Single().ByteOffset, Is.EqualTo(10));

        // Changing the subcode on new must NOT let the byte mask suppress the mismatch.
        var wrongSubCode = new[]
        {
            new PacketFrame(PacketDirection.S2C, [0xC1, 0x0B, 0xF1, 0x01, 0x99, 0x88, 0x01, 0x02, 0x03, 0x04, 0x55]),
        };
        var subCodeReport = runner.CompareFrames("welcome", RealmId.S6, oldFrames, wrongSubCode);
        Assert.That(subCodeReport.Success, Is.False);
        Assert.That(subCodeReport.Mismatches.Any(m => m.ByteOffset == 3), Is.True);
        Assert.That(subCodeReport.Mismatches.Any(m => m.ByteOffset == 4), Is.True);
    }

    [Test]
    public void CompareFrames_And_CompareRawS2CStreams_RefuseWhenHubNotOff()
    {
        var runner = new PacketReplayRunner(PacketNormalizationPolicy.Default, _ => null);
        Assert.Throws<DeveloperHubGuardException>(() => runner.CompareFrames("x", RealmId.S6, [], []));
        Assert.Throws<DeveloperHubGuardException>(() => runner.CompareRawS2CStreams("x", RealmId.Classic, [], []));
    }

    [Test]
    public void ReadNormalizedJson_ParsesEnvelopeAndBareArray()
    {
        const string envelope = """
            {
              "realm": "arena",
              "connectionId": "c1",
              "sessionId": "s1",
              "frames": [
                { "direction": "C->S", "hex": "C1 04 0E 01", "timestampTicks": 10 },
                { "direction": "S2C", "hex": "C104F100", "timestampTicks": 20 }
              ]
            }
            """;

        var frames = PacketFrameReader.ReadNormalizedJson(envelope);
        Assert.That(frames, Has.Count.EqualTo(2));
        Assert.That(frames[0].ConnectionId, Is.EqualTo("c1"));
        Assert.That(frames[1].SessionId, Is.EqualTo("s1"));
        Assert.That(frames[1].Direction, Is.EqualTo(PacketDirection.S2C));
    }
}
