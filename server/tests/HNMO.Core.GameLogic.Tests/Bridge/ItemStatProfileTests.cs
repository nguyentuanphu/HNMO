// <copyright file="ItemStatProfileTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bridge;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using static ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how the profile of an item and the default one become the settings of the rules.</summary>
[TestFixture]
internal class ItemStatProfileTests
{
    private readonly Model.GameConfiguration _configuration = new() { ExcellentDropLevelBonus = 25, AncientDropLevelBonus = 30 };

    /// <summary>Removes the profiles.</summary>
    [SetUp]
    public void SetUp() => this._configuration.ItemStatProfiles.Clear();

    /// <summary>The formula of a bonus (IF-TERM-01 to IF-TERM-05), and the states without one.</summary>
    /// <param name="times">The factor.</param>
    /// <param name="add">The number to add.</param>
    /// <param name="divisor">The divisor of the drop level.</param>
    /// <param name="value">The value.</param>
    /// <param name="dropLevel">The drop level.</param>
    /// <param name="expected">The expected bonus.</param>
    [TestCase(25, 5, 0, 100, 80, 36)]
    [TestCase(0, 5, 40, 100, 110, 7)]
    [TestCase(12, 4, 5, 50, 72, 26)]
    [TestCase(25, 5, 0, 100, 0, 5)]
    [TestCase(2_000_000_000, 100, 0, 2_000_000_000, 1, int.MaxValue)]
    [TestCase(-2_000_000_000, 100, 0, 2_000_000_000, 1, int.MinValue)]
    [TestCase(25, 5, 0, -100, 80, -26)]
    [TestCase(25, 5, -7, 100, 80, 25)]
    public void BonusIsCalculated(int times, int add, int divisor, int value, int dropLevel, int expected)
        => Assert.That(new ItemStatTermPart(times, add, divisor).Compute(value, dropLevel), Is.EqualTo(expected));

    /// <summary>Without a default profile, the built-in numbers count.</summary>
    [Test]
    public void BuiltInSettings()
    {
        var settings = this.Get(null);
        Assert.That(settings.Requirements, Is.EqualTo(ItemRequirementProfile.Default));
        var weapon = new ItemStatTermPart(25, 5, 0);
        var rise = new BaseBonusTerms(weapon, new ItemStatTermPart(0, 2, 60));
        Assert.That(settings.Bonuses, Is.EqualTo(new BonusProfile
        {
            ArmorDefense = new(new ItemStatTermPart(12, 4, 5), new ItemStatTermPart(3, 2, 30)),
            ShieldDefenseRate = new(weapon, null),
            ShieldDefense = new(null, new ItemStatTermPart(20, 2, 0), true),
            WeaponDamage = new(weapon, new ItemStatTermPart(0, 5, 40)),
            StaffRise = rise,
            ScepterRise = rise,
            BookRise = rise,
        }));
    }

    /// <summary>The built-in numbers also fill the parts which the profile of an item doesn't write.</summary>
    [Test]
    public void BuiltInTermsAreOverlaid()
    {
        var terms = Terms(Stats.DefenseBase, excellentAdd: 10, ancientAdd: 20);
        terms.AncientState = ItemStatTermState.NotWritten;
        var profile = new Model.ItemStatProfile { Name = "armor" };
        profile.StatTerms.Add(terms);
        Assert.That(this.Get(profile).Bonuses.ArmorDefense, Is.EqualTo(new BaseBonusTerms(new ItemStatTermPart(0, 10, 0), new ItemStatTermPart(3, 2, 30))));
    }

    /// <summary>A stored default profile stands in place of all built-in terms and formulas, also if it's empty.</summary>
    [Test]
    public void EmptyDefaultProfile()
    {
        this.AddDefault();
        var settings = this.Get(null);
        Assert.That(settings.Bonuses, Is.EqualTo(new BonusProfile()));
        Assert.That((settings.Requirements.Strength, settings.Requirements.StrengthPerOptionLevel), Is.EqualTo(((RequirementFormula?)null, ItemRequirementProfile.Default.StrengthPerOptionLevel)));
    }

    /// <summary>The default profile is found by its whole name.</summary>
    [Test]
    public void OtherProfileIsNotTheDefault()
    {
        this._configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = ItemStatProfile.DefaultName + "2", LevelPerItemLevel = 99 });
        Assert.That(this.Get(null).Requirements, Is.EqualTo(ItemRequirementProfile.Default));
    }

    /// <summary>The bonuses of drop levels come from the configuration, and one switch from the kind of item.</summary>
    [Test]
    public void SettingsFromOtherPlaces()
    {
        var configuration = new Model.GameConfiguration { ExcellentDropLevelBonus = 26, AncientDropLevelBonus = 31 };
        var settings = new ResolvedItemStatProfile(configuration).Get(new Model.ItemDefinition { ExcellentRaisesLevel = false });
        Assert.That((settings.Requirements.ExcellentDropLevelBonus, settings.Requirements.AncientDropLevelBonus, settings.Requirements.ExcellentRaisesLevel), Is.EqualTo((26, 31, false)));
        Assert.That(settings.Bonuses.AncientDropLevelBonus, Is.EqualTo(31));
        Assert.That(new ResolvedItemStatProfile(configuration).Get(new Model.ItemDefinition()).Requirements.ExcellentRaisesLevel, Is.True);
    }

    /// <summary>A number of the profile comes before the one of the default profile, also if it's 0.</summary>
    [Test]
    public void ProfileComesBeforeTheDefault()
    {
        this._configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = "other", LevelPerItemLevel = 99 });
        this._configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = "default", LevelPerItemLevel = 4, ExcellentLevelAdd = 20, StrengthPerOptionLevel = 4 });
        Assert.That(Numbers(this.Get(null)), Is.EqualTo((4, 20, 4)));
        Assert.That(Numbers(this.Get(new Model.ItemStatProfile { Name = "armor", StrengthPerOptionLevel = 5, ExcellentLevelAdd = 0 })), Is.EqualTo((4, 0, 5)));

        static (int LevelPerItemLevel, int ExcellentLevelAdd, int StrengthPerOptionLevel) Numbers(ItemStatSettings settings)
            => (settings.Requirements.LevelPerItemLevel, settings.Requirements.ExcellentLevelAdd, settings.Requirements.StrengthPerOptionLevel);
    }

    /// <summary>Each formula of the profile comes before the one of the default profile. Without both, the value stays.</summary>
    [Test]
    public void FormulasAreOverlaid()
    {
        var standard = this.AddDefault();
        standard.RequirementFormulas.Add(Formula(Stats.TotalStrength, 20, 3, 3));
        standard.RequirementFormulas.Add(Formula(Stats.TotalEnergyRequirementValue, 20, 3, 4));
        standard.RequirementFormulas.Add(Formula(Stats.TotalAgility, 21, 3, 3));
        var book = new Model.ItemStatProfile { Name = "book" };
        book.RequirementFormulas.Add(Formula(Stats.TotalEnergy, 20, 1, 3));
        var keeping = Formula(Stats.TotalAgility, 1, 2, 3);
        keeping.KeepBase = true;
        book.RequirementFormulas.Add(keeping);
        var byLevel = Formula(Stats.TotalLeadership, 1, 2, 3);
        byLevel.LevelRequirementBasis = true;
        book.RequirementFormulas.Add(byLevel);

        var settings = this.Get(book).Requirements;
        Assert.That((settings.Strength, settings.Energy, settings.Agility, settings.Vitality), Is.EqualTo((new RequirementFormula(20, 3, 3), new RequirementFormula(20, 1, 3), (RequirementFormula?)null, (RequirementFormula?)null)));
        Assert.That(settings.Leadership, Is.EqualTo(new RequirementFormula(1, 2, 3) { UsesLevelRequirement = true }));
        Assert.That(this.Get(null).Requirements.Energy, Is.EqualTo(new RequirementFormula(20, 3, 4)));
        Assert.That(this.Get(null).Requirements.Agility, Is.EqualTo(new RequirementFormula(21, 3, 3)));
    }

    /// <summary>IF-REQ-01 and IF-REQ-02 with stored items.</summary>
    [Test]
    public void RequirementsOfStoredItems()
    {
        var standard = this.AddDefault();
        standard.RequirementFormulas.Add(Formula(Stats.TotalStrength, 20, 3, 3));
        var armor = Definition(3);
        (armor.DropLevel, armor.StatProfile) = (52, new Model.ItemStatProfile { Name = "armor", StrengthPerOptionLevel = 5 });
        armor.Requirements.Add(Requirement(Stats.TotalStrengthRequirementValue, 80));
        Assert.That(this.GetRequirement(Item(armor, 13, (Option(ItemOptionTypes.Excellent), 0), (Option(ItemOptionTypes.Option, Stats.DefenseBase, 4), 4))), Is.EqualTo(318));

        var profile = new Model.ItemStatProfile { Name = "book" };
        profile.RequirementFormulas.Add(Formula(Stats.TotalEnergy, 20, 1, 3));
        var book = Definition(0);
        (book.DropLevel, book.StatProfile) = (40, profile);
        book.Requirements.Add(Requirement(Stats.TotalEnergyRequirementValue, 60));
        Assert.That(this.GetRequirement(Item(book, 9)), Is.EqualTo(108));
    }

    /// <summary>The terms belong to the values of the item.</summary>
    [Test]
    public void TermsBelongToTheirValues()
    {
        var profile = new Model.ItemStatProfile();
        AttributeDefinition[] attributes = [Stats.DefenseBase, Stats.DefenseRatePvm, Stats.DefenseShield, Stats.MinimumPhysBaseDmgByWeapon, Stats.StaffRise, Stats.ScepterRise, Stats.BookRise];
        for (var i = 0; i < attributes.Length; i++)
        {
            profile.StatTerms.Add(Terms(attributes[i], excellentAdd: 10 + i, ancientAdd: 20 + i));
        }

        profile.StatTerms.Single(x => x.Attribute == Stats.StaffRise).AncientAfterLevelBonus = true;
        var bonuses = this.Get(profile).Bonuses;
        BaseBonusTerms[] all = [bonuses.ArmorDefense, bonuses.ShieldDefenseRate, bonuses.ShieldDefense, bonuses.WeaponDamage, bonuses.StaffRise, bonuses.ScepterRise, bonuses.BookRise];
        Assert.That(all.Select(x => x.Excellent!.Compute(0, 0)), Is.EqualTo(Enumerable.Range(10, 7)));
        Assert.That(all.Select(x => x.Ancient!.Compute(0, 0)), Is.EqualTo(Enumerable.Range(20, 7)));
        Assert.That(all.Select(x => x.AncientCountsLevelBonus), Is.EqualTo(new[] { false, false, false, false, true, false, false }));
    }

    /// <summary>Each part of the terms is overlaid by itself: a part which isn't written comes from the default profile, and one can be switched off.</summary>
    /// <param name="excellent">The state of the excellent part.</param>
    /// <param name="ancient">The state of the ancient part.</param>
    /// <param name="expectedExcellent">The expected excellent bonus.</param>
    /// <param name="expectedAncient">The expected ancient bonus.</param>
    /// <param name="countsLevelBonus">Whether the ancient part counts the level bonus. Only the default profile says so.</param>
    [TestCase(ItemStatTermState.NotWritten, ItemStatTermState.NotWritten, 1, 2, true)]
    [TestCase(ItemStatTermState.Values, ItemStatTermState.NotWritten, 10, 2, true)]
    [TestCase(ItemStatTermState.NotWritten, ItemStatTermState.Values, 1, 20, false)]
    [TestCase(ItemStatTermState.None, ItemStatTermState.Values, null, 20, false)]
    [TestCase(ItemStatTermState.Values, ItemStatTermState.None, 10, null, false)]
    public void PartsOfTermsAreOverlaid(ItemStatTermState excellent, ItemStatTermState ancient, int? expectedExcellent, int? expectedAncient, bool countsLevelBonus)
    {
        var ofDefault = Terms(Stats.DefenseBase, excellentAdd: 1, ancientAdd: 2);
        ofDefault.AncientAfterLevelBonus = true;
        this.AddDefault().StatTerms.Add(ofDefault);
        var profile = new Model.ItemStatProfile();
        var terms = Terms(Stats.DefenseBase, excellentAdd: 10, ancientAdd: 20);
        (terms.ExcellentState, terms.AncientState) = (excellent, ancient);
        profile.StatTerms.Add(terms);

        var result = this.Get(profile).Bonuses.ArmorDefense;
        Assert.That((result.Excellent?.Compute(0, 0), result.Ancient?.Compute(0, 0), result.AncientCountsLevelBonus), Is.EqualTo((expectedExcellent, expectedAncient, countsLevelBonus)));
    }

    /// <summary>All numbers of a term are used.</summary>
    [Test]
    public void NumbersOfTermsAreUsed()
    {
        var terms = Terms(Stats.DefenseBase, excellentAdd: 4, ancientAdd: 5);
        (terms.ExcellentTimes, terms.ExcellentDropLevelDivisor, terms.AncientTimes, terms.AncientDropLevelDivisor) = (12, 5, 25, 40);
        var profile = new Model.ItemStatProfile();
        profile.StatTerms.Add(terms);
        var result = this.Get(profile).Bonuses.ArmorDefense;
        Assert.That(result.Excellent!.Compute(50, 72), Is.EqualTo(8 + 4 + 14));
        Assert.That(result.Ancient!.Compute(100, 80), Is.EqualTo(31 + 5 + 2));
    }

    private static Model.ItemRequirementFormula Formula(AttributeDefinition attribute, int add, int levelWeight, int percent)
        => new() { Id = Guid.NewGuid(), Attribute = Stored(attribute), Add = add, LevelWeight = levelWeight, Percent = percent };

    private static Model.ItemStatTerms Terms(AttributeDefinition attribute, int excellentAdd, int ancientAdd) => new()
    {
        Id = Guid.NewGuid(),
        Attribute = Stored(attribute),
        ExcellentState = ItemStatTermState.Values,
        ExcellentAdd = excellentAdd,
        AncientState = ItemStatTermState.Values,
        AncientAdd = ancientAdd,
    };

    private int GetRequirement(Model.Item item)
    {
        var settings = new ResolvedItemStatProfile(this._configuration);
        var facts = new ItemFacts(item, settings);
        return ItemRequirements.GetValue(facts, facts.Requirements.Single(), settings.Get(item.Definition!).Requirements);
    }

    private Model.ItemStatProfile AddDefault()
    {
        var result = new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = ItemStatProfile.DefaultName };
        this._configuration.ItemStatProfiles.Add(result);
        return result;
    }

    private ItemStatSettings Get(Model.ItemStatProfile? profile) => new ResolvedItemStatProfile(this._configuration).Get(new Model.ItemDefinition { StatProfile = profile });
}
