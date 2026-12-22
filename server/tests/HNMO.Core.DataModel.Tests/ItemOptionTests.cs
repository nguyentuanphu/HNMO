// <copyright file="ItemOptionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the types of options, their texts and their links to items.
/// </summary>
[TestFixture]
internal class ItemOptionTests
{
    /// <summary>The ids are stored in the databases.</summary>
    [Test]
    public void WellKnownTypesHaveTheirIds()
    {
        var expected = new Dictionary<string, (string Id, bool IsVisible)>
        {
            ["Excellent"] = ("6487c498-58e0-48e5-b409-35d7598313fc", true),
            ["Wing"] = ("55cb57a7-4fc6-47bb-9fee-84e6c4ebce95", false),
            ["Luck"] = ("3e3e9be8-4e16-4f27-a7cf-986d48454d76", false),
            ["Option"] = ("f193f91e-86d7-4456-add8-a3667e731303", false),
            ["HarmonyOption"] = ("0ca234f0-4a0f-4fa1-8e07-cfb89c1ec94f", false),
            ["AncientOption"] = ("436d820f-6d50-429d-af63-bb0f59567dd1", true),
            ["AncientBonus"] = ("5e2c10ef-e580-48d5-a48b-0ffcd0678966", false),
            ["GuardianOption"] = ("4aa95715-1ed3-453d-8d1d-093b281416ca", false),
            ["SocketOption"] = ("aab309d3-cd97-4f77-ae1b-e9f904102502", false),
            ["SocketBonusOption"] = ("43da2c68-d6e1-4b94-adb1-8864d92f8fb9", false),
            ["BlueFenrir"] = ("c3ed45bc-5713-494d-a8c8-dc4afae56223", true),
            ["BlackFenrir"] = ("ed978695-bd3e-46ea-86d8-f8c30ea99b50", true),
            ["GoldFenrir"] = ("78e6db0b-ac53-454c-956f-cd2b5467856e", true),
            ["DarkHorse"] = ("d2295c44-e458-40f8-8555-87cfd9626616", true),
        };
        var types = typeof(ItemOptionTypes).GetProperties().ToDictionary(x => x.Name, x => (ItemOptionType)x.GetValue(null)!);

        Assert.That(types.ToDictionary(x => x.Key, x => (x.Value.Id.ToString(), x.Value.IsVisible)), Is.EquivalentTo(expected));
    }

    [Test]
    public void WellKnownTypesAreFixedInstances()
    {
        foreach (var property in typeof(ItemOptionTypes).GetProperties())
        {
            Assert.That(property.GetValue(null), Is.SameAs(property.GetValue(null)), property.Name);
        }
    }

    /// <summary>The properties are still missing. This test starts to compare each of them as soon as it exists.</summary>
    /// <param name="propertyName">The name of the property.</param>
    [TestCase("Name")]
    [TestCase("Description")]
    public void WellKnownTypesHaveTheirTexts(string propertyName)
    {
        var expected = new Dictionary<string, (string Name, string Description)>
        {
            ["Excellent"] = ("Excellent Option", string.Empty),
            ["Wing"] = ("Wing Option", string.Empty),
            ["Luck"] = ("Luck (Critical Damage Chance 5%)", string.Empty),
            ["Option"] = ("Option", string.Empty),
            ["HarmonyOption"] = ("Jewel of Harmony Option", string.Empty),
            ["AncientOption"] = ("Ancient Option", string.Empty),
            ["AncientBonus"] = ("Ancient Bonus Option", string.Empty),
            ["GuardianOption"] = ("Guardian Option", "This option is added by the chaos machine with a jewel of guardian on level 380 items."),
            ["SocketOption"] = ("Socket Option", string.Empty),
            ["SocketBonusOption"] = ("Socket Bonus Option", string.Empty),
            ["BlueFenrir"] = ("Blue Fenrir Option", string.Empty),
            ["BlackFenrir"] = ("Black Fenrir Option", string.Empty),
            ["GoldFenrir"] = ("Gold Fenrir Option", string.Empty),
            ["DarkHorse"] = ("Dark Horse Option", string.Empty),
        };
        var types = typeof(ItemOptionTypes).GetProperties().ToDictionary(x => x.Name, x => x.GetValue(null)!);
        Assert.That(types.Keys, Is.EquivalentTo(expected.Keys));

        if (typeof(ItemOptionType).GetProperty(propertyName) is { } text)
        {
            var actual = types.ToDictionary(x => x.Key, x => text.GetValue(x.Value)?.ToString() ?? string.Empty);
            Assert.That(actual, Is.EquivalentTo(expected.ToDictionary(x => x.Key, x => propertyName == "Name" ? x.Value.Name : x.Value.Description)));
        }
    }

    /// <summary>DM-031. The names of the vector are still missing, so the types differ in their visibility instead.</summary>
    [Test]
    public void TypesAreEqualByTheirId()
    {
        var type = new ItemOptionType { Id = ItemOptionTypes.Excellent.Id, IsVisible = true };
        var same = new TestOptionType("Other label") { Id = ItemOptionTypes.Excellent.Id };
        var other = new ItemOptionType { Id = ItemOptionTypes.Luck.Id, IsVisible = true };
        ItemOptionType? nothing = null;

        Assert.That(type.Equals(same) && same.Equals(type), Is.True);
        Assert.That(type == same, Is.True);
        Assert.That(type != same, Is.False);
        Assert.That(type.GetHashCode(), Is.EqualTo(same.GetHashCode()));
        Assert.That(type.Equals(other), Is.False);
        Assert.That(type == other, Is.False);
        Assert.That(type != other, Is.True);
        Assert.That(nothing == null, Is.True);
        Assert.That(nothing != null, Is.False);
        Assert.That(type == nothing, Is.False);
        Assert.That(nothing == type, Is.False);
        Assert.That(nothing != type, Is.True);
        Assert.That(type.Equals(nothing), Is.False);
        Assert.That(type.Equals(type.Id), Is.False);
    }

    /// <summary>DM-032.</summary>
    /// <param name="level">The level of the link.</param>
    /// <param name="level2Text">The effect at level 2.</param>
    /// <param name="baseText">The effect without level.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(2, "8 Defense", "4 Defense", "8 Defense")]
    [TestCase(1, "8 Defense", "4 Defense", "4 Defense")]
    [TestCase(3, "8 Defense", "4 Defense", "4 Defense")]
    [TestCase(2, null, "4 Defense", "4 Defense")]
    [TestCase(1, "8 Defense", null, "empty")]
    [TestCase(1, null, null, "empty")]
    public void LinkShowsTheEffectOfItsLevel(int level, string? level2Text, string? baseText, string expected)
    {
        foreach (var levelType in Enum.GetValues<LevelType>())
        {
            var option = new TestOption((2, level2Text)) { PowerUpDefinition = TestPowerUp.Create(baseText), LevelType = levelType };
            Assert.That(new ItemOptionLink { ItemOption = option, Level = level }.ToString(), Is.EqualTo(expected));
        }
    }

    [Test]
    public void LinkWithoutOptionIsEmpty()
    {
        Assert.That(new ItemOptionLink().ToString(), Is.EqualTo("empty"));
        Assert.That(new ItemOptionLink { ItemOption = new() }.ToString(), Is.EqualTo("empty"));
    }

    [Test]
    public void ClonedLinkIsIndependent()
    {
        var link = new ItemOptionLink { ItemOption = new(), Level = 4, Index = 2 };
        var clone = link.Clone();
        link.Level = 5;

        Assert.That(clone, Is.Not.SameAs(link));
        Assert.That(clone.ItemOption, Is.SameAs(link.ItemOption));
        Assert.That((clone.Level, clone.Index), Is.EqualTo((4, 2)));
    }

    [Test]
    public void OptionShowsTypeEffectAndNumber()
    {
        var type = new TestOptionType("Luck");

        Assert.That(new ItemOption { OptionType = type, PowerUpDefinition = new TestPowerUp("5 Chance"), Number = 3 }.ToString(), Is.EqualTo("Luck: 5 Chance (3)"));
        Assert.That(new ItemOption { OptionType = type }.ToString(), Is.EqualTo("Luck:  (0)"));
    }

    [Test]
    public void IncreasableOptionShowsItsFirstEffect()
    {
        var option = new TestOption((3, "12 Defense"), (1, null), (2, "8 Defense")) { OptionType = new TestOptionType("Option"), Number = 1 };
        Assert.That(option.ToString(), Is.EqualTo("Option: 8 Defense (1)"));

        option.PowerUpDefinition = new TestPowerUp("4 Defense");
        Assert.That(option.ToString(), Is.EqualTo("Option: 4 Defense (1)"));

        Assert.That(new TestOption((1, null)) { OptionType = option.OptionType }.ToString(), Is.EqualTo("Option:  (0)"));
        Assert.That(new IncreasableItemOption { OptionType = option.OptionType }.ToString(), Is.EqualTo("Option:  (0)"));
    }

    [Test]
    public void ItemOfSetShowsItsBonus()
    {
        Assert.That(new ItemOfItemSet { BonusOption = new() { PowerUpDefinition = new TestPowerUp("10 Strength") } }.ToString(), Is.EqualTo("10 Strength"));
        Assert.That(new ItemOfItemSet { BonusOption = new() }.ToString(), Is.Empty);
        Assert.That(new ItemOfItemSet().ToString(), Is.Empty);
    }

    [Test]
    public void LevelBonusTakesItsValues()
    {
        var bonus = new LevelBonus(9, 27.5f);
        Assert.That((bonus.Level, bonus.AdditionalValue), Is.EqualTo((9, 27.5f)));
    }

    [Test]
    public void StatProfileShowsItsName()
    {
        Assert.That(ItemStatProfile.DefaultName, Is.EqualTo("default"));
        Assert.That(new ItemStatProfile { Name = ItemStatProfile.DefaultName }.ToString(), Is.EqualTo("default"));
    }
}
