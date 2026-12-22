// <copyright file="ItemPowerUpFactoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bridge;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using static ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what stored items, sets and combinations add to the attributes.</summary>
[TestFixture]
internal class ItemPowerUpFactoryTests
{
    private readonly Model.GameConfiguration _configuration = new();

    private ItemPowerUpFactory _factory = null!;

    /// <summary>Makes a new factory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._configuration.ItemOptionCombinationBonuses.Clear();
        this._factory = new(this._configuration, new ResolvedItemStatProfile(this._configuration));
    }

    /// <summary>The value of the first entry for the level is added to the base value.</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The expected value.</param>
    [TestCase(0, 20)]
    [TestCase(9, 51)]
    [TestCase(10, 20)]
    public void BaseValues(byte level, float expected)
    {
        var definition = Definition(3);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.DefenseBase, 20, (9, 31), (9, 99), (15, 60)));
        definition.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition { Id = Guid.NewGuid(), BaseValue = 5 });
        this.Verify(Item(definition, level), (Stats.DefenseBase, expected, AggregateType.AddRaw));
    }

    /// <summary>The built-in bonuses of excellent and ancient armor (defense 30, drop level 72).</summary>
    [Test]
    public void BuiltInBonusesOfArmor()
    {
        var definition = Definition(3);
        (definition.DropLevel, definition.Durability) = (72, 200);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.DefenseBase, 30));
        var item = Item(definition, 0, (Option(ItemOptionTypes.Excellent), 0));
        this.Verify(item, (Stats.DefenseBase, 30, AggregateType.AddRaw), (Stats.DefenseBase, 23, AggregateType.AddRaw));
        item.ItemSetGroups.Add(Set([definition], Option(ItemOptionTypes.AncientOption)).Items.Single());
        this.Verify(item, (Stats.DefenseBase, 30, AggregateType.AddRaw), (Stats.DefenseBase, 23, AggregateType.AddRaw), (Stats.DefenseBase, 6, AggregateType.AddRaw));
    }

    /// <summary>An item without a kind gives nothing, neither by itself nor for a set.</summary>
    [Test]
    public void ItemWithoutAKind()
    {
        var item = new Model.Item { Id = Guid.NewGuid(), Durability = 40 };
        Assert.That(this._factory.GetPowerUps(item, Attributes()), Is.Empty);
        Assert.That(this.GetSetValues(item), Is.Empty);
    }

    /// <summary>How a base value is added is stored too.</summary>
    [Test]
    public void AggregateTypeOfBaseValues()
    {
        var definition = Definition(8);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.AttackDamageIncrease, 1.3f));
        definition.BasePowerUpAttributes.Single().AggregateType = AggregateType.Multiplicate;
        this.Verify(Item(definition), (Stats.AttackDamageIncrease, 1.3f, AggregateType.Multiplicate));
    }

    /// <summary>The level of the option decides, or the level of the item.</summary>
    [Test]
    public void OptionsWithLevels()
    {
        var byItem = Option(ItemOptionTypes.HarmonyOption, Stats.DefenseFinal, 1, (3, 13), (9, 19));
        byItem.LevelType = LevelType.ItemLevel;
        this.Verify(
            Item(Definition(3), 9, (Option(ItemOptionTypes.Option, Stats.DefenseBase, 4, (2, 8), (3, 12)), 3), (byItem, 3), (Option(ItemOptionTypes.Luck, Stats.CriticalDamageChance, 0.05f), 0)),
            (Stats.DefenseBase, 12, AggregateType.AddRaw),
            (Stats.DefenseFinal, 19, AggregateType.AddRaw),
            (Stats.CriticalDamageChance, 0.05f, AggregateType.AddRaw));
    }

    /// <summary>An option gives nothing if the item level is too low, or if the entry of its level has no boost.</summary>
    [Test]
    public void OptionsWithoutEffect()
    {
        var tooHigh = Option(ItemOptionTypes.HarmonyOption, Stats.DefenseFinal, 1, (2, 13));
        tooHigh.LevelDependentOptions.Single().RequiredItemLevel = 10;
        var withoutBoost = Option(ItemOptionTypes.HarmonyOption, Stats.DefenseFinal, 1, (2, 13));
        withoutBoost.LevelDependentOptions.Single().PowerUpDefinition!.Boost = null;
        this.Verify(Item(Definition(3), 9, (tooHigh, 2), (withoutBoost, 2), (Option(ItemOptionTypes.Luck), 0)));
        this.Verify(Item(Definition(3), 10, (tooHigh, 2)), (Stats.DefenseFinal, 13, AggregateType.AddRaw));
    }

    /// <summary>A worn-out item weakens the additional option and the ancient bonus only.</summary>
    /// <param name="type">The type of the option.</param>
    /// <param name="isWeakened">If set to <c>true</c>, the option gets weaker.</param>
    [TestCase(nameof(ItemOptionTypes.Option), true)]
    [TestCase(nameof(ItemOptionTypes.AncientBonus), true)]
    [TestCase(nameof(ItemOptionTypes.Luck), false)]
    [TestCase(nameof(ItemOptionTypes.Excellent), false)]
    [TestCase(nameof(ItemOptionTypes.Wing), false)]
    [TestCase(nameof(ItemOptionTypes.HarmonyOption), false)]
    [TestCase(nameof(ItemOptionTypes.SocketOption), false)]
    [TestCase(nameof(ItemOptionTypes.GuardianOption), false)]
    public void DurabilityOfOptions(string type, bool isWeakened)
    {
        var item = Item(Definition(3), 0, (Option(GetType(type), Stats.DefenseFinal, 100), 1));
        item.Durability = 1;
        Assert.That(this._factory.GetPowerUps(item, Attributes()).Single().Element.Value, isWeakened ? Is.LessThan(100) : Is.EqualTo(100));
    }

    /// <summary>Only the damage of an excellent pendant is added at the end.</summary>
    /// <param name="type">The type of the option.</param>
    /// <param name="expected">How the damage is added.</param>
    [TestCase(nameof(ItemOptionTypes.Excellent), AggregateType.AddFinal)]
    [TestCase(nameof(ItemOptionTypes.SocketOption), AggregateType.AddRaw)]
    public void DamageOfAPendant(string type, AggregateType expected)
    {
        var item = Item(Definition(EquipmentSlots.PendantSlot), 0, (Option(GetType(type), Stats.PhysicalBaseDmg, 20), 1));
        item.ItemSlot = EquipmentSlots.PendantSlot;
        this.Verify(item, (Stats.PhysicalBaseDmg, 20, expected));
    }

    /// <summary>How the value of an option is added is stored too.</summary>
    [Test]
    public void AggregateTypeOfOptions()
    {
        var option = Option(ItemOptionTypes.Excellent);
        option.PowerUpDefinition = PowerUp(Stats.MaximumHealth, 1.04f, AggregateType.Multiplicate);
        this.Verify(Item(Definition(3), 0, (option, 0)), (Stats.MaximumHealth, 1.04f, AggregateType.Multiplicate));
    }

    /// <summary>A value which follows another attribute is kept.</summary>
    [Test]
    public void OptionsWithRelatedValues()
    {
        var option = Option(ItemOptionTypes.Excellent, Stats.MaximumHealth, 0);
        option.PowerUpDefinition!.Boost!.RelatedValues.Add(new Model.AttributeRelationship
        {
            Id = Guid.NewGuid(),
            InputAttribute = Stored(Stats.TotalVitality),
            TargetAttribute = Stored(Stats.MaximumHealth),
            InputOperand = 0.5f,
            InputOperator = InputOperator.Multiply,
        });
        this.Verify(Item(Definition(3), 0, (option, 0)), (Stats.MaximumHealth, 50, AggregateType.AddRaw));
    }

    /// <summary>The bonuses of an excellent item come from its profile.</summary>
    [Test]
    public void BonusesOfTheProfile()
    {
        var definition = Definition(3);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.DefenseBase, 50));
        definition.DropLevel = 72;
        var profile = new Model.ItemStatProfile { Id = Guid.NewGuid() };
        profile.StatTerms.Add(new Model.ItemStatTerms { Id = Guid.NewGuid(), Attribute = Stored(Stats.DefenseBase), ExcellentState = ItemStatTermState.Values, ExcellentTimes = 12, ExcellentAdd = 4, ExcellentDropLevelDivisor = 5 });
        definition.StatProfile = profile;
        this.Verify(Item(definition, 0, (Option(ItemOptionTypes.Excellent), 0)), (Stats.DefenseBase, 50, AggregateType.AddRaw), (Stats.DefenseBase, 26, AggregateType.AddRaw));
    }

    /// <summary>A part of an ancient set gives its first options by number, and the whole set gives all.</summary>
    /// <param name="worn">The number of worn items.</param>
    /// <param name="expected">The expected values.</param>
    [TestCase(1, new float[0])]
    [TestCase(2, new[] { 1f })]
    [TestCase(3, new[] { 1f, 2f })]
    [TestCase(4, new[] { 4f, 3f, 2f, 1f })]
    public void AncientSets(int worn, float[] expected)
    {
        Model.ItemDefinition[] definitions = [Definition(2), Definition(3), Definition(4), Definition(5)];
        var options = Enumerable.Range(1, 4).Select(x => Option(ItemOptionTypes.AncientOption, Stats.TotalStrength, x)).Reverse().ToArray();
        var set = Set(definitions, options);
        for (var i = 0; i < 4; i++)
        {
            options[i].Number = 4 - i;
        }

        var items = definitions.Select(x => Item(x)).ToArray();
        for (var i = 0; i < worn; i++)
        {
            items[i].ItemSetGroups.Add(set.Items.ElementAt(i));
        }

        Assert.That(this.GetSetValues(items), Is.EqualTo(expected), "The other items are worn, but not part of the set.");
        Array.ForEach(items, x => x.Durability = 0);
        Assert.That(this.GetSetValues(items), Is.Empty);
    }

    /// <summary>An armor set counts for all items which can belong to it, from its level on.</summary>
    [Test]
    public void ArmorSets()
    {
        Model.ItemDefinition[] definitions = [Definition(2), Definition(3)];
        var set = Set(definitions, Option(ItemOptionTypes.Option, Stats.DefenseBase, 1.05f));
        (set.AlwaysApplies, set.SetLevel) = (true, 10);
        var higher = Set(definitions, Option(ItemOptionTypes.Option, Stats.DefenseBase, 1.1f));
        (higher.AlwaysApplies, higher.SetLevel) = (true, 11);
        Assert.That(this.GetSetValues(Item(definitions[0], 10), Item(definitions[1], 11)), Is.EqualTo(new[] { 1.05f, 7f }));
        Assert.That(this.GetSetValues(Item(definitions[0], 11), Item(definitions[1], 11)), Is.EqualTo(new[] { 1.1f, 7f }));
        Assert.That(this.GetSetValues(Item(definitions[0], 9), Item(definitions[1], 11)), Is.Empty);
        set.AlwaysApplies = higher.AlwaysApplies = false;
        Assert.That(this.GetSetValues(Item(definitions[0], 11), Item(definitions[1], 11)), Is.Empty);
    }

    /// <summary>Two items of the same kind can count once.</summary>
    /// <param name="countDistinct">If set to <c>true</c>, they do.</param>
    /// <param name="expected">The expected number of values.</param>
    [TestCase(false, 2)]
    [TestCase(true, 0)]
    public void EqualItemsOfASet(bool countDistinct, int expected)
    {
        var ring = Definition(10, 11);
        var set = Set([ring, Definition(9)], Option(ItemOptionTypes.AncientOption, Stats.TotalStrength, 1), Option(ItemOptionTypes.AncientOption, Stats.TotalStrength, 2));
        set.CountDistinct = countDistinct;
        Model.Item[] items = [Item(ring), Item(ring)];
        Array.ForEach(items, x => x.ItemSetGroups.Add(set.Items.First()));
        Assert.That(this.GetSetValues(items), Has.Length.EqualTo(expected));
    }

    /// <summary>A set without options, and an option without an effect, give nothing.</summary>
    [Test]
    public void SetsWithoutEffects()
    {
        var definition = Definition(3);
        var item = Item(definition);
        item.ItemSetGroups.Add(Set([definition], Option(ItemOptionTypes.AncientOption)).Items.Single());
        var empty = Set([definition]);
        empty.Options = null;
        item.ItemSetGroups.Add(empty.Items.Single());
        item.ItemSetGroups.Add(new Model.ItemOfItemSet { Id = Guid.NewGuid() });
        Assert.That(this.GetSetValues(item), Is.Empty);
    }

    /// <summary>Combinations count the options of all worn items by type and sub type.</summary>
    /// <param name="appliesMultipleTimes">If set to <c>true</c>, the bonus can be given several times.</param>
    /// <param name="expected">The expected values.</param>
    [TestCase(false, new[] { 10f })]
    [TestCase(true, new[] { 10f, 10f })]
    public void Combinations(bool appliesMultipleTimes, float[] expected)
    {
        var bonus = new Model.ItemOptionCombinationBonus { Id = Guid.NewGuid(), AppliesMultipleTimes = appliesMultipleTimes, Bonus = PowerUp(Stats.DefenseBase, 10) };
        bonus.Requirements.Add(new Model.CombinationBonusRequirement { Id = Guid.NewGuid(), OptionType = Stored(ItemOptionTypes.SocketOption), SubOptionType = 1, MinimumCount = 2 });
        bonus.Requirements.Add(new Model.CombinationBonusRequirement { Id = Guid.NewGuid(), OptionType = Stored(ItemOptionTypes.SocketOption), SubOptionType = 2 });
        this._configuration.ItemOptionCombinationBonuses.Add(bonus);
        this._configuration.ItemOptionCombinationBonuses.Add(new Model.ItemOptionCombinationBonus { Id = Guid.NewGuid() });

        var items = new[] { Item(Definition(2), 0, Sockets(1, 1, 2)), Item(Definition(3), 0, Sockets(1, 2, 1)) };
        Assert.That(this.GetSetValues(items), Is.EqualTo(expected));
        items[1].Durability = 0;
        Assert.That(this.GetSetValues(items), Is.EqualTo(new[] { 10f }));
        items[0].ItemOptions.Remove(items[0].ItemOptions.Last());
        Assert.That(this.GetSetValues(items), Is.Empty);

        static (IncreasableItemOption Option, int Level)[] Sockets(params int[] types) => [.. types.Select(x =>
        {
            var option = Option(ItemOptionTypes.SocketOption);
            option.SubOptionType = x;
            return ((IncreasableItemOption)option, 1);
        })];
    }

    private static Model.ItemOptionType Stored(ItemOptionType type) => new() { Id = type.Id };

    private static ItemOptionType GetType(string name) => (ItemOptionType)typeof(ItemOptionTypes).GetProperty(name)!.GetValue(null)!;

    private static AttributeDefinition Stored(AttributeDefinition attribute) => ModelBuilder.Stored(attribute);

    private static AttributeSystem Attributes() => new([new StatAttribute(Stats.TotalVitality, 100), new StatAttribute(Stats.ArmorSetDefenseBonus, 7)], [], []);

    private void Verify(Model.Item item, params (AttributeDefinition Target, float Value, AggregateType Type)[] expected)
        => Assert.That(this._factory.GetPowerUps(item, Attributes()).Select(x => (x.Target.Id, x.Element.Value, x.Element.AggregateType)), Is.EqualTo(expected.Select(x => (x.Target.Id, x.Value, x.Type))));

    private float[] GetSetValues(params Model.Item[] items) => [.. this._factory.GetSetPowerUps(items, Attributes()).Select(x => x.Element.Value)];
}
