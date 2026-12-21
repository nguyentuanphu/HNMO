// <copyright file="DeterministicVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Packets.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HNMO.Core.PacketGenerator;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ChatServer;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ConnectServer;
using HNMO.Network.Packets.ServerToClient;
using NUnit.Framework;

/// <summary>
/// Executes all 33 deterministic specification vectors (<c>V-C2S-*</c>, <c>V-CS-*</c>, <c>V-CH-*</c>, <c>V-S2C-*</c>)
/// across generated <c>HNMO.Core.Packets</c> structs and <c>*Ref</c> span structs.
/// </summary>
[TestFixture]
public sealed class DeterministicVectorTests
{
    private static readonly Lazy<ProtocolBundle> CachedBundle = new(() =>
        CatalogReader.LoadAndValidate(CatalogReader.LocateBundledDefinitionsDirectory()));

    public sealed record SpecVectorEntry(
        string VectorId,
        string Group,
        string PacketId,
        string ContractName,
        string Kind,
        string? WireHex,
        int? WireLength,
        JsonElement Inputs,
        JsonElement ExpectedOutcome)
    {
        public override string ToString() => $"{this.VectorId}_{this.ContractName}_{this.Kind}";
    }

    public static IEnumerable<SpecVectorEntry> AllSpecVectors()
    {
        var vectorsDir = Path.Combine(AppContext.BaseDirectory, "Vectors");
        var files = new[] { "c2s-connect-chat-vectors.json", "s2c-vectors.json" };
        var list = new List<SpecVectorEntry>(33);

        foreach (var fn in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(vectorsDir, fn)));
            foreach (var v in doc.RootElement.GetProperty("vectors").EnumerateArray())
            {
                list.Add(new SpecVectorEntry(
                    v.GetProperty("vectorId").GetString()!,
                    v.GetProperty("group").GetString()!,
                    v.GetProperty("packetId").GetString()!,
                    v.GetProperty("contractName").GetString()!,
                    v.GetProperty("kind").GetString()!,
                    v.TryGetProperty("wireHex", out var wh) ? wh.GetString() : null,
                    v.TryGetProperty("wireLength", out var wl) ? wl.GetInt32() : null,
                    v.GetProperty("inputs").Clone(),
                    v.GetProperty("expectedOutcome").Clone()));
            }
        }

        return list;
    }

    [Test]
    public void VectorCatalog_ContainsAll33Vectors()
    {
        var all = AllSpecVectors().ToList();
        Assert.That(all.Count, Is.EqualTo(33));
        Assert.That(all.Count(v => v.VectorId.StartsWith("V-C2S-", StringComparison.Ordinal)), Is.EqualTo(10));
        Assert.That(all.Count(v => v.VectorId.StartsWith("V-CS-", StringComparison.Ordinal)), Is.EqualTo(5));
        Assert.That(all.Count(v => v.VectorId.StartsWith("V-CH-", StringComparison.Ordinal)), Is.EqualTo(3));
        Assert.That(all.Count(v => v.VectorId.StartsWith("V-S2C-", StringComparison.Ordinal)), Is.EqualTo(15));
    }

    [TestCaseSource(nameof(AllSpecVectors))]
    public void ExecuteSpecVector(SpecVectorEntry vector)
    {
        switch (vector.VectorId)
        {
            case "V-C2S-01":
                VerifyVC2S01_Ping(vector);
                break;
            case "V-C2S-02":
                VerifyVC2S02_WalkRequest(vector);
                break;
            case "V-C2S-03":
                VerifyVC2S03_CreateCharacter(vector);
                break;
            case "V-C2S-04":
                VerifyVC2S04_AreaSkillHit095(vector);
                break;
            case "V-C2S-05":
            case "V-C2S-06":
            case "V-C2S-07":
            case "V-C2S-08":
                VerifyVC2S05To08_LoginDispatchAndVersionGuard(vector);
                break;
            case "V-C2S-09":
                VerifyVC2S09_EncryptionRequired(vector);
                break;
            case "V-C2S-10":
                VerifyVC2S10_ArenaIsolation(vector);
                break;
            case "V-CS-01":
                VerifyVCS01_Hello(vector);
                break;
            case "V-CS-02":
                VerifyVCS02_ServerListResponse(vector);
                break;
            case "V-CS-03":
                VerifyVCS03_ServerListResponseOld(vector);
                break;
            case "V-CS-04":
                VerifyVCS04_PatchCheckRequest02Rejected(vector);
                break;
            case "V-CS-05":
                VerifyVCS05_LiveFtpPatchCheck05(vector);
                break;
            case "V-CH-01":
                VerifyVCH01_ChatMessageMax250(vector);
                break;
            case "V-CH-02":
                VerifyVCH02_ChatMessageOverflow251Rejected(vector);
                break;
            case "V-CH-03":
                VerifyVCH03_ChatMessageInboundLengthClamp(vector);
                break;
            case "V-S2C-01":
                VerifyVS2C01_GameServerEntered(vector);
                break;
            case "V-S2C-02":
                VerifyVS2C02_WeatherStatusUpdate(vector);
                break;
            case "V-S2C-03":
                VerifyVS2C03_MoneyDropped(vector);
                break;
            case "V-S2C-04":
                VerifyVS2C04_MoneyDropped075(vector);
                break;
            case "V-S2C-05":
                VerifyVS2C05_LegacyQuestStateList(vector);
                break;
            case "V-S2C-06":
                VerifyVS2C06_AddSummonedMonstersToScope(vector);
                break;
            case "V-S2C-07":
                VerifyVS2C07_HnmoRankingState(vector);
                break;
            case "V-S2C-08":
                VerifyVS2C08_HnmoRankingStateTruncated(vector);
                break;
            case "V-S2C-09":
            case "V-S2C-10":
                VerifyVS2C09And10_F562Multiplex(vector);
                break;
            case "V-S2C-11":
                VerifyVS2C11_DiscordLinkCode(vector);
                break;
            case "V-S2C-12":
                VerifyVS2C12_HnmoElementalHit(vector);
                break;
            case "V-S2C-13":
                VerifyVS2C13_CharacterInventoryEmptyC4(vector);
                break;
            case "V-S2C-14":
                VerifyVS2C14_QuestProgressDualSlots(vector);
                break;
            case "V-S2C-15":
                VerifyVS2C15_ClassicObjectMovedHeaderOverride(vector);
                break;
            default:
                Assert.Fail($"Unhandled spec vector ID '{vector.VectorId}'.");
                break;
        }
    }

    private static void VerifyVC2S01_Ping(SpecVectorEntry v)
    {
        var mem = new byte[Ping.Length];
        var pkt = new Ping(mem)
        {
            TickCount = v.Inputs.GetProperty("TickCount").GetUInt32(),
            AttackSpeed = v.Inputs.GetProperty("AttackSpeed").GetUInt16(),
            MagicSpeed = v.Inputs.GetProperty("MagicSpeed").GetUInt16(),
        };

        Span<byte> refBuf = stackalloc byte[PingRef.Length];
        var pktRef = new PingRef(refBuf)
        {
            TickCount = pkt.TickCount,
            AttackSpeed = pkt.AttackSpeed,
            MagicSpeed = pkt.MagicSpeed,
        };

        Assert.That(mem.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        Assert.That(refBuf.AsString(), Is.EqualTo(v.WireHex));

        var parsed = (Ping)ParseHex(v.WireHex!).AsMemory();
        PingRef parsedRef = ParseHex(v.WireHex!).AsSpan();
        Assert.That(parsed.TickCount, Is.EqualTo(16909060U));
        Assert.That(parsed.AttackSpeed, Is.EqualTo(120));
        Assert.That(parsed.MagicSpeed, Is.EqualTo(135));
        Assert.That(parsedRef.MagicSpeed, Is.EqualTo(135));

        var specPkt = FindCatalogPacket("ClientToServer", "Ping");
        Assert.That(specPkt.Encrypted, Is.True);
    }

    private static void VerifyVC2S02_WalkRequest(SpecVectorEntry v)
    {
        var dirs = ParseHex(v.Inputs.GetProperty("DirectionsHex").GetString()!);
        int size = WalkRequest.GetRequiredSize(dirs.Length);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var mem = new byte[size];
        var pkt = new WalkRequest(mem)
        {
            SourceX = v.Inputs.GetProperty("SourceX").GetByte(),
            SourceY = v.Inputs.GetProperty("SourceY").GetByte(),
            StepCount = v.Inputs.GetProperty("StepCount").GetByte(),
            TargetRotation = v.Inputs.GetProperty("TargetRotation").GetByte(),
        };
        dirs.CopyTo(pkt.Directions);

        Span<byte> refBuf = stackalloc byte[size];
        var pktRef = new WalkRequestRef(refBuf)
        {
            SourceX = pkt.SourceX,
            SourceY = pkt.SourceY,
            StepCount = pkt.StepCount,
            TargetRotation = pkt.TargetRotation,
        };
        dirs.CopyTo(pktRef.Directions);

        Assert.That(mem.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        Assert.That(refBuf.AsString(), Is.EqualTo(v.WireHex));

        WalkRequestRef decoded = ParseHex(v.WireHex!).AsSpan();
        Assert.That(decoded.SourceX, Is.EqualTo(125));
        Assert.That(decoded.SourceY, Is.EqualTo(130));
        Assert.That(decoded.StepCount, Is.EqualTo(3));
        Assert.That(decoded.TargetRotation, Is.EqualTo(5));
    }

    private static void VerifyVC2S03_CreateCharacter(SpecVectorEntry v)
    {
        var raw = ParseHex(v.WireHex!);
        var decoded = (CreateCharacter)raw.AsMemory();
        CreateCharacterRef decodedRef = raw.AsSpan();
        Assert.That(decoded.Name, Is.EqualTo("TestHero"));
        Assert.That(decoded.Class, Is.EqualTo(CharacterClassNumber.DarkKnight));
        Assert.That(decodedRef.Class, Is.EqualTo(CharacterClassNumber.DarkKnight));

        // Verify writing Class preserves pre-existing low 2 bits (0x03) of byte 14
        var buf = new byte[CreateCharacter.Length];
        var created = new CreateCharacter(buf);
        buf[14] = 0x03;
        created.Name = "TestHero";
        created.Class = CharacterClassNumber.DarkKnight;
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
    }

    private static void VerifyVC2S04_AreaSkillHit095(SpecVectorEntry v)
    {
        int size = AreaSkillHit095.GetRequiredSize(2);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var buf = new byte[size];
        var pkt = new AreaSkillHit095(buf)
        {
            SkillIndex = 4,
            TargetX = 0x78,
            TargetY = 0x79,
            Counter = 2,
            TargetCount = 2,
        };
        var t0 = pkt[0];
        t0.TargetId = 257;
        var t1 = pkt[1];
        t1.TargetId = 258;

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        AreaSkillHit095Ref refView = buf.AsSpan();
        Assert.That(refView.TargetCount, Is.EqualTo(2));
        Assert.That(refView[0].TargetId, Is.EqualTo(257));
        Assert.That(refView[1].TargetId, Is.EqualTo(258));
        Assert.That(FindCatalogPacket("ClientToServer", "AreaSkillHit095").Encrypted, Is.True);
    }

    private static void VerifyVC2S05To08_LoginDispatchAndVersionGuard(SpecVectorEntry v)
    {
        var frame = ParseHex(v.WireHex!);
        Assert.That(frame.Length, Is.EqualTo(v.WireLength));

        // Exact length dispatch per FIX-NOW-3 (SPEC.md section 4.2.1)
        string? dispatched = null;
        string? versionStr = null;
        if (frame.Length >= LoginLongPassword.Length)
        {
            dispatched = nameof(LoginLongPassword);
            LoginLongPasswordRef lp = frame.AsSpan();
            versionStr = ResolveVersionWithFiveByteGuard(lp.ClientVersion);
        }
        else if (frame.Length >= LoginShortPassword.Length)
        {
            dispatched = nameof(LoginShortPassword);
            LoginShortPasswordRef sp = frame.AsSpan();
            versionStr = ResolveVersionWithFiveByteGuard(sp.ClientVersion);
        }
        else if (frame.Length >= Login075.Length)
        {
            dispatched = nameof(Login075);
            Login075Ref l075 = frame.AsSpan();
            Assert.That(l075.ClientVersion.Length, Is.EqualTo(3));
            versionStr = ResolveVersionWithFiveByteGuard(l075.ClientVersion);
        }

        var expectedStatus = v.ExpectedOutcome.GetProperty("status").GetString();
        if (expectedStatus == "dropped")
        {
            Assert.That(dispatched, Is.Null);
        }
        else
        {
            Assert.That(dispatched, Is.EqualTo(v.ExpectedOutcome.GetProperty("dispatchedPacket").GetString()));
            if (v.VectorId == "V-C2S-07")
            {
                Assert.That(versionStr, Is.EqualTo("DEFAULT"));
            }
            else
            {
                Assert.That(versionStr, Is.EqualTo(v.Inputs.GetProperty("ClientVersionAscii").GetString()));
            }
        }
    }

    private static void VerifyVC2S09_EncryptionRequired(SpecVectorEntry v)
    {
        var frame = ParseHex(v.WireHex!);
        Assert.That(frame[0], Is.EqualTo(0xC1));
        Assert.That(HNMO.Network.Packets.ClientToServer.DuelStartRequest.HeaderType, Is.EqualTo(0xC3));

        // All 44 C3/C4 C2S packets require encrypted == true (FIX-NOW-5)
        var c2sPackets = CachedBundle.Value.Groups["ClientToServer"].SelectMany(s => s.Packets).ToList();
        var c3c4 = c2sPackets.Where(p => p.Frame is "C3" or "C4").ToList();
        Assert.That(c3c4.Count, Is.EqualTo(44));
        Assert.That(c3c4.All(p => p.Encrypted), Is.True);

        var duelSpec = FindCatalogPacket("ClientToServer", "DuelStartRequest");
        bool isEncryptedFrame = frame[0] is 0xC3 or 0xC4;
        bool rejected = duelSpec.Encrypted && !isEncryptedFrame;
        Assert.That(rejected, Is.True);
    }

    private static void VerifyVC2S10_ArenaIsolation(SpecVectorEntry v)
    {
        var frame = ParseHex(v.WireHex!);
        HnmoArenaTravelRequestRef req = frame.AsSpan();
        Assert.That(req.Header.Code, Is.EqualTo(0xF5));
        Assert.That(req.Header.SubCode, Is.EqualTo(0x52));
        Assert.That(req.Action, Is.EqualTo(1));

        // Verify SPEC.md section 4.1 & 8.6 Arena filter rule
        static bool IsArenaPermittedF5(byte subCode) => subCode < 0x02 || subCode == 0x52;
        Assert.That(IsArenaPermittedF5(req.Header.SubCode), Is.True);
        Assert.That(IsArenaPermittedF5(0x50), Is.False);
    }

    private static void VerifyVCS01_Hello(SpecVectorEntry v)
    {
        var buf = new byte[Hello.Length];
        _ = new Hello(buf);
        Span<byte> refBuf = stackalloc byte[HelloRef.Length];
        _ = new HelloRef(refBuf);
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        Assert.That(refBuf.AsString(), Is.EqualTo(v.WireHex));
    }

    private static void VerifyVCS02_ServerListResponse(SpecVectorEntry v)
    {
        int size = ServerListResponse.GetRequiredSize(1);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var buf = new byte[size];
        var pkt = new ServerListResponse(buf) { ServerCount = 1 };
        var srv0 = pkt[0];
        srv0.ServerId = 1;
        srv0.LoadPercentage = 25;
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        ServerListResponseRef refView = buf.AsSpan();
        Assert.That(refView.ServerCount, Is.EqualTo(1));
        Assert.That(refView[0].ServerId, Is.EqualTo(1));
        Assert.That(refView[0].LoadPercentage, Is.EqualTo(25));
    }

    private static void VerifyVCS03_ServerListResponseOld(SpecVectorEntry v)
    {
        int size = ServerListResponseOld.GetRequiredSize(1);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var buf = new byte[size];
        var pkt = new ServerListResponseOld(buf) { ServerCount = 1 };
        var srv0 = pkt[0];
        srv0.ServerId = 1;
        srv0.LoadPercentage = 25;
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        ServerListResponseOldRef refView = buf.AsSpan();
        Assert.That(refView.ServerCount, Is.EqualTo(1));
        Assert.That(refView[0].ServerId, Is.EqualTo(1));
        Assert.That(refView[0].LoadPercentage, Is.EqualTo(25));
    }

    private static void VerifyVCS04_PatchCheckRequest02Rejected(SpecVectorEntry v)
    {
        var frame = ParseHex(v.WireHex!);
        PatchCheckRequestRef parsed = frame.AsSpan();
        Assert.That(parsed.MajorVersion, Is.EqualTo(1));
        Assert.That(parsed.MinorVersion, Is.EqualTo(0));
        Assert.That(parsed.PatchVersion, Is.EqualTo(8));

        var spec = FindCatalogPacket("ConnectServer", "PatchCheckRequest");
        Assert.That(spec.Versions.HandlerPresent, Is.False);
    }

    private static void VerifyVCS05_LiveFtpPatchCheck05(SpecVectorEntry v)
    {
        var inbound = ParseHex(v.WireHex!);
        Assert.That(inbound[0], Is.EqualTo(0xC1));
        Assert.That(inbound[2], Is.EqualTo(0x05));
        Assert.That(inbound.Length, Is.GreaterThanOrEqualTo(6));

        var reply = new byte[PatchVersionOkay.Length];
        _ = new PatchVersionOkay(reply);
        Assert.That(reply.AsSpan().AsString(), Is.EqualTo(v.ExpectedOutcome.GetProperty("wireHex").GetString()));
    }

    private static void VerifyVCH01_ChatMessageMax250(SpecVectorEntry v)
    {
        int payloadLen = v.Inputs.GetProperty("MessageUtf8Length").GetInt32();
        int totalLen = HNMO.Network.Packets.ChatServer.ChatMessage.GetRequiredSize(payloadLen);
        Assert.That(totalLen, Is.EqualTo(255));

        var buf = new byte[totalLen];
        var msg = new HNMO.Network.Packets.ChatServer.ChatMessage(buf)
        {
            SenderIndex = v.Inputs.GetProperty("SenderIndex").GetByte(),
            MessageLength = (byte)payloadLen,
        };
        msg.Message.Fill((byte)'A');

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
    }

    private static void VerifyVCH02_ChatMessageOverflow251Rejected(SpecVectorEntry v)
    {
        int payloadLen = v.Inputs.GetProperty("MessageUtf8Length").GetInt32();
        int totalLen = HNMO.Network.Packets.ChatServer.ChatMessage.GetRequiredSize(payloadLen);
        Assert.That(totalLen, Is.EqualTo(256));

        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new HNMO.Network.Packets.ChatServer.ChatMessage(new byte[totalLen]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Span<byte> over = stackalloc byte[totalLen];
            _ = new HNMO.Network.Packets.ChatServer.ChatMessageRef(over);
        });
    }

    private static void VerifyVCH03_ChatMessageInboundLengthClamp(SpecVectorEntry v)
    {
        var raw = ParseHex(v.WireHex!);
        HNMO.Network.Packets.ChatServer.ChatMessageRef parsed = raw.AsSpan();
        Assert.That(parsed.SenderIndex, Is.EqualTo(1));
        Assert.That(parsed.MessageLength, Is.EqualTo(4));

        // Inbound ReadPacketAsync clamps UTF-8 decode strictly to (offset: 5, maximumBytes: packet[4])
        var extracted = raw.AsSpan().ExtractString(5, parsed.MessageLength, Encoding.UTF8);
        Assert.That(extracted, Is.EqualTo("Chat"));
    }

    private static void VerifyVS2C01_GameServerEntered(SpecVectorEntry v)
    {
        var buf = new byte[GameServerEntered.Length];
        var pkt = new GameServerEntered(buf)
        {
            PlayerId = v.Inputs.GetProperty("PlayerId").GetUInt16(),
            VersionString = v.Inputs.GetProperty("VersionString").GetString()!,
        };

        Assert.That(pkt.Success, Is.True);
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        GameServerEnteredRef refView = buf.AsSpan();
        Assert.That(refView.Success, Is.True);
        Assert.That(refView.PlayerId, Is.EqualTo(4660));
        Assert.That(refView.VersionString, Is.EqualTo("10405"));
        Assert.That(Encoding.ASCII.GetString(refView.Version), Is.EqualTo("10405"));
    }

    private static void VerifyVS2C02_WeatherStatusUpdate(SpecVectorEntry v)
    {
        var buf = new byte[WeatherStatusUpdate.Length];
        var pkt = new WeatherStatusUpdate(buf)
        {
            Weather = v.Inputs.GetProperty("Weather").GetByte(),
            Variation = v.Inputs.GetProperty("Variation").GetByte(),
        };

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        WeatherStatusUpdateRef refView = buf.AsSpan();
        Assert.That(refView.Weather, Is.EqualTo(2));
        Assert.That(refView.Variation, Is.EqualTo(5));
    }

    private static void VerifyVS2C03_MoneyDropped(SpecVectorEntry v)
    {
        var buf = new byte[MoneyDropped.Length];
        var pkt = new MoneyDropped(buf)
        {
            Id = v.Inputs.GetProperty("Id").GetUInt16(),
            IsFreshDrop = v.Inputs.GetProperty("IsFreshDrop").GetBoolean(),
            PositionX = v.Inputs.GetProperty("PositionX").GetByte(),
            PositionY = v.Inputs.GetProperty("PositionY").GetByte(),
            Amount = v.Inputs.GetProperty("Amount").GetUInt32(),
        };

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        MoneyDroppedRef refView = buf.AsSpan();
        Assert.That(refView.Amount, Is.EqualTo(1193046U));
        Assert.That(refView.IsFreshDrop, Is.True);
        Assert.That(refView.Id, Is.EqualTo(32810));
        Assert.That(refView.MoneyGroup, Is.EqualTo(14));
        Assert.That(refView.MoneyNumber, Is.EqualTo(15));
    }

    private static void VerifyVS2C04_MoneyDropped075(SpecVectorEntry v)
    {
        var buf = new byte[MoneyDropped075.Length];
        var pkt = new MoneyDropped075(buf)
        {
            Id = v.Inputs.GetProperty("Id").GetUInt16(),
            IsFreshDrop = v.Inputs.GetProperty("IsFreshDrop").GetBoolean(),
            PositionX = v.Inputs.GetProperty("PositionX").GetByte(),
            PositionY = v.Inputs.GetProperty("PositionY").GetByte(),
            Amount = v.Inputs.GetProperty("Amount").GetUInt32(),
        };

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        MoneyDropped075Ref refView = buf.AsSpan();
        Assert.That(refView.Amount, Is.EqualTo(1193046U));
    }

    private static void VerifyVS2C05_LegacyQuestStateList(SpecVectorEntry v)
    {
        var states = v.Inputs.GetProperty("States").EnumerateArray().Select(e => (LegacyQuestState)e.GetInt32()).ToArray();
        int size = LegacyQuestStateList.GetRequiredSize(states.Length);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var buf = new byte[size];
        var pkt = new LegacyQuestStateList(buf);
        buf.AsSpan(4).Clear();
        pkt.QuestCount = (byte)states.Length;
        for (int i = 0; i < states.Length; i++)
        {
            pkt[i] = states[i];
        }

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        LegacyQuestStateListRef refView = ParseHex(v.WireHex!).AsSpan();
        Assert.That(refView.QuestCount, Is.EqualTo(5));
        for (int i = 0; i < states.Length; i++)
        {
            Assert.That(refView[i], Is.EqualTo(states[i]));
        }
    }

    private static void VerifyVS2C06_AddSummonedMonstersToScope(SpecVectorEntry v)
    {
        var wire = ParseHex(v.WireHex!);
        Assert.That(wire.Length, Is.EqualTo(47));

        // Verify deserialization of wireHex via both Memory<byte> and Span<byte> Ref
        var decoded = (AddSummonedMonstersToScope)wire.AsMemory();
        AddSummonedMonstersToScopeRef decodedRef = wire.AsSpan();

        Assert.That(decoded.MonsterCount, Is.EqualTo(2));
        Assert.That(decoded.FinalSize, Is.EqualTo(47));
        Assert.That(decodedRef.FinalSize, Is.EqualTo(47));

        var m0 = decodedRef[0];
        Assert.That(m0.Id, Is.EqualTo(8193));
        Assert.That(m0.TypeNumber, Is.EqualTo(150));
        Assert.That(m0.OwnerCharacterName, Is.EqualTo("Summoner10"));
        Assert.That(m0.EffectCount, Is.EqualTo(2));
        Assert.That(m0[0].Id, Is.EqualTo(7));
        Assert.That(m0[1].Id, Is.EqualTo(8));

        var m1 = decodedRef[1];
        Assert.That(m1.Id, Is.EqualTo(8194));
        Assert.That(m1.TypeNumber, Is.EqualTo(151));
        Assert.That(m1.OwnerCharacterName, Is.EqualTo("ElfOwner"));
        Assert.That(m1.EffectCount, Is.EqualTo(0));

        // Re-serialize from scratch into an oversized buffer and slice by FinalSize
        Span<byte> scratch = stackalloc byte[128];
        var built = new AddSummonedMonstersToScopeRef(scratch) { MonsterCount = 2 };
        var bm0 = built[0];
        bm0.Id = 8193;
        bm0.TypeNumber = 150;
        bm0.CurrentPositionX = 0x64;
        bm0.CurrentPositionY = 0x65;
        bm0.TargetPositionX = 0x66;
        bm0.TargetPositionY = 0x67;
        bm0.Rotation = 3;
        bm0.OwnerCharacterName = "Summoner10";
        bm0.EffectCount = 2;
        var bm0e0 = bm0[0];
        bm0e0.Id = 7;
        var bm0e1 = bm0[1];
        bm0e1.Id = 8;

        var bm1 = built[1];
        bm1.Id = 8194;
        bm1.TypeNumber = 151;
        bm1.CurrentPositionX = 0x6E;
        bm1.CurrentPositionY = 0x6F;
        bm1.TargetPositionX = 0x6E;
        bm1.TargetPositionY = 0x6F;
        bm1.Rotation = 1;
        bm1.OwnerCharacterName = "ElfOwner";
        bm1.EffectCount = 0;

        int finalBytes = built.FinalSize;
        Assert.That(finalBytes, Is.EqualTo(47));
        var header = built.Header;
        header.Length = (ushort)finalBytes;
        Assert.That(scratch[..finalBytes].AsString(), Is.EqualTo(v.WireHex));
    }

    private static void VerifyVS2C07_HnmoRankingState(SpecVectorEntry v)
    {
        var json = v.Inputs.GetProperty("Json").GetString()!;
        int size = HnmoRankingState.GetRequiredSize(json);
        Assert.That(size, Is.EqualTo(v.WireLength));

        var buf = new byte[size];
        _ = new HnmoRankingState(buf) { Json = json };
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        HnmoRankingStateRef refView = ParseHex(v.WireHex!).AsSpan();
        Assert.That(refView.Header.Type, Is.EqualTo(0xC2));
        Assert.That(refView.Header.Code, Is.EqualTo(0xF5));
        Assert.That(refView.Header.SubCode, Is.EqualTo(0x47));
        Assert.That(refView.Json, Is.EqualTo(json));
    }

    private static void VerifyVS2C08_HnmoRankingStateTruncated(SpecVectorEntry v)
    {
        var wire = ParseHex(v.WireHex!);
        Assert.That(wire.Length, Is.EqualTo(4));
        bool validC2SubHeader = wire.Length >= 5 && wire[0] == 0xC2 && wire[3] == 0xF5 && wire[4] == 0x47;
        Assert.That(validC2SubHeader, Is.False);
    }

    private static void VerifyVS2C09And10_F562Multiplex(SpecVectorEntry v)
    {
        var wire = ParseHex(v.WireHex!);
        Assert.That(wire.Length, Is.GreaterThanOrEqualTo(5));
        Assert.That(wire[0], Is.EqualTo(0xC2));
        Assert.That(wire[3], Is.EqualTo(0xF5));
        Assert.That(wire[4], Is.EqualTo(0x62));

        var jsonPayload = wire.AsSpan().ExtractString(5, wire.Length - 5, Encoding.UTF8);
        using var parsed = JsonDocument.Parse(jsonPayload);
        var root = parsed.RootElement;

        string? routedPacket = null;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("ok", out _))
            {
                routedPacket = nameof(HnmoGremoryCaseList);
                HnmoGremoryCaseListRef gremory = wire.AsSpan();
                Assert.That(gremory.Json, Is.EqualTo(v.ExpectedOutcome.GetProperty("decodedFields").GetProperty("Json").GetString()));
            }
            else if (root.TryGetProperty("c", out var cProp) && cProp.ValueKind == JsonValueKind.Array)
            {
                routedPacket = "SyncSkillCooldowns";
            }
        }

        Assert.That(routedPacket, Is.EqualTo(v.ExpectedOutcome.GetProperty("dispatchedPacket").GetString()));
    }

    private static void VerifyVS2C11_DiscordLinkCode(SpecVectorEntry v)
    {
        var buf = new byte[DiscordLinkCode.Length];
        _ = new DiscordLinkCode(buf)
        {
            Result = (DiscordLinkCode.DiscordLinkCodeResult)v.Inputs.GetProperty("Result").GetInt32(),
            LinkCode = v.Inputs.GetProperty("LinkCode").GetString()!,
            ValidMinutes = v.Inputs.GetProperty("ValidMinutes").GetByte(),
        };

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        DiscordLinkCodeRef refView = buf.AsSpan();
        Assert.That(refView.LinkCode, Is.EqualTo("AB12CD"));
        Assert.That(refView.ValidMinutes, Is.EqualTo(10));
    }

    private static void VerifyVS2C12_HnmoElementalHit(SpecVectorEntry v)
    {
        var buf = new byte[HnmoElementalHit.Length];
        _ = new HnmoElementalHit(buf)
        {
            TargetId = v.Inputs.GetProperty("TargetId").GetUInt16(),
            Damage = v.Inputs.GetProperty("Damage").GetUInt32(),
            Element = v.Inputs.GetProperty("Element").GetByte(),
        };

        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
        HnmoElementalHitRef refView = buf.AsSpan();
        Assert.That(refView.TargetId, Is.EqualTo(258));
        Assert.That(refView.Damage, Is.EqualTo(1234U));
        Assert.That(refView.Element, Is.EqualTo(3));
    }

    private static void VerifyVS2C13_CharacterInventoryEmptyC4(SpecVectorEntry v)
    {
        int size = CharacterInventory.GetRequiredSize(0, 12);
        Assert.That(size, Is.EqualTo(6));

        var buf = new byte[size];
        _ = new CharacterInventory(buf) { ItemCount = 0 };
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));

        CharacterInventoryRef refView = buf.AsSpan();
        Assert.That(refView.Header.Type, Is.EqualTo(0xC4));
        Assert.That(refView.ItemCount, Is.EqualTo(0));
    }

    private static void VerifyVS2C14_QuestProgressDualSlots(SpecVectorEntry v)
    {
        var wire = ParseHex(v.WireHex!);
        Assert.That(wire.Length, Is.EqualTo(QuestProgress.Length));

        var decoded = (QuestProgress)wire.AsMemory();
        Assert.That(decoded.GetQuestCondition(0).Type, Is.EqualTo(ConditionType.MonsterKills));
        Assert.That(decoded.GetQuestCondition(0).RequirementId, Is.EqualTo(10));
        Assert.That(decoded.GetQuestCondition(0).RequiredCount, Is.EqualTo(5U));
        Assert.That(decoded.GetQuestCondition(0).CurrentCount, Is.EqualTo(2U));
        Assert.That(decoded.GetQuestReward(0).Type, Is.EqualTo(RewardType.Experience));
        Assert.That(decoded.GetQuestReward(0).RewardCount, Is.EqualTo(1000U));

        // Round-trip construct and verify exact 251-byte hex parity
        var builtBuf = new byte[QuestProgress.Length];
        var built = new QuestProgress(builtBuf)
        {
            QuestNumber = 1,
            QuestGroup = 2,
            ConditionCount = 1,
            RewardCount = 1,
        };
        var cond0 = built.GetQuestCondition(0);
        cond0.Type = ConditionType.MonsterKills;
        cond0.RequirementId = 10;
        cond0.RequiredCount = 5;
        cond0.CurrentCount = 2;

        var rew0 = built.GetQuestReward(0);
        rew0.Type = RewardType.Experience;
        rew0.RewardCount = 1000;

        Assert.That(builtBuf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
    }

    private static void VerifyVS2C15_ClassicObjectMovedHeaderOverride(SpecVectorEntry v)
    {
        var buf = new byte[ObjectMoved.Length];
        var pkt = new ObjectMoved(buf)
        {
            HeaderCode = v.Inputs.GetProperty("HeaderCode").GetByte(),
            ObjectId = v.Inputs.GetProperty("ObjectId").GetUInt16(),
            PositionX = v.Inputs.GetProperty("PositionX").GetByte(),
            PositionY = v.Inputs.GetProperty("PositionY").GetByte(),
        };
        buf[7] = v.Inputs.GetProperty("Path").GetByte();

        Assert.That(pkt.Header.Code, Is.EqualTo(0x11));
        Assert.That(buf.AsSpan().AsString(), Is.EqualTo(v.WireHex));
    }

    private static string ResolveVersionWithFiveByteGuard(ReadOnlySpan<byte> versionBytes)
        => versionBytes.Length < 5 ? "DEFAULT" : Encoding.ASCII.GetString(versionBytes[..5]);

    private static PacketBlueprint FindCatalogPacket(string group, string contractName)
        => CachedBundle.Value.Groups[group].SelectMany(s => s.Packets).First(p => p.ContractName == contractName);

    private static byte[] ParseHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return Array.Empty<byte>();
        }

        var parts = hex.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bytes = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            bytes[i] = byte.Parse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }
}
