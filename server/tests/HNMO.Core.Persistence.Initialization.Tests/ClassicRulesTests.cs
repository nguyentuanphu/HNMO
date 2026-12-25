// <copyright file="ClassicRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;

/// <summary>Tests for <see cref="ClassicRules"/>.</summary>
[TestFixture]
public class ClassicRulesTests
{
    private GameConfiguration _configuration = null!;

    /// <summary>Makes an empty configuration.</summary>
    [SetUp]
    public void SetUp() => this._configuration = new BasicModel.GameConfiguration();

    /// <summary>Classic has 20 maps. The others stay, but aren't active, and nobody can warp there.</summary>
    [Test]
    public void Maps()
    {
        for (short number = -1; number < 100; number++)
        {
            for (var discriminator = 0; discriminator < 8; discriminator++)
            {
                var map = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = number, Discriminator = discriminator };
                this._configuration.Maps.Add(map);
                this._configuration.WarpList.Add(new BasicModel.WarpInfo { Id = Guid.NewGuid(), Gate = new BasicModel.ExitGate { Id = Guid.NewGuid(), Map = map } });
            }
        }

        this._configuration.WarpList.Add(new BasicModel.WarpInfo { Id = Guid.NewGuid() });

        ClassicRules.Restrict(this._configuration);

        (short, int)[] expected = [.. Enumerable.Range(0, 9).Select(x => ((short)x, 0)), (9, 1), (9, 2), (9, 3), (9, 4), .. Enumerable.Range(10, 7).Select(x => ((short)x, 0))];
        Assert.Multiple(() =>
        {
            Assert.That(expected, Has.Length.EqualTo(20));
            Assert.That(this._configuration.Maps, Has.Count.EqualTo(808));
            Assert.That(this._configuration.Maps.Where(x => x.IsActive).Select(x => (x.Number, x.Discriminator)), Is.EqualTo(expected));
            Assert.That(this._configuration.WarpList, Has.Count.EqualTo(21));
            Assert.That(this._configuration.WarpList.Select(x => x.Gate?.Map?.IsActive), Has.None.False);
        });
    }

    /// <summary>Classic has seven classes.</summary>
    [Test]
    public void Classes()
    {
        for (byte number = 0; number < 30; number++)
        {
            this._configuration.CharacterClasses.Add(new BasicModel.CharacterClass { Id = Guid.NewGuid(), Number = number });
        }

        ClassicRules.Restrict(this._configuration);
        Assert.That(this._configuration.CharacterClasses.Where(x => x.IsActive).Select(x => x.Number), Is.EqualTo(new[] { 0, 2, 4, 6, 8, 10, 12 }));
    }

    /// <summary>Checks which mini games stay.</summary>
    [Test]
    public void MiniGames()
    {
        foreach (var type in Enum.GetValues<MiniGameType>())
        {
            for (byte level = 0; level < 10; level++)
            {
                this._configuration.MiniGameDefinitions.Add(new BasicModel.MiniGameDefinition { Id = Guid.NewGuid(), Type = type, GameLevel = level });
            }
        }

        ClassicRules.Restrict(this._configuration);
        var active = this._configuration.MiniGameDefinitions.Where(x => x.IsActive).ToLookup(x => x.Type, x => (int)x.GameLevel);
        Assert.That(active, Has.Count.EqualTo(2));
        Assert.That(active[MiniGameType.BloodCastle], Is.EqualTo(Enumerable.Range(1, 6)));
        Assert.That(active[MiniGameType.DevilSquare], Is.EqualTo(Enumerable.Range(1, 4)));
    }

    /// <summary>What came later or is unknown isn't active.</summary>
    /// <param name="version">The version in which it came.</param>
    /// <param name="expected">Whether it's active.</param>
    [TestCase(GameVersion.Unknown, false)]
    [TestCase(GameVersion.Version029, true)]
    [TestCase(GameVersion.Version097d, true)]
    [TestCase(GameVersion.Version097p, false)]
    [TestCase(GameVersion.Season6Episode3, false)]
    public void Versions(GameVersion version, bool expected)
    {
        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), IntroducedIn = version };
        var item = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), IntroducedIn = version };
        this._configuration.Monsters.Add(monster);
        this._configuration.Items.Add(item);
        ClassicRules.Restrict(this._configuration);
        Assert.That(monster.IsActive, Is.EqualTo(expected));
        Assert.That(item.IsActive, Is.EqualTo(expected));
    }

    /// <summary>NPCs with windows of later versions aren't active.</summary>
    [Test]
    public void Windows()
    {
        foreach (var window in Enum.GetValues<NpcWindow>())
        {
            this._configuration.Monsters.Add(new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = window, IntroducedIn = GameVersion.Version029 });
        }

        ClassicRules.Restrict(this._configuration);
        Assert.That(
            this._configuration.Monsters.Where(x => x.IsActive).Select(x => x.NpcWindow),
            Is.EqualTo(new[]
            {
                NpcWindow.Undefined, NpcWindow.Merchant, NpcWindow.Merchant1, NpcWindow.Storage, NpcWindow.VaultStorage, NpcWindow.ChaosMachine, NpcWindow.DevilSquare,
                NpcWindow.BloodCastle, NpcWindow.StatReInitializer, NpcWindow.GuildMaster, NpcWindow.NpcDialog, NpcWindow.LegacyQuest,
            }));
    }

    /// <summary>Only the chaos goblin loses mixes, and only those which Classic doesn't have.</summary>
    [Test]
    public void ChaosMixes()
    {
        var goblin = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine };
        var other = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.PetTrainer };
        this._configuration.Monsters.Add(goblin);
        this._configuration.Monsters.Add(other);
        for (byte number = 0; number < 50; number++)
        {
            goblin.ItemCraftings.Add(new BasicModel.ItemCrafting { Id = Guid.NewGuid(), Number = number });
            other.ItemCraftings.Add(new BasicModel.ItemCrafting { Id = Guid.NewGuid(), Number = number });
        }

        ClassicRules.RestrictChaosMixes(this._configuration);
        Assert.That(goblin.ItemCraftings.Select(x => x.Number), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 11 }));
        Assert.That(other.ItemCraftings, Has.Count.EqualTo(50));
    }

    /// <summary>The shop keeps the packages whose items are all active, but doesn't sell them.</summary>
    [Test]
    public void CashShop()
    {
        var old = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), IntroducedIn = GameVersion.Version075 };
        var later = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), IntroducedIn = GameVersion.Season1 };
        this._configuration.Items.Add(old);
        this._configuration.Items.Add(later);
        var shop = new BasicModel.CashShopConfiguration { Id = Guid.NewGuid() };
        this._configuration.CashShopConfiguration = shop;
        AddPackage(1, old);
        AddPackage(2, later);
        AddPackage(3, old, later);
        AddPackage(4);
        AddPackage(5, old, old);

        ClassicRules.Restrict(this._configuration);
        Assert.That(shop.Packages.Select(x => x.PackageSequence), Is.EqualTo(new[] { 1, 5 }));
        Assert.That(shop.Packages.Select(x => x.IsForSale), Has.None.True);

        void AddPackage(int number, params ItemDefinition[] items)
        {
            var package = new BasicModel.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = number, IsForSale = true };
            foreach (var item in items)
            {
                package.Products.Add(new BasicModel.CashShopProduct { Id = Guid.NewGuid(), ItemDefinition = item });
            }

            shop.Packages.Add(package);
        }
    }
}
