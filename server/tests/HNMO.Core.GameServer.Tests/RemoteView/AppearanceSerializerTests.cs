// <copyright file="AppearanceSerializerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.ComponentModel.Design;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.RemoteView;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that every client gets the right bytes of how a character looks.</summary>
[TestFixture]
internal class AppearanceSerializerTests
{
    private const string EmptyExtended = " FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF FF FF";

    private Look _look = null!;

    [SetUp]
    public void SetUp() => this._look = new();

    /// <summary>APP-S6-01.</summary>
    [Test]
    public void SeasonSixKnight()
    {
        this._look.Class(4).Wear(0, 1, 0);
        Assert.That(this.Write(new AppearanceSerializer()), Is.EqualTo("20 00 FF FF FF F3 00 00 00 F8 00 00 20 FF FF FF 00 00"));
    }

    /// <summary>APP-S6-02.</summary>
    [Test]
    public void SeasonSixMaster()
    {
        this._look.Class(7).Wear(2, 7, 46, 15, ItemOptionTypes.Excellent).Wear(7, 12, 36).Wear(8, 13, 37, 0, ItemOptionTypes.GoldFenrir);
        this._look.FullAncientSetEquipped = true;
        Assert.That(this.Write(new AppearanceSerializer()), Is.EqualTo("38 FF FF EF FF FF 00 01 C0 79 80 01 F4 F1 FF FF 00 01"));
    }

    /// <summary>All armor parts of season 6: each has its own place, and so have the options.</summary>
    [Test]
    public void SeasonSixArmor()
    {
        this._look.Class(0).Wear(0, 0, 300).Wear(1, 6, 21).Wear(2, 7, 32 + 1).Wear(3, 8, 64 + 16 + 2, 3).Wear(4, 9, 96 + 3).Wear(5, 10, 128 + 4, 0, ItemOptionTypes.AncientOption).Wear(6, 11, 160 + 5, 5, ItemOptionTypes.Excellent);
        Assert.That(this.Write(new AppearanceSerializer()), Is.EqualTo("00 2C 15 12 34 53 08 02 00 40 08 10 00 C1 23 45 00 00"));
    }

    /// <summary>The wings and pets of season 6 change only some bytes.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="number">The number of the item.</param>
    /// <param name="expected">The sixth, 10th, 11th, 13th, 17th and 18th byte.</param>
    [TestCase(7, 0, "F7 F9 00 F0 00 00")]
    [TestCase(7, 2, "F7 FB 00 F0 00 00")]
    [TestCase(7, 41, "F7 FC 00 F0 00 00")]
    [TestCase(7, 3, "FB F9 00 F0 00 00")]
    [TestCase(7, 6, "FB FC 00 F0 00 00")]
    [TestCase(7, 30, "FB FD 00 F0 00 00")]
    [TestCase(7, 42, "FB FE 00 F0 00 00")]
    [TestCase(7, 49, "FB FF 00 F0 00 00")]
    [TestCase(7, 40, "FF FD 00 F0 00 00")]
    [TestCase(7, 43, "FF FE 00 F0 00 00")]
    [TestCase(7, 50, "FF FF 00 F0 00 00")]
    [TestCase(7, 130, "FF F8 00 F0 00 20")]
    [TestCase(7, 135, "FF F8 00 F0 00 C0")]
    [TestCase(7, 268, "F3 F8 00 F0 00 00")]
    [TestCase(8, 0, "F0 F8 00 F0 00 00")]
    [TestCase(8, 2, "F2 F8 00 F0 00 00")]
    [TestCase(8, 3, "F3 F8 01 F0 00 00")]
    [TestCase(8, 4, "F3 F8 00 F1 00 00")]
    [TestCase(8, 37, "F3 F8 00 F4 00 00")]
    [TestCase(8, 64, "F3 F8 00 F0 20 00")]
    [TestCase(8, 65, "F3 F8 00 F0 40 00")]
    [TestCase(8, 123, "F3 F8 00 F0 60 00")]
    [TestCase(8, 66, "F3 F8 00 F0 80 00")]
    [TestCase(8, 106, "F3 F8 00 F0 A0 00")]
    [TestCase(8, 80, "F3 F8 00 F0 E0 00")]
    [TestCase(8, 5, "F3 F8 00 F0 00 00")]
    public void SeasonSixWingsAndPets(int slot, int number, string expected)
    {
        this._look.Class(0).Wear(slot, slot == 7 ? 12 : 13, number);
        var bytes = this.Write(new AppearanceSerializer()).Split(' ');
        Assert.That(string.Join(' ', new[] { 5, 9, 10, 12, 16, 17 }.Select(x => bytes[x])), Is.EqualTo(expected));
    }

    /// <summary>The kinds of Fenrir.</summary>
    [Test]
    public void Fenrir()
    {
        ItemOptionType[] kinds = [ItemOptionTypes.BlackFenrir, ItemOptionTypes.BlueFenrir, ItemOptionTypes.GoldFenrir];
        var results = kinds.Select(kind =>
        {
            this._look = new Look().Class(0).Wear(8, 13, 37, 0, kind);
            return this.Write(new AppearanceSerializer())[^5..] + ", " + this.Write(new AppearanceSerializerExtended())[^5..];
        });
        Assert.That(results, Is.EqualTo(new[] { "01 00, D2 25", "02 00, D4 25", "00 01, D6 25" }));
    }

    /// <summary>APP-095-01.</summary>
    [Test]
    public void ClassicKnight()
    {
        this._look.Class(6);
        for (var slot = 2; slot < 7; slot++)
        {
            this._look.Wear(slot, slot + 5, 1, 11, ItemOptionTypes.Excellent);
        }

        this._look.Wear(7, 12, 5).Wear(8, 13, 3);
        Assert.That(this.Write(new AppearanceSerializer095()), Is.EqualTo("30 FF FF 11 11 17 16 DB 40 04 F8"));
    }

    /// <summary>APP-095-02: the sets with the numbers from 16 to 31 are shown, and newer ones aren't.</summary>
    /// <param name="number">The number of the set.</param>
    /// <param name="expected">The bytes.</param>
    [TestCase(16, "30 FF FF 00 00 03 00 00 00 F8 00")]
    [TestCase(17, "30 FF FF 11 11 13 00 00 00 F8 00")]
    [TestCase(15, "30 FF FF FF FF F3 00 00 00 00 00")]
    [TestCase(32, "30 FF FF FF FF F3 00 00 00 F8 00")]
    public void ClassicSets(int number, string expected)
    {
        this._look.Class(6).Wear(7, 12, 4).Wear(8, 13, 4);
        for (var slot = 2; slot < 7; slot++)
        {
            this._look.Wear(slot, slot + 5, number);
        }

        Assert.That(this.Write(new AppearanceSerializer095()), Is.EqualTo(expected));
    }

    /// <summary>APP-095-02: without anything, and with weapons and small pets.</summary>
    [Test]
    public void ClassicNaked()
    {
        this._look.Class(6);
        Assert.That(this.Write(new AppearanceSerializer095()), Is.EqualTo("30 FF FF FF FF FF 00 00 00 F8 00"));
        this._look.Pose = CharacterPose.Sitting;
        this._look.Wear(0, 2, 3, 3).Wear(1, 6, 17, 5).Wear(8, 13, 1);
        Assert.That(this.Write(new AppearanceSerializer095()), Is.EqualTo("32 43 D1 FF FF FD 00 00 11 F8 00"));
    }

    /// <summary>The oldest client: the sets of the elves begin at 10, and there are only 16 numbers.</summary>
    [Test]
    public void OldestClient()
    {
        this._look.Class(2);
        Assert.That(this.Write(new AppearanceSerializer075()), Is.EqualTo("10 FF FF FF FF FF 00 00 00"));
        this._look.Wear(0, 4, 15).Wear(1, 0, 16).Wear(2, 7, 10).Wear(3, 8, 9).Wear(4, 9, 15).Wear(5, 10, 16, 15).Wear(6, 11, 0, 15).Wear(7, 12, 2).Wear(8, 13, 0);
        Assert.That(this.Write(new AppearanceSerializer075()), Is.EqualTo("10 4F FF 09 5F 08 1C 00 00"));
        this._look = new Look().Class(2).Wear(7, 12, 4).Wear(8, 13, 3);
        Assert.That(this.Write(new AppearanceSerializer075()), Is.EqualTo("10 FF FF FF FF FF 00 00 00"));
    }

    /// <summary>APP-EXT-01.</summary>
    [Test]
    public void ExtendedNaked()
    {
        Assert.That(this.Write(new AppearanceSerializerExtended()), Is.EqualTo("00 00" + EmptyExtended));
        this._look.Class(0);
        Assert.That(this.Write(new AppearanceSerializerExtended()), Is.EqualTo("00 00" + EmptyExtended));
    }

    /// <summary>APP-EXT-02, and an ancient item.</summary>
    [Test]
    public void ExtendedGameMaster()
    {
        this._look.Class(3).Wear(0, 0, 515, 15, ItemOptionTypes.Excellent).Wear(7, 12, 268).Wear(8, 13, 37, 0, ItemOptionTypes.GoldFenrir);
        (this._look.FullAncientSetEquipped, this._look.CharacterStatus, this._look.Pose) = (true, CharacterStatus.GameMaster, CharacterPose.Sitting);
        Assert.That(this.Write(new AppearanceSerializerExtended()), Is.EqualTo("03 32 02 03 78 FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF 00 FF FF 00 C1 0C D6 25"));
        this._look = new Look().Class(0).Wear(6, 11, 1, 2, ItemOptionTypes.AncientOption);
        Assert.That(this.Write(new AppearanceSerializerExtended()), Does.EndWith("B0 01 04 FF FF FF FF"));
    }

    /// <summary>The glow has 8 steps.</summary>
    [Test]
    public void Glow()
    {
        var expected = new byte[] { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7 };
        Assert.That(Enumerable.Range(0, 16).Select(x => new Model.Item { Level = (byte)x }.GetGlowLevel()), Is.EqualTo(expected));
        Assert.That(Enumerable.Range(0, 16).Select(x => new Model.ItemAppearance { Level = (byte)x }.GetGlowLevel()), Is.EqualTo(expected));
    }

    /// <summary>What was written is used again for all of the same kind, until the character changes. Others don't get it.</summary>
    [Test]
    public void Cache()
    {
        this._look.Class(1);
        var before = this.Write(new AppearanceSerializer(), useCache: true);
        this._look.Class(2);
        Assert.That(this.Write(new AppearanceSerializer(), useCache: true), Is.EqualTo(before));
        Assert.That(this.Write(new AppearanceSerializer()), Does.StartWith("10"));
        Assert.That(this.Write(new AppearanceSerializerExtended(), useCache: true), Does.StartWith("02"));
        this._look.Change();
        Assert.That(this.Write(new AppearanceSerializer(), useCache: true), Does.StartWith("10"));
        this._look.Class(3);
        Assert.That(this.Write(new AppearanceSerializer(), useCache: true), Does.StartWith("10"));
        new AppearanceSerializer().InvalidateCache(this._look);
        new AppearanceSerializerExtended().InvalidateCache(this._look);
        Assert.That(this._look.ListenerCount, Is.Zero);
        Assert.That(this.Write(new AppearanceSerializer(), useCache: true), Does.StartWith("18"));
        Assert.That(this._look.ListenerCount, Is.EqualTo(1));
    }

    /// <summary>Rings and what else nobody can see don't disturb.</summary>
    [Test]
    public void Ring()
    {
        this._look.Class(1);
        var expected = this.Write(new AppearanceSerializer());
        this._look.Wear(10, 13, 8);
        Assert.That(this.Write(new AppearanceSerializer()), Is.EqualTo(expected));
    }

    /// <summary>If the character changes while it's written, the old bytes aren't used again.</summary>
    [Test]
    public void ChangeWhileWriting()
    {
        this._look.Class(1);
        this._look.WhenRead = () =>
        {
            this._look.WhenRead = null;
            this._look.Change();
        };
        this.Write(new AppearanceSerializer(), useCache: true);
        this._look.Class(2);
        Assert.That(this.Write(new AppearanceSerializer(), useCache: true), Does.StartWith("10"));
    }

    /// <summary>Too little space is an error, and more than enough isn't touched.</summary>
    [Test]
    public void Space()
    {
        foreach (var serializer in new IAppearanceSerializer[] { new AppearanceSerializer075(), new AppearanceSerializer095(), new AppearanceSerializer(), new AppearanceSerializerExtended() })
        {
            Assert.That(() => serializer.WriteAppearanceData(new byte[serializer.NeededSpace - 1], this._look, false), Throws.ArgumentException);
            var bytes = Enumerable.Repeat((byte)0xAA, serializer.NeededSpace + 1).ToArray();
            serializer.WriteAppearanceData(bytes, this._look, false);
            Assert.That(bytes[^1], Is.EqualTo(0xAA));
        }
    }

    /// <summary>The version of the client decides which ones it gets, in every realm.</summary>
    /// <param name="season">The season of the client.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="language">The language.</param>
    /// <param name="items">Writes the items.</param>
    /// <param name="appearance">Writes how characters look.</param>
    [TestCase((byte)6, (byte)3, ClientLanguage.English, typeof(ItemSerializer), typeof(AppearanceSerializer))]
    [TestCase((byte)106, (byte)3, ClientLanguage.English, typeof(ItemSerializerExtended), typeof(AppearanceSerializerExtended))]
    [TestCase((byte)106, (byte)3, ClientLanguage.Vietnamese, typeof(ItemSerializerExtended), typeof(AppearanceSerializerExtended))]
    [TestCase((byte)0, (byte)97, ClientLanguage.English, typeof(ItemSerializer095), typeof(AppearanceSerializer095))]
    [TestCase((byte)0, (byte)95, ClientLanguage.English, typeof(ItemSerializer095), typeof(AppearanceSerializer095))]
    [TestCase((byte)0, (byte)75, ClientLanguage.English, typeof(ItemSerializer075), typeof(AppearanceSerializer075))]
    public void Selection(byte season, byte episode, ClientLanguage language, Type items, Type appearance)
    {
        using var services = new ServiceContainer();
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, services, null);
        manager.DiscoverAndRegisterPlugInsOf<HNMO.Core.PlugIns.IViewPlugIn>();
        using var container = new ViewPlugInContainer(manager, new ClientVersion(season, episode, language), NullLoggerFactory.Instance);
        Assert.That((container.GetPlugIn<IItemSerializer>()?.GetType(), container.GetPlugIn<IAppearanceSerializer>()?.GetType()), Is.EqualTo((items, appearance)));
    }

    private string Write(IAppearanceSerializer serializer, bool useCache = false)
    {
        var bytes = Enumerable.Repeat((byte)0xAA, serializer.NeededSpace).ToArray();
        serializer.WriteAppearanceData(bytes, this._look, useCache);
        return string.Join(' ', bytes.Select(x => x.ToString("X2")));
    }

    private sealed class Look : IAppearanceData
    {
        private readonly List<ItemAppearance> _items = [];
        private EventHandler? _changed;

        public event EventHandler? AppearanceChanged
        {
            add => this._changed += value;
            remove => this._changed -= value;
        }

        public int ListenerCount => this._changed?.GetInvocationList().Length ?? 0;

        public Action? WhenRead { get; set; }

        public DataModel.Configuration.CharacterClass? CharacterClass { get; private set; }

        public CharacterStatus CharacterStatus { get; set; }

        public CharacterPose Pose { get; set; }

        public bool FullAncientSetEquipped { get; set; }

        public IEnumerable<ItemAppearance> EquippedItems
        {
            get
            {
                this.WhenRead?.Invoke();
                return this._items;
            }
        }

        public void Change() => this._changed?.Invoke(this, EventArgs.Empty);

        public Look Class(int number)
        {
            this.CharacterClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = (byte)number };
            return this;
        }

        public Look Wear(int slot, int group, int number, int level = 0, params ItemOptionType[] options)
        {
            var definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = (byte)group, Number = (short)number };
            var item = new Model.ItemAppearance { Id = Guid.NewGuid(), ItemSlot = (byte)slot, Definition = definition, Level = (byte)level };
            foreach (var option in options)
            {
                item.VisibleOptions.Add(new Model.ItemOptionType { Id = option.Id });
            }

            this._items.Add(item);
            return this;
        }
    }
}
