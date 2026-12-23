// <copyright file="WingCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for chaos weapons, wings, and the pets which are made at the machine.</summary>
[TestFixture]
internal sealed class WingCraftingTests : CraftingTestBase
{
    private readonly Model.IncreasableItemOption _luck = ModelBuilder.Option(ItemOptionTypes.Luck);
    private readonly Model.IncreasableItemOption _damage = ModelBuilder.Option(ItemOptionTypes.Option, Stats.PhysicalBaseDmg, 4);
    private readonly Model.IncreasableItemOption _defense = ModelBuilder.Option(ItemOptionTypes.Option, Stats.DefenseBase, 4);
    private readonly Model.IncreasableItemOption _recovery = ModelBuilder.Option(ItemOptionTypes.Option, Stats.HealthRecoveryMultiplier, 0.01f);

    /// <summary>CRAFT-CHAOS-WEAPON-001: 1,100,000 make 55 % for 550,000 Zen. After the failure the item is worse.</summary>
    [Test]
    public async Task ChaosWeaponFailsAsync()
    {
        this.Use<ChaosWeaponAndFirstWingsCrafting>();
        (this.Settings.SuccessPercent, this.Settings.NpcPriceDivisor, this.Settings.MoneyPerFinalSuccessPercentage) = (0, 20_000, 10_000);
        var (gear, chaos) = (this.Priced(this.Kind(2, 3, 0), 1_060_000), this.Priced(this.Kind(12, 15), 40_000));
        this.Require(gear, x => (x.MinimumItemLevel, x.MaximumItemLevel, x.FailResult) = (4, 15, MixResult.ChaosWeaponAndFirstWingsDowngradedRandom));
        this.Require(chaos);
        await this.OpenAsync(56, 2, 1, 1).ConfigureAwait(false);
        this.Money = 1_000_000;
        var item = await this.PutAsync(0, gear, 6, 20, (this._damage, 1), (this._luck, 0)).ConfigureAwait(false);
        item.HasSkill = true;
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 55% 550000"));
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 450000", "mix Failed", "store ChaosMachine 1", "money 450000" }));
        Assert.That((this.Left.Single(), item.Level, item.HasSkill, item.ItemOptions.Single().ItemOption), Is.EqualTo((item, (byte)4, false, (ItemOption)this._damage)));
    }

    /// <summary>The better the chance, the better is the new weapon.</summary>
    /// <param name="draws">The draws after the choice: luck, the option, its chance, and the skill.</param>
    /// <param name="hasLuck">Whether it has luck.</param>
    /// <param name="level">The level of the option.</param>
    /// <param name="hasSkill">Whether it has its skill.</param>
    [TestCase(new[] { 24.0, 0, 24, 26 }, true, 3, true)]
    [TestCase(new[] { 25.0, 0, 25, 27 }, false, 0, false)]
    [TestCase(new[] { 25.0, 1, 28, 27 }, false, 2, false)]
    [TestCase(new[] { 25.0, 2, 32, 27 }, false, 1, false)]
    [TestCase(new[] { 25.0, 2, 33, 27 }, false, 0, false)]
    public async Task ChaosWeaponAsync(double[] draws, bool hasLuck, int level, bool hasSkill)
    {
        this.Use<ChaosWeaponAndFirstWingsCrafting>();
        var item = await this.MakeAsync([0, .. draws], this.WithOptions(this.Kind(2, 6, 0), this._luck, this._damage)).ConfigureAwait(false);
        Assert.That((item.ItemOptions.Any(x => x.ItemOption == this._luck), item.ItemOptions.FirstOrDefault(x => x.ItemOption == this._damage)?.Level ?? 0, item.HasSkill), Is.EqualTo((hasLuck, level, hasSkill)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..1", "int 0..100", "int 0..3", "int 0..100", "int 0..100" }));
    }

    /// <summary>CRAFT-WINGS2-001: 25 % and what the used items are worth, up to 90 %.</summary>
    [Test]
    public async Task SecondWingsAsync()
    {
        this.Use<SecondWingsCrafting>();
        var (first, excellent, chaos) = (this.Kind(12, 1, 7), this.Kind(7, 9, 2), this.Kind(12, 15));
        var (firstPrice, excellentPrice) = (this.World.ItemPrices.GetBuyingPrice(ModelBuilder.Item(first))!.Value, this.World.ItemPrices.GetBuyingPrice(ModelBuilder.Item(excellent))!.Value);
        this.Require(first, x => x.NpcPriceDivisor = (int)(firstPrice / 10));
        this.Require(excellent, x => x.NpcPriceDivisor = (int)(excellentPrice / 100));
        this.Require(chaos);
        (this.Settings.SuccessPercent, this.Settings.MaximumSuccessPercent, this.Settings.Money, this.Settings.ResultItemLuckOptionChance) = (25, 90, 5_000_000, 100);
        var wings = Enumerable.Range(3, 5).Select(x => this.WithOptions(this.Kind(12, (short)x, 7), this._luck, this._damage, this._recovery)).ToList();
        wings.ForEach(x => this.Give(x));
        await this.OpenAsync(90, 1, 0, 20, 0).ConfigureAwait(false);
        this.Money = 5_000_000;
        await this.PutAsync(0, first, durability: 255).ConfigureAwait(false);
        await this.PutAsync(1, excellent, durability: 255).ConfigureAwait(false);
        await this.PutAsync(2, chaos).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Success 0 +0", "money 0" }));
        var item = this.Left.Single();
        Assert.That((item.Definition, item.ItemOptions.Count), Is.EqualTo(((ItemDefinition)wings[1], 2)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { ((IncreasableItemOption)this._luck, 0), (this._damage, 1) }));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "int 0..100", "int 0..5", "int 0..3", "int 0..100", "int 0..2" }));
    }

    /// <summary>Higher options of second wings are rarer. The Cape of Lord has only one option, so there is no draw for it.</summary>
    /// <param name="draws">The draws.</param>
    /// <param name="isCape">Whether there is only one option.</param>
    /// <param name="level">The level; 0 for no option.</param>
    /// <param name="isSecond">Whether it's the second option.</param>
    [TestCase(new[] { 0.0, 0, 21 }, false, 0, false)]
    [TestCase(new[] { 0.0, 1, 10, 1 }, false, 2, true)]
    [TestCase(new[] { 0.0, 1, 11 }, false, 0, false)]
    [TestCase(new[] { 0.0, 2, 4 }, true, 3, false)]
    [TestCase(new[] { 0.0, 2, 5 }, true, 0, false)]
    public async Task SecondWingOptionAsync(double[] draws, bool isCape, int level, bool isSecond)
    {
        this.Use<SecondWingsCrafting>();
        var item = await this.MakeAsync(draws, this.WithOptions(this.Kind(12, 3, 7), isCape ? [this._damage] : [this._damage, this._recovery])).ConfigureAwait(false);
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(level == 0 ? [] : new[] { ((IncreasableItemOption)(isSecond ? this._recovery : this._damage), level) }));
    }

    /// <summary>CRAFT-WINGS3-001 and the other draws for the options of third wings.</summary>
    /// <param name="draws">The draws.</param>
    /// <param name="expected">The options with their levels.</param>
    [TestCase(new[] { 0.0, 0, 2, 7 }, new[] { "health 2" })]
    [TestCase(new[] { 0.0, 0, 2, 8 }, new string[0])]
    [TestCase(new[] { 0.0, 0, 0, 4 }, new[] { "ignore 2" })]
    [TestCase(new[] { 0.0, 0, 0, 5 }, new string[0])]
    [TestCase(new[] { 0.0, 0, 1, 2 }, new[] { "reflect 2" })]
    [TestCase(new[] { 0.0, 0, 3, 7 }, new[] { "mana 2" })]
    [TestCase(new[] { 0.0, 1, 12, 1, 40, 0, 5 }, new[] { "damage 1" })]
    [TestCase(new[] { 0.0, 1, 12, 1, 41, 0, 5 }, new[] { "recovery 1" })]
    [TestCase(new[] { 0.0, 2, 6, 0, 30, 0, 5 }, new[] { "defense 2" })]
    [TestCase(new[] { 0.0, 3, 3, 0, 31, 0, 5 }, new[] { "recovery 3" })]
    [TestCase(new[] { 0.0, 3, 4, 0, 5 }, new string[0])]
    public async Task ThirdWingsAsync(double[] draws, string[] expected)
    {
        this.Use<ThirdWingsCrafting>();
        var special = new[] { Stats.FullyRecoverManaAfterHitChance, Stats.FullyRecoverHealthAfterHitChance, Stats.DefenseIgnoreChance, Stats.FullyReflectDamageAfterHitChance }
            .Select(x => ModelBuilder.Option(ItemOptionTypes.Wing, x, 0.05f, (1, 0.03f), (2, 0.05f))).ToList();
        var names = new Dictionary<ItemOption, string>
        {
            [this._damage] = "damage", [this._defense] = "defense", [this._recovery] = "recovery",
            [special[0]] = "mana", [special[1]] = "health", [special[2]] = "ignore", [special[3]] = "reflect",
        };
        var item = await this.MakeAsync(draws, this.WithOptions(this.Kind(12, 36, 7), [this._recovery, this._damage, this._defense, .. special])).ConfigureAwait(false);
        Assert.That(item.ItemOptions.Select(x => $"{names[x.ItemOption!]} {x.Level}"), Is.EqualTo(expected));
        Assert.That(this.Random.Draws, Has.Count.EqualTo(draws.Length));
    }

    /// <summary>The Feather of Condor has no options, so nothing is drawn for them.</summary>
    [Test]
    public async Task FeatherAsync()
    {
        this.Use<ThirdWingsCrafting>();
        var item = await this.MakeAsync([0], this.Kind(13, 53)).ConfigureAwait(false);
        Assert.That((item.ItemOptions.Count, this.Random.Draws.Count), Is.EqualTo((0, 1)));
    }

    /// <summary>A Dinorant can get up to two different options.</summary>
    /// <param name="draws">The draws.</param>
    /// <param name="options">The indexes of the options.</param>
    [TestCase(new[] { 0.0, 31 }, new int[0])]
    [TestCase(new[] { 0.0, 30, 2, 21 }, new[] { 2 })]
    [TestCase(new[] { 0.0, 30, 2, 20, 0 }, new[] { 2, 0 })]
    [TestCase(new[] { 0.0, 30, 2, 20, 2 }, new[] { 2 })]
    public async Task DinorantAsync(double[] draws, int[] options)
    {
        this.Use<DinorantCrafting>();
        var possible = Enumerable.Range(0, 3).Select(_ => ModelBuilder.Option(ItemOptionTypes.Option)).ToArray();
        var item = await this.MakeAsync(draws, this.WithOptions(this.Kind(13, 3, 8), possible)).ConfigureAwait(false);
        Assert.That(item.ItemOptions.Select(x => Array.IndexOf(possible, x.ItemOption)), Is.EqualTo(options));
    }

    /// <summary>A damaged Horn of Uniria isn't good enough.</summary>
    /// <param name="durability">Its durability.</param>
    /// <param name="result">The result.</param>
    [TestCase(255, "preview 3 100% 0")]
    [TestCase(254, "preview - 0% 0")]
    public async Task DamagedUniriaAsync(double durability, string result)
    {
        this.Use<DinorantCrafting>();
        var (uniria, chaos) = (this.Kind(13, 2, 8), this.Kind(12, 15));
        this.Require(uniria, x => (x.MinimumAmount, x.MaximumAmount) = (10, 10));
        this.Require(chaos);
        for (byte i = 0; i < 9; i++)
        {
            await this.PutAsync(i, uniria, durability: 255).ConfigureAwait(false);
        }

        await this.PutAsync(9, uniria, durability: durability).ConfigureAwait(false);
        await this.PutAsync(10, chaos).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo(result));
    }

    /// <summary>A Dark Horse gets all its options without a draw.</summary>
    [Test]
    public async Task DarkHorseAsync()
    {
        this.Use<DarkHorseCrafting>();
        var options = new[] { ModelBuilder.Option(ItemOptionTypes.DarkHorse, Stats.DefenseBase, 1, (1, 1f), (2, 2f)), ModelBuilder.Option(ItemOptionTypes.DarkHorse) };
        var item = await this.MakeAsync([0], this.WithOptions(this.Kind(13, 4, 8), [.. options, this._damage])).ConfigureAwait(false);
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { ((IncreasableItemOption)options[0], 1), (options[1], 0) }));
        Assert.That(this.Random.Draws, Has.Count.EqualTo(1));
    }

    private Model.ItemDefinition Priced(Model.ItemDefinition definition, long price)
    {
        definition.PriceDefinition = new Model.ItemPriceDefinition { Id = Guid.NewGuid(), CraftingReferencePrice = price };
        return definition;
    }

    private Model.ItemDefinition WithOptions(Model.ItemDefinition definition, params Model.IncreasableItemOption[] options)
    {
        definition.PossibleItemOptions.Add(ModelBuilder.Options(options));
        definition.Skill = new Model.Skill { Id = Guid.NewGuid() };
        return definition;
    }

    /// <summary>Makes an item with a certain success.</summary>
    private async Task<Model.Item> MakeAsync(double[] draws, Model.ItemDefinition result)
    {
        var jewel = this.Kind(12, 15);
        this.Require(jewel);
        this.Give(result);
        await this.OpenAsync(draws).ConfigureAwait(false);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Has.One.EqualTo("mix Success 0 +0"));
        return (Model.Item)this.Left.Single();
    }
}
