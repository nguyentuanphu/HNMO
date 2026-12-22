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

    [Test]
    public void WellKnownTypesHaveTheirTexts()
    {
        var expected = new Dictionary<string, (string? Name, string? Description)>
        {
            ["Excellent"] = ("Excellent Option", null),
            ["Wing"] = ("Wing Option", null),
            ["Luck"] = ("Luck (Critical Damage Chance 5%)", null),
            ["Option"] = ("Option", null),
            ["HarmonyOption"] = ("Jewel of Harmony Option", null),
            ["AncientOption"] = ("Ancient Option", null),
            ["AncientBonus"] = ("Ancient Bonus Option", null),
            ["GuardianOption"] = ("Guardian Option", "This option is added by the chaos machine with a jewel of guardian on level 380 items."),
            ["SocketOption"] = ("Socket Option", null),
            ["SocketBonusOption"] = ("Socket Bonus Option", null),
            ["BlueFenrir"] = ("Blue Fenrir Option", null),
            ["BlackFenrir"] = ("Black Fenrir Option", null),
            ["GoldFenrir"] = ("Gold Fenrir Option", null),
            ["DarkHorse"] = ("Dark Horse Option", null),
        };
        var types = typeof(ItemOptionTypes).GetProperties().ToDictionary(x => x.Name, x => (ItemOptionType)x.GetValue(null)!);

        Assert.That(types.ToDictionary(x => x.Key, x => (x.Value.Name.Value, x.Value.Description.Value)), Is.EquivalentTo(expected));
        Assert.That(ItemOptionTypes.Excellent.ToString(), Is.EqualTo("Excellent Option"));
        Assert.That(new ItemOptionType().ToString(), Is.Empty);
    }

    /// <summary>DM-031, also with different visibility.</summary>
    [Test]
    public void TypesAreEqualByTheirId()
    {
        var type = new ItemOptionType { Id = ItemOptionTypes.Excellent.Id, Name = "Excellent Option", IsVisible = true };
        var same = new ItemOptionType { Id = ItemOptionTypes.Excellent.Id, Name = "Other Label", Description = "Other text" };
        var other = new ItemOptionType { Id = ItemOptionTypes.Luck.Id, Name = "Excellent Option", IsVisible = true };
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
        var type = new ItemOptionType { Name = "Luck" };

        Assert.That(new ItemOption { OptionType = type, PowerUpDefinition = new TestPowerUp("5 Chance"), Number = 3 }.ToString(), Is.EqualTo("Luck: 5 Chance (3)"));
        Assert.That(new ItemOption { OptionType = type }.ToString(), Is.EqualTo("Luck:  (0)"));
    }

    [Test]
    public void IncreasableOptionShowsItsFirstEffect()
    {
        var option = new TestOption((3, "12 Defense"), (1, null), (2, "8 Defense")) { OptionType = new ItemOptionType { Name = "Option" }, Number = 1 };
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

    /// <summary>The names follow the current culture. The space stays when a name is missing.</summary>
    [Test]
    [SetCulture("vi-VN")]
    public void ItemOfSetIsNamedByItsParts()
    {
        var part = new ItemOfItemSet { ItemSetGroup = new() { Name = "Hyon" }, ItemDefinition = new() { Name = "Blade||vi=Kiếm" } };
        Assert.That(part.Name, Is.EqualTo("Hyon Kiếm"));
        part.ItemDefinition = null;
        Assert.That(part.Name, Is.EqualTo("Hyon "));
    }

    [Test]
    public void OptionDefinitionShowsItsName()
    {
        Assert.That(new ItemOptionDefinition { Name = "Luck" }.ToString(), Is.EqualTo("Luck"));
        Assert.That(new ItemOptionDefinition().ToString(), Is.Empty);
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
