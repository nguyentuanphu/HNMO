// <copyright file="GeneratorIdempotenceAndContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Packets.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HNMO.Core.PacketGenerator;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using NUnit.Framework;

/// <summary>
/// Verifies schema validation, exact unified counts, deterministic idempotent regeneration,
/// web <c>packets.generated.ts</c> 705/705 descriptor parity, and desktop <c>ClientLibrary</c> ABI generation.
/// </summary>
[TestFixture]
public sealed class GeneratorIdempotenceAndContractTests
{
    private ProtocolBundle _bundle = null!;
    private string _definitionsDir = null!;
    private string _repoRoot = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        this._definitionsDir = CatalogReader.LocateBundledDefinitionsDirectory();
        this._bundle = CatalogReader.LoadAndValidate(this._definitionsDir);
        this._repoRoot = LocateRepoRoot();
    }

    [Test]
    public void CatalogCounts_MatchUnifiedSpecV11()
    {
        var totals = this._bundle.Manifest.Totals;
        Assert.Multiple(() =>
        {
            Assert.That(totals.CatalogPackets, Is.EqualTo(705));
            Assert.That(totals.RawExtensionPackets, Is.EqualTo(1));
            Assert.That(totals.TotalPackets, Is.EqualTo(706));
            Assert.That(totals.Headers, Is.EqualTo(8));
            Assert.That(totals.CommonEnums, Is.EqualTo(7));
            Assert.That(totals.TopLevelStructures, Is.EqualTo(8));
            Assert.That(totals.PacketLocalStructures, Is.EqualTo(62));
            Assert.That(totals.TotalStructuresIncludingHeaders, Is.EqualTo(78));
            Assert.That(totals.TopLevelEnums, Is.EqualTo(33));
            Assert.That(totals.PacketLocalEnums, Is.EqualTo(95));
            Assert.That(totals.TotalEnumsIncludingCommon, Is.EqualTo(135));
        });

        // Verify ConditionType underlying type is 32-bit int and holds values 256..263
        Assert.That(Enum.GetUnderlyingType(typeof(ConditionType)), Is.EqualTo(typeof(int)));
        Assert.That((int)ConditionType.WinBloodCastle, Is.EqualTo(256));
        Assert.That((int)ConditionType.NpcTalk, Is.EqualTo(263));

        // Verify raw-only SyncSkillCooldowns is NOT emitted as a C# struct
        var packetsAssembly = typeof(C1Header).Assembly;
        Assert.That(packetsAssembly.GetType("HNMO.Network.Packets.ServerToClient.SyncSkillCooldowns"), Is.Null);
    }

    [Test]
    public void CSharpEmitter_IsByteIdenticalAcrossRuns_AndMatchesCommittedGeneratedSources()
    {
        var passOne = CSharpPacketEmitter.RenderAllFiles(this._bundle);
        var passTwo = CSharpPacketEmitter.RenderAllFiles(this._bundle);

        Assert.That(passTwo.Keys, Is.EqualTo(passOne.Keys));
        foreach (var fileName in passOne.Keys)
        {
            Assert.That(passTwo[fileName], Is.EqualTo(passOne[fileName]), $"Non-deterministic C# output in {fileName}.");
        }

        // Verify EmitToDirectory twice into a temp folder produces byte-identical files
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-pktgen-idem-" + Guid.NewGuid().ToString("N"));
        try
        {
            CSharpPacketEmitter.EmitToDirectory(this._bundle, tempDir);
            var snapshotOne = Directory.GetFiles(tempDir, "*.g.cs")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(tempDir, n)), StringComparer.Ordinal);

            CSharpPacketEmitter.EmitToDirectory(this._bundle, tempDir);
            var snapshotTwo = Directory.GetFiles(tempDir, "*.g.cs")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(tempDir, n)), StringComparer.Ordinal);

            Assert.That(snapshotTwo.Keys, Is.EqualTo(snapshotOne.Keys));
            foreach (var key in snapshotOne.Keys)
            {
                Assert.That(snapshotTwo[key], Is.EqualTo(snapshotOne[key]), $"Idempotence byte mismatch in {key}.");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // Verify zero drift against server/src/Core/Packets/Generated
        var committedGenDir = Path.Combine(this._repoRoot, "server", "src", "Core", "Packets", "Generated");
        var exitCode = Program.Main(new[] { "--spec-dir", this._definitionsDir, "--verify-csharp", committedGenDir });
        Assert.That(exitCode, Is.EqualTo(0), "Committed generated C# files drifted from generator output.");
    }

    [Test]
    public void WebDescriptorEmitter_IsIdempotent_AndMatchesAll705CatalogPacketsAnd70Structures()
    {
        var tsOne = WebDescriptorEmitter.RenderTypeScriptModule(this._bundle);
        var tsTwo = WebDescriptorEmitter.RenderTypeScriptModule(this._bundle);
        Assert.That(tsTwo, Is.EqualTo(tsOne));

        var emittedJson = WebDescriptorEmitter.RenderPacketsJson(this._bundle);
        using var emittedDoc = JsonDocument.Parse(emittedJson);

        // Verify exact group ordering and catalog counts (11 + 255 + 432 + 7 = 705)
        var groupNames = emittedDoc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.That(groupNames, Is.EqualTo(new[] { "ConnectServer", "ClientToServer", "ServerToClient", "ChatServer" }));

        Assert.That(emittedDoc.RootElement.GetProperty("ConnectServer").GetProperty("packets").EnumerateObject().Count(), Is.EqualTo(11));
        Assert.That(emittedDoc.RootElement.GetProperty("ClientToServer").GetProperty("packets").EnumerateObject().Count(), Is.EqualTo(255));
        Assert.That(emittedDoc.RootElement.GetProperty("ServerToClient").GetProperty("packets").EnumerateObject().Count(), Is.EqualTo(432));
        Assert.That(emittedDoc.RootElement.GetProperty("ChatServer").GetProperty("packets").EnumerateObject().Count(), Is.EqualTo(7));
        Assert.That(emittedDoc.RootElement.GetProperty("ServerToClient").GetProperty("structures").EnumerateObject().Count(), Is.EqualTo(8));

        // Compare against client/web/src/net/packets.generated.ts for 0 runtime-effective diffs
        var existingWebPath = Path.Combine(this._repoRoot, "client", "web", "src", "net", "packets.generated.ts");
        if (File.Exists(existingWebPath))
        {
            var rawTs = File.ReadAllText(existingWebPath);
            const string marker = "export const PACKETS: Record<string, PacketGroup> = ";
            int startIdx = rawTs.IndexOf(marker, StringComparison.Ordinal);
            Assert.That(startIdx, Is.GreaterThanOrEqualTo(0));
            var jsonSlice = rawTs[(startIdx + marker.Length)..].Trim().TrimEnd(';');
            using var existingDoc = JsonDocument.Parse(jsonSlice);

            CompareWebPacketGroupsRuntimeEffective(existingDoc.RootElement, emittedDoc.RootElement);
        }
    }

    [Test]
    public void DesktopInteropEmitter_GeneratesAll16Files_AndEnforcesAbiInvariants()
    {
        var passOne = DesktopInteropEmitter.RenderAllFiles(this._bundle);
        var passTwo = DesktopInteropEmitter.RenderAllFiles(this._bundle);
        Assert.That(passOne.Count, Is.EqualTo(16));
        Assert.That(passTwo.Keys, Is.EqualTo(passOne.Keys));
        foreach (var k in passOne.Keys)
        {
            Assert.That(passTwo[k], Is.EqualTo(passOne[k]));
        }

        // Check inclusion counts: 252 C2S, 9 ConnectServer, 6 ChatServer
        Assert.That(CountOccurrences(passOne["ConnectionManager.ClientToServerFunctions.cs"], "[UnmanagedCallersOnly(EntryPoint = \"Send"), Is.EqualTo(252));
        Assert.That(CountOccurrences(passOne["ConnectionManager.ConnectServerFunctions.cs"], "[UnmanagedCallersOnly(EntryPoint = \"Send"), Is.EqualTo(9));
        Assert.That(CountOccurrences(passOne["ConnectionManager.ChatServerFunctions.cs"], "[UnmanagedCallersOnly(EntryPoint = \"Send"), Is.EqualTo(6));

        // ABI parameter ordering invariant: GuildRoleAssignRequest has Type (default=1) @3, Role @4, PlayerName @5 -> Role, PlayerName must precede Type!
        Assert.That(
            passOne["ConnectionManager.ClientToServerFunctions.cs"],
            Does.Contain("SendGuildRoleAssignRequest(int handle, HNMO.Network.Packets.ServerToClient.GuildMemberRole role, IntPtr playerName, byte type)"));
        Assert.That(
            passOne["PacketBindings_ClientToServer.h"],
            Does.Contain("typedef void(CORECLR_DELEGATE_CALLTYPE* SendGuildRoleAssignRequest)(int32_t, uint32_t, const char16_t*, BYTE);"));

        // Keyword collision rule: CreateCharacter.Class -> @class in C#, class_ in C++
        Assert.That(
            passOne["ConnectionManager.ClientToServerFunctions.cs"],
            Does.Contain("SendCreateCharacter(int handle, IntPtr name, CharacterClassNumber @class)"));
        Assert.That(
            passOne["PacketFunctions_ClientToServer.h"],
            Does.Contain("void SendCreateCharacter(const char16_t* name, CharacterClassNumber class_);"));

        // Bytes marshaling rule: byte* <camel>, uint <camel>ByteLength
        Assert.That(
            passOne["ConnectionManager.ChatServerFunctions.cs"],
            Does.Contain("SendAuthenticate(int handle, ushort roomId, byte* token, uint tokenByteLength)"));

        // C++ enum headers use #ifndef guards and enum class : uint32_t
        foreach (var (name, content) in passOne.Where(kv => kv.Key.EndsWith("_Enums.h", StringComparison.Ordinal) || kv.Key == "PacketFunctions_CommonEnums.h"))
        {
            Assert.That(content, Does.StartWith("#ifndef "), $"Missing #ifndef guard in {name}");
            Assert.That(content, Does.Not.Contain("#pragma once"), $"Unexpected #pragma once in {name}");
            if (content.Contains("enum class", StringComparison.Ordinal))
            {
                Assert.That(content, Does.Contain(" : uint32_t"));
            }
        }

        // S2C wire-size map check
        var fixedMap = DesktopInteropEmitter.ExtractServerToClientFixedSizes(this._bundle);
        Assert.That(fixedMap["GameServerEntered"], Is.EqualTo(12));
        Assert.That(fixedMap["QuestProgress"], Is.EqualTo(251));
        Assert.That(fixedMap["QuestProgressExtended"], Is.EqualTo(272));
        Assert.That(fixedMap.ContainsKey("AddSummonedMonstersToScope"), Is.False);
    }

    [Test]
    public void CatalogReader_RejectsMalformedJsonDefinitions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-pktgen-neg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var file in Directory.GetFiles(this._definitionsDir, "*.json"))
            {
                File.Copy(file, Path.Combine(tempDir, Path.GetFileName(file)));
            }

            // Inject an unmapped property into chat-server.json
            var chatPath = Path.Combine(tempDir, "chat-server.json");
            var tampered = File.ReadAllText(chatPath).Replace("\"group\": \"ChatServer\",", "\"group\": \"ChatServer\", \"rogueField\": 123,", StringComparison.Ordinal);
            File.WriteAllText(chatPath, tampered);

            Assert.Throws<CatalogValidationException>(() => CatalogReader.LoadAndValidate(tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void CompareWebPacketGroupsRuntimeEffective(JsonElement expectedRoot, JsonElement actualRoot)
    {
        foreach (var expectedGroup in expectedRoot.EnumerateObject())
        {
            Assert.That(actualRoot.TryGetProperty(expectedGroup.Name, out var actualGroup), Is.True, $"Missing group {expectedGroup.Name}");

            var expStructs = expectedGroup.Value.GetProperty("structures");
            var actStructs = actualGroup.GetProperty("structures");
            Assert.That(actStructs.EnumerateObject().Select(p => p.Name), Is.EqualTo(expStructs.EnumerateObject().Select(p => p.Name)));
            foreach (var es in expStructs.EnumerateObject())
            {
                CompareWebStructure(es.Value, actStructs.GetProperty(es.Name), $"{expectedGroup.Name}.structures.{es.Name}");
            }

            var expPackets = expectedGroup.Value.GetProperty("packets");
            var actPackets = actualGroup.GetProperty("packets");
            Assert.That(actPackets.EnumerateObject().Count(), Is.EqualTo(expPackets.EnumerateObject().Count()));

            foreach (var ep in expPackets.EnumerateObject())
            {
                Assert.That(actPackets.TryGetProperty(ep.Name, out var ap), Is.True, $"Missing web packet {expectedGroup.Name}.{ep.Name}");
                var ctx = $"{expectedGroup.Name}.{ep.Name}";
                Assert.That(ap.GetProperty("name").GetString(), Is.EqualTo(ep.Value.GetProperty("name").GetString()), ctx);
                Assert.That(ap.GetProperty("header").GetString(), Is.EqualTo(ep.Value.GetProperty("header").GetString()), ctx);
                Assert.That(ap.GetProperty("hasSubCode").GetBoolean(), Is.EqualTo(ep.Value.GetProperty("hasSubCode").GetBoolean()), ctx);
                Assert.That(ap.GetProperty("code").GetInt32(), Is.EqualTo(ep.Value.GetProperty("code").GetInt32()), ctx);
                Assert.That(TryGetInt(ap, "subCode"), Is.EqualTo(TryGetInt(ep.Value, "subCode")), ctx);
                Assert.That(TryGetInt(ap, "length"), Is.EqualTo(TryGetInt(ep.Value, "length")), ctx);

                CompareWebFields(ep.Value.GetProperty("fields"), ap.GetProperty("fields"), ctx);

                var epLocalStructs = ep.Value.GetProperty("structures");
                var apLocalStructs = ap.GetProperty("structures");
                Assert.That(apLocalStructs.EnumerateObject().Count(), Is.EqualTo(epLocalStructs.EnumerateObject().Count()), ctx);
                foreach (var ls in epLocalStructs.EnumerateObject())
                {
                    CompareWebStructure(ls.Value, apLocalStructs.GetProperty(ls.Name), $"{ctx}.{ls.Name}");
                }
            }
        }
    }

    private static void CompareWebStructure(JsonElement expected, JsonElement actual, string ctx)
    {
        Assert.That(TryGetInt(actual, "length"), Is.EqualTo(TryGetInt(expected, "length")), ctx);
        CompareWebFields(expected.GetProperty("fields"), actual.GetProperty("fields"), ctx);
    }

    private static void CompareWebFields(JsonElement expectedFields, JsonElement actualFields, string ctx)
    {
        Assert.That(actualFields.GetArrayLength(), Is.EqualTo(expectedFields.GetArrayLength()), ctx);
        for (int i = 0; i < expectedFields.GetArrayLength(); i++)
        {
            var ef = expectedFields[i];
            var af = actualFields[i];
            var fCtx = $"{ctx}.fields[{i}]({ef.GetProperty("name").GetString()})";

            var fType = ef.GetProperty("type").GetString();
            Assert.That(af.GetProperty("name").GetString(), Is.EqualTo(ef.GetProperty("name").GetString()), fCtx);
            Assert.That(af.GetProperty("index").GetInt32(), Is.EqualTo(ef.GetProperty("index").GetInt32()), fCtx);
            Assert.That(af.GetProperty("type").GetString(), Is.EqualTo(fType), fCtx);
            if (fType is "String" or "Binary" or "Structure[]" or "Byte" or "Enum")
            {
                Assert.That(TryGetInt(af, "length"), Is.EqualTo(TryGetInt(ef, "length")), fCtx);
            }

            // Runtime-effective shift in packets.ts: field.shift ?? 0
            int expShift = TryGetInt(ef, "shift") ?? 0;
            int actShift = TryGetInt(af, "shift") ?? 0;
            Assert.That(actShift, Is.EqualTo(expShift), fCtx);

            Assert.That(TryGetString(af, "typeName"), Is.EqualTo(TryGetString(ef, "typeName")), fCtx);
            Assert.That(TryGetString(af, "countField"), Is.EqualTo(TryGetString(ef, "countField")), fCtx);
            Assert.That(TryGetString(af, "defaultValue"), Is.EqualTo(TryGetString(ef, "defaultValue")), fCtx);
        }
    }

    private static int? TryGetInt(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var v) ? v.GetInt32() : null;

    private static string? TryGetString(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var v) ? v.GetString() : null;

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }

        return count;
    }

    internal static string LocateRepoRoot()
    {
        var cursor = new DirectoryInfo(AppContext.BaseDirectory);
        while (cursor is not null)
        {
            if (Directory.Exists(Path.Combine(cursor.FullName, "server", "src", "Core", "Packets")))
            {
                return cursor.FullName;
            }

            cursor = cursor.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate repository root.");
    }
}
