// <copyright file="BotEquipmentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the items, the jewels and the wings of bots.</summary>
[TestFixture]
internal sealed class BotEquipmentTests : BotProgressTestBase
{
    private const byte Bag = 20;

    /// <summary>What is better is worn, and what was worn before is in the bag.</summary>
    /// <param name="slot">The place.</param>
    /// <param name="group">The group of both items.</param>
    /// <param name="worn">The drop level of the worn item, or nothing.</param>
    /// <param name="found">The drop level of the other one.</param>
    /// <param name="level">The level of the other one.</param>
    /// <param name="isExpected">Whether the other one is worn then.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 0, null, 0, 0, true)]
    [TestCase(0, 0, 20, 21, 0, true)]
    [TestCase(0, 0, 20, 20, 0, false)]
    [TestCase(0, 0, 20, 18, 1, true)]
    [TestCase(0, 0, 20, 17, 1, false)]
    [TestCase(0, 0, 20, 30, 10, false)]
    [TestCase(0, 0, 20, 30, 9, true)]
    [TestCase(0, 5, null, 30, 0, false)]
    [TestCase(1, 0, null, 30, 0, true)]
    [TestCase(1, 6, null, 30, 0, true)]
    [TestCase(1, 13, null, 30, 0, false)]
    [TestCase(2, 7, 20, 21, 0, true)]
    [TestCase(6, 11, 20, 21, 0, true)]
    [TestCase(7, 12, 20, 21, 0, true)]
    [TestCase(8, 13, null, 30, 0, false)]
    [TestCase(9, 13, 20, 21, 0, true)]
    [TestCase(10, 13, 20, 21, 0, true)]
    [TestCase(11, 13, 20, 21, 0, true)]
    [TestCase(236, 12, null, 30, 0, false)]
    public async Task EquipAsync(int slot, int group, int? worn, int found, int level, bool isExpected)
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var old = worn is { } dropLevel ? await this.GiveAsync(bot, slot, this.AddItem(group, dropLevel, slot)).ConfigureAwait(false) : null;
        var item = await this.GiveAsync(bot, Bag, this.AddItem(group, found, slot), (byte)level).ConfigureAwait(false);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, item), Is.EqualTo(isExpected));
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Inventory!.GetItem((byte)slot), Is.SameAs(isExpected ? item : old));
        Assert.That(bot.Inventory.Items.Count(), Is.EqualTo(old is null ? 1 : 2));
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, item), Is.False);
    }

    /// <summary>What makes an item better than another one of the same kind. Luck and the usual option don't count.</summary>
    /// <param name="option">The option.</param>
    /// <param name="advantage">How much better the other one can be.</param>
    /// <returns>The task.</returns>
    [TestCase("luck", 0)]
    [TestCase("option", 0)]
    [TestCase("excellent", 12)]
    [TestCase("excellent twice", 24)]
    [TestCase("ancient", 15)]
    public async Task ValueAsync(string option, int advantage)
    {
        ItemOptionType[] types = option switch
        {
            "luck" => [ItemOptionTypes.Luck],
            "option" => [ItemOptionTypes.Option],
            "excellent" => [ItemOptionTypes.Excellent],
            "excellent twice" => [ItemOptionTypes.Excellent, ItemOptionTypes.Excellent],
            _ => [],
        };
        this.Settings.AllowExcellentGear = this.Settings.AllowAncientGear = true;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        await this.GiveAsync(bot, 3, this.AddItem(8, 40, 3)).ConfigureAwait(false);
        foreach (var isBetter in new[] { false, true })
        {
            var kind = this.AddItem(8, 40 - advantage + (isBetter ? 1 : 0), 3);
            var item = ModelBuilder.Item(kind, 0, [.. types.Select(x => (ModelBuilder.Option(x), 3))]);
            if (option == "ancient")
            {
                item.ItemSetGroups.Add(ModelBuilder.Set([kind], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
            }

            Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, item), Is.EqualTo(isBetter));
        }
    }

    /// <summary>What a bot can't or shouldn't wear stays in the bag.</summary>
    /// <param name="problem">What is wrong.</param>
    /// <returns>The task.</returns>
    [TestCase("class")]
    [TestCase("level")]
    [TestCase("excellent")]
    [TestCase("ancient")]
    [TestCase("ammunition")]
    [TestCase("ring")]
    [TestCase("dead")]
    public async Task RefusalAsync(string problem)
    {
        this.Settings.AllowExcellentGear = problem != "excellent";
        var slot = problem switch { "ammunition" => 1, "ring" => 10, _ => 3 };
        var kind = this.AddItem(8, 10, slot, (Stats.Level, problem == "level" ? 51 : 50));
        kind.IsAmmunition = problem == "ammunition";
        if (problem == "class")
        {
            kind.QualifiedCharacters.Clear();
        }
        else if (problem == "ring")
        {
            kind.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.TransformationSkin, 5));
        }
        else
        {
            // The rest is special in the bot or in the item.
        }

        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var item = problem == "excellent" ? ModelBuilder.Item(kind, 0, (ModelBuilder.Option(ItemOptionTypes.Excellent), 0)) : ModelBuilder.Item(kind);
        if (problem == "ancient")
        {
            item.ItemSetGroups.Add(ModelBuilder.Set([kind], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
        }

        Assert.That(await bot.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false), Is.True);
        if (problem == "dead")
        {
            await bot.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        }

        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(item.ItemSlot, Is.EqualTo(Bag));
    }

    /// <summary>A shield doesn't go with a weapon for both hands, and the arrows stay where they are.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HandsAsync()
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var kind = this.AddItem(3, 10, 0);
        kind.Width = 2;
        var spear = await this.GiveAsync(bot, 0, kind).ConfigureAwait(false);
        var shield = await this.GiveAsync(bot, Bag, this.AddItem(6, 30, 1)).ConfigureAwait(false);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, shield), Is.False);
        Assert.That(await bot.Inventory!.RemoveItemAsync(spear).ConfigureAwait(false), Is.True);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, shield), Is.True);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, spear), Is.False);
        Assert.That(await bot.Inventory.RemoveItemAsync(shield).ConfigureAwait(false), Is.True);
        var arrows = this.AddItem(4, 0, 1);
        arrows.IsAmmunition = true;
        await this.GiveAsync(bot, 1, arrows).ConfigureAwait(false);
        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, shield), Is.False);
    }

    /// <summary>With a full bag, nothing can be changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullBagAsync()
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var old = await this.GiveAsync(bot, 3, this.AddItem(8, 10, 3)).ConfigureAwait(false);
        var better = await this.GiveAsync(bot, Bag, this.AddItem(8, 20, 3)).ConfigureAwait(false);
        var stone = this.AddItem(14, 0, null);
        while (bot.Inventory!.CheckInvSpace(old) is { } place)
        {
            await this.GiveAsync(bot, place, stone).ConfigureAwait(false);
        }

        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        Assert.That((old.ItemSlot, better.ItemSlot), Is.EqualTo(((byte)3, Bag)));
    }

    /// <summary>Jewels make the worn items better, one at a time.</summary>
    /// <param name="number">The kind of jewel.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="maximum">The highest level which bots may wear.</param>
    /// <param name="expected">The possible levels afterwards. Nothing means that no jewel is used.</param>
    /// <returns>The task.</returns>
    [TestCase(13, 0, 9, new[] { 1 })]
    [TestCase(13, 5, 9, new[] { 6 })]
    [TestCase(13, 6, 9, new int[0])]
    [TestCase(13, 3, 3, new int[0])]
    [TestCase(13, 2, 3, new[] { 3 })]
    [TestCase(14, 5, 9, new int[0])]
    [TestCase(14, 6, 9, new[] { 5, 7 })]
    [TestCase(14, 7, 9, new[] { 0, 8 })]
    [TestCase(14, 8, 9, new[] { 0, 9 })]
    [TestCase(14, 9, 15, new int[0])]
    [TestCase(14, 8, 8, new int[0])]
    [TestCase(22, 0, 9, new int[0])]
    public async Task JewelAsync(int number, int level, int maximum, int[] expected)
    {
        this.RegisterConsumption();
        this.Settings.MaxWearItemLevel = maximum;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var armor = await this.GiveAsync(bot, 3, this.AddItem(8, 10, 3), (byte)level).ConfigureAwait(false);
        var jewels = await this.GiveAsync(bot, Bag, this.AddJewel(number), 0, 2).ConfigureAwait(false);
        var isUsed = expected.Length > 0;
        Assert.That(await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false), Is.EqualTo(isUsed));
        Assert.That((int)armor.Level, isUsed ? Is.AnyOf([.. expected.Cast<object>()]) : Is.EqualTo(level));
        Assert.That((armor.ItemSlot, jewels.Durability), Is.EqualTo(((byte)3, isUsed ? 1d : 2d)));
    }

    /// <summary>When a jewel can't be used, the item is worn again and nothing else changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedJewelAsync()
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var armor = await this.GiveAsync(bot, 3, this.AddItem(8, 10, 3)).ConfigureAwait(false);
        var jewels = await this.GiveAsync(bot, Bag, this.AddJewel(13), 0, 2).ConfigureAwait(false);
        Assert.That(await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false), Is.False);
        Assert.That((armor.ItemSlot, armor.Level, jewels.Durability, jewels.ItemSlot), Is.EqualTo(((byte)3, (byte)0, 2d, Bag)));
    }

    /// <summary>The weakest item comes first, but only if it can still be worn afterwards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeakestAsync()
    {
        this.RegisterConsumption();
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var armor = await this.GiveAsync(bot, 3, this.AddItem(8, 10, 3), 2).ConfigureAwait(false);
        var pants = await this.GiveAsync(bot, 4, this.AddItem(9, 10, 4), 1).ConfigureAwait(false);
        var ring = await this.GiveAsync(bot, 10, this.AddItem(13, 10, 10)).ConfigureAwait(false);
        var boots = this.AddItem(11, 10, 6);
        boots.Requirements.Add(ModelBuilder.Requirement(Stats.Level, 51, 1));
        await this.GiveAsync(bot, 6, boots).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag, this.AddJewel(13), 0, 10).ConfigureAwait(false);
        var levels = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            Assert.That(await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false), Is.True);
            levels.Add($"{armor.Level}{pants.Level}{ring.Level}{bot.Inventory!.GetItem(6)!.Level}");
        }

        Assert.That(levels, Is.EqualTo(new[] { "2200", "3200", "3300" }));
    }

    /// <summary>The Jewel of Life adds or raises an option.</summary>
    /// <param name="before">The level of the option before.</param>
    /// <param name="expected">The possible levels afterwards. Nothing means that no jewel is used.</param>
    /// <returns>The task.</returns>
    [TestCase(0, new[] { 0, 1 })]
    [TestCase(1, new[] { 0, 2 })]
    [TestCase(2, new int[0])]
    [TestCase(-1, new int[0])]
    public async Task LifeAsync(int before, int[] expected)
    {
        this.RegisterConsumption();
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.MaximumHealth, 0, (1, 4), (2, 8));
        var kind = this.AddItem(8, 10, 3);
        if (before >= 0)
        {
            kind.PossibleItemOptions.Add(ModelBuilder.Options(option));
        }

        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var armor = before > 0 ? ModelBuilder.Item(kind, 0, (option, before)) : ModelBuilder.Item(kind);
        Assert.That(await bot.Inventory!.AddItemAsync(3, armor).ConfigureAwait(false), Is.True);
        var jewel = await this.GiveAsync(bot, Bag, this.AddJewel(16), 0, 2).ConfigureAwait(false);
        Assert.That(await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false), Is.EqualTo(expected.Length > 0));
        Assert.That(armor.ItemOptions.Sum(x => x.Level), expected.Length > 0 ? Is.AnyOf([.. expected.Cast<object>()]) : Is.EqualTo(Math.Max(0, before)));
        Assert.That((armor.ItemSlot, jewel.Durability), Is.EqualTo(((byte)3, expected.Length > 0 ? 1d : 2d)));
    }

    /// <summary>Adding a first option checks the extra strength needed for level one.</summary>
    /// <param name="bonusStrength">Extra strength above the base item requirement (+3 fails +4 option rise, +4 fits).</param>
    /// <param name="isExpected">Whether the jewel is tried.</param>
    /// <returns>The task.</returns>
    [TestCase(3, false)]
    [TestCase(4, true)]
    public async Task LifeChecksLevelOneOptionRequirementAsync(int bonusStrength, bool isExpected)
    {
        this.RegisterConsumption();
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.MaximumHealth, 0, (1, 4));
        var kind = this.AddItem(8, 0, 3, (Stats.TotalStrengthRequirementValue, 20));
        kind.PossibleItemOptions.Add(ModelBuilder.Options(option));
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var armor = ModelBuilder.Item(kind);
        var strength = new HNMO.AttributeSystem.SimpleElement(0, HNMO.AttributeSystem.AggregateType.AddRaw);
        bot.Attributes!.AddElement(strength, Stats.TotalStrength);
        for (var i = 0; i < 100 && !BotEquipmentHandler.IsUpgradeFor(bot, armor); i++)
        {
            strength.Value++;
        }

        Assert.That(BotEquipmentHandler.IsUpgradeFor(bot, armor), Is.True);
        strength.Value += bonusStrength;
        Assert.That(await bot.Inventory!.AddItemAsync(3, armor).ConfigureAwait(false), Is.True);
        var jewel = await this.GiveAsync(bot, Bag, this.AddJewel(16)).ConfigureAwait(false);
        Assert.That(await BotJewelHandler.TryUpgradeGearAsync(bot).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EqualTo(isExpected));
        Assert.That((armor.ItemSlot, bot.Inventory.Items.Contains(jewel)), Is.EqualTo(((byte)3, !isExpected)));
    }

    /// <summary>A bot takes jewels until it has enough of a kind.</summary>
    /// <param name="number">The kind of jewel.</param>
    /// <param name="amount">How many it has.</param>
    /// <param name="isWanted">Whether it wants one more.</param>
    /// <returns>The task.</returns>
    [TestCase(13, 2, true)]
    [TestCase(14, 2, true)]
    [TestCase(16, 2, true)]
    [TestCase(13, 3, false)]
    [TestCase(15, 2, false)]
    public async Task StockAsync(int number, int amount, bool isWanted)
    {
        this.Settings.JewelStockPerKind = 3;
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var kind = this.AddJewel(number);
        await this.GiveAsync(bot, Bag, kind).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 1, kind, 0, amount - 1).ConfigureAwait(false);
        Assert.That(BotJewelHandler.WantsJewel(bot, ModelBuilder.Item(kind)), Is.EqualTo(isWanted));
    }

    /// <summary>Wings come with the level and the class.</summary>
    /// <param name="level">The level.</param>
    /// <param name="classNumber">The class.</param>
    /// <param name="worn">The number of the worn wings, if any.</param>
    /// <param name="expected">The number of the wings afterwards.</param>
    /// <param name="problem">What prevents some.</param>
    /// <returns>The task.</returns>
    [TestCase(179, 6, null, null)]
    [TestCase(180, 6, null, 2)]
    [TestCase(180, 4, null, 2)]
    [TestCase(279, 6, null, 2)]
    [TestCase(280, 6, null, 5)]
    [TestCase(280, 4, null, 2)]
    [TestCase(280, 6, 2, 5)]
    [TestCase(280, 6, 5, 5)]
    [TestCase(400, 6, 5, 5)]
    [TestCase(399, 7, null, 5)]
    [TestCase(400, 7, 5, 36)]
    [TestCase(400, 7, 36, 36)]
    [TestCase(400, 7, null, 5, "no master levels")]
    [TestCase(400, 7, null, 5, "inactive")]
    [TestCase(400, 7, null, null, "off")]
    public async Task WingsAsync(int level, int classNumber, int? worn, int? expected, string? problem = null)
    {
        this.Settings.AutoEquipMilestoneWings = problem != "off";
        if (problem == "no master levels")
        {
            this.World.Leveling = new(new(400, 0, 95));
        }

        var kinds = new[] { 36, 1, 5, 2 }.ToDictionary(x => x, this.AddWings);
        kinds[36].IsActive = problem != "inactive";
        var bot = await this.SpawnAsync(level, 0, classNumber).ConfigureAwait(false);
        Item? old = null;
        if (worn is { } number)
        {
            old = bot.PersistenceContext.CreateNew<Item>();
            (old.Definition, old.Durability) = (kinds[number], 1);
            Assert.That(await bot.Inventory!.AddItemAsync(7, old).ConfigureAwait(false), Is.True);
            await bot.SaveProgressAsync().ConfigureAwait(false);
        }

        Assert.That(await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false), Is.EqualTo(worn != expected));
        Assert.That(await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false), Is.False);
        Assert.That(bot.Inventory!.Items.Select(x => ((int)x.ItemSlot, (int?)x.Definition!.Number, x.Durability)), Is.EqualTo(expected is null ? [] : new[] { (7, expected, worn == expected ? 1d : expected switch { 2 => 200d, 5 => 214d, _ => 247d }) }));
        if (old is not null)
        {
            await bot.SaveProgressAsync().ConfigureAwait(false);
            using var context = this.World.PersistenceContextProvider.CreateNewContext();
            Assert.That(await context.GetByIdAsync<Item>(old.GetId()).ConfigureAwait(false), worn == expected ? Is.Not.Null : Is.Null, "What it doesn't wear any more isn't stored.");
        }
    }

    /// <summary>Lords and fighters get their cape at level 180 already, and those with energy get the first wings.</summary>
    /// <param name="classNumber">The class.</param>
    /// <param name="level">The level.</param>
    /// <param name="group">The group of the wings.</param>
    /// <param name="number">The number of the wings.</param>
    /// <returns>The task.</returns>
    [TestCase(16, 280, 13, 30)]
    [TestCase(16, 180, 13, 30)]
    [TestCase(0, 180, 12, 1)]
    public async Task ClassesAsync(int classNumber, int level, int group, int number)
    {
        this.AddClass(16).NextGenerationClass = this.AddClass(17);
        this.World.Configuration.CharacterClasses.Single(x => x.Number == 17).IsMasterClass = true;
        this.AddClass(0);
        this.AddWings(1);
        this.AddWings(2);
        this.AddWings(30).Group = 13;
        var bot = await this.SpawnAsync(level, 0, classNumber).ConfigureAwait(false);
        Assert.That(await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false), Is.True);
        var wings = bot.Inventory!.GetItem(7)!.Definition!;
        Assert.That((wings.Group, wings.Number), Is.EqualTo(((byte)group, (short)number)));
    }

    /// <summary>Skills are learned from scrolls and orbs when the character is strong enough.</summary>
    /// <param name="problem">What prevents it.</param>
    /// <param name="isWanted">Whether a bot takes the item from the ground.</param>
    /// <param name="isLearned">Whether it learns the skill.</param>
    /// <returns>The task.</returns>
    [TestCase(null, true, true)]
    [TestCase("level", true, false)]
    [TestCase("class", false, false)]
    [TestCase("skill class", false, false)]
    [TestCase("weapon", false, false)]
    [TestCase("summon", false, false)]
    public async Task ScrollAsync(string? problem, bool isWanted, bool isLearned)
    {
        this.RegisterConsumption();
        var kind = this.AddItem(problem == "weapon" ? 5 : 15, 10, problem == "weapon" ? 0 : null, (Stats.Level, problem == "level" ? 51 : 50));
        kind.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 41, SkillType = problem == "summon" ? SkillType.SummonMonster : SkillType.AreaSkillAutomaticHits };
        if (problem == "class")
        {
            kind.QualifiedCharacters.Clear();
        }

        if (problem is null or "skill class")
        {
            kind.Skill.QualifiedCharacters.Add(problem is null ? this.Knight : this.Knight.NextGenerationClass!);
        }

        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var item = ModelBuilder.Item(kind);
        item.Durability = 1;
        Assert.That(BotSkillHandler.WantsSkillItem(bot, item), Is.EqualTo(isWanted));
        Assert.That(await bot.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false), Is.True);
        Assert.That(BotSkillHandler.WantsSkillItem(bot, ModelBuilder.Item(kind)), Is.False, "One is enough.");
        await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
        Assert.That(bot.SkillList!.Skills.Select(x => (int)x.Skill!.Number), Is.EqualTo(isLearned ? new[] { 41 } : []));
        Assert.That(bot.Inventory.Items.Count(), Is.EqualTo(isLearned ? 0 : 1));
        Assert.That(BotSkillHandler.WantsSkillItem(bot, ModelBuilder.Item(kind)), Is.False);
    }

    /// <summary>Bots pick up what they need themselves.</summary>
    /// <param name="kind">The kind of item.</param>
    /// <param name="isTaken">Whether they take it.</param>
    /// <returns>The task.</returns>
    [TestCase("armor", true)]
    [TestCase("jewel", true)]
    [TestCase("scroll", true)]
    [TestCase("stone", false)]
    public async Task PickUpAsync(string kind, bool isTaken)
    {
        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        var definition = kind switch { "armor" => this.AddItem(8, 10, 3), "jewel" => this.AddJewel(16), "scroll" => this.AddItem(15, 10, null), _ => this.AddJewel(99) };
        definition.Skill = kind == "scroll" ? new Model.Skill { Id = Guid.NewGuid(), Number = 41 } : null;
        var drop = new DroppedItem(new TemporaryItem { Definition = definition, Durability = 1 }, new Point(bot.Position.X, bot.Position.Y), this.World.FirstMap, TimeSpan.FromSeconds(5), null, this.World.Clock);
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);
        await new ItemPickupHandler(bot, bot.MuHelperSettings).PickupItemsAsync().ConfigureAwait(false);
        Assert.That(bot.Inventory!.Items.Count(), Is.EqualTo(isTaken ? 1 : 0));
    }

    /// <summary>It does all that by itself: wings, a skill, an item from the bag, and a jewel for it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ProgressAsync()
    {
        this.RegisterConsumption();
        this.AddWings(2);
        var scroll = this.AddItem(15, 10, null);
        scroll.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 41 };
        var bot = await this.SpawnAsync(180).ConfigureAwait(false);
        var armor = await this.GiveAsync(bot, Bag, this.AddItem(8, 10, 3)).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 1, this.AddJewel(13)).ConfigureAwait(false);
        await this.GiveAsync(bot, Bag + 2, scroll).ConfigureAwait(false);
        await this.PassUntilAsync(() => armor.Level == 1 && armor.ItemSlot == 3, 5).ConfigureAwait(false);
        Assert.That(bot.Inventory!.GetItem(7)?.Definition?.Number, Is.EqualTo(2));
        Assert.That(bot.SkillList!.ContainsSkill(41), Is.True);
        Assert.That(bot.Inventory.Items.Count(), Is.EqualTo(2));
    }

    private void RegisterConsumption()
    {
        foreach (var handler in new IItemConsumeHandlerPlugIn[] { new BlessJewelConsumeHandlerPlugIn(), new SoulJewelConsumeHandlerPlugIn(), new LifeJewelConsumeHandlerPlugIn(), new LearnablesConsumeHandlerPlugIn() })
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint(handler);
        }
    }

    private Model.ItemDefinition AddJewel(int number)
    {
        var result = this.AddItem(14, 0, null);
        result.Number = (short)number;
        return result;
    }

    /// <summary>The second and third wings have a level, and all have luck and an option.</summary>
    /// <param name="level">The level of the bot.</param>
    /// <param name="worn">The number of the worn wings, if any.</param>
    /// <param name="wornLevel">The level of these.</param>
    /// <param name="expected">The number of the wings, their level and the level of the option.</param>
    /// <returns>The task.</returns>
    [TestCase(180, null, 0, "2+0 3")]
    [TestCase(280, null, 0, "5+9 4")]
    [TestCase(400, null, 0, "36+15 4")]
    [TestCase(180, null, 0, "49+0 3", true)]
    [TestCase(280, null, 0, "49+9 4", true)]
    [TestCase(280, 49, 8, "49+9 4", true)]
    [TestCase(280, 49, 9, null, true)]
    [TestCase(180, 49, 0, null, true)]
    public async Task WingOptionsAsync(int level, int? worn, int wornLevel, string? expected, bool isCape = false)
    {
        var kinds = (isCape ? new[] { 49 } : [2, 5, 36]).ToDictionary(x => x, this.AddWings);
        foreach (var kind in kinds.Values)
        {
            var options = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
            options.PossibleOptions.Add(ModelBuilder.Option(ItemOptionTypes.Luck));
            options.PossibleOptions.Add(ModelBuilder.Option(ItemOptionTypes.Option));
            options.PossibleOptions.Add(ModelBuilder.Option(ItemOptionTypes.Excellent));
            kind.PossibleItemOptions.Add(options);
        }

        var bot = await this.SpawnAsync(level, 0, level == 400 ? 7 : 6).ConfigureAwait(false);
        if (worn is { } number)
        {
            await this.GiveAsync(bot, 7, kinds[number], (byte)wornLevel).ConfigureAwait(false);
        }

        Assert.That(await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false), Is.EqualTo(expected is not null));
        Assert.That(await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false), Is.False);
        if (expected is not null)
        {
            var wings = bot.Inventory!.Items.Single();
            Assert.That(wings.ItemOptions.Select(x => x.ItemOption!.OptionType!.Id), Is.EqualTo(new[] { ItemOptionTypes.Luck.Id, ItemOptionTypes.Option.Id }));
            Assert.That($"{wings.Definition!.Number}+{wings.Level} {wings.ItemOptions.Last().Level}", Is.EqualTo(expected));
        }
    }

    private Model.ItemDefinition AddWings(int number)
    {
        var result = this.AddItem(12, 100, 7);
        (result.Number, result.Durability) = ((short)number, 200);
        return result;
    }

    private async Task<Item> GiveAsync(BotPlayer bot, int slot, ItemDefinition definition, byte level = 0, int amount = 1)
    {
        var result = ModelBuilder.Item(definition, level);
        result.Durability = amount;
        Assert.That(await bot.Inventory!.AddItemAsync((byte)slot, result).ConfigureAwait(false), Is.True);
        return result;
    }
}
