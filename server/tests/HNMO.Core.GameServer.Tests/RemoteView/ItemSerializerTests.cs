// <copyright file="ItemSerializerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.RemoteView;

/// <summary>Tests that every client gets the right bytes of an item, and that they become the same item again.</summary>
[TestFixture]
internal class ItemSerializerTests
{
    private TestItems _items = null!;

    [SetUp]
    public void SetUp() => this._items = new();

    [TearDown]
    public void TearDown() => this._items.Dispose();

    /// <summary>The bytes of the specification. They also come out right if the target isn't empty.</summary>
    /// <param name="name">The name in the specification.</param>
    /// <param name="expected">The bytes.</param>
    [TestCase("ITEM-075-01", "00 00 14")]
    [TestCase("ITEM-075-02", "81 DF 41")]
    [TestCase("ITEM-095-01", "05 FC 17 52")]
    [TestCase("ITEM-095-02", "01 4F 32 C0")]
    [TestCase("ITEM-095-03", "A3 02 FF C0")]
    [TestCase("ITEM-095-04", "01 00 16 00")]
    [TestCase("ITEM-S6-01", "0D 00 01 00 00 E0 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-02", "05 FE 17 24 00 00 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-03", "05 03 17 40 00 00 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-04", "04 00 01 80 00 C0 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-05", "24 6D DC 65 00 C0 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-06", "0E F8 64 00 09 00 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-07", "1C 00 0A 00 01 D0 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-08", "16 EC 5F 00 00 08 1D FF FF FF FF FF")]
    [TestCase("ITEM-S6-09", "2E 18 64 40 00 70 01 0A FE EE FF FF")]
    [TestCase("ITEM-S6-10", "25 00 FF 04 00 D0 00 FF FF FF FF FF")]
    [TestCase("ITEM-S6-11", "82 00 01 00 00 C0 00 FF FF FF FF FF")]
    [TestCase("ITEM-EXT-01", "E0 0D 00 01 00")]
    [TestCase("ITEM-EXT-02", "C2 03 09 64 06")]
    [TestCase("ITEM-EXT-03", "00 05 0F 17 0F 07 24")]
    [TestCase("ITEM-EXT-04", "00 0E 0F 64 14 21")]
    [TestCase("ITEM-EXT-05", "D0 1C 00 0A 10 01")]
    [TestCase("ITEM-EXT-06", "70 2E 0F 78 FF 27 3F 12 1D F5 0A FE EE 33 AE")]
    [TestCase("ITEM-EXT-07", "D0 25 00 FF 08 01")]
    public void Vectors(string name, string expected)
    {
        var serializer = Serializer(name);
        var item = this.Make(name);
        var target = new byte[serializer.NeededSpace + 1];
        Array.Fill(target, (byte)0xAA);
        var length = serializer.SerializeItem(target, item);
        Assert.That(Hex(target.AsSpan(0, length)), Is.EqualTo(expected));

        // ITEM-EXT-08: the rest of the needed space is empty, and what comes after it isn't touched.
        Assert.That(target[length..^1], Is.All.Zero);
        Assert.That(target[^1], Is.EqualTo(0xAA));
    }

    /// <summary>What was read is the same item. Bytes don't tell the level of a sphere above 5.</summary>
    /// <param name="number">Which one of the items for season 6 it is.</param>
    /// <param name="kind">For which client it's written.</param>
    [Test]
    public void ReadBack([Values(1, 2, 3, 5, 6, 7, 8, 9, 10)] int number, [Values("S6", "EXT")] string kind)
    {
        var name = $"ITEM-S6-{number:00}";
        var item = this.Make(name);
        var serializer = Serializer("ITEM-" + kind);
        var bytes = new byte[15];
        serializer.SerializeItem(bytes, item);
        if (kind == "EXT" && number == 10)
        {
            Assert.That(() => serializer.DeserializeItem(bytes, this._items.Configuration, this._items.Context), Throws.InvalidOperationException);
            return;
        }

        Assert.That(Describe(serializer.DeserializeItem(bytes, this._items.Configuration, this._items.Context)), Is.EqualTo(Describe(item)));
    }

    /// <summary>ITEM-S6-11: the reader takes the highest bit of the number from the wrong byte.</summary>
    /// <param name="number">The number of the item.</param>
    /// <param name="expected">The number which is read.</param>
    [TestCase(127, 127)]
    [TestCase(130, 386)]
    [TestCase(260, 4)]
    public void WrongNumber(int number, int expected)
    {
        this._items.Define(12, expected);
        var bytes = new byte[12];
        new ItemSerializer().SerializeItem(bytes, this._items.Item(12, number));
        Assert.That(new ItemSerializer().DeserializeItem(bytes, this._items.Configuration, this._items.Context).Definition!.Number, Is.EqualTo(expected));
    }

    /// <summary>Many items for the extended client, also with numbers which only season 9 has.</summary>
    [Test]
    public void RandomItems()
    {
        var random = new Random(20261224);
        var serializer = new ItemSerializerExtended();
        for (var i = 0; i < 2000; i++)
        {
            var item = this._items.Item(random.Next(16), i, random.Next(16), random.Next(256));
            item.HasSkill = random.Next(2) == 0;
            this.AddRandomOptions(item, random);
            var bytes = new byte[15];
            var length = serializer.SerializeItem(bytes, item);
            var copy = serializer.DeserializeItem(bytes.AsSpan(0, length), this._items.Configuration, this._items.Context);
            Assert.That(Describe(copy), Is.EqualTo(Describe(item)));
            var again = new byte[15];
            Assert.That(serializer.SerializeItem(again, copy), Is.EqualTo(length));
            Assert.That(again, Is.EqualTo(bytes));
        }
    }

    /// <summary>The client isn't told the level of a pet which gains experience, except for the oldest one.</summary>
    [Test]
    public void PetLevel()
    {
        var pet = this._items.Item(13, 4, 5);
        pet.Definition!.PetExperienceFormula = "level";
        Assert.That((this.Write("ITEM-075", pet)[1], this.Write("ITEM-095", pet)[1], this.Write("ITEM-S6", pet)[1], this.Write("ITEM-EXT", pet)[2]), Is.EqualTo(((byte)0x28, (byte)0, (byte)0, (byte)0)));
    }

    /// <summary>A normal option comes before the fixed ones. Only the newer clients are told the options of wings.</summary>
    [Test]
    public void MixedOptions()
    {
        var item = this._items.Item(12, 3);
        TestItems.MakeWing(item);
        TestItems.Add(item, ItemOptionTypes.Option, 4, isFixed: true);
        TestItems.Add(item, ItemOptionTypes.Option, 2, isFixed: true);
        TestItems.AddBits(item, ItemOptionTypes.Wing, 1);
        Assert.That(Hex(this.Write("ITEM-095", item)), Is.EqualTo("83 02 01 C0"));
        Assert.That(Hex(this.Write("ITEM-S6", item)), Is.EqualTo("03 02 01 41 00 C0 00 FF FF FF FF FF"));
        Assert.That(Hex(this.Write("ITEM-EXT", item)), Is.EqualTo("C0 03 00 01 09 06 01"));
        Assert.That(Describe(new ItemSerializerExtended().DeserializeItem(this.Write("ITEM-EXT", item), this._items.Configuration, this._items.Context)), Does.Contain("Option/2").And.Contain("Option/4"));
        TestItems.Add(item, ItemOptionTypes.Option, 1, level: 3);
        Assert.That(Hex(this.Write("ITEM-EXT", item)), Is.EqualTo("C0 03 00 01 09 13 01"));
    }

    /// <summary>The kinds of Fenrir.</summary>
    /// <param name="kind">The kind.</param>
    [Test]
    public void Fenrir([Values(1, 2, 4)] int kind)
    {
        var item = this._items.Item(13, 37);
        TestItems.Add(item, FenrirType(kind));
        Assert.That(this.Write("ITEM-S6", item)[3], Is.EqualTo(kind));
        var copy = new ItemSerializer().DeserializeItem(this.Write("ITEM-S6", item), this._items.Configuration, this._items.Context);
        Assert.That(copy.ItemOptions.Single().ItemOption!.OptionType, Is.EqualTo(FenrirType(kind)));
    }

    /// <summary>The bonus of the sockets is 255 if there is none. In the extended bytes there is only space for five sockets.</summary>
    [Test]
    public void Sockets()
    {
        var item = this._items.Item(7, 46);
        item.SocketCount = 6;
        Assert.That(Hex(this.Write("ITEM-S6", item)), Is.EqualTo("2E 00 01 00 00 70 FF FE FE FE FE FE"));
        Assert.That(Hex(this.Write("ITEM-EXT", item)), Is.EqualTo("70 2E 00 01 80 F5 FE FE FE FE FE"));
    }

    /// <summary>A sphere without a level counts like one with the first level.</summary>
    [Test]
    public void SphereWithoutLevel()
    {
        var (first, without) = (this._items.Item(7, 46), this._items.Item(7, 46));
        foreach (var (item, level) in new[] { (first, 1), (without, 0) })
        {
            item.SocketCount = 1;
            TestItems.Add(item, ItemOptionTypes.SocketOption, 2, level, 3);
        }

        Assert.That(this.Write("ITEM-S6", without), Is.EqualTo(this.Write("ITEM-S6", first)));
    }

    /// <summary>An item which belongs to a normal set and an ancient one shows the ancient one.</summary>
    [Test]
    public void NormalSet()
    {
        var item = this._items.Item(7, 1);
        TestItems.AddAncient(item, 0);
        TestItems.AddAncient(item, 2);
        Assert.That(this.Write("ITEM-S6", item)[4] & 0x03, Is.EqualTo(2));
    }

    /// <summary>If a definition offers several options and sets, the ones which were written are read again.</summary>
    /// <param name="kind">The format.</param>
    [TestCase("ITEM-S6")]
    [TestCase("ITEM-EXT")]
    public void Choice(string kind)
    {
        var other = this._items.Item(12, 3);
        TestItems.MakeWing(other);
        TestItems.Add(other, ItemOptionTypes.Option, 1, 1);
        TestItems.AddAncient(other, 1);
        var item = this._items.Item(12, 3);
        TestItems.Add(item, ItemOptionTypes.Option, 2, 3);
        TestItems.AddAncient(item, 2);
        var copy = Serializer(kind).DeserializeItem(this.Write(kind, item), this._items.Configuration, this._items.Context);
        Assert.That((copy.ItemOptions.Single().ItemOption!.Number, copy.ItemOptions.Single().Level, copy.ItemSetGroups.Single().AncientSetDiscriminator), Is.EqualTo((2, 3, 2)));
    }

    /// <summary>Items without a definition can't be written, and unknown ones can't be read.</summary>
    [Test]
    public void NoDefinition()
    {
        var item = this._items.Item(1, 1);
        item.Definition = null;
        foreach (var kind in new[] { "ITEM-075", "ITEM-095", "ITEM-S6", "ITEM-EXT" })
        {
            Assert.That(() => this.Write(kind, item), Throws.ArgumentException);
        }

        Assert.That(() => new ItemSerializerExtended().DeserializeItem(new byte[15], this._items.Configuration, this._items.Context), Throws.ArgumentException);
        Assert.That(() => new ItemSerializer075().DeserializeItem(new byte[3], this._items.Configuration, this._items.Context), Throws.TypeOf<NotImplementedException>());
        Assert.That(() => new ItemSerializer095().DeserializeItem(new byte[4], this._items.Configuration, this._items.Context), Throws.TypeOf<NotImplementedException>());
    }

    private static IItemSerializer Serializer(string name) => name.Split('-')[1] switch
    {
        "075" => new ItemSerializer075(),
        "095" => new ItemSerializer095(),
        "S6" => new ItemSerializer(),
        _ => new ItemSerializerExtended(),
    };

    private static ItemOptionType FenrirType(int kind) => kind switch
    {
        1 => ItemOptionTypes.BlackFenrir,
        2 => ItemOptionTypes.BlueFenrir,
        _ => ItemOptionTypes.GoldFenrir,
    };

    private static string Hex(ReadOnlySpan<byte> bytes) => string.Join(' ', bytes.ToArray().Select(x => x.ToString("X2")));

    private static string Describe(Item item)
    {
        var options = item.ItemOptions.Select(x => $"{x.ItemOption!.OptionType!.Name}/{x.ItemOption.Number}/{x.ItemOption.SubOptionType}/{Math.Min(x.Level, x.ItemOption.OptionType == ItemOptionTypes.SocketOption ? 5 : 15)}/{x.Index}").Order();
        return $"{item.Definition!.Group}/{item.Definition.Number} +{item.Level} {item.Durability} {item.HasSkill} {item.SocketCount} [{string.Join(' ', options)}] {item.ItemSetGroups.FirstOrDefault()?.AncientSetDiscriminator}";
    }

    private static void AddCommon(Item item, int optionLevel, bool luck, bool skill)
    {
        item.HasSkill = skill;
        if (luck)
        {
            TestItems.Add(item, ItemOptionTypes.Luck);
        }

        if (optionLevel > 0)
        {
            TestItems.Add(item, ItemOptionTypes.Option, 0, optionLevel);
        }
    }

    private byte[] Write(string kind, Item item)
    {
        var bytes = new byte[15];
        return bytes[..Serializer(kind).SerializeItem(bytes, item)];
    }

    private void AddRandomOptions(Item item, Random random)
    {
        if (random.Next(4) == 0)
        {
            TestItems.MakeWing(item);
        }

        var isWing = item.Definition!.Durability > 0 && item.Definition.Group is 12 or 13 && item.Definition.ItemSlot is not null;
        TestItems.AddBits(item, isWing ? ItemOptionTypes.Wing : ItemOptionTypes.Excellent, random.Next(64));
        if (random.Next(2) == 0)
        {
            TestItems.Add(item, ItemOptionTypes.Luck);
        }

        if (random.Next(2) == 0)
        {
            TestItems.Add(item, ItemOptionTypes.Option, random.Next(4), random.Next(1, 8));
        }

        if (random.Next(2) == 0)
        {
            TestItems.AddAncient(item, random.Next(1, 4), random.Next(3));
        }

        if (random.Next(2) == 0)
        {
            TestItems.Add(item, ItemOptionTypes.GuardianOption);
        }

        if (random.Next(2) == 0)
        {
            TestItems.Add(item, ItemOptionTypes.HarmonyOption, random.Next(1, 11), random.Next(14));
        }

        item.SocketCount = random.Next(6);
        for (var i = 0; i < item.SocketCount; i++)
        {
            if (random.Next(3) > 0)
            {
                var element = random.Next(6);
                TestItems.Add(item, ItemOptionTypes.SocketOption, random.Next(5), random.Next(1, 6), element, i);
            }
        }

        if (item.SocketCount > 0 && random.Next(2) == 0)
        {
            TestItems.Add(item, ItemOptionTypes.SocketBonusOption, random.Next(1, 6));
        }
    }

    private Item Make(string name)
    {
        Item item;
        switch (name)
        {
            case "ITEM-075-01":
                return this._items.Item(0, 0, 0, 20);
            case "ITEM-075-02":
                item = this._items.Item(8, 1, 11, 65);
                AddCommon(item, optionLevel: 3, luck: true, skill: true);
                return item;
            case "ITEM-095-01":
                item = this._items.Item(0, 5, 15, 23);
                AddCommon(item, 4, true, true);
                TestItems.AddBits(item, ItemOptionTypes.Excellent, 0x12);
                return item;
            case "ITEM-095-02":
                item = this._items.Item(8, 1, 9, 50);
                AddCommon(item, 7, true, false);
                return item;
            case "ITEM-095-03":
                item = this._items.Item(13, 3, 0, 255);
                TestItems.Add(item, ItemOptionTypes.Option, 4, isFixed: true);
                TestItems.Add(item, ItemOptionTypes.Option, 2, isFixed: true);
                return item;
            case "ITEM-095-04":
                return this._items.Item(0, 1, 0, 22);
            case "ITEM-S6-01" or "ITEM-EXT-01":
                return this._items.Item(14, 13);
            case "ITEM-S6-02":
                item = this._items.Item(0, 5, 15, 23);
                AddCommon(item, 2, true, true);
                TestItems.AddBits(item, ItemOptionTypes.Excellent, 0x24);
                return item;
            case "ITEM-S6-03":
                item = this._items.Item(0, 5, 0, 23);
                AddCommon(item, 7, false, false);
                return item;
            case "ITEM-S6-04":
                return this._items.Item(12, 260);
            case "ITEM-S6-05":
                item = this._items.Item(12, 36, 13, 220);
                TestItems.MakeWing(item);
                TestItems.Add(item, ItemOptionTypes.Option, 2, 5);
                AddCommon(item, 0, true, false);
                TestItems.AddBits(item, ItemOptionTypes.Wing, 5);
                return item;
            case "ITEM-S6-06" or "ITEM-EXT-04":
                item = this._items.Item(0, 14, 15, 100);
                AddCommon(item, 0, false, true);
                TestItems.AddAncient(item, 1, 2);
                return item;
            case "ITEM-S6-07" or "ITEM-EXT-05":
                item = this._items.Item(13, 28, 0, 10);
                TestItems.AddAncient(item, 1);
                return item;
            case "ITEM-S6-08":
                item = this._items.Item(0, 22, 13, 95);
                AddCommon(item, 0, true, true);
                TestItems.Add(item, ItemOptionTypes.GuardianOption);
                TestItems.Add(item, ItemOptionTypes.HarmonyOption, 1, 13);
                return item;
            case "ITEM-S6-09":
                item = this._items.Item(7, 46, 3, 100);
                AddCommon(item, 4, false, false);
                item.SocketCount = 3;
                TestItems.Add(item, ItemOptionTypes.SocketBonusOption, 1);
                TestItems.Add(item, ItemOptionTypes.SocketOption, 0, 1, 1, 0);
                TestItems.Add(item, ItemOptionTypes.SocketOption, 2, 6, 5, 2);
                return item;
            case "ITEM-S6-10":
                item = this._items.Item(13, 37, 0, 255);
                TestItems.Add(item, ItemOptionTypes.GoldFenrir);
                return item;
            case "ITEM-S6-11":
                return this._items.Item(12, 130);
            case "ITEM-EXT-02":
                item = this._items.Item(12, 515, 9, 100);
                AddCommon(item, 0, true, true);
                return item;
            case "ITEM-EXT-03":
                item = this._items.Item(0, 5, 15, 23);
                AddCommon(item, 7, true, true);
                TestItems.AddBits(item, ItemOptionTypes.Excellent, 0x24);
                return item;
            case "ITEM-EXT-06":
                item = this._items.Item(7, 46, 15, 120);
                AddCommon(item, 0, true, true);
                TestItems.Add(item, ItemOptionTypes.Option, 2, 7);
                TestItems.AddBits(item, ItemOptionTypes.Excellent, 0x3F);
                TestItems.AddAncient(item, 2, 1);
                TestItems.Add(item, ItemOptionTypes.HarmonyOption, 1, 13);
                TestItems.Add(item, ItemOptionTypes.GuardianOption);
                item.SocketCount = 5;
                TestItems.Add(item, ItemOptionTypes.SocketOption, 0, 1, 1, 0);
                TestItems.Add(item, ItemOptionTypes.SocketOption, 2, 5, 5, 2);
                TestItems.Add(item, ItemOptionTypes.SocketOption, 1, 2, 0, 3);
                TestItems.Add(item, ItemOptionTypes.SocketOption, 3, 4, 3, 4);
                return item;
            case "ITEM-EXT-07":
                item = this._items.Item(13, 37, 0, 255);
                TestItems.Add(item, ItemOptionTypes.BlackFenrir);
                return item;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }
}
