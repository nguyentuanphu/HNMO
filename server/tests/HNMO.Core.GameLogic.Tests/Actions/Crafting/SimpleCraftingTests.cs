// <copyright file="SimpleCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.PlugIns;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for combining items by the settings of a recipe.</summary>
[TestFixture]
internal sealed class SimpleCraftingTests : CraftingTestBase
{
    private static readonly Model.IncreasableItemOption Luck = ModelBuilder.Option(ItemOptionTypes.Luck);

    /// <summary>CRAFT-UPG10-001: 60 % and 25 % for luck and 5 % for the talisman are capped at 90 %. The bound item stays bound, and the castle gets its tax.</summary>
    [Test]
    public async Task UpgradeToTenAsync()
    {
        var tribute = 0L;
        this.World.CastleSiegeTaxes = new CastleSiegeTaxProvider(_ => new CastleSiegeTaxes(0, 3, x => tribute += x));
        var (gear, chaos, bless, soul, talisman) = await this.PrepareUpgradeAsync(9, 10, 90, 2_000_000).ConfigureAwait(false);
        (this.Settings.SuccessPercent, this.Settings.SuccessPercentageAdditionForLuck) = (60, 25);
        await this.OpenAsync(90).ConfigureAwait(false);
        this.Money = 3_000_000;
        var item = await this.PutAsync(0, gear, 9, 20, (Luck, 0)).ConfigureAwait(false);
        this.Restrictions.Bound.Add(item);
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        await this.PutAsync(2, bless).ConfigureAwait(false);
        await this.PutAsync(3, soul).ConfigureAwait(false);
        await this.PutAsync(4, talisman, durability: 5).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 90% 2000000"));
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 940000", "mix Success 0 +10", "money 940000" }));
        Assert.That((this.Left.Single(), item.Level, this.Restrictions.IsBound(item), tribute), Is.EqualTo((item, (byte)10, true, 60_000L)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100" }));
        Assert.That(item.Durability, Is.EqualTo(this.World.ItemPrices.GetMaximumDurability(item)));
    }

    /// <summary>CRAFT-UPG13-FAIL-001: a failure destroys everything. A Talisman of Chaos Assembly keeps the item, but not the jewels.</summary>
    /// <param name="hasTalisman">Whether the talisman is used.</param>
    /// <param name="log">What the client is told.</param>
    [TestCase(false, "money 1000000|mix Failed|money 1000000")]
    [TestCase(true, "money 1000000|mix Failed|store ChaosMachine 1|money 1000000")]
    public async Task UpgradeToThirteenFailsAsync(bool hasTalisman, string log)
    {
        var (gear, chaos, bless, soul, _) = await this.PrepareUpgradeAsync(12, 13, 45, 8_000_000).ConfigureAwait(false);
        this.Settings.SuccessPercent = 45;
        var assembly = this.Kind(14, 96);
        this.Require(assembly, x => (x.MinimumAmount, x.Reference, x.FailResult) = (0, 1, MixResult.DisappearAndProtectReferencedItems));
        await this.OpenAsync(46).ConfigureAwait(false);
        this.Money = 9_000_000;
        var item = await this.PutAsync(0, gear, 12, 20).ConfigureAwait(false);
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        await this.PutAsync(2, bless).ConfigureAwait(false);
        await this.PutAsync(3, soul).ConfigureAwait(false);
        if (hasTalisman)
        {
            await this.PutAsync(4, assembly).ConfigureAwait(false);
        }

        Assert.That(string.Join('|', await this.MixAsync().ConfigureAwait(false)), Is.EqualTo(log));
        Assert.That(this.Left, Is.EqualTo(hasTalisman ? new[] { item } : []));
        Assert.That((item.Level, item.Durability), Is.EqualTo(((byte)12, 20.0)));
    }

    /// <summary>The first draw decides, and a chance of 0 or 100 costs none.</summary>
    /// <param name="percent">The chance.</param>
    /// <param name="draw">The draw.</param>
    /// <param name="isSuccess">Whether it succeeds.</param>
    [TestCase(0, null, false)]
    [TestCase(100, null, true)]
    [TestCase(60, 60, true)]
    [TestCase(60, 61, false)]
    public async Task DrawAsync(byte percent, int? draw, bool isSuccess)
    {
        this.Settings.SuccessPercent = percent;
        var jewel = this.Kind(12, 15);
        this.Require(jewel);
        await this.OpenAsync(draw is null ? [] : [draw.Value]).ConfigureAwait(false);
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "mix LackingMixItems" }));
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", isSuccess ? "mix Success" : "mix Failed", "money 500" }));
        Assert.That(events.Log, Is.EqualTo(new[] { $"{this.Player.Name} crafted: {(isSuccess ? "Success" : "Failed")}" }));
        Assert.That((this.Left.Count, this.Random.Draws.Count), Is.EqualTo((0, draw is null ? 0 : 1)));
    }

    /// <summary>Without the right items or enough money nothing happens.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="result">The result.</param>
    [TestCase("missing", "mix LackingMixItems")]
    [TestCase("level", "mix LackingMixItems")]
    [TestCase("option", "mix LackingMixItems")]
    [TestCase("too many", "mix TooManyItems")]
    [TestCase("other item", "mix IncorrectMixItems")]
    [TestCase("money", "mix NotEnoughMoney")]
    [TestCase("number", "mix IncorrectMixItems")]
    [TestCase("realm", "mix IncorrectMixItems")]
    [TestCase("class", "mix IncorrectMixItems")]
    [TestCase("result", "mix IncorrectMixItems")]
    [TestCase("space", "mix TooManyItems")]
    [TestCase("refused", "BlueNormal: realm")]
    [TestCase("locked", "BlueNormal: locked")]
    [TestCase("closed", "")]
    [TestCase("other npc", "")]
    public async Task RefusedAsync(string reason, string result)
    {
        var (jewel, gear, big) = (this.Kind(12, 15), this.Kind(7, 9, 2), this.Kind(12, 0, 7));
        (big.Width, big.Height) = ((byte)8, (byte)4);
        this.Require(jewel);
        this.Require(gear, x =>
        {
            (x.MinimumItemLevel, x.MaximumItemLevel, x.SuccessResult) = (4, 6, MixResult.StaysAsIs);
            x.RequiredItemOptions.Add(new Model.ItemOptionType { Id = ItemOptionTypes.Luck.Id });
        });
        this.Give(big);
        big.Height = (byte)(reason == "space" ? 4 : 3);
        big.IsActive = reason != "result";
        this.Settings.Money = 400;
        this.Settings.SuccessPercent = 50;
        this.Recipe.ItemCraftingHandlerClassName = reason == "class" ? "Something.Else" : this.HandlerName;
        await this.OpenAsync().ConfigureAwait(false);
        this.Money = reason == "money" ? 399 : 500;
        await this.PutAsync(24, jewel, durability: reason == "big stack" ? 2 : 1).ConfigureAwait(false);
        if (reason != "missing")
        {
            await this.PutAsync(25, gear, (byte)(reason == "level" ? 7 : 5), 20, reason == "option" ? [] : [(Luck, 0)]).ConfigureAwait(false);
        }

        switch (reason)
        {
            case "too many":
                await this.PutAsync(26, jewel).ConfigureAwait(false);
                break;
            case "other item":
                await this.PutAsync(26, this.Kind(14, 0)).ConfigureAwait(false);
                break;
            case "realm":
                this.Restrictions.MissingCraftings.Add(Number);
                break;
            case "refused":
                this.Restrictions.Refused.Add(RestrictedAction.Craft);
                break;
            case "locked":
                this.Restrictions.Locked.Add(RestrictedAction.Craft);
                break;
            case "closed":
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
                break;
            case "other npc":
                await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
                await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
                break;
        }

        var before = this.Left;
        Assert.That(string.Join('|', await this.MixAsync((byte)(reason == "number" ? 9 : Number)).ConfigureAwait(false)), Is.EqualTo(result));
        Assert.That(this.Left, Is.EqualTo(before));
        Assert.That((this.Player.Money, this.Random.Draws.Count), Is.EqualTo((reason == "money" ? 399 : 500, 0)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>What adds to the chance: the settings for the item, amounts, prices and the talisman. The price follows the chance.</summary>
    /// <param name="what">What adds.</param>
    /// <param name="percent">The chance.</param>
    [TestCase("nothing", 10)]
    [TestCase("excellent", 13)]
    [TestCase("ancient", 14)]
    [TestCase("guardian", 15)]
    [TestCase("socket", 16)]
    [TestCase("minus", 0)]
    [TestCase("pieces", 14)]
    [TestCase("price", 15)]
    [TestCase("reference price", 17)]
    [TestCase("talisman", 20)]
    [TestCase("maximum", 40)]
    public async Task ChanceAsync(string what, byte percent)
    {
        var (gear, jewel, set) = (this.Kind(7, 9, 2), this.Kind(12, 15), (Model.ItemSetGroup?)null);
        gear.Value = 100;
        jewel.PriceDefinition = new Model.ItemPriceDefinition { Id = Guid.NewGuid(), CraftingReferencePrice = 7_000 };
        (this.Settings.SuccessPercent, this.Settings.MaximumSuccessPercent, this.Settings.Money, this.Settings.MoneyPerFinalSuccessPercentage) = (10, 40, 100, 10);
        this.Settings.SuccessPercentageAdditionForExcellentItem = what == "minus" ? -50 : 3;
        this.Settings.SuccessPercentageAdditionForAncientItem = 4;
        this.Settings.SuccessPercentageAdditionForGuardianItem = 5;
        this.Settings.SuccessPercentageAdditionForSocketItem = 6;
        var price = this.World.ItemPrices.GetBuyingPrice(ModelBuilder.Item(gear))!.Value;
        this.Require(gear, x => x.NpcPriceDivisor = what == "price" ? (int)(price / 5) : 0);
        this.Require(jewel, x => (x.MaximumAmount, x.AddPercentage) = (100, (byte)(what is "pieces" ? 2 : what == "maximum" ? 1 : 0)));
        this.Settings.NpcPriceDivisor = what == "reference price" ? (int)((price + 7_000) / 7) : 0;
        await this.OpenAsync().ConfigureAwait(false);
        this.Money = 100_000;
        (IncreasableItemOption, int)[] options = what switch
        {
            "excellent" or "minus" => [(ModelBuilder.Option(ItemOptionTypes.Excellent), 0), (ModelBuilder.Option(ItemOptionTypes.Excellent), 0)],
            "guardian" => [(ModelBuilder.Option(ItemOptionTypes.GuardianOption), 0)],
            _ => [],
        };
        var item = await this.PutAsync(0, gear, 0, 255, options).ConfigureAwait(false);
        if (what == "ancient")
        {
            set = ModelBuilder.Set([gear], ModelBuilder.Option(ItemOptionTypes.AncientOption));
            item.ItemSetGroups.Add(set.Items.Single());
        }

        item.SocketCount = what == "socket" ? 1 : 0;
        await this.PutAsync(1, jewel, durability: what switch { "pieces" => 3, "maximum" => 40, _ => 1 }).ConfigureAwait(false);
        if (what == "talisman")
        {
            await this.PutAsync(2, this.Kind(14, 53), durability: 12).ConfigureAwait(false);
        }

        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo($"preview 3 {percent}% {100 + (10 * percent)}"));
    }

    /// <summary>A new item: which one, its level, luck, the skill and the excellent options are drawn in this order.</summary>
    [Test]
    public async Task NewItemAsync()
    {
        var (jewel, sword, bow) = (this.Kind(12, 15), this.Kind(0, 1, 0), this.Kind(4, 1, 0));
        var excellent = new[] { ModelBuilder.Option(ItemOptionTypes.Excellent), ModelBuilder.Option(ItemOptionTypes.Excellent), ModelBuilder.Option(ItemOptionTypes.Excellent) };
        bow.Skill = new Model.Skill { Id = Guid.NewGuid() };
        bow.PossibleItemOptions.Add(ModelBuilder.Options(Luck));
        bow.PossibleItemOptions.Add(ModelBuilder.Options(excellent));
        this.Require(jewel);
        this.Give(sword);
        this.Give(this.Unknown());
        this.Give(bow, x => (x.RandomMinimumLevel, x.RandomMaximumLevel) = (2, 4));
        (this.Settings.ResultItemLuckOptionChance, this.Settings.ResultItemSkillChance) = (30, 40);
        (this.Settings.ResultItemExcellentOptionChance, this.Settings.ResultItemMaxExcOptionCount) = (20, 2);
        await this.OpenAsync(1, 3, 30, 40, 20, 1, 20, 1).ConfigureAwait(false);
        await this.PutAsync(5, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Success 0 +3", "money 500" }));
        var item = this.Left.Single();
        Assert.That((item.Definition, item.Level, item.HasSkill), Is.EqualTo(((ItemDefinition)bow, (byte)3, true)));
        Assert.That(item.ItemOptions.Select(x => x.ItemOption), Is.EqualTo(new[] { Luck, excellent[1], excellent[2] }));
        Assert.That(item.Durability, Is.EqualTo(this.World.ItemPrices.GetMaximumDurability(item)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..2", "int 2..5", "int 0..100", "int 0..100", "int 0..100", "int 0..3", "int 0..100", "int 0..2" }));
    }

    /// <summary>An item which can't have luck or a skill gets none, and without chances there are no draws.</summary>
    /// <param name="hasChances">Whether there are chances.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PlainItemAsync(bool hasChances)
    {
        var (jewel, sword) = (this.Kind(12, 15), this.Kind(0, 1, 0));
        this.Require(jewel);
        this.Give(sword, x => x.Durability = 7);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        if (hasChances)
        {
            (this.Settings.ResultItemLuckOptionChance, this.Settings.ResultItemSkillChance) = (30, 40);
            (this.Settings.ResultItemExcellentOptionChance, this.Settings.ResultItemMaxExcOptionCount) = (20, 2);
        }
        else
        {
            sword.Skill = new Model.Skill { Id = Guid.NewGuid() };
            sword.PossibleItemOptions.Add(ModelBuilder.Options(Luck));
            sword.PossibleItemOptions.Add(ModelBuilder.Options(ModelBuilder.Option(ItemOptionTypes.Excellent)));
        }

        await this.PutAsync(5, jewel).ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        var item = this.Left.Single();
        Assert.That((item.Durability, item.HasSkill, item.ItemOptions.Count, this.Random.Draws.Count), Is.EqualTo((7.0, false, 0, 0)));
    }

    /// <summary>All results come out if the recipe says so.</summary>
    [Test]
    public async Task AllResultsAsync()
    {
        var (jewel, sword, bow) = (this.Kind(12, 15), this.Kind(0, 1, 0), this.Kind(4, 1, 0));
        this.Require(jewel);
        this.Give(sword);
        this.Give(bow);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        await this.PutAsync(5, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Success 0 +0", "store ChaosMachine 2", "money 500" }));
        Assert.That(this.Left.Select(x => x.Definition), Is.EqualTo(new[] { sword, bow }));
    }

    /// <summary>Kinds which the recipe names go first, so that they aren't taken for the item of any kind.</summary>
    [Test]
    public async Task NamedKindsFirstAsync()
    {
        var (jewel, gear) = (this.Kind(12, 15), this.Kind(7, 9, 2));
        this.Require(null, x => x.SuccessResult = MixResult.StaysAsIs);
        this.Require(jewel);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var item = await this.PutAsync(1, gear).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Has.One.EqualTo("mix Success"));
        Assert.That(this.Left, Is.EqualTo(new[] { item }));
    }

    /// <summary>A requirement with an option goes before one without, so that the right item stays.</summary>
    [Test]
    public async Task OptionsFirstAsync()
    {
        var gear = this.Kind(7, 9, 2);
        this.Require(null);
        this.Require(null, x =>
        {
            x.SuccessResult = MixResult.StaysAsIs;
            x.RequiredItemOptions.Add(new Model.ItemOptionType { Id = ItemOptionTypes.Luck.Id });
        });
        var item = await this.PutAsync(0, gear, 0, 1, (Luck, 0)).ConfigureAwait(false);
        await this.PutAsync(1, gear).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Has.One.EqualTo("mix Success"));
        Assert.That(this.Left, Is.EqualTo(new[] { item }));
    }

    /// <summary>CRAFT-CHAOS-WEAPON-001: after a failure the item rolls a level in 0..Level-1, preserves luck, rolls skill loss, and has a 50% chance to lower option level by 1 (removing at 0).</summary>
    /// <param name="optionRoll">The draw for option-level loss (1 drops, 0 keeps).</param>
    [TestCase(0)]
    [TestCase(1)]
    public async Task DowngradeAsync(int optionRoll)
    {
        var (jewel, gear, option) = (this.Kind(12, 15), this.Kind(7, 9, 2), ModelBuilder.Option(ItemOptionTypes.Option));
        this.Settings.SuccessPercent = 55;
        this.Require(jewel);
        this.Require(gear, x => (x.MaximumItemLevel, x.FailResult) = (15, MixResult.ChaosWeaponAndFirstWingsDowngradedRandom));
        await this.OpenAsync(56, 2, 1, optionRoll).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var item = await this.PutAsync(1, gear, 6, 255, (Luck, 0), (option, 1)).ConfigureAwait(false);
        item.HasSkill = true;
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Failed", "store ChaosMachine 1", "money 500" }));
        Assert.That((item.Level, item.HasSkill), Is.EqualTo(((byte)2, false)));
        ItemOption[] expectedOptions = optionRoll == 1 ? [Luck] : [Luck, option];
        Assert.That(item.ItemOptions.Select(x => x.ItemOption), Is.EquivalentTo(expectedOptions));
        Assert.That(item.Durability, Is.EqualTo(this.World.ItemPrices.GetMaximumDurability(item)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..6", "int 0..2", "int 0..2" }));
    }

    /// <summary>Third wings failure drops 2 or 3 levels (clamped to >= 0) and removes ItemOptionTypes.Option.</summary>
    /// <param name="startLevel">Starting level.</param>
    /// <param name="drop">Rolled drop (2 or 3).</param>
    /// <param name="expectedLevel">Expected level.</param>
    [TestCase((byte)9, 2, (byte)7)]
    [TestCase((byte)2, 3, (byte)0)]
    public async Task ThirdWingsDowngradeAsync(byte startLevel, int drop, byte expectedLevel)
    {
        var (jewel, wings, option) = (this.Kind(12, 15), this.Kind(12, 36, 7), ModelBuilder.Option(ItemOptionTypes.Option));
        this.Settings.SuccessPercent = 55;
        this.Require(jewel);
        this.Require(wings, x => (x.MaximumItemLevel, x.FailResult) = (15, MixResult.ThirdWingsDowngradedRandom));
        await this.OpenAsync(56, drop).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var item = await this.PutAsync(1, wings, startLevel, 255, (Luck, 0), (option, 3)).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Failed", "store ChaosMachine 1", "money 500" }));
        Assert.That(item.Level, Is.EqualTo(expectedLevel));
        Assert.That(item.ItemOptions.Select(x => x.ItemOption), Is.EquivalentTo(new ItemOption[] { Luck }));
        Assert.That(item.Durability, Is.EqualTo(this.World.ItemPrices.GetMaximumDurability(item)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100", "int 2..4" }));
    }

    /// <summary>An excellent chaos weapon keeps its skill on failed downgrade while rolling option-level drop.</summary>
    [Test]
    public async Task ExcellentChaosWeaponKeepsSkillAsync()
    {
        var (jewel, gear, exc, option) = (this.Kind(12, 15), this.Kind(0, 1, 0), ModelBuilder.Option(ItemOptionTypes.Excellent), ModelBuilder.Option(ItemOptionTypes.Option));
        this.Settings.SuccessPercent = 55;
        this.Require(jewel);
        this.Require(gear, x => (x.MaximumItemLevel, x.FailResult) = (15, MixResult.ChaosWeaponAndFirstWingsDowngradedRandom));
        await this.OpenAsync(56, 3, 1).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var item = await this.PutAsync(1, gear, 7, 255, (exc, 0), (option, 2)).ConfigureAwait(false);
        item.HasSkill = true;
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Failed", "store ChaosMachine 1", "money 500" }));
        Assert.That((item.Level, item.HasSkill), Is.EqualTo(((byte)3, true)));
        Assert.That(item.ItemOptions.First(x => x.ItemOption == option).Level, Is.EqualTo(1));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..7", "int 0..2" }));
    }

    /// <summary>MixResult.LevelLowered lowers only items strictly above LevelAfterFail and clamps durability to the lower level's maximum.</summary>
    /// <param name="startLevel">The item level before the failed mix.</param>
    /// <param name="levelAfterFail">The configured threshold level after failure.</param>
    /// <param name="expectedLevel">The expected level after the failed mix.</param>
    [TestCase((byte)2, (byte)6, (byte)2)]
    [TestCase((byte)9, (byte)6, (byte)6)]
    public async Task LevelLoweredOnlyLowersAboveThresholdAsync(byte startLevel, byte levelAfterFail, byte expectedLevel)
    {
        var (jewel, gear) = (this.Kind(12, 15), this.Kind(7, 9, 2));
        this.Settings.SuccessPercent = 55;
        this.Require(jewel);
        this.Require(gear, x => (x.MaximumItemLevel, x.FailResult, x.LevelAfterFail) = (15, MixResult.LevelLowered, levelAfterFail));
        await this.OpenAsync(56).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var item = await this.PutAsync(1, gear, startLevel, 255).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Failed", "store ChaosMachine 1", "money 500" }));
        Assert.That(item.Level, Is.EqualTo(expectedLevel));
        if (startLevel > levelAfterFail)
        {
            Assert.That(item.Durability, Is.EqualTo(this.World.ItemPrices.GetMaximumDurability(item)));
        }
        else
        {
            Assert.That(item.Durability, Is.EqualTo(255.0));
        }
    }

    /// <summary>The host can change the chance, but not the price, and is told of what came out.</summary>
    [Test]
    public async Task HostAsync()
    {
        var tuning = new TestRateTuning { Change = (number, percent) => percent + number };
        this.World.RateTuning = tuning;
        var (jewel, sword) = (this.Kind(12, 15), this.Kind(0, 1, 0));
        (this.Settings.SuccessPercent, this.Settings.MoneyPerFinalSuccessPercentage) = (20, 1);
        this.Require(jewel);
        this.Give(sword, x => (x.RandomMinimumLevel, x.RandomMaximumLevel) = (11, 11));
        await this.OpenAsync(23, 0).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 480", "mix Success 0 +11", "money 480" }));
        Assert.That(tuning.Created, Is.EqualTo(new[] { this.Left.Single() }));
    }

    /// <summary>It's saved at once. Whoever leaves afterwards doesn't get the used up items and the money back.</summary>
    [Test]
    public async Task SavedAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        var (jewel, sword) = (this.Kind(12, 15), this.Kind(0, 1, 0));
        this.Require(jewel);
        this.Give(sword);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        this.Settings.Money = 100;
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(this.Recipe);
        var used = this.Player.PersistenceContext.CreateNew<DataModel.Entities.Item>();
        used.AssignValues(ModelBuilder.Item(jewel));
        used.Durability = 1;
        await this.Window.AddItemAsync(0, used).ConfigureAwait(false);
        provider.Log.Clear();
        await this.MixAsync().ConfigureAwait(false);
        Assert.That(provider.Log, Has.One.EqualTo("SaveChangesAsync"));
        var stored = this.Player.SelectedCharacter!;
        await this.Player.DisposeAsync().ConfigureAwait(false);
        Assert.That((stored.Inventory!.Money, stored.Inventory.Items.Single().Definition), Is.EqualTo((400, (ItemDefinition)sword)));
    }

    /// <summary>The preview shows the first recipe which fits the items, or none.</summary>
    [Test]
    public async Task PreviewWithoutRecipeAsync()
    {
        this.Require(this.Kind(12, 15));
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview - 0% 0"));
        Assert.That(new ItemCraftAction().FindAppropriateCraftingByItems(this.Player), Is.Null);
    }

    /// <summary>Classic only has some recipes.</summary>
    /// <param name="number">The number of the recipe.</param>
    /// <param name="isInClassic">Whether Classic has it.</param>
    [TestCase(1, true)]
    [TestCase(8, true)]
    [TestCase(9, false)]
    [TestCase(10, false)]
    [TestCase(11, true)]
    [TestCase(12, false)]
    [TestCase(0, false)]
    public void ClassicRecipes(byte number, bool isInClassic)
    {
        this.Recipe.Number = number;
        Assert.That(PlayerRestrictions.Instance.IsCraftingAllowed(RealmKind.Classic, this.Recipe), Is.EqualTo(isInClassic));
        Assert.That(new[] { RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena }.All(x => PlayerRestrictions.Instance.IsCraftingAllowed(x, this.Recipe)), Is.True);
    }

    /// <summary>Empty or whitespace ItemCraftingHandlerClassName falls back to SimpleItemCraftingHandler when settings exist.</summary>
    [Test]
    public void EmptyHandlerClassNameFallsBackToSimpleHandler()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ItemCraftAction.Create(string.Empty, this.Settings), Is.InstanceOf<SimpleItemCraftingHandler>());
            Assert.That(ItemCraftAction.Create("   ", this.Settings), Is.InstanceOf<SimpleItemCraftingHandler>());
            Assert.That(ItemCraftAction.Create(string.Empty, null), Is.Null);
        });
    }

    /// <summary>MultipleAllowed outputs one result stack per input batch for both separate jewels and a single stack.</summary>
    /// <param name="asSingleStack">Whether the 4 jewels are placed as one stack or four separate items.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MultipleAllowedOutputsOneStackPerJewelAsync(bool asSingleStack)
    {
        var bless = this.Kind(14, 13);
        bless.Durability = 10;
        var potion = this.Kind(14, 7);
        potion.Durability = 3;
        this.Require(bless, x => (x.MinimumAmount, x.MaximumAmount) = (1, 1));
        this.Give(potion, x => x.Durability = 3);
        this.Settings.MultipleAllowed = true;
        this.Settings.SuccessPercent = 100;
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        await this.OpenAsync().ConfigureAwait(false);

        if (asSingleStack)
        {
            await this.PutAsync(0, bless, durability: 4).ConfigureAwait(false);
        }
        else
        {
            for (byte i = 0; i < 4; i++)
            {
                await this.PutAsync(i, bless, durability: 1).ConfigureAwait(false);
            }
        }

        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 0 +0"));
        Assert.That(this.Left, Has.Count.EqualTo(4));
        Assert.That(this.Left.All(x => x.Definition == potion && x.Durability == 3), Is.True);
    }

    /// <summary>Placing a stack larger than MaximumAmount consumes only the required piece and leaves the rest.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LargerStackConsumesRequiredPieceAndLeavesRestAsync()
    {
        var bless = this.Kind(14, 13);
        bless.Durability = 10;
        var result = this.Kind(0, 1, 0);
        this.Require(bless, x => (x.MinimumAmount, x.MaximumAmount, x.AddPercentage) = (1, 1, 0));
        this.Give(result);
        this.Settings.SuccessPercent = 100;
        await this.OpenAsync(0).ConfigureAwait(false);
        await this.PutAsync(0, bless, durability: 5).ConfigureAwait(false);

        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 1 +0"));
        var leftover = this.Left.Single(x => x.Definition == bless);
        Assert.That(leftover.Durability, Is.EqualTo(4));
        Assert.That(this.Left.Any(x => x.Definition == result), Is.True);
    }

    /// <summary>When extra pieces raise the success rate via AddPercentage, all counted pieces are consumed while excess above max stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExtraPiecesRaisingRateAreAllConsumedAsync()
    {
        var jewel = this.Kind(14, 13);
        jewel.Durability = 10;
        this.Require(jewel, x => (x.MinimumAmount, x.MaximumAmount, x.AddPercentage) = (1, 3, 5));
        this.Settings.SuccessPercent = 10;
        this.Settings.MaximumSuccessPercent = 100;
        await this.OpenAsync(19).ConfigureAwait(false);
        await this.PutAsync(0, jewel, durability: 3).ConfigureAwait(false);

        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 20% 0"));
        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success"));
        Assert.That(this.Left, Is.Empty, "All 3 counted pieces must be consumed when they raised the success rate.");
    }

    /// <summary>Excellent results grant skill when supported, treat MaxExcOptionCount=0 as uncapped, and honor per-result ExcellentOptionChance overrides.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExcellentResultGrantsSkillRespectsUncappedCountAndResultOverrideAsync()
    {
        var jewel = this.Kind(12, 15);
        var sword = this.Kind(0, 1, 0);
        var exc1 = ModelBuilder.Option(ItemOptionTypes.Excellent);
        var exc2 = ModelBuilder.Option(ItemOptionTypes.Excellent);
        sword.Skill = new Model.Skill { Id = Guid.NewGuid() };
        sword.PossibleItemOptions.Add(ModelBuilder.Options(exc1, exc2));
        this.Require(jewel);
        this.Give(sword, x => x.ExcellentOptionChance = 100);
        this.Settings.SuccessPercent = 100;
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        this.Settings.ResultItemSkillChance = 0;
        this.Settings.ResultItemExcellentOptionChance = 0;
        this.Settings.ResultItemMaxExcOptionCount = 0;
        await this.OpenAsync(0, 0).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);

        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 0 +0"));
        var created = this.Left.Single();
        Assert.Multiple(() =>
        {
            Assert.That(created.HasSkill, Is.True);
            Assert.That(created.ItemOptions.Where(o => o.ItemOption?.OptionType?.Id == ItemOptionTypes.Excellent.Id).Count(), Is.EqualTo(2));
        });

        // Explicit ExcellentOptionChance = 0 overrides non-zero Settings.ResultItemExcellentOptionChance.
        this.Settings.ResultItems.Single().ExcellentOptionChance = 0;
        this.Settings.ResultItemExcellentOptionChance = 100;
        await this.Window.RemoveItemAsync(created).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 0 +0"));
        var plain = this.Left.Single();
        Assert.Multiple(() =>
        {
            Assert.That(plain.HasSkill, Is.False);
            Assert.That(plain.ItemOptions, Is.Empty);
        });
    }

    private Model.ItemDefinition Unknown()
    {
        var result = this.Kind(1, 1, 0);
        result.IsActive = false;
        return result;
    }

    private Task<(Model.ItemDefinition Gear, Model.ItemDefinition Chaos, Model.ItemDefinition Bless, Model.ItemDefinition Soul, Model.ItemDefinition Talisman)> PrepareUpgradeAsync(byte from, byte to, byte maximum, int price)
    {
        var (gear, chaos, bless, soul) = (this.Kind(7, 9, 2), this.Kind(12, 15), this.Kind(14, 13), this.Kind(14, 14));
        this.Require(gear, x => (x.MinimumItemLevel, x.MaximumItemLevel, x.Reference, x.SuccessResult) = (from, from, 1, MixResult.StaysAsIs));
        this.Require(chaos);
        this.Require(bless);
        this.Require(soul);
        this.Give(null, x => (x.Reference, x.AddLevel) = (1, (byte)(to - from)));
        (this.Settings.ResultItemSelect, this.Settings.MaximumSuccessPercent, this.Settings.Money) = (ResultItemSelection.All, maximum, price);
        return Task.FromResult((gear, chaos, bless, soul, this.Kind(14, 53)));
    }
}
