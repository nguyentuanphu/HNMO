// <copyright file="ItemTextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the names of items and their summaries.
/// </summary>
[TestFixture]
internal class ItemTextTests
{
    private const string BoxNames = "Box of Kundun+1;Box of Kundun+2;Box of Kundun+3";

    /// <summary>DM-028.</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The expected name.</param>
    [TestCase(0, "Box of Kundun+1")]
    [TestCase(2, "Box of Kundun+3")]
    [TestCase(3, BoxNames)]
    [TestCase(5, BoxNames)]
    public void NameCanDependOnTheLevel(byte level, string expected)
    {
        Assert.That(new ItemDefinition { Name = BoxNames }.GetNameForLevel(level), Is.EqualTo(expected));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void NameForLevelIsTranslated()
    {
        var definition = new ItemDefinition { Name = "a;b||vi=c;;d" };
        Assert.That(new byte[] { 0, 1, 2, 3 }.Select(definition.GetNameForLevel), Is.EqualTo(new[] { "c", string.Empty, "d", "c;;d" }));
        Assert.That(new ItemDefinition { Name = "a" }.GetNameForLevel(1), Is.EqualTo("a"));
        Assert.That(new ItemDefinition().GetNameForLevel(0), Is.Empty);
        Assert.That(new ItemDefinition { Name = "a||vi=" }.GetNameForLevel(0), Is.Empty);
    }

    [Test]
    [SetCulture("vi-VN")]
    public void DefinitionShowsNameNumbersAndSize()
    {
        var definition = new ItemDefinition { Name = "Blade||vi=Kiếm", Group = 7, Number = 1234, Width = 5, Height = 6 };
        Assert.That(definition.ToString(), Is.EqualTo("Kiếm (7, 1234) [5x6]"));
        Assert.That(new ItemDefinition().ToString(), Is.EqualTo(" (0, 0) [0x0]"));
    }

    /// <summary>DM-029, with the normal option first in the list.</summary>
    [Test]
    public void SummaryHasAFixedOrder()
    {
        var item = new TestItem
        {
            Definition = new() { Name = "Blade" },
            Level = 9,
            HasSkill = true,
            SocketCount = 2,
        };
        AddOption(item, ItemOptionTypes.Option, "16 Dmg");
        AddOption(item, ItemOptionTypes.Luck, "5% Luck");
        AddOption(item, ItemOptionTypes.Excellent, "10% Crit");
        item.ItemSetGroups.Add(new() { AncientSetDiscriminator = 1, ItemSetGroup = new() { Name = "Hyon" } });

        Assert.That(item.ToString(), Is.EqualTo("Slot 0: Excellent Hyon Blade+9+10% Crit+16 Dmg+Skill+Luck+2S"));
    }

    [Test]
    public void SummaryLeavesOutWhatIsMissing()
    {
        Assert.That(new TestItem { ItemSlot = 12 }.ToString(), Is.EqualTo("Slot 12: "));
        Assert.That(new TestItem { Definition = new() { Name = "a;b" }, Level = 1 }.ToString(), Is.EqualTo("Slot 0: b+1"));
    }

    [Test]
    public void OnlyTheNormalOptionMovesToTheEnd()
    {
        var item = new TestItem();
        AddOption(item, ItemOptionTypes.Option, "1");
        AddOption(item, ItemOptionTypes.Wing, "2");
        AddOption(item, null, "3");
        AddOption(item, ItemOptionTypes.Option, "4");
        AddOption(item, ItemOptionTypes.AncientOption, "5");
        AddOption(item, ItemOptionTypes.Wing, null);
        item.ItemOptions.Add(new());

        Assert.That(item.ToString(), Is.EqualTo("Slot 0: +2+3+5+1+4"));
    }

    /// <summary>The first ancient set decides, also when it has no name.</summary>
    [Test]
    public void OnlyTheFirstAncientSetIsNamed()
    {
        var item = new TestItem();
        item.ItemSetGroups.Add(new() { ItemSetGroup = new() { Name = "Normal" } });
        Assert.That(item.ToString(), Is.EqualTo("Slot 0: "));

        item.ItemSetGroups.Add(new() { AncientSetDiscriminator = 2, ItemSetGroup = new() { Name = "Second" } });
        item.ItemSetGroups.Add(new() { AncientSetDiscriminator = 1, ItemSetGroup = new() { Name = "Third" } });
        Assert.That(item.ToString(), Is.EqualTo("Slot 0: Second "));

        item.ItemSetGroups.ElementAt(1).ItemSetGroup = null;
        Assert.That(item.ToString(), Is.EqualTo("Slot 0: "));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void NamesOfOtherPartsAreTranslated()
    {
        var item = new TestItem();
        var set = new ItemSetGroup { Name = "Set A||vi=Bộ A" };
        item.ItemSetGroups.Add(new() { AncientSetDiscriminator = 1, ItemSetGroup = set });

        Assert.That(item.ToString(), Is.EqualTo("Slot 0: Bộ A "));
        Assert.That(new ItemOfItemSet { ItemSetGroup = set, ItemDefinition = new() { Name = "Blade||vi=Kiếm" } }.Name, Is.EqualTo("Bộ A Kiếm"));
        Assert.That(new ItemOptionDefinition { Name = "Luck||vi=May mắn" }.ToString(), Is.EqualTo("May mắn"));
        Assert.That(new ItemOptionType { Name = "Luck||vi=May mắn" }.ToString(), Is.EqualTo("May mắn"));
        Assert.That(new SkillEntry { Skill = new() { Name = "Skill A||vi=Kỹ năng A" } }.ToString(), Is.EqualTo("Kỹ năng A"));
        Assert.That(new SkillEntry { Skill = new() { Name = "Skill A||vi=Kỹ năng A" }, Level = 1 }.ToString(), Is.EqualTo("Kỹ năng A, Level: 1"));
    }

    [Test]
    public void SocketsAreOnlyNamedWhenThereAreSome()
    {
        var texts = new[] { -1, 0, 1 }.Select(count => new TestItem { SocketCount = count }.ToString());
        Assert.That(texts, Is.EqualTo(new[] { "Slot 0: ", "Slot 0: ", "Slot 0: +1S" }));
    }

    [Test]
    public void SpacesOfNamesByLevelStay()
    {
        var definition = new ItemDefinition { Name = "a ; b" };
        Assert.That(new byte[] { 0, 1 }.Select(definition.GetNameForLevel), Is.EqualTo(new[] { "a ", " b" }));
    }

    /// <summary>The level type decides whether the level of the item or of the link counts.</summary>
    /// <param name="levelType">The level type.</param>
    /// <param name="itemLevel">The level of the item.</param>
    /// <param name="linkLevel">The level of the link.</param>
    /// <param name="expected">The expected effect.</param>
    [TestCase(LevelType.ItemLevel, 1, 2, "one")]
    [TestCase(LevelType.OptionLevel, 1, 2, "two")]
    [TestCase(LevelType.ItemLevel, 4, 2, "base")]
    [TestCase(LevelType.OptionLevel, 1, 4, "base")]
    [TestCase(LevelType.OptionLevel, 1, 3, "base")]
    public void OptionShowsTheEffectOfItsLevel(LevelType levelType, byte itemLevel, int linkLevel, string expected)
    {
        var item = new TestItem { Level = itemLevel };
        var option = new TestOption((1, "one"), (2, "two"), (3, null), (1, "last")) { LevelType = levelType, PowerUpDefinition = new TestPowerUp("base") };
        item.ItemOptions.Add(new() { ItemOption = option, Level = linkLevel });

        Assert.That(item.ToString(), Is.EqualTo($"Slot 0: +{itemLevel}+{expected}"));
    }

    private static void AddOption(TestItem item, ItemOptionType? type, string? effect)
    {
        // Options are recognized by the id of their type.
        var copy = type is null ? null : new ItemOptionType { Id = type.Id };
        item.ItemOptions.Add(new() { ItemOption = new() { OptionType = copy, PowerUpDefinition = TestPowerUp.Create(effect) } });
    }
}
