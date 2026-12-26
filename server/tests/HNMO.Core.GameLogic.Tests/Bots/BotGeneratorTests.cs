// <copyright file="BotGeneratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests which bots are made.</summary>
[TestFixture]
internal sealed class BotGeneratorTests
{
    private static readonly BotStartupProfile Fresh = new(1, 1, 0, 0, false);

    private PlayerWorld _world = null!;
    private BotGenerator _generator = null!;
    private Model.CharacterClass _knight = null!;
    private Model.CharacterClass _wizard = null!;
    private Model.CharacterClass _elf = null!;

    /// <summary>Makes a world with three classes. The knight has two later classes.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._generator = new(this._world, new SystemRandomSource(new Random(5)));
        this._world.FirstMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.FirstMap.Definition, X1 = 20, X2 = 25, Y1 = 30, Y2 = 32, IsSpawnGate = true });
        this._world.FirstMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.FirstMap.Definition, X1 = 90, X2 = 95, Y1 = 90, Y2 = 92 });
        this._wizard = this.AddClass(0);
        this._knight = this.AddClass(4);
        this._elf = this.AddClass(8);
        var second = this.AddClass(6, false);
        this._knight.NextGenerationClass = second;
        second.NextGenerationClass = this.AddClass(7, false);
        second.NextGenerationClass.IsMasterClass = true;
    }

    /// <summary>Nothing fails without being expected.</summary>
    [TearDown]
    public void TearDown() => Assert.That(this._world.Logger.Errors, Is.Empty);

    /// <summary>New accounts and characters of level 1.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshAsync()
    {
        Assert.That(await this._generator.EnsureBotsAsync(12, 5, Fresh).ConfigureAwait(false), Is.EqualTo(60));
        var characters = new List<Character>();
        for (var i = 1; i <= 12; i++)
        {
            var account = await this.GetAsync(i).ConfigureAwait(false);
            Assert.That((account!.LoginName, account.IsBot, account.IsTemplate, account.RegistrationDate), Is.EqualTo(($"bot{i:0000}", true, false, this._world.Clock.UtcNow)));
            Assert.That(account.PasswordHash, Does.Match("^\\$2[aby]\\$04\\$"));
            Assert.That(account.Characters.Select(x => (int)x.CharacterSlot).Order(), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
            characters.AddRange(account.Characters);
        }

        Assert.That(await this.GetAsync(13).ConfigureAwait(false), Is.Null);
        Assert.That(characters.Select(x => x.Name.ToUpperInvariant()).Distinct().Count(), Is.EqualTo(60));
        Assert.That(characters.Select(x => x.CharacterClass!.Number).Distinct().Order(), Is.EqualTo(new[] { 0, 4, 8 }));
        Assert.That(characters.Count(x => BotBuild.Get(x.Name, x.CharacterClass!.Number).IsSupportElf), Is.GreaterThanOrEqualTo(16));
        Assert.That(characters.Count(x => x.CharacterClass!.Number == 8), Is.EqualTo(20));
        foreach (var character in characters)
        {
            Assert.That(character.Name, Does.Match("^[A-Za-z]{4,10}$"));
            Assert.That((character.CurrentMap, character.PositionX is >= 20 and <= 25, character.PositionY is >= 30 and <= 32), Is.EqualTo((this._world.FirstMap.Definition, true, true)));
            Assert.That((Get(character, Stats.Level), character.Experience, character.LevelUpPoints, character.CreateDate), Is.EqualTo((1f, 0L, 0, this._world.Clock.UtcNow)));
            Assert.That((Get(character, Stats.BaseStrength), character.Inventory!.Items.Count), Is.EqualTo((20f, 0)));
        }

        Assert.That(await this._generator.EnsureBotsAsync(12, 5, Fresh).ConfigureAwait(false), Is.Zero, "All are there.");
    }

    /// <summary>Elves take places of other classes, but only as many as the parties need.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ElvesAsync()
    {
        for (byte i = 12; i < 40; i += 4)
        {
            this.AddClass(i);
        }

        Assert.That(await this._generator.EnsureBotsAsync(8, 5, Fresh).ConfigureAwait(false), Is.EqualTo(40));
        var characters = await this.GetAllAsync(8).ConfigureAwait(false);
        var elves = characters.Where(x => x.CharacterClass!.Number == 8).ToList();
        Assert.That((elves.Count, elves.Count(x => BotBuild.Get(x.Name, 8).IsSupportElf)), Is.EqualTo((11, 11)));
        Assert.That(characters.GroupBy(x => x.CharacterClass!.Number).Where(x => x.Key != 8).Select(x => x.Count()), Is.All.InRange(3, 4));

        // The helping elves of the existing accounts count for the new ones.
        Assert.That(await this._generator.EnsureBotsAsync(10, 5, Fresh).ConfigureAwait(false), Is.EqualTo(10));
        characters = await this.GetAllAsync(10).ConfigureAwait(false);
        Assert.That(characters.Count(x => BotBuild.Get(x.Name, x.CharacterClass!.Number).IsSupportElf), Is.InRange(14, 15));
        Assert.That(characters.Count(x => x.CharacterClass!.Number == 8), Is.InRange(14, 15));
    }

    /// <summary>When there are enough helping elves, the names of further ones are free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnoughElvesAsync()
    {
        this.KeepOnly(this._elf);
        Assert.That(await this._generator.EnsureBotsAsync(20, 5, Fresh).ConfigureAwait(false), Is.EqualTo(100));
        var firsts = new List<Character>();
        for (var i = 11; i <= 20; i++)
        {
            firsts.Add((await this.GetAsync(i).ConfigureAwait(false))!.Characters.Single(x => x.CharacterSlot == 0));
        }

        Assert.That(firsts.Any(x => !BotBuild.Get(x.Name, 8).IsSupportElf), Is.True, "The first ones of the later accounts.");
        firsts.Clear();
        for (var i = 21; i <= 30; i++)
        {
            Assert.That(await this._generator.EnsureBotsAsync(i, 1, Fresh).ConfigureAwait(false), Is.EqualTo(1));
            firsts.Add((await this.GetAsync(i).ConfigureAwait(false))!.Characters.Single());
        }

        Assert.That(firsts.Any(x => !BotBuild.Get(x.Name, 8).IsSupportElf), Is.True, "Those which come one by one.");
    }

    /// <summary>Also single bots have different classes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SingleBotsAsync()
    {
        this._world.Configuration.CharacterClasses.Remove(this._elf);
        for (var i = 1; i <= 12; i++)
        {
            Assert.That(await this._generator.EnsureBotsAsync(i, 1, Fresh).ConfigureAwait(false), Is.EqualTo(1));
        }

        Assert.That((await this.GetAllAsync(12).ConfigureAwait(false)).Select(x => (int)x.CharacterClass!.Number).Distinct().Order(), Is.EqualTo(new[] { 0, 4 }));
    }

    /// <summary>Only what is missing comes. The account of a player isn't touched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingAsync()
    {
        await this.StoreAsync("bot0001", true, ("Alden", 1)).ConfigureAwait(false);
        await this.StoreAsync("BOT0002", false, ("Human", 0)).ConfigureAwait(false);
        Assert.That(await this._generator.EnsureBotsAsync(3, 2, Fresh).ConfigureAwait(false), Is.EqualTo(3));
        this._world.Logger.Errors.Clear();
        var first = (await this.GetAsync(1).ConfigureAwait(false))!;
        Assert.That(first.Characters.OrderBy(x => x.CharacterSlot).Select(x => (x.CharacterSlot, x.Name == "Alden")), Is.EqualTo(new[] { ((byte)0, false), ((byte)1, true) }));
        Assert.That((await this.GetAsync(2).ConfigureAwait(false))!.Characters.Select(x => x.Name), Is.EqualTo(new[] { "Human" }));
        Assert.That((await this.GetAsync(3).ConfigureAwait(false))!.Characters, Has.Count.EqualTo(2));
    }

    /// <summary>What a class needs so that a bot can have it.</summary>
    /// <param name="reason">What is wrong with the class of the wizard.</param>
    /// <param name="isPossible">Whether bots have it nevertheless.</param>
    /// <returns>The task.</returns>
    [TestCase("creation", false)]
    [TestCase("active", false)]
    [TestCase("home", false)]
    [TestCase("map", false)]
    [TestCase("rules", false)]
    [TestCase("mapRules", false)]
    [TestCase("level", true)]
    public async Task ClassAsync(string reason, bool isPossible)
    {
        var rules = new Rules();
        this._world.CharacterRules = rules;
        switch (reason)
        {
            case "creation":
                this._wizard.CanGetCreated = false;
                break;
            case "active":
                this._wizard.IsActive = false;
                break;
            case "home":
                this._wizard.HomeMap = null;
                break;
            case "map":
                this._wizard.HomeMap = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 77, IsActive = false };
                break;
            case "rules":
                rules.ForbiddenClass = 0;
                break;
            case "mapRules":
                this._wizard.HomeMap = this._world.SecondMap.Definition;
                rules.ForbiddenMap = this._world.SecondMap.Definition.Number;
                break;
            default:
                this._wizard.LevelRequirementByCreation = 250;
                break;
        }

        Assert.That(await this._generator.EnsureBotsAsync(2, 5, Fresh).ConfigureAwait(false), Is.EqualTo(10));
        Assert.That((await this.GetAllAsync(2).ConfigureAwait(false)).Any(x => x.CharacterClass == this._wizard), Is.EqualTo(isPossible));
    }

    /// <summary>Without classes, places or names, nothing is made.</summary>
    /// <param name="reason">What is missing.</param>
    /// <returns>The task.</returns>
    [TestCase("class")]
    [TestCase("gate")]
    [TestCase("name")]
    public async Task NothingAsync(string reason)
    {
        switch (reason)
        {
            case "class":
                this._world.Configuration.CharacterClasses.Clear();
                break;
            case "gate":
                this._world.FirstMap.Definition.ExitGates.First().IsSpawnGate = false;
                break;
            default:
                this._world.CharacterRules = new Rules { ForbidsNames = true };
                break;
        }

        Assert.That(await this._generator.EnsureBotsAsync(1, 2, Fresh).ConfigureAwait(false), Is.Zero);
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(reason == "class" ? 0 : 2));
        this._world.Logger.Errors.Clear();
        Assert.That(await this.GetAsync(1).ConfigureAwait(false), Is.Null);
    }

    /// <summary>After 200 names which aren't allowed, it gives up.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NameTriesAsync()
    {
        var rules = new Rules { ForbidsNames = true };
        this._world.CharacterRules = rules;

        // For an elf, only some of the names are possible.
        this._world.Configuration.CharacterClasses.Remove(this._elf);
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, Fresh).ConfigureAwait(false), Is.Zero);
        this._world.Logger.Errors.Clear();
        Assert.That((rules.Names.Count, rules.Names.Distinct().Count()), Is.EqualTo((200, 200)));
    }

    /// <summary>From level 200 on, a character has the second class, but never the master class.</summary>
    /// <param name="level">The level.</param>
    /// <param name="problem">What stands against it.</param>
    /// <param name="expected">The number of the class.</param>
    /// <returns>The task.</returns>
    [TestCase(199, null, 4)]
    [TestCase(200, null, 6)]
    [TestCase(250, null, 6)]
    [TestCase(250, "active", 4)]
    [TestCase(250, "master", 4)]
    [TestCase(250, "rules", 4)]
    public async Task EvolutionAsync(int level, string? problem, int expected)
    {
        this.KeepOnly(this._knight);
        var next = this._knight.NextGenerationClass!;
        (next.IsActive, next.IsMasterClass) = (problem != "active", problem == "master");
        this._world.CharacterRules = new Rules { ForbiddenClass = problem == "rules" ? 6 : -1 };
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(level, level, 0, 0, false)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        Assert.That((character.CharacterClass!.Number, Get(character, Stats.Level)), Is.EqualTo(((byte)expected, (float)level)));
        Assert.That(character.Experience, Is.EqualTo(this._world.Leveling.GetExperienceOfLevel(level, false)));
    }

    /// <summary>All points of the levels are spent like the build says.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PointsAsync()
    {
        this.KeepOnly(this._wizard);
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(101, 101, 3, 0, false)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        Assert.That(
            (Get(character, Stats.BaseEnergy), Get(character, Stats.BaseVitality), Get(character, Stats.BaseAgility), Get(character, Stats.BaseStrength), character.LevelUpPoints),
            Is.EqualTo((20 + 330f, 20 + 110f, 20 + 40f, 20 + 20f, 0)));
        Assert.That(Get(character, Stats.Resets), Is.Zero, "The server has no resets.");
    }

    /// <summary>On a server with resets, new bots have some, with their points.</summary>
    /// <param name="replaces">Whether only the points of the last reset count.</param>
    /// <param name="resetsStats">Whether a reset takes the stats back.</param>
    /// <param name="points">The points of three resets.</param>
    /// <returns>The task.</returns>
    [TestCase(true, true, 3000)]
    [TestCase(false, true, 6000)]
    [TestCase(true, false, 6000)]
    public async Task ResetsAsync(bool replaces, bool resetsStats, int points)
    {
        this.KeepOnly(this._wizard);
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ResetFeaturePlugIn>();
        new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<ResetFeaturePlugIn>()!.Configuration = new() { PointsPerReset = 1000, ReplacePointsPerReset = replaces, ResetStats = resetsStats };
        Assert.That(await this._generator.EnsureBotsAsync(4, 5, new(11, 11, 3, 0, false)).ConfigureAwait(false), Is.EqualTo(20));
        var characters = await this.GetAllAsync(4).ConfigureAwait(false);
        Assert.That(characters.Select(x => Get(x, Stats.Resets)).Distinct().Order(), Is.EqualTo(new[] { 0f, 1f, 2f, 3f }));
        foreach (var character in characters)
        {
            var vitality = Get(character, Stats.BaseVitality);
            var sum = Get(character, Stats.BaseEnergy) + vitality + Get(character, Stats.BaseAgility) + Get(character, Stats.BaseStrength) - 80;
            Assert.That(sum + character.LevelUpPoints, Is.EqualTo(50 + Get(character, Stats.Resets) switch { 0 => 0, 1 => 1000, 2 => replaces && resetsStats ? 2000 : 3000, _ => points }));
            Assert.That(vitality, Is.LessThanOrEqualTo(BotBuild.GetVitalityTarget(character.Name)));
        }

        Assert.That(characters.Any(x => Get(x, Stats.BaseVitality) == BotBuild.GetVitalityTarget(x.Name)), Is.True);
    }

    /// <summary>What no stat can take stays free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreePointsAsync()
    {
        this.KeepOnly(this._wizard);
        foreach (var stat in this._wizard.StatAttributes.Where(x => x.IncreasableByPlayer))
        {
            stat.Attribute!.MaximumValue = stat.Attribute == Stats.BaseStrength ? 20 : 50;
        }

        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(101, 101, 0, 0, false)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        Assert.That((Get(character, Stats.BaseEnergy), character.LevelUpPoints), Is.EqualTo((50f, 500 - 90)));
        Assert.That(Get(character, Stats.BaseStrength), Is.EqualTo(20));
    }

    /// <summary>What a class doesn't have gets no points.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingStatAsync()
    {
        this.KeepOnly(this._wizard);
        this._wizard.StatAttributes.Remove(this._wizard.StatAttributes.Single(x => x.Attribute == Stats.BaseStrength));
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(101, 101, 0, 0, false)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        Assert.That(Get(character, Stats.BaseEnergy) + Get(character, Stats.BaseVitality) + Get(character, Stats.BaseAgility) - 60 + character.LevelUpPoints, Is.EqualTo(500));
        Assert.That(Get(character, Stats.BaseStrength), Is.Zero);
    }

    /// <summary>Large level-up points keep long precision and clamp to the signed integer maximum.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HugePointsClampWithoutOverflowAsync()
    {
        this.KeepOnly(this._wizard);
        foreach (var stat in this._wizard.StatAttributes.Where(x => x.IncreasableByPlayer).ToList())
        {
            this._wizard.StatAttributes.Remove(stat);
        }

        this._wizard.BaseAttributeValues.Clear();
        this._wizard.BaseAttributeValues.Add(new Model.ConstValueAttribute(100_000_000, ModelBuilder.Stored(Stats.PointsPerLevelUp)) { Id = Guid.NewGuid() });
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(30, 30, 0, 0, false)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        Assert.That(character.LevelUpPoints, Is.EqualTo(int.MaxValue));
    }

    /// <summary>A veteran wears a weapon and armor, and has the stats for these.</summary>
    /// <param name="hasArmor">Whether it gets armor.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task GearAsync(bool hasArmor)
    {
        this.KeepOnly(this._knight);
        var sword = this.AddItem(0, 1, 20, EquipmentSlots.LeftHandSlot);
        sword.Requirements.Add(ModelBuilder.Requirement(Stats.TotalStrength, 60));
        var armor = this.AddItem(8, 5, 10, EquipmentSlots.ArmorSlot);
        armor.Requirements.Add(ModelBuilder.Requirement(Stats.TotalEnergy, 100));
        armor.MaximumItemLevel = 4;
        Assert.That(await this._generator.EnsureBotsAsync(1, 1, new(101, 101, 0, 6, hasArmor)).ConfigureAwait(false), Is.EqualTo(1));
        var character = (await this.GetAsync(1).ConfigureAwait(false))!.Characters.Single();
        var items = character.Inventory!.Items.OrderBy(x => x.ItemSlot).Select(x => (x.Definition!.Group, x.ItemSlot, x.Level));
        Assert.That(items, Is.EqualTo(hasArmor ? [((byte)0, (byte)0, (byte)6), (8, 3, 4)] : new[] { ((byte)0, (byte)0, (byte)6) }));
        Assert.That(character.Inventory.Items.All(x => x.Durability > 0), Is.True);
        Assert.That(Get(character, Stats.BaseEnergy) >= 100, Is.EqualTo(hasArmor));
    }

    /// <summary>The weapon fits the way of the bot; bows and crossbows come with what they shoot.</summary>
    /// <param name="line">The class.</param>
    /// <param name="variant">The way.</param>
    /// <param name="expected">The groups, numbers and slots of the items.</param>
    [TestCase(0, 0, "5.1@0")]
    [TestCase(4, 0, "0.1@0")]
    [TestCase(8, 0, "4.8@0 4.7@1")]
    [TestCase(8, 1, "4.8@0 4.7@1")]
    [TestCase(12, 0, "0.1@0")]
    [TestCase(12, 1, "5.1@0")]
    [TestCase(20, 0, "5.1@0")]
    [TestCase(48, 0, "5.1@0")]
    public void Weapon(int line, int variant, string expected)
    {
        this.AddWeapons();
        Assert.That(this.Select(line, variant, 30), Is.EqualTo(expected));
    }

    /// <summary>A bow is in the other hand, and another weapon is better than none.</summary>
    [Test]
    public void OtherWeapons()
    {
        this.AddWeapons();
        var bow = this._world.Configuration.Items.Single(x => x is { Group: 4, Number: 2 });
        this._world.Configuration.Items.Single(x => x is { Group: 4, Number: 8 }).DropsFromMonsters = false;
        Assert.That(this.Select(8, 0, 30), Is.EqualTo("4.2@1 4.15@0"));
        bow.IsActive = false;
        Assert.That(this.Select(8, 0, 30), Is.EqualTo("5.1@0"));
        Assert.That(this.Select(8, 0, 4), Is.EqualTo("5.1@0"));
        Assert.That(this.Select(8, 0, 3), Is.Empty);
        bow.IsActive = true;
        this._world.Configuration.Items.Remove(this._world.Configuration.Items.Single(x => x is { Group: 4, Number: 15 }));
        Assert.That(this.Select(8, 0, 30), Is.EqualTo("4.2@1"));
    }

    /// <summary>A sword fits a knight better than a staff of a lower level.</summary>
    [Test]
    public void Sword()
    {
        this.AddItem(0, 1, 9, EquipmentSlots.LeftHandSlot);
        this.AddItem(5, 2, 5, EquipmentSlots.LeftHandSlot);
        Assert.That(this.Select(4, 0, 30), Is.EqualTo("0.1@0"));
    }

    /// <summary>What a bot can't wear, or can't afford with half of its points, is left out.</summary>
    /// <param name="problem">What is wrong with the first sword.</param>
    /// <param name="isTaken">Whether it's taken nevertheless.</param>
    [TestCase("nothing", true)]
    [TestCase("class", false)]
    [TestCase("dropLevel", false)]
    [TestCase("quest", false)]
    [TestCase("level", false)]
    [TestCase("ownLevel", true)]
    [TestCase("half", true)]
    [TestCase("moreThanHalf", false)]
    [TestCase("sum", false)]
    [TestCase("base", true)]
    [TestCase("unknown", false)]
    [TestCase("unknownZero", true)]
    [TestCase("slot", false)]
    public void Affordable(string problem, bool isTaken)
    {
        this.AddItem(0, 3, 30, EquipmentSlots.LeftHandSlot);
        var sword = this.AddItem(0, 2, problem == "dropLevel" ? 31 : 30, problem == "slot" ? [EquipmentSlots.PetSlot] : [EquipmentSlots.LeftHandSlot, EquipmentSlots.RightHandSlot]);
        sword.IsQuestItem = problem == "quest";
        if (problem == "class")
        {
            sword.QualifiedCharacters.Clear();
        }

        (AttributeDefinition Attribute, int Value)[] requirements = problem switch
        {
            "level" => [(Stats.Level, 31)],
            "ownLevel" => [(Stats.Level, 30)],
            "half" => [(Stats.TotalStrength, 112)],
            "moreThanHalf" => [(Stats.TotalStrength, 113)],
            "sum" => [(Stats.TotalStrength, 71), (Stats.TotalAgility, 70)],
            "base" => [(Stats.TotalStrength, 1), (Stats.TotalAgility, 1), (Stats.TotalVitality, 1)],
            "unknown" => [(Stats.TotalLeadership, 1)],
            "unknownZero" => [(Stats.TotalLeadership, 0)],
            _ => [],
        };
        // With this drop level, the character needs 20 and nine tenths of the value.
        foreach (var (attribute, value) in requirements)
        {
            sword.Requirements.Add(ModelBuilder.Requirement(attribute, value));
        }

        var gear = this.CreateGear(30);
        Assert.That(gear.Select(new(4, 0), 0, true).Select(x => (int)x.Definition!.Number), Is.EqualTo(new[] { isTaken ? 2 : 3 }));
        Assert.That(gear.Minimums, Is.EquivalentTo(problem == "half" ? new Dictionary<AttributeDefinition, int> { [Stats.BaseStrength] = 100 } : []));
    }

    /// <summary>The parts of one set come, and share the points with the weapon.</summary>
    [Test]
    public void Armor()
    {
        this.AddItem(0, 1, 10, EquipmentSlots.LeftHandSlot).Requirements.Add(ModelBuilder.Requirement(Stats.TotalStrength, 80));
        foreach (var slot in new[] { EquipmentSlots.HelmSlot, EquipmentSlots.ArmorSlot, EquipmentSlots.PantsSlot, EquipmentSlots.GlovesSlot, EquipmentSlots.BootsSlot })
        {
            this.AddItem(slot + 5, 0, 5, slot);
            var part = this.AddItem(slot + 5, 2, 20, slot);
            part.Requirements.Add(ModelBuilder.Requirement(slot == EquipmentSlots.HelmSlot ? Stats.TotalAgility : Stats.TotalStrength, slot == EquipmentSlots.BootsSlot ? 121 : slot == EquipmentSlots.HelmSlot ? 60 : 70));
        }

        var gear = this.CreateGear(30);
        Assert.That(
            string.Join(' ', gear.Select(new(4, 0), 0, true).OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}.{x.Definition!.Number}")),
            Is.EqualTo("0.1 2.2 3.2 4.2 5.2"));
        Assert.That((gear.Minimums[Stats.BaseStrength], gear.Minimums[Stats.BaseAgility], gear.Minimums.Count), Is.EqualTo((42, 36, 2)));
    }

    /// <summary>The sets have an order, which isn't the one of their levels.</summary>
    [Test]
    public void ArmorSets()
    {
        short[] order = [5, 2, 10, 39, 6, 0, 4, 8];
        foreach (var number in order.Reverse())
        {
            this.AddItem(8, number, number == 5 ? 30 : 10, EquipmentSlots.ArmorSlot);
        }

        this.AddItem(8, 1, 1, EquipmentSlots.ArmorSlot);
        foreach (var number in order)
        {
            Assert.That(this.Select(4, 0, 30), Is.EqualTo($"8.{number}@3"));
            this._world.Configuration.Items.Single(x => x.Number == number).QualifiedCharacters.Clear();
        }

        Assert.That(this.Select(4, 0, 30), Is.Empty);
    }

    /// <summary>Only bots are deleted, whatever their accounts are called.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteAsync()
    {
        await this.StoreAsync("bot0001", true, ("Falcon", 0)).ConfigureAwait(false);
        await this.StoreAsync("bot0002", false, ("Human", 0)).ConfigureAwait(false);
        await this.StoreAsync("bot0003", true, ("Alden", 0)).ConfigureAwait(false);
        await this.StoreAsync("bot0103", true, ("Seraph", 0)).ConfigureAwait(false);
        await this.StoreAsync("bot0204", true, ("DeadFang", 0)).ConfigureAwait(false);
        await this.StoreAsync("zoe", true, ("Zoe", 0)).ConfigureAwait(false);
        for (var i = 0; i < 100; i++)
        {
            await this.StoreAsync($"player{i:000}", false, ($"Player{i:000}", 0)).ConfigureAwait(false);
        }

        Assert.That(await this._generator.DeleteAllBotsAsync().ConfigureAwait(false), Is.EqualTo(5));
        Assert.That(await this.GetAsync(1).ConfigureAwait(false), Is.Null);
        Assert.That((await this.GetAsync(2).ConfigureAwait(false))?.Characters.Count, Is.EqualTo(1));
        Assert.That((await this.GetAsync(3).ConfigureAwait(false), await this.GetAsync(103).ConfigureAwait(false)), Is.EqualTo(((Account?)null, (Account?)null)));
        Assert.That(await this.GetAsync(204).ConfigureAwait(false), Is.Null);
        Assert.That(await this._generator.DeleteAllBotsAsync().ConfigureAwait(false), Is.Zero);
    }

    private static float Get(Character character, AttributeDefinition attribute) => character.Attributes.FirstOrDefault(x => x.Definition == attribute)?.Value ?? 0;

    private void KeepOnly(Model.CharacterClass characterClass)
    {
        this._world.Configuration.CharacterClasses.Clear();
        this._world.Configuration.CharacterClasses.Add(characterClass);
    }

    private BotStarterGear CreateGear(int level) => new(this._world.Configuration, this._world.ItemStatSettings, this._knight, level, 200);

    private string Select(int line, int variant, int level)
        => string.Join(' ', this.CreateGear(level).Select(new((byte)line, variant), 6, true).Select(x => $"{x.Definition!.Group}.{x.Definition.Number}@{x.ItemSlot}"));

    private void AddWeapons()
    {
        this.AddItem(5, 1, 4, EquipmentSlots.LeftHandSlot);
        this.AddItem(0, 1, 9, EquipmentSlots.LeftHandSlot, EquipmentSlots.RightHandSlot);
        this.AddItem(2, 1, 12, EquipmentSlots.LeftHandSlot, EquipmentSlots.RightHandSlot);
        this.AddItem(4, 8, 6, EquipmentSlots.LeftHandSlot);
        this.AddItem(4, 2, 8, EquipmentSlots.RightHandSlot);
        this.AddItem(6, 1, 20, EquipmentSlots.RightHandSlot);
        this.AddItem(4, 7, 0, EquipmentSlots.RightHandSlot).IsAmmunition = true;
        this.AddItem(4, 15, 0, EquipmentSlots.LeftHandSlot).IsAmmunition = true;
    }

    private Model.ItemDefinition AddItem(int group, int number, int dropLevel, params int[] slots)
    {
        var result = ModelBuilder.Definition(slots);
        (result.Group, result.Number, result.DropLevel, result.DropsFromMonsters, result.IsActive) = ((byte)group, (short)number, (byte)dropLevel, true, true);
        result.QualifiedCharacters.Add(this._knight);
        this._world.Configuration.Items.Add(result);
        return result;
    }

    private Model.CharacterClass AddClass(byte number, bool canBeCreated = true)
    {
        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, CanGetCreated = canBeCreated, IsActive = true, HomeMap = this._world.FirstMap.Definition };
        result.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.Level), 1, false) { Id = Guid.NewGuid() });
        foreach (var stat in new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy })
        {
            result.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(stat), 20, true) { Id = Guid.NewGuid() });
        }

        result.BaseAttributeValues.Add(new Model.ConstValueAttribute(5, ModelBuilder.Stored(Stats.PointsPerLevelUp)) { Id = Guid.NewGuid() });
        this._world.Configuration.CharacterClasses.Add(result);
        return result;
    }

    private async Task<List<Character>> GetAllAsync(int accounts)
    {
        var result = new List<Character>();
        for (var i = 1; i <= accounts; i++)
        {
            result.AddRange((await this.GetAsync(i).ConfigureAwait(false))!.Characters);
        }

        return result;
    }

    private async Task<Account?> GetAsync(int number)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        return await context.GetAccountByLoginNameAsync(BotGenerator.GetLoginName(number)).ConfigureAwait(false);
    }

    private async Task StoreAsync(string login, bool isBot, params (string Name, int Slot)[] characters)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        (account.LoginName, account.PasswordHash, account.IsBot) = (login, "-", isBot);
        foreach (var (name, slot) in characters)
        {
            var character = this._world.Character();
            (character.Name, character.CharacterSlot) = (name, (byte)slot);
            account.Characters.Add(character);
        }

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private sealed class Rules : ICharacterRules
    {
        public int ForbiddenClass { get; set; } = -1;

        public int ForbiddenMap { get; set; } = -1;

        public bool ForbidsNames { get; set; }

        public List<string> Names { get; } = [];

        public bool IsClassAllowed(RealmKind realm, DataModel.Configuration.CharacterClass characterClass) => characterClass.Number != this.ForbiddenClass;

        public bool IsMapAllowed(RealmKind realm, DataModel.Configuration.GameMapDefinition map) => map.Number != this.ForbiddenMap;

        public ValueTask<bool> IsNameAllowedAsync(string name)
        {
            this.Names.Add(name);
            return new(!this.ForbidsNames);
        }

        public ValueTask RefundMasterSkillsAsync(Player player, Character character) => default;

        public ValueTask<Character> GetPlayedCharacterAsync(Player player, Character character) => new(character);
    }
}
