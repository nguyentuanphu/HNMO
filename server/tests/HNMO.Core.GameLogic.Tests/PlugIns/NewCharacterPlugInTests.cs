// <copyright file="NewCharacterPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what a new character has from the start.</summary>
[TestFixture]
internal sealed class NewCharacterPlugInTests
{
    private const string Rings = "12:13.20+1*51 13:13.20+2*52";

    private PlayerWorld _world = null!;
    private Player _player = null!;

    /// <summary>Makes a world with all plug-ins for new characters.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        foreach (var type in Types)
        {
            this._world.PlugInManager.RegisterPlugInAtPlugInPoint((ICharacterCreatedPlugIn)Activator.CreateInstance(type)!);
        }

        foreach (var (group, number, durability) in new[] { (0, 0, 1), (0, 1, 20), (1, 0, 18), (4, 0, 21), (4, 1, 1), (4, 15, 30), (6, 0, 22), (13, 20, 50), (20, 13, 1) })
        {
            this._world.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = (byte)group, Number = (short)number, Durability = (byte)durability, Width = 1, Height = 1, ItemSlot = new Model.ItemSlotType { Id = Guid.NewGuid() } });
        }

        foreach (var number in new[] { 1, 17, 44, 45, 46, 57, 60, 73, 74, 269 })
        {
            this._world.Configuration.Skills.Add(new Model.Skill { Id = Guid.NewGuid(), Number = (short)number });
        }

        (this._player, _) = await this._world.LogInAsync().ConfigureAwait(false);
    }

    /// <summary>Lets the player leave.</summary>
    [TearDown]
    public ValueTask TearDownAsync() => this._player.DisposeAsync();

    /// <summary>Each first class has its skills and items. Others only get the rings.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <param name="skills">The numbers of the skills.</param>
    /// <param name="items">The items, as slot, group, number, level and durability.</param>
    /// <returns>The task.</returns>
    [TestCase(0, "17", "")]
    [TestCase(4, "44", "0:1.0+0*18 ")]
    [TestCase(8, "46", "0:4.15+0*255 1:4.0+0*21 ")]
    [TestCase(12, "57 73", "0:0.1+0*20 1:6.0+0*22 ")]
    [TestCase(16, "60 74", "0:0.1+0*20 1:6.0+0*22 ")]
    [TestCase(20, "45", "")]
    [TestCase(24, "269", "")]
    [TestCase(2, "", "")]
    [TestCase(17, "", "")]
    public async Task FirstSkillsAndItemsAsync(byte classNumber, string skills, string items)
    {
        var character = await this.CreateAsync(classNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(string.Join(' ', character.LearnedSkills.Select(x => x.Skill!.Number).Order()), Is.EqualTo(skills));
            Assert.That(character.LearnedSkills.Select(x => x.Level), Is.All.Zero);
            Assert.That(string.Join(' ', character.Inventory!.Items.OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}:{x.Definition!.Group}.{x.Definition.Number}+{x.Level}*{x.Durability}")), Is.EqualTo(items + Rings));
        });
    }

    /// <summary>What isn't in the configuration is left out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingKindsAreLeftOutAsync()
    {
        this._world.Configuration.Items.Clear();
        this._world.Configuration.Skills.Clear();
        var character = await this.CreateAsync(16).ConfigureAwait(false);
        Assert.That((character.LearnedSkills.Count, character.Inventory!.Items.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>Without an inventory or a class there is no error.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IncompleteCharacterAsync()
    {
        var character = new Model.Character { Id = Guid.NewGuid() };
        await this._world.PlugInManager.GetPlugInPoint<ICharacterCreatedPlugIn>()!.CharacterCreatedAsync(this._player, character).ConfigureAwait(false);
        Assert.That((character.LearnedSkills.Count, character.Inventory), Is.EqualTo((0, (ItemStorage?)null)));
    }

    /// <summary>There are 18 of these plug-ins, with their fixed identifiers.</summary>
    [Test]
    public void Identifiers()
    {
        var expected = new Dictionary<string, string>
        {
            ["AddArrowsForFairyElf"] = "71B6EB8D-E676-4B22-9E7E-15C7C3969852",
            ["AddChargeForRageFighter"] = "53F23DDD-3676-4D24-8DFF-2EF657255832",
            ["AddCrescentMoonSlashForDarkKnight"] = "2BB94D35-0DEF-4458-84AC-ECAAE6E896BE",
            ["AddEnergyBallForDarkWizard"] = "6A721FED-51CD-41AD-BA7C-EC1642FFF00A",
            ["AddFireBlastForDarkLord"] = "49D2D6F2-4E70-4F4B-B7CE-0645EC2F094A",
            ["AddForceForDarkLord"] = "D197321F-1BAC-4A82-8548-13674AF6D82C",
            ["AddLanceForSummoner"] = "AC326833-D60E-4705-A7DF-740FA37ACBA8",
            ["AddManaRaysForMagicGladiator"] = "D83347DB-4D33-47E9-B898-5EDB2777B8A1",
            ["AddRingOfWarriorLevel40ForNewCharacters"] = "19B0BB9D-32C9-4DBC-BD95-41801D078962",
            ["AddRingOfWarriorLevel80ForNewCharacters"] = "BF9A7B67-9404-4E86-B1A4-77B96C19F55C",
            ["AddShortBowForFairyElf"] = "9EF17296-0436-4059-BC4E-0A71967F36EC",
            ["AddShortSwordForDarkLord"] = "BAC120D0-D981-4EBB-8F5A-0EC19434AF16",
            ["AddShortSwordForMagicGladiator"] = "3D2790E3-B757-46FD-8618-2441B7E9E2B3",
            ["AddSmallAxeForDarkKnight"] = "2377C222-4418-4F17-8388-1F8825E6243C",
            ["AddSmallShieldForDarkLord"] = "CD60BD4A-2BD5-4E36-95D0-EDB6B94CDDD8",
            ["AddSmallShieldForMagicGladiator"] = "74FC7D85-7AA0-4437-88BA-CE008FD31745",
            ["AddSpiralSlashForMagicGladiator"] = "83B0D163-7E97-40FC-851A-D5500B4BB33E",
            ["AddStarfallForFairyElf"] = "5AC4F8C8-8B4C-4DD6-B1CF-D4F6491DC17A",
        };
        Assert.That(Types.ToDictionary(x => x.Name, x => x.GUID.ToString().ToUpperInvariant()), Is.EquivalentTo(expected));
    }

    private static List<Type> Types => [.. PlugInManager.DiscoverPlugInTypes(typeof(ICharacterCreatedPlugIn).Assembly).Where(x => x.IsAssignableTo(typeof(ICharacterCreatedPlugIn)))];

    private async Task<Model.Character> CreateAsync(byte classNumber)
    {
        var character = new Model.Character { Id = Guid.NewGuid(), CharacterClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = classNumber }, Inventory = new Model.ItemStorage { Id = Guid.NewGuid() } };
        await this._world.PlugInManager.GetPlugInPoint<ICharacterCreatedPlugIn>()!.CharacterCreatedAsync(this._player, character).ConfigureAwait(false);
        return character;
    }
}
