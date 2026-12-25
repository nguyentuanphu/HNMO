// <copyright file="PacketAnalyzerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Tests;

using HNMO.Interfaces;

/// <summary>Tests for <see cref="PacketAnalyzer"/> and <see cref="Packet"/>.</summary>
[TestFixture]
internal class PacketAnalyzerTests
{
    [Test]
    public void DirectionAndCodes()
    {
        var connection = new LiveCapturedConnection(Guid.NewGuid(), "Test", null);
        foreach (var item in Cases.Input("CAP-05").GetProperty("events").EnumerateArray())
        {
            connection.PacketCaptured(item.GetProperty("packetHex").GetString()!.TryParseArray(), item.GetProperty("sent").GetBoolean());
        }

        var expected = Cases.Expected("CAP-05").GetProperty("packets").EnumerateArray().ToList();
        Assert.That(connection.PacketList, Has.Count.EqualTo(expected.Count));
        foreach (var (packet, values) in connection.PacketList.Zip(expected))
        {
            Assert.That(packet.ToServer, Is.EqualTo(values.GetProperty("toServer").GetBoolean()));
            Assert.That(packet.Direction, Is.EqualTo(values.GetProperty("direction").GetString()));
            Assert.That(packet.Type, Is.EqualTo(values.GetProperty("type").GetByte()));
            Assert.That(packet.Code, Is.EqualTo(values.GetProperty("code").GetByte()));
            Assert.That(packet.SubCode, Is.EqualTo(values.GetProperty("subCode").GetByte()));
            Assert.That(packet.Size, Is.EqualTo(values.GetProperty("size").GetInt32()));
        }
    }

    [TestCase("C1 03 0E", 0x0E, null, "0E")]
    [TestCase("C3 04 0E 05", 0x0E, 5, "0E 05")]
    [TestCase("C2 00 04 0E", 0x0E, null, "0E")]
    [TestCase("C4 00 06 0E 05 01", 0x0E, 5, "0E 05 01")]
    public void Codes(string data, byte code, int? subCode, string innerData)
    {
        var packet = new Packet(default, data.TryParseArray()!, true);
        Assert.That(packet.Code, Is.EqualTo(code));
        Assert.That(packet.SubCode, Is.EqualTo(subCode));
        Assert.That(packet.InnerData.ToArray(), Is.EqualTo(innerData.TryParseArray()));
        Assert.That(packet.Data, Is.EqualTo(data));
        Assert.That(packet.Name, Is.EqualTo("Unknown"));
    }

    [Test]
    public void Versions()
    {
        Assert.That(Cases.Input("ANA-01").Texts("definitionNames").Select(x => (long)PacketAnalyzer.GetVersionOfName(x)), Is.EqualTo(Cases.Expected("ANA-01").Numbers("parsedDefinitionVersions")));
        Assert.That(
            Cases.Input("ANA-01").GetProperty("clientTuples").EnumerateArray().Select(x => (long)PacketAnalyzer.GetVersionValue(x.GetProperty("season").GetByte(), x.GetProperty("episode").GetByte())),
            Is.EqualTo(Cases.Expected("ANA-01").Numbers("clientVersionValues")));
        Assert.That(PacketAnalyzer.GetVersionOfName("RequestD000"), Is.EqualTo(0));
        Assert.That(PacketAnalyzer.GetVersionOfName("Request1234"), Is.EqualTo(100));
    }

    [Test]
    public void DefinitionForTheVersion()
    {
        using var analyzer = new PacketAnalyzer(Cases.Input("ANA-02").GetProperty("candidateDefinitions").EnumerateArray()
            .Select(x => Define(x.GetProperty("name").GetString()!, length: x.GetProperty("length").GetInt32())).Reverse());
        var packet = new Packet(default, [0xC1, 5, 1, 2, 3], true);
        var names = Cases.Input("ANA-02").Numbers("queriesByClientVersion").Select(x => analyzer.ExtractPacketDefinition(packet, (int)x)?.Name);
        Assert.That(names, Is.EqualTo(Cases.Expected("ANA-02").Texts("selectedNames")));
        Assert.That(analyzer.ExtractPacketDefinition(packet)?.Name, Is.EqualTo("Action902"));
    }

    [Test]
    public void DisplayCodes()
    {
        var codes = Cases.Input("ANA-03").GetProperty("cases").EnumerateArray().Select(x =>
        {
            var data = x.GetProperty("packetHex").GetString()!.TryParseArray()!;
            using var analyzer = new PacketAnalyzer([Define("Action", code: data[2], subCode: x.GetProperty("definitionSubCodeSpecified").GetBoolean() ? data[3] : null)]);
            return (long)new Packet(default, data, true, analyzer).DisplayCode;
        });
        Assert.That(codes, Is.EqualTo(Cases.Expected("ANA-03").Numbers("displayCodes")));
    }

    [Test]
    public void OnlyWhatFits()
    {
        using var analyzer = new PacketAnalyzer([Define("FromClient", toServer: true), Define("FromServer", toServer: false), Define("Other", type: 0xC2), Define("WithSubCode", code: 9, subCode: 7), Define("Both", code: 8, toServer: null)]);
        Assert.That(new Packet(default, [0xC1, 3, 1], true, analyzer).Name, Is.EqualTo("FromClient"));
        Assert.That(new Packet(default, [0xC1, 3, 1], false, analyzer).Name, Is.EqualTo("FromServer"));
        Assert.That(new Packet(default, [0xC3, 3, 1], true, analyzer).Name, Is.EqualTo("Unknown"));
        Assert.That(new Packet(default, [0xC1, 4, 9, 7], true, analyzer).Name, Is.EqualTo("WithSubCode"));
        Assert.That(new Packet(default, [0xC1, 4, 9, 6], true, analyzer).Name, Is.EqualTo("Unknown"));
        Assert.That(new Packet(default, [0xC1, 3, 9], true, analyzer).Name, Is.EqualTo("Unknown"));
        Assert.That(new Packet(default, [0xC1, 3, 8], true, analyzer).Name, Is.EqualTo("Both"));
        Assert.That(new Packet(default, [0xC1, 3, 8], false, analyzer).Name, Is.EqualTo("Both"));
    }

    [Test]
    public void LengthAndDefaultValues()
    {
        using var analyzer = new PacketAnalyzer([
            Define("Free", length: 5, fields: [Field("Value", 3)]),
            Define("Two", length: 5, fields: [Field("Kind", 3, 2)]),
            Define("Three", length: 5, fields: [Field("Kind", 3, 3)]),
            Define("Long", length: 6),
        ]);
        Assert.That(new Packet(default, [0xC1, 6, 1, 0, 0, 0], true, analyzer).Name, Is.EqualTo("Long"));
        Assert.That(new Packet(default, [0xC1, 5, 1, 3, 0], true, analyzer).Name, Is.EqualTo("Three"));
        Assert.That(new Packet(default, [0xC1, 5, 1, 2, 0], true, analyzer).Name, Is.EqualTo("Two"));
        Assert.That(new Packet(default, [0xC1, 5, 1, 4, 0], true, analyzer).Name, Is.EqualTo("Free"));
        Assert.That(new Packet(default, [0xC1, 4, 1, 4], true, analyzer).Name, Is.EqualTo("Long"));
    }

    [Test]
    public void SizeOfExtendedItems()
    {
        var item = Cases.Input("ANA-04").GetProperty("itemBytesHex").GetString()!.TryParseArray()!;
        Assert.That(PacketDescriptionSize(item), Is.EqualTo(Cases.Expected("ANA-04").GetProperty("correctExtendedItemSize").GetInt32()));
        Assert.That(PacketDescriptionSize([0, 1, 2, 3, 0, 9, 9]), Is.EqualTo(5));
        Assert.That(PacketDescriptionSize([0, 1, 2, 3, 0x39, 9, 9, 9, 9, 9, 9]), Is.EqualTo(9));
        Assert.That(PacketDescriptionSize([0, 1, 2, 3, 0x80]), Is.EqualTo(5));
        Assert.That(PacketDescriptionSize([0, 1, 2, 3, 0x80, 5, 1]), Is.EqualTo(7));
        Assert.That(PacketDescriptionSize([0, 1, 2]), Is.EqualTo(3));

        // Two items one after the other: the second starts where the first ends.
        static int PacketDescriptionSize(byte[] item)
        {
            using var analyzer = new PacketAnalyzer([Define("ListExtended", fields: [List("Items", 3, new("Item", null, [new("ItemData", 0, "bytes", false, null, null, null, false, null, null, null, null, null)]))])]);
            var text = analyzer.ExtractInformation(new(default, [0xC1, (byte)(3 + item.Length), 1, .. item], true));
            return text.Split("ItemData: ")[1].Split(Environment.NewLine)[0].TryParseArray()!.Length;
        }
    }

    [Test]
    public void Description()
    {
        var names = new Dictionary<ulong, string> { [2] = "Two" };
        using var analyzer = new PacketAnalyzer([Define("Everything", fields:
        [
            new("Yes", 3, "bool", false, null, 7, 1, false, null, null, null, null, null),
            new("Low", 3, "u8", false, null, 0, 4, false, null, null, null, null, null),
            new("Little", 4, "u16", false, null, null, null, false, null, null, null, null, null),
            new("Big", 4, "u16", true, null, null, null, false, null, null, null, null, null),
            new("Kind", 5, "enum", false, null, null, null, false, null, names, null, null, null),
            new("Other", 4, "enum", false, null, null, null, false, null, names, null, null, null),
            new("Text", 6, "string", false, 4, null, null, false, null, null, null, null, null),
            new("Hidden", 6, "string", false, 4, null, null, true, null, null, null, null, null),
            new("Real", 10, "f32", false, null, null, null, false, null, null, null, null, null),
            Field("Count", 14),
            List("Parts", 15, new("Part", 2, [Field("A", 0), Field("B", 1)]), "Count"),
            new("Behind", 40, "u8", false, null, null, null, false, null, null, null, null, null),
        ])]);
        byte[] data = [0xC1, 21, 1, 0x83, 1, 2, (byte)'H', (byte)'i', 0, (byte)'x', 0, 0, 0xC0, 0x3F, 2, 1, 2, 3, 4, 5, 6];
        Assert.That(analyzer.ExtractInformation(new(default, data, true)).Split(Environment.NewLine), Is.EqualTo(new[]
        {
            "Everything",
            "  Yes: True",
            "  Low: 3",
            "  Little: 513",
            "  Big: 258",
            "  Kind: 2 (Two)",
            "  Other: 1",
            "  Text: Hi",
            "  Hidden: 48 69 00 78",
            "  Real: 1.5",
            "  Count: 2",
            "  Parts: ",
            "    Part 0:",
            "      A: 1",
            "      B: 2",
            "    Part 1:",
            "      A: 3",
            "      B: 4",
            "  Behind: ",
        }));
        Assert.That(analyzer.ExtractInformation(new(default, [0xC1, 3, 7], true)), Is.EqualTo("C1 03 07"));
    }

    [Test]
    public void KnownPackets()
    {
        using var provider = new PacketAnalyzerProvider();
        var game = provider.GetAnalyzer(3);
        Assert.That(provider.GetAnalyzer(0), Is.SameAs(game));
        Assert.That(new Packet(default, [0xC1, 3, 1], true, provider.GetAnalyzer(SpecialServerIds.ChatServer)).Name, Is.EqualTo("LeaveChatRoom"));
        Assert.That(new Packet(default, [0xC1, 3, 1], true, provider.GetAnalyzer(SpecialServerIds.ConnectServer)).Name, Is.Not.EqualTo("LeaveChatRoom"));
        Assert.That(new Packet(default, new byte[] { 0xC1, 5, 0x18, 1, 2 }, true, game).Name, Is.EqualTo("AnimationRequest"));
    }

    [Test]
    public void AllPacketsAreDescribed([Values] PacketDefinitionSet set)
    {
        using var analyzer = new PacketAnalyzer(set);
        var random = new Random(1);
        var count = 0;
        for (var i = 0; i < 0x10000; i++)
        {
            var data = new byte[random.Next(5, 60)];
            random.NextBytes(data);
            data[0] = (byte)(0xC1 + (i % 4));
            data[(data[0] & 1) == 0 ? 3 : 2] = (byte)(i >> 2);
            var packet = new Packet(default, data, (i >> 10) % 2 == 0, analyzer);
            count += packet.Name == "Unknown" ? 0 : 1;
            Assert.DoesNotThrow(() => analyzer.ExtractInformation(packet, i % 3 == 0 ? PacketAnalyzer.ExtendedVersion : null), packet.Data);
        }

        Assert.That(count, Is.Positive);
    }

    [TestCase("", null)]
    [TestCase("  ", null)]
    [TestCase("C1 0G", null)]
    [TestCase("C1 123", null)]
    [TestCase("c1  04 ", new byte[] { 0xC1, 4 })]
    public void BytesAsText(string text, byte[]? expected) => Assert.That(text.TryParseArray(), Is.EqualTo(expected));

    private static PacketDefinition Define(string name, byte type = 0xC1, byte code = 1, byte? subCode = null, bool? toServer = true, int? length = null, IReadOnlyList<PacketField>? fields = null)
        => new(name, toServer, type, code, subCode, length, PacketAnalyzer.GetVersionOfName(name), fields ?? []);

    private static PacketField Field(string name, int offset, ulong? defaultValue = null) => new(name, offset, "u8", false, null, null, null, false, defaultValue, null, null, null, null);

    private static PacketField List(string name, int offset, PacketStructure elements, string? count = null) => new(name, offset, "struct[]", false, null, null, null, false, null, null, elements, count, null);
}
