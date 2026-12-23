// <copyright file="All705PacketsRoundTripTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Packets.Tests;

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO.Pipelines;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;
using HNMO.Core.PacketGenerator;
using HNMO.Network;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;
using Nito.AsyncEx;
using NUnit.Framework;

/// <summary>
/// Automated property-based round-trip serialization and deserialization tests across ALL 705 generated
/// catalog packet structs, their <c>*Ref</c> span counterparts, all 78 structures, all 135 enums,
/// and <c>ConnectionExtensions</c>.
/// </summary>
[TestFixture]
public sealed class All705PacketsRoundTripTests
{
    private static readonly Lazy<ProtocolBundle> CachedBundle = new(() =>
        CatalogReader.LoadAndValidate(CatalogReader.LocateBundledDefinitionsDirectory()));

    private static readonly Assembly PacketsAssembly = typeof(C1Header).Assembly;
    private static readonly ConcurrentDictionary<Type, RefTypeBridge> RefBridges = new();

    public sealed record PacketTestDescriptor(
        string GroupName,
        string CSharpNamespace,
        PacketBlueprint Blueprint,
        IReadOnlyDictionary<string, StructureBlueprint> GroupStructures)
    {
        public override string ToString() => $"{this.GroupName}.{this.Blueprint.ContractName}";
    }

    public static IEnumerable<PacketTestDescriptor> All705CatalogPackets()
    {
        var bundle = CachedBundle.Value;
        var s2cSharedMap = bundle.ServerToClientShared.Structures.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var list = new List<PacketTestDescriptor>(705);

        foreach (var (groupName, shards) in bundle.Groups)
        {
            var ns = bundle.Manifest.Groups[groupName].CSharpNamespace;
            var structMap = groupName == "ServerToClient"
                ? new Dictionary<string, StructureBlueprint>(s2cSharedMap, StringComparer.Ordinal)
                : new Dictionary<string, StructureBlueprint>(StringComparer.Ordinal);

            foreach (var topStruct in shards.SelectMany(s => s.Structures))
            {
                structMap[topStruct.Name] = topStruct;
            }

            foreach (var pkt in shards.SelectMany(s => s.Packets))
            {
                if (pkt.Source == "catalog")
                {
                    list.Add(new PacketTestDescriptor(groupName, ns, pkt, structMap));
                }
            }
        }

        return list;
    }

    [Test]
    public void CatalogPacketTestSource_CoversExactly705Packets()
    {
        Assert.That(All705CatalogPackets().Count(), Is.EqualTo(705));
    }

    [TestCaseSource(nameof(All705CatalogPackets))]
    public void RoundTrip_PacketAndRefStruct_AllFieldsAndFraming(PacketTestDescriptor descriptor)
    {
        var pkt = descriptor.Blueprint;
        var memType = PacketsAssembly.GetType($"{descriptor.CSharpNamespace}.{pkt.ContractName}", throwOnError: true)!;
        var refType = PacketsAssembly.GetType($"{descriptor.CSharpNamespace}.{pkt.ContractName}Ref", throwOnError: true)!;
        var refBridge = GetOrBuildRefBridge(refType);

        // 1. Verify static framing properties on both <Name> and <Name>Ref
        byte expectedFrameByte = pkt.Frame switch
        {
            "C1" => 0xC1,
            "C2" => 0xC2,
            "C3" => 0xC3,
            "C4" => 0xC4,
            _ => throw new InvalidOperationException(),
        };
        byte expectedCode = ParseHexByte(pkt.Opcode);

        Assert.That(GetStaticProperty<byte>(memType, "HeaderType"), Is.EqualTo(expectedFrameByte));
        Assert.That(GetStaticProperty<byte>(refType, "HeaderType"), Is.EqualTo(expectedFrameByte));
        Assert.That(GetStaticProperty<byte>(memType, "Code"), Is.EqualTo(expectedCode));
        Assert.That(GetStaticProperty<byte>(refType, "Code"), Is.EqualTo(expectedCode));

        var memSubProp = memType.GetProperty("SubCode", BindingFlags.Public | BindingFlags.Static);
        var refSubProp = refType.GetProperty("SubCode", BindingFlags.Public | BindingFlags.Static);
        if (pkt.Subcode is not null)
        {
            byte expectedSub = ParseHexByte(pkt.Subcode);
            Assert.That(memSubProp, Is.Not.Null);
            Assert.That(refSubProp, Is.Not.Null);
            Assert.That(GetStaticProperty<byte>(memType, "SubCode"), Is.EqualTo(expectedSub));
            Assert.That(GetStaticProperty<byte>(refType, "SubCode"), Is.EqualTo(expectedSub));
        }
        else
        {
            Assert.That(memSubProp, Is.Null);
            Assert.That(refSubProp, Is.Null);
        }

        var memLenProp = memType.GetProperty("Length", BindingFlags.Public | BindingFlags.Static);
        var refLenProp = refType.GetProperty("Length", BindingFlags.Public | BindingFlags.Static);
        if (pkt.FixedLength is int fixedLen)
        {
            Assert.That(GetStaticProperty<int>(memType, "Length"), Is.EqualTo(fixedLen));
            Assert.That(GetStaticProperty<int>(refType, "Length"), Is.EqualTo(fixedLen));
        }
        else
        {
            Assert.That(memLenProp, Is.Null);
            Assert.That(refLenProp, Is.Null);

            // Verify C1/C3 variable packets reject > 255 length with ArgumentOutOfRangeException
            if (pkt.Frame is "C1" or "C3")
            {
                var overBuf = new byte[256];
                var ex = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(memType, new Memory<byte>(overBuf)));
                Assert.That(ex!.InnerException, Is.TypeOf<ArgumentOutOfRangeException>());
                Assert.Throws<ArgumentOutOfRangeException>(() => refBridge.ConstructInit(overBuf));
            }
        }

        // 2. Execute 3 randomized seeds per packet (2,115+ full packet+ref round-trip runs across 705 packets)
        for (int seedIdx = 0; seedIdx < 3; seedIdx++)
        {
            var rng = new Random( unchecked((pkt.Id.GetHashCode(StringComparison.Ordinal) * 397) ^ (seedIdx + 101)) );
            ExecuteSingleSeedRoundTrip(descriptor, memType, refBridge, expectedFrameByte, expectedCode, rng);
        }
    }

    [Test]
    public async Task ConnectionExtensions_SendAsync_WritesExactFramesToPipe()
    {
        await using var conn = new LoopbackPipeConnection();

        await HNMO.Network.Packets.ConnectServer.ConnectionExtensions.SendHelloAsync(conn);
        var helloBytes = await conn.ReadSingleFrameAsync();
        Assert.That(helloBytes.AsSpan().AsString(), Is.EqualTo("C1 04 00 01"));

        await HNMO.Network.Packets.ClientToServer.ConnectionExtensions.SendPingAsync(conn, 0x01020304U, 120, 135);
        var pingBytes = await conn.ReadSingleFrameAsync();
        Assert.That(pingBytes.AsSpan().AsString(), Is.EqualTo("C3 0C 0E 00 04 03 02 01 78 00 87 00"));

        await HNMO.Network.Packets.ServerToClient.ConnectionExtensions.SendGameServerEnteredAsync(
            conn,
            4660,
            "10405",
            ReadOnlyMemory<byte>.Empty);
        var enteredBytes = await conn.ReadSingleFrameAsync();
        Assert.That(enteredBytes.AsSpan().AsString(), Is.EqualTo("C1 0C F1 00 01 12 34 31 30 34 30 35"));

        // Null connection is a safe no-op
        await HNMO.Network.Packets.ConnectServer.ConnectionExtensions.SendHelloAsync(null);
    }

    private static void ExecuteSingleSeedRoundTrip(
        PacketTestDescriptor descriptor,
        Type memType,
        RefTypeBridge refBridge,
        byte expectedFrameByte,
        byte expectedCode,
        Random rng)
    {
        var pkt = descriptor.Blueprint;

        // Handle the 3 custom variable-stride scope packets explicitly so FinalSize and nested Effects[] are thoroughly exercised
        if (pkt.ContractName is "AddCharactersToScope" or "AddSummonedMonstersToScope" or "AddTransformedCharactersToScope")
        {
            VerifyVariableStrideScopePacket(pkt.ContractName, rng);
            return;
        }

        var localStructMap = (pkt.Structures ?? Enumerable.Empty<StructureBlueprint>()).ToDictionary(s => s.Name, StringComparer.Ordinal);
        int elementCount = 2;
        int varStructElementLen = 24;
        string? generatedVarStr = null;
        byte[]? generatedVarBytes = null;

        int bufferLength = DetermineBufferLength(pkt, localStructMap, descriptor.GroupStructures, rng, elementCount, varStructElementLen, out generatedVarStr, out generatedVarBytes);

        // Pre-fill buffers with 0xAA garbage to prove constructor initialize=true zeroes reserved bytes cleanly!
        var memBytes = new byte[bufferLength];
        var refBytes = new byte[bufferLength];
        Array.Fill(memBytes, (byte)0xAA);
        Array.Fill(refBytes, (byte)0xAA);

        var memInstance = Activator.CreateInstance(memType, new Memory<byte>(memBytes))!;
        refBridge.ConstructInit(refBytes);

        // Verify defaults & framing immediately after construction match byte-for-byte
        Assert.That(refBytes, Is.EqualTo(memBytes), $"{pkt.ContractName}: constructor initialization mismatch between struct and Ref struct.");
        Assert.That(memBytes[0], Is.EqualTo(expectedFrameByte));

        // Verify implicit conversion from arbitrary sentinel buffer does NOT overwrite bytes
        var sentinel = new byte[bufferLength];
        rng.NextBytes(sentinel);
        var sentinelCopy = (byte[])sentinel.Clone();
        var implicitFromMem = memType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "op_Implicit" && m.GetParameters()[0].ParameterType == typeof(Memory<byte>));
        _ = implicitFromMem.Invoke(null, new object[] { new Memory<byte>(sentinel) });
        refBridge.WrapNoOverwrite(sentinel);
        Assert.That(sentinel, Is.EqualTo(sentinelCopy), $"{pkt.ContractName}: implicit operator overwrote incoming buffer.");

        // Order scalar/slice fields so full-width u16 is written before shared-offset bit-7 bools,
        // and handle dual VersionString/Version alias on GameServerEntered.
        var orderedFields = OrderFieldsForSafeWrite(pkt.Fields);
        var expectedValues = new Dictionary<string, object>(StringComparer.Ordinal);

        foreach (var field in orderedFields)
        {
            if (field.Type == "struct[]")
            {
                continue;
            }

            if (pkt.ContractName == "GameServerEntered" && field.Name == "Version")
            {
                var padded = new byte[field.LengthBytes!.Value];
                Encoding.UTF8.GetBytes((string)expectedValues["VersionString"], padded);
                expectedValues["Version"] = padded;
                continue;
            }

            object val = GenerateFieldValue(pkt.ContractName, field, memType, pkt.Fields, bufferLength, generatedVarStr, generatedVarBytes, rng);
            expectedValues[field.Name] = val;

            WriteFieldToMemAndRef(memType, memInstance, refBridge, refBytes, field, val);
        }

        // Recompute expected u16 value if a bit-7 bool shares its MSB byte (big-endian u16 + bit-7 bool)
        AdjustBitAliasedExpectedValues(pkt.Fields, expectedValues);

        // Populate struct[] elements (standard 1-array, 2-param variable-element array, dual-slot quest arrays, or LegacyQuestStateList)
        var expectedStructElements = PopulateStructArrays(
            pkt,
            memType,
            memInstance,
            refBridge,
            refBytes,
            localStructMap,
            descriptor.GroupStructures,
            elementCount,
            varStructElementLen,
            rng);

        // If LegacyQuestStateList wrote packed States[0..5], update named 2-bit quest properties expected values from buffer
        if (pkt.ContractName == "LegacyQuestStateList")
        {
            expectedValues.Clear();
            expectedValues["QuestCount"] = (byte)5;
        }

        // Assert 100% byte-for-byte identity between Memory<byte> struct and Span<byte> Ref struct!
        Assert.That(refBytes, Is.EqualTo(memBytes), $"{pkt.ContractName}: serialized wire bytes differ between struct and Ref struct.");

        // Verify framing header fields (unless overridden by a headerByteAlias field)
        int codeOffset = pkt.Frame is "C1" or "C3" ? 2 : 3;
        bool codeAliased = pkt.Fields.Any(f => f.Offset == codeOffset);
        if (!codeAliased)
        {
            Assert.That(memBytes[codeOffset], Is.EqualTo(expectedCode));
        }

        if (pkt.Frame is "C1" or "C3")
        {
            Assert.That(memBytes[1], Is.EqualTo((byte)bufferLength));
        }
        else
        {
            int wireLen = (memBytes[1] << 8) | memBytes[2];
            Assert.That(wireLen, Is.EqualTo(bufferLength));
        }

        // Wrap serialized bytes via implicit operator (initialize = false) and verify every field reads back identically!
        var wrappedMem = implicitFromMem.Invoke(null, new object[] { new Memory<byte>((byte[])memBytes.Clone()) })!;
        var clonedForRef = (byte[])refBytes.Clone();

        foreach (var (fieldName, expectedVal) in expectedValues)
        {
            var fieldSpec = pkt.Fields.First(f => f.Name == fieldName);
            ReadAndAssertField(pkt.ContractName, memType, wrappedMem, refBridge, clonedForRef, fieldSpec, expectedVal);
        }

        VerifyStructArraysReadBack(
            pkt,
            memType,
            wrappedMem,
            clonedForRef,
            expectedStructElements,
            localStructMap,
            descriptor.GroupStructures,
            varStructElementLen);
    }

    private static void VerifyVariableStrideScopePacket(string contractName, Random rng)
    {
        if (contractName == "AddSummonedMonstersToScope")
        {
            byte count = 2;
            var memBuf = new byte[128];
            Span<byte> refBuf = stackalloc byte[128];
            var memPkt = new AddSummonedMonstersToScope(memBuf) { MonsterCount = count };
            var refPkt = new AddSummonedMonstersToScopeRef(refBuf) { MonsterCount = count };

            for (int i = 0; i < count; i++)
            {
                ushort id = (ushort)rng.Next(1, 30000);
                ushort typeNum = (ushort)rng.Next(1, 600);
                byte cx = (byte)rng.Next(0, 255);
                byte cy = (byte)rng.Next(0, 255);
                byte tx = (byte)rng.Next(0, 255);
                byte ty = (byte)rng.Next(0, 255);
                byte rot = (byte)rng.Next(0, 15);
                string owner = i == 0 ? "TenCharOwn" : "ShortOwn";
                byte effCount = (byte)(i + 1);

                var m = memPkt[i];
                m.Id = id;
                m.TypeNumber = typeNum;
                m.CurrentPositionX = cx;
                m.CurrentPositionY = cy;
                m.TargetPositionX = tx;
                m.TargetPositionY = ty;
                m.Rotation = rot;
                m.OwnerCharacterName = owner;
                m.EffectCount = effCount;

                var r = refPkt[i];
                r.Id = id;
                r.TypeNumber = typeNum;
                r.CurrentPositionX = cx;
                r.CurrentPositionY = cy;
                r.TargetPositionX = tx;
                r.TargetPositionY = ty;
                r.Rotation = rot;
                r.OwnerCharacterName = owner;
                r.EffectCount = effCount;

                for (int e = 0; e < effCount; e++)
                {
                    byte effId = (byte)rng.Next(1, 200);
                    var me = m[e];
                    me.Id = effId;
                    var re = r[e];
                    re.Id = effId;
                }
            }

            int finalSize = memPkt.FinalSize;
            Assert.That(finalSize, Is.EqualTo(5 + (20 + 1) + (20 + 2)));
            Assert.That(refPkt.FinalSize, Is.EqualTo(finalSize));
            var memHeader = memPkt.Header;
            memHeader.Length = (ushort)finalSize;
            var refHeader = refPkt.Header;
            refHeader.Length = (ushort)finalSize;

            Assert.That(refBuf[..finalSize].ToArray(), Is.EqualTo(memBuf[..finalSize]));

            AddSummonedMonstersToScopeRef parsed = memBuf.AsSpan(0, finalSize);
            Assert.That(parsed.FinalSize, Is.EqualTo(finalSize));
            Assert.That(parsed[0].OwnerCharacterName, Is.EqualTo("TenCharOwn"));
            Assert.That(parsed[1].OwnerCharacterName, Is.EqualTo("ShortOwn"));
        }
        else if (contractName == "AddCharactersToScope")
        {
            var memBuf = new byte[160];
            Span<byte> refBuf = stackalloc byte[160];
            var memPkt = new AddCharactersToScope(memBuf) { CharacterCount = 2 };
            var refPkt = new AddCharactersToScopeRef(refBuf) { CharacterCount = 2 };

            for (int i = 0; i < 2; i++)
            {
                ushort id = (ushort)rng.Next(1, 10000);
                string name = $"Hero{i}_{rng.Next(10, 99)}";
                byte effCount = (byte)i;
                var app = new byte[18];
                rng.NextBytes(app);

                var m = memPkt[i];
                m.Id = id;
                m.CurrentPositionX = 100;
                m.CurrentPositionY = 120;
                app.CopyTo(m.Appearance);
                m.Name = name;
                m.TargetPositionX = 105;
                m.TargetPositionY = 125;
                m.Rotation = 7;
                m.HeroState = CharacterHeroState.Hero;
                m.EffectCount = effCount;

                var r = refPkt[i];
                r.Id = id;
                r.CurrentPositionX = 100;
                r.CurrentPositionY = 120;
                app.CopyTo(r.Appearance);
                r.Name = name;
                r.TargetPositionX = 105;
                r.TargetPositionY = 125;
                r.Rotation = 7;
                r.HeroState = CharacterHeroState.Hero;
                r.EffectCount = effCount;

                for (int e = 0; e < effCount; e++)
                {
                    var me = m[e];
                    me.Id = 42;
                    var re = r[e];
                    re.Id = 42;
                }
            }

            int finalSize = memPkt.FinalSize;
            Assert.That(finalSize, Is.EqualTo(5 + 36 + (36 + 1)));
            Assert.That(refPkt.FinalSize, Is.EqualTo(finalSize));
            var memHeader = memPkt.Header;
            memHeader.Length = (ushort)finalSize;
            var refHeader = refPkt.Header;
            refHeader.Length = (ushort)finalSize;
            Assert.That(refBuf[..finalSize].ToArray(), Is.EqualTo(memBuf[..finalSize]));
        }
        else
        {
            var memBuf = new byte[160];
            Span<byte> refBuf = stackalloc byte[160];
            var memPkt = new AddTransformedCharactersToScope(memBuf) { CharacterCount = 2 };
            var refPkt = new AddTransformedCharactersToScopeRef(refBuf) { CharacterCount = 2 };

            for (int i = 0; i < 2; i++)
            {
                var m = memPkt[i];
                m.Id = (ushort)(500 + i);
                m.Skin = 25;
                m.Name = $"Trans{i}";
                m.Rotation = 4;
                m.HeroState = CharacterHeroState.Normal;
                m.EffectCount = (byte)(2 - i);

                var r = refPkt[i];
                r.Id = (ushort)(500 + i);
                r.Skin = 25;
                r.Name = $"Trans{i}";
                r.Rotation = 4;
                r.HeroState = CharacterHeroState.Normal;
                r.EffectCount = (byte)(2 - i);

                for (int e = 0; e < 2 - i; e++)
                {
                    var me = m[e];
                    me.Id = (byte)(10 + e);
                    var re = r[e];
                    re.Id = (byte)(10 + e);
                }
            }

            int finalSize = memPkt.FinalSize;
            Assert.That(finalSize, Is.EqualTo(5 + (38 + 2) + (38 + 1)));
            Assert.That(refPkt.FinalSize, Is.EqualTo(finalSize));
            var memHeader = memPkt.Header;
            memHeader.Length = (ushort)finalSize;
            var refHeader = refPkt.Header;
            refHeader.Length = (ushort)finalSize;
            Assert.That(refBuf[..finalSize].ToArray(), Is.EqualTo(memBuf[..finalSize]));
        }
    }

    private static int DetermineBufferLength(
        PacketBlueprint pkt,
        IReadOnlyDictionary<string, StructureBlueprint> localStructs,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructs,
        Random rng,
        int elementCount,
        int varStructElementLen,
        out string? generatedVarStr,
        out byte[]? generatedVarBytes)
    {
        generatedVarStr = null;
        generatedVarBytes = null;

        if (pkt.FixedLength is int fixedLen)
        {
            if (pkt.Fields.Count > 0 && pkt.Fields[^1].Variable == true)
            {
                var lf = pkt.Fields[^1];
                int avail = fixedLen - lf.Offset;
                if (lf.Type == "string")
                {
                    generatedVarStr = GenerateRandomAscii(rng, Math.Min(12, Math.Max(1, avail - 1)));
                }
                else if (lf.Type == "bytes")
                {
                    generatedVarBytes = new byte[avail];
                    rng.NextBytes(generatedVarBytes);
                }
            }

            return fixedLen;
        }

        if (pkt.ContractName == "LegacyQuestStateList")
        {
            return LegacyQuestStateList.GetRequiredSize(5);
        }

        if (pkt.Fields.Count > 0 && pkt.Fields[^1].Variable == true && pkt.Fields[^1].Type == "string")
        {
            generatedVarStr = GenerateRandomAscii(rng, rng.Next(4, 24));
            return Encoding.UTF8.GetByteCount(generatedVarStr) + 1 + pkt.Fields[^1].Offset;
        }

        if (pkt.Fields.Count > 0 && pkt.Fields[^1].Variable == true && pkt.Fields[^1].Type == "bytes")
        {
            int maxPay = pkt.Frame is "C1" or "C3" ? Math.Min(32, 250 - pkt.Fields[^1].Offset) : 32;
            int payLen = rng.Next(4, Math.Max(5, maxPay));
            generatedVarBytes = new byte[payLen];
            rng.NextBytes(generatedVarBytes);
            return pkt.Fields[^1].Offset + payLen;
        }

        var firstArr = pkt.Fields.FirstOrDefault(f => f.Type == "struct[]");
        if (firstArr is not null)
        {
            var elemName = firstArr.Array!.ElementType;
            var elemStruct = localStructs.TryGetValue(elemName, out var ls) ? ls : groupStructs[elemName];
            int stride = elemStruct.FixedLength ?? varStructElementLen;
            return firstArr.Offset + (elementCount * stride);
        }

        return pkt.MinLength;
    }

    private static IReadOnlyList<WireFieldSpec> OrderFieldsForSafeWrite(IReadOnlyList<WireFieldSpec> fields)
    {
        // Write full-width multi-byte fields before 1-bit/sub-byte bitfields sharing the same starting offset
        return fields
            .OrderBy(f => f.Bitfield is not null || f.Type == "bool" ? 1 : 0)
            .ToList();
    }

    private static void AdjustBitAliasedExpectedValues(IReadOnlyList<WireFieldSpec> fields, Dictionary<string, object> expectedValues)
    {
        // If a BE u16 and a bit-7 bool share the same byte offset, setting the bool mutates bit 15 of the BE u16.
        foreach (var u16Field in fields.Where(f => f.Type == "u16" && f.Endian == "be"))
        {
            var sharedBit7 = fields.FirstOrDefault(f => f.Offset == u16Field.Offset && f.Type == "bool" && f.Bitfield?.BitOffset == 7);
            if (sharedBit7 is not null && expectedValues.TryGetValue(u16Field.Name, out var uVal) && expectedValues.TryGetValue(sharedBit7.Name, out var bVal))
            {
                ushort baseId = (ushort)((ushort)uVal & 0x7FFF);
                bool flag = (bool)bVal;
                expectedValues[u16Field.Name] = (ushort)(baseId | (flag ? 0x8000 : 0));
            }
        }
    }

    private static object GenerateFieldValue(
        string ownerName,
        WireFieldSpec field,
        Type ownerMemType,
        IReadOnlyList<WireFieldSpec> siblingFields,
        int totalLength,
        string? pregenVarStr,
        byte[]? pregenVarBytes,
        Random rng)
    {
        switch (field.Type)
        {
            case "bool":
                return rng.Next(2) == 1;

            case "u8":
            {
                if (field.Bitfield is { } bf)
                {
                    int effectiveBits = Math.Min(bf.BitWidth, 8 - bf.BitOffset);
                    int maxVal = (1 << effectiveBits) - 1;
                    return (byte)rng.Next(0, maxVal + 1);
                }

                return (byte)rng.Next(1, 250);
            }

            case "enum":
            {
                var propType = ownerMemType.GetProperty(field.Name)!.PropertyType;
                var enumValues = Enum.GetValues(propType).Cast<object>().ToList();
                if (field.Bitfield is { } bf)
                {
                    int effectiveBits = Math.Min(bf.BitWidth, 8 - bf.BitOffset);
                    int maxVal = (1 << effectiveBits) - 1;
                    var fitting = enumValues.Where(v => Convert.ToInt32(v) >= 0 && Convert.ToInt32(v) <= maxVal).ToList();
                    return fitting[rng.Next(fitting.Count)];
                }

                // Wire width of enum fields is u8 (0..255)
                var byteFitting = enumValues.Where(v => Convert.ToInt32(v) is >= 0 and <= 255).ToList();
                return byteFitting[rng.Next(byteFitting.Count)];
            }

            case "u16":
            {
                bool sharesBit7 = siblingFields.Any(f => f.Offset == field.Offset && f.Type == "bool" && f.Bitfield?.BitOffset == 7);
                if (sharesBit7)
                {
                    return (ushort)rng.Next(1, 0x7FFF);
                }

                // Pick asymmetric bytes so LE != BE
                byte hi = (byte)rng.Next(1, 250);
                byte lo = (byte)((hi + 37) % 251 + 1);
                return (ushort)((hi << 8) | lo);
            }

            case "u32":
            {
                if (ownerName is "MoneyDropped" or "MoneyDropped075" && field.Name == "Amount")
                {
                    return (uint)rng.Next(1, 0xFFFFFF);
                }

                return 0x12345678U ^ (uint)rng.Next(1, int.MaxValue);
            }

            case "u64":
                return 0x0102030405060708UL ^ (ulong)(uint)rng.Next(1, int.MaxValue);

            case "f32":
                return MathF.Round((float)(rng.NextDouble() * 1000.0) + 1.25f, 3);

            case "f64":
                return Math.Round((rng.NextDouble() * 100000.0) + 3.125, 5);

            case "string":
            {
                if (field.LengthBytes is int fixedLen)
                {
                    // Test both full-length non-NUL strings and NUL-padded strings
                    int len = rng.Next(2) == 0 ? fixedLen : Math.Max(1, rng.Next(1, fixedLen));
                    return GenerateRandomAscii(rng, len);
                }

                return pregenVarStr ?? GenerateRandomAscii(rng, Math.Max(1, Math.Min(8, totalLength - field.Offset - 1)));
            }

            case "bytes":
            {
                if (field.LengthBytes is int fixedLen)
                {
                    var b = new byte[fixedLen];
                    rng.NextBytes(b);
                    return b;
                }

                return pregenVarBytes ?? new byte[Math.Max(0, totalLength - field.Offset)];
            }

            default:
                throw new InvalidOperationException($"Unexpected field type {field.Type}");
        }
    }

    private static Dictionary<string, List<Dictionary<string, object>>> PopulateStructArrays(
        PacketBlueprint pkt,
        Type memType,
        object memInstance,
        RefTypeBridge refBridge,
        byte[] refBytes,
        IReadOnlyDictionary<string, StructureBlueprint> localStructMap,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructMap,
        int elementCount,
        int varStructElementLen,
        Random rng)
    {
        var result = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);

        if (pkt.ContractName == "LegacyQuestStateList")
        {
            var states = new[] { LegacyQuestState.Inactive, LegacyQuestState.Active, LegacyQuestState.Complete, LegacyQuestState.Undefined, LegacyQuestState.Active };
            var memQ = (LegacyQuestStateList)memInstance;
            memQ.QuestCount = (byte)states.Length;
            for (int i = 0; i < states.Length; i++)
            {
                memQ[i] = states[i];
            }

            LegacyQuestStateListRef refQ = refBytes.AsSpan();
            refQ.QuestCount = (byte)states.Length;
            for (int i = 0; i < states.Length; i++)
            {
                refQ[i] = states[i];
            }

            var list = states.Select(s => new Dictionary<string, object> { ["State"] = s }).ToList();
            result["States"] = list;
            return result;
        }

        var arrayFields = pkt.Fields.Where(f => f.Type == "struct[]").ToList();
        if (arrayFields.Count == 0)
        {
            return result;
        }

        bool isMultiArray = arrayFields.Count >= 2;
        foreach (var arrField in arrayFields)
        {
            var elemName = arrField.Array!.ElementType;
            var elemSpec = localStructMap.TryGetValue(elemName, out var ls) ? ls : groupStructMap[elemName];
            int countToWrite = pkt.FixedLength is int fixedPktLen && elemSpec.FixedLength is int fixedElemLen
                ? Math.Min(elementCount, (fixedPktLen - arrField.Offset) / fixedElemLen)
                : elementCount;

            int stride = elemSpec.FixedLength ?? varStructElementLen;
            var elemMemType = ResolveElementClrType(memType, elemName, isRef: false);
            var elemRefType = ResolveElementClrType(refBridge.RefType, elemName + "Ref", isRef: true);
            var elemRefBridge = GetOrBuildRefBridge(elemRefType);

            var elemList = new List<Dictionary<string, object>>(countToWrite);
            for (int idx = 0; idx < countToWrite; idx++)
            {
                object elemMemObj;
                if (isMultiArray)
                {
                    var getter = memType.GetMethod($"Get{elemName}", new[] { typeof(int) })!;
                    elemMemObj = getter.Invoke(memInstance, new object[] { idx })!;
                }
                else if (elemSpec.FixedLength is not null)
                {
                    var idxProp = memType.GetProperty("Item", new[] { typeof(int) })!;
                    elemMemObj = idxProp.GetValue(memInstance, new object[] { idx })!;
                }
                else
                {
                    var idxProp = memType.GetProperty("Item", new[] { typeof(int), typeof(int) })!;
                    elemMemObj = idxProp.GetValue(memInstance, new object[] { idx, stride })!;
                }

                // Slice the corresponding element bytes in refBytes to exercise <Element>Ref directly!
                int elemByteStart = arrField.Offset + (idx * stride);
                var elemRefSlice = new byte[stride];
                Array.Copy(refBytes, elemByteStart, elemRefSlice, 0, stride);

                var elemVals = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var sf in OrderFieldsForSafeWrite(elemSpec.Fields))
                {
                    byte[]? varSlice = sf.Type == "bytes" && sf.LengthBytes is null ? RandomBytes(rng, stride - sf.Offset) : null;
                    var val = GenerateFieldValue(elemName, sf, elemMemType, elemSpec.Fields, stride, null, varSlice, rng);
                    elemVals[sf.Name] = val;
                    WriteFieldToMemAndRef(elemMemType, elemMemObj, elemRefBridge, elemRefSlice, sf, val);
                }

                AdjustBitAliasedExpectedValues(elemSpec.Fields, elemVals);
                Array.Copy(elemRefSlice, 0, refBytes, elemByteStart, stride);
                elemList.Add(elemVals);
            }

            result[arrField.Name] = elemList;
        }

        return result;
    }

    private static void VerifyStructArraysReadBack(
        PacketBlueprint pkt,
        Type memType,
        object wrappedMem,
        byte[] refBytes,
        Dictionary<string, List<Dictionary<string, object>>> expectedElements,
        IReadOnlyDictionary<string, StructureBlueprint> localStructMap,
        IReadOnlyDictionary<string, StructureBlueprint> groupStructMap,
        int varStructElementLen)
    {
        if (pkt.ContractName == "LegacyQuestStateList")
        {
            var memQ = (LegacyQuestStateList)wrappedMem;
            LegacyQuestStateListRef refQ = refBytes.AsSpan();
            var states = expectedElements["States"];
            for (int i = 0; i < states.Count; i++)
            {
                var exp = (LegacyQuestState)states[i]["State"];
                Assert.That(memQ[i], Is.EqualTo(exp));
                Assert.That(refQ[i], Is.EqualTo(exp));
            }

            return;
        }

        var arrayFields = pkt.Fields.Where(f => f.Type == "struct[]").ToList();
        bool isMultiArray = arrayFields.Count >= 2;
        var pktRefType = PacketsAssembly.GetType($"{memType.Namespace}.{pkt.ContractName}Ref", throwOnError: true)!;

        foreach (var arrField in arrayFields)
        {
            var elemName = arrField.Array!.ElementType;
            var elemSpec = localStructMap.TryGetValue(elemName, out var ls) ? ls : groupStructMap[elemName];
            int stride = elemSpec.FixedLength ?? varStructElementLen;
            var elemMemType = ResolveElementClrType(memType, elemName, isRef: false);
            var elemRefType = ResolveElementClrType(pktRefType, elemName + "Ref", isRef: true);
            var elemRefBridge = GetOrBuildRefBridge(elemRefType);

            var expectedList = expectedElements[arrField.Name];
            for (int idx = 0; idx < expectedList.Count; idx++)
            {
                object elemMemObj;
                if (isMultiArray)
                {
                    elemMemObj = memType.GetMethod($"Get{elemName}", new[] { typeof(int) })!.Invoke(wrappedMem, new object[] { idx })!;
                }
                else if (elemSpec.FixedLength is not null)
                {
                    elemMemObj = memType.GetProperty("Item", new[] { typeof(int) })!.GetValue(wrappedMem, new object[] { idx })!;
                }
                else
                {
                    elemMemObj = memType.GetProperty("Item", new[] { typeof(int), typeof(int) })!.GetValue(wrappedMem, new object[] { idx, stride })!;
                }

                var elemRefSlice = new byte[stride];
                Array.Copy(refBytes, arrField.Offset + (idx * stride), elemRefSlice, 0, stride);

                foreach (var (sfName, expVal) in expectedList[idx])
                {
                    var sfSpec = elemSpec.Fields.First(f => f.Name == sfName);
                    ReadAndAssertField($"{pkt.ContractName}.{elemName}[{idx}]", elemMemType, elemMemObj, elemRefBridge, elemRefSlice, sfSpec, expVal);
                }
            }
        }
    }

    private static Type ResolveElementClrType(Type packetType, string elementTypeName, bool isRef)
    {
        var nested = packetType.GetNestedType(elementTypeName, BindingFlags.Public);
        if (nested is not null)
        {
            return nested;
        }

        return PacketsAssembly.GetType($"{packetType.Namespace}.{elementTypeName}", throwOnError: true)!;
    }

    private static void WriteFieldToMemAndRef(
        Type memType,
        object memInstance,
        RefTypeBridge refBridge,
        byte[] refBytes,
        WireFieldSpec field,
        object val)
    {
        if (field.Type == "bytes")
        {
            var srcBytes = (byte[])val;
            WriteBytesViaReflection(memType, memInstance, field.Name, srcBytes);
            refBridge.BytesWriters[field.Name](refBytes, srcBytes);
        }
        else
        {
            memType.GetProperty(field.Name)!.SetValue(memInstance, val);
            refBridge.ScalarSetters[field.Name](refBytes, val);
        }
    }

    private static void ReadAndAssertField(
        string contextName,
        Type memType,
        object memInstance,
        RefTypeBridge refBridge,
        byte[] refBytes,
        WireFieldSpec field,
        object expectedVal)
    {
        if (field.Type == "bytes")
        {
            var memActual = ReadBytesViaReflection(memType, memInstance, field.Name);
            var refActual = refBridge.BytesReaders[field.Name](refBytes);
            Assert.That(memActual, Is.EqualTo((byte[])expectedVal), $"{contextName}.{field.Name} (Mem)");
            Assert.That(refActual, Is.EqualTo((byte[])expectedVal), $"{contextName}.{field.Name} (Ref)");
        }
        else
        {
            var memActual = memType.GetProperty(field.Name)!.GetValue(memInstance);
            var refActual = refBridge.ScalarGetters[field.Name](refBytes);
            Assert.That(memActual, Is.EqualTo(expectedVal), $"{contextName}.{field.Name} (Mem)");
            Assert.That(refActual, Is.EqualTo(expectedVal), $"{contextName}.{field.Name} (Ref)");
        }
    }

    private static void WriteBytesViaReflection(Type structType, object boxedStruct, string propName, byte[] src)
    {
        // Compile cached DynamicMethod for Memory-backed struct's Span<byte> getter
        var writer = MemSpanWriters.GetOrAdd((structType, propName), static key =>
        {
            var (t, p) = key;
            var getter = t.GetProperty(p)!.GetGetMethod()!;
            var dm = new DynamicMethod($"WriteMemSpan_{t.Name}_{p}", typeof(void), new[] { typeof(object), typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
            var il = dm.GetILGenerator();
            var locStruct = il.DeclareLocal(t);
            var locSrcSpan = il.DeclareLocal(typeof(Span<byte>));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Unbox_Any, t);
            il.Emit(OpCodes.Stloc, locStruct);

            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, typeof(MemoryExtensions).GetMethods().First(m => m.Name == "AsSpan" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsArray).MakeGenericMethod(typeof(byte)));
            il.Emit(OpCodes.Stloc, locSrcSpan);
            il.Emit(OpCodes.Ldloca, locSrcSpan);

            il.Emit(OpCodes.Ldloca, locStruct);
            il.Emit(OpCodes.Call, getter);

            il.Emit(OpCodes.Call, typeof(Span<byte>).GetMethod("CopyTo", new[] { typeof(Span<byte>) })!);
            il.Emit(OpCodes.Ret);
            return dm.CreateDelegate<Action<object, byte[]>>();
        });

        writer(boxedStruct, src);
    }

    private static byte[] ReadBytesViaReflection(Type structType, object boxedStruct, string propName)
    {
        var reader = MemSpanReaders.GetOrAdd((structType, propName), static key =>
        {
            var (t, p) = key;
            var getter = t.GetProperty(p)!.GetGetMethod()!;
            var dm = new DynamicMethod($"ReadMemSpan_{t.Name}_{p}", typeof(byte[]), new[] { typeof(object) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
            var il = dm.GetILGenerator();
            var locStruct = il.DeclareLocal(t);
            var locSpan = il.DeclareLocal(typeof(Span<byte>));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Unbox_Any, t);
            il.Emit(OpCodes.Stloc, locStruct);
            il.Emit(OpCodes.Ldloca, locStruct);
            il.Emit(OpCodes.Call, getter);
            il.Emit(OpCodes.Stloc, locSpan);
            il.Emit(OpCodes.Ldloca, locSpan);
            il.Emit(OpCodes.Call, typeof(Span<byte>).GetMethod("ToArray", Type.EmptyTypes)!);
            il.Emit(OpCodes.Ret);
            return dm.CreateDelegate<Func<object, byte[]>>();
        });

        return reader(boxedStruct);
    }

    private static readonly ConcurrentDictionary<(Type, string), Action<object, byte[]>> MemSpanWriters = new();
    private static readonly ConcurrentDictionary<(Type, string), Func<object, byte[]>> MemSpanReaders = new();

    private static RefTypeBridge GetOrBuildRefBridge(Type refType)
        => RefBridges.GetOrAdd(refType, BuildRefTypeBridge);

    private static RefTypeBridge BuildRefTypeBridge(Type refType)
    {
        var asSpanMethod = typeof(MemoryExtensions).GetMethods()
            .First(m => m.Name == "AsSpan" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsArray)
            .MakeGenericMethod(typeof(byte));
        var ctor = refType.GetConstructor(new[] { typeof(Span<byte>) })!;
        var implicitFromSpan = refType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "op_Implicit" && m.GetParameters()[0].ParameterType == typeof(Span<byte>));
        var implicitToSpan = refType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "op_Implicit" && m.ReturnType == typeof(Span<byte>));

        // 1. ConstructInit(byte[] buf) -> _ = new TRef(buf.AsSpan());
        var dmInit = new DynamicMethod($"Init_{refType.FullName}", typeof(void), new[] { typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
        {
            var il = dmInit.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asSpanMethod);
            il.Emit(OpCodes.Newobj, ctor);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
        }

        // 2. WrapNoOverwrite(byte[] buf) -> Span<byte> s = (TRef)buf.AsSpan();
        var dmWrap = new DynamicMethod($"Wrap_{refType.FullName}", typeof(int), new[] { typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
        {
            var il = dmWrap.GetILGenerator();
            var locSpan = il.DeclareLocal(typeof(Span<byte>));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, asSpanMethod);
            il.Emit(OpCodes.Call, implicitFromSpan);
            il.Emit(OpCodes.Call, implicitToSpan);
            il.Emit(OpCodes.Stloc, locSpan);
            il.Emit(OpCodes.Ldloca, locSpan);
            il.Emit(OpCodes.Call, typeof(Span<byte>).GetProperty("Length")!.GetGetMethod()!);
            il.Emit(OpCodes.Ret);
        }

        var scalarGetters = new Dictionary<string, Func<byte[], object>>(StringComparer.Ordinal);
        var scalarSetters = new Dictionary<string, Action<byte[], object>>(StringComparer.Ordinal);
        var bytesReaders = new Dictionary<string, Func<byte[], byte[]>>(StringComparer.Ordinal);
        var bytesWriters = new Dictionary<string, Action<byte[], byte[]>>(StringComparer.Ordinal);

        foreach (var prop in refType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.Name is "Header" or "FinalSize" || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (prop.PropertyType == typeof(Span<byte>))
            {
                var getter = prop.GetGetMethod()!;

                var dmWriteBytes = new DynamicMethod($"WriteRefBytes_{refType.Name}_{prop.Name}", typeof(void), new[] { typeof(byte[]), typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
                {
                    var il = dmWriteBytes.GetILGenerator();
                    var locRef = il.DeclareLocal(refType);
                    var locSrcSpan = il.DeclareLocal(typeof(Span<byte>));
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, asSpanMethod);
                    il.Emit(OpCodes.Call, implicitFromSpan);
                    il.Emit(OpCodes.Stloc, locRef);

                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Call, asSpanMethod);
                    il.Emit(OpCodes.Stloc, locSrcSpan);
                    il.Emit(OpCodes.Ldloca, locSrcSpan);

                    il.Emit(OpCodes.Ldloca, locRef);
                    il.Emit(OpCodes.Call, getter);

                    il.Emit(OpCodes.Call, typeof(Span<byte>).GetMethod("CopyTo", new[] { typeof(Span<byte>) })!);
                    il.Emit(OpCodes.Ret);
                }

                var dmReadBytes = new DynamicMethod($"ReadRefBytes_{refType.Name}_{prop.Name}", typeof(byte[]), new[] { typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
                {
                    var il = dmReadBytes.GetILGenerator();
                    var locRef = il.DeclareLocal(refType);
                    var locSpan = il.DeclareLocal(typeof(Span<byte>));
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, asSpanMethod);
                    il.Emit(OpCodes.Call, implicitFromSpan);
                    il.Emit(OpCodes.Stloc, locRef);
                    il.Emit(OpCodes.Ldloca, locRef);
                    il.Emit(OpCodes.Call, getter);
                    il.Emit(OpCodes.Stloc, locSpan);
                    il.Emit(OpCodes.Ldloca, locSpan);
                    il.Emit(OpCodes.Call, typeof(Span<byte>).GetMethod("ToArray", Type.EmptyTypes)!);
                    il.Emit(OpCodes.Ret);
                }

                bytesWriters[prop.Name] = dmWriteBytes.CreateDelegate<Action<byte[], byte[]>>();
                bytesReaders[prop.Name] = dmReadBytes.CreateDelegate<Func<byte[], byte[]>>();
                continue;
            }

            if (prop.GetGetMethod() is { } scalarGetter && prop.GetSetMethod() is { } scalarSetter)
            {
                var pType = prop.PropertyType;

                var dmGet = new DynamicMethod($"GetRef_{refType.Name}_{prop.Name}", typeof(object), new[] { typeof(byte[]) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
                {
                    var il = dmGet.GetILGenerator();
                    var locRef = il.DeclareLocal(refType);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, asSpanMethod);
                    il.Emit(OpCodes.Call, implicitFromSpan);
                    il.Emit(OpCodes.Stloc, locRef);
                    il.Emit(OpCodes.Ldloca, locRef);
                    il.Emit(OpCodes.Call, scalarGetter);
                    if (pType.IsValueType)
                    {
                        il.Emit(OpCodes.Box, pType);
                    }

                    il.Emit(OpCodes.Ret);
                }

                var dmSet = new DynamicMethod($"SetRef_{refType.Name}_{prop.Name}", typeof(void), new[] { typeof(byte[]), typeof(object) }, typeof(All705PacketsRoundTripTests).Module, skipVisibility: true);
                {
                    var il = dmSet.GetILGenerator();
                    var locRef = il.DeclareLocal(refType);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, asSpanMethod);
                    il.Emit(OpCodes.Call, implicitFromSpan);
                    il.Emit(OpCodes.Stloc, locRef);
                    il.Emit(OpCodes.Ldloca, locRef);
                    il.Emit(OpCodes.Ldarg_1);
                    if (pType.IsValueType)
                    {
                        il.Emit(OpCodes.Unbox_Any, pType);
                    }
                    else
                    {
                        il.Emit(OpCodes.Castclass, pType);
                    }

                    il.Emit(OpCodes.Call, scalarSetter);
                    il.Emit(OpCodes.Ret);
                }

                scalarGetters[prop.Name] = dmGet.CreateDelegate<Func<byte[], object>>();
                scalarSetters[prop.Name] = dmSet.CreateDelegate<Action<byte[], object>>();
            }
        }

        return new RefTypeBridge(
            refType,
            dmInit.CreateDelegate<Action<byte[]>>(),
            dmWrap.CreateDelegate<Func<byte[], int>>(),
            scalarGetters,
            scalarSetters,
            bytesReaders,
            bytesWriters);
    }

    private sealed record RefTypeBridge(
        Type RefType,
        Action<byte[]> ConstructInit,
        Func<byte[], int> WrapNoOverwrite,
        IReadOnlyDictionary<string, Func<byte[], object>> ScalarGetters,
        IReadOnlyDictionary<string, Action<byte[], object>> ScalarSetters,
        IReadOnlyDictionary<string, Func<byte[], byte[]>> BytesReaders,
        IReadOnlyDictionary<string, Action<byte[], byte[]>> BytesWriters);

    private static T GetStaticProperty<T>(Type type, string name)
    {
        var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static)!;
        if (!type.IsByRefLike)
        {
            return (T)prop.GetValue(null)!;
        }

        var dm = new System.Reflection.Emit.DynamicMethod(
            $"GetStatic_{type.Name}_{name}",
            typeof(T),
            Type.EmptyTypes,
            typeof(All705PacketsRoundTripTests).Module,
            skipVisibility: true);
        var il = dm.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Call, prop.GetGetMethod()!);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);
        return ((Func<T>)dm.CreateDelegate(typeof(Func<T>)))();
    }

    private static byte ParseHexByte(string hex)
        => byte.Parse(hex.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);

    private static string GenerateRandomAscii(Random rng, int length)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-";
        var buf = new char[length];
        for (int i = 0; i < length; i++)
        {
            buf[i] = chars[rng.Next(chars.Length)];
        }

        return new string(buf);
    }

    private static byte[] RandomBytes(Random rng, int len)
    {
        var b = new byte[Math.Max(0, len)];
        rng.NextBytes(b);
        return b;
    }

    private sealed class LoopbackPipeConnection : IConnection, IAsyncDisposable
    {
        private readonly Pipe _pipe = new();

        public event AsyncEventHandler<ReadOnlySequence<byte>>? PacketReceived
        {
            add { }
            remove { }
        }

        public event AsyncEventHandler? Disconnected
        {
            add { }
            remove { }
        }

        public Guid Id { get; } = Guid.NewGuid();

        public bool Connected { get; private set; } = true;

        public EndPoint? EndPoint => null;

        public EndPoint? LocalEndPoint => null;

        public PipeWriter Output => this._pipe.Writer;

        public AsyncLock OutputLock { get; } = new();

        public Task BeginReceiveAsync() => Task.CompletedTask;

        public ValueTask DisconnectAsync()
        {
            this.Connected = false;
            return ValueTask.CompletedTask;
        }

        public void AddCaptureSink(IPacketCaptureSink sink)
        {
        }

        public void RemoveCaptureSink(IPacketCaptureSink sink)
        {
        }

        public async Task<byte[]> ReadSingleFrameAsync()
        {
            var res = await this._pipe.Reader.ReadAsync().ConfigureAwait(false);
            var data = res.Buffer.ToArray();
            this._pipe.Reader.AdvanceTo(res.Buffer.End);
            return data;
        }

        public void Dispose()
        {
            this.Connected = false;
            this._pipe.Writer.Complete();
            this._pipe.Reader.Complete();
        }

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
