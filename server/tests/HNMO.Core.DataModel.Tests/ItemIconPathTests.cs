// <copyright file="ItemIconPathTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Tests for the shared <see cref="ItemExtensions.BuildIconPath"/> and <see cref="ItemExtensions.GetIconPath"/> helpers.</summary>
[TestFixture]
internal sealed class ItemIconPathTests
{
    /// <summary>Verifies wing, mount, wearable mapping, non-wearable level, option suffixes, and leading slash.</summary>
    [Test]
    public void BuildMatchesEditorAndAuctionRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ItemExtensions.BuildIconPath(0, 14, 9, isWing: false, isWearable: true, hasAncient: false, hasExcellent: false), Is.EqualTo("item-icons/items/item_0_14_9.png"));
            Assert.That(ItemExtensions.BuildIconPath(0, 14, 10, isWing: false, isWearable: true, hasAncient: false, hasExcellent: true, leadingSlash: true), Is.EqualTo("/item-icons/items/item_0_14_9_e.png"));
            Assert.That(ItemExtensions.BuildIconPath(0, 14, 15, isWing: false, isWearable: true, hasAncient: true, hasExcellent: true, leadingSlash: true), Is.EqualTo("/item-icons/items/item_0_14_15_a.png"));
            Assert.That(ItemExtensions.BuildIconPath(12, 3, 15, isWing: true, isWearable: true, hasAncient: false, hasExcellent: true), Is.EqualTo("item-icons/items/item_12_3_0.png"));
            Assert.That(ItemExtensions.BuildIconPath(13, 37, 15, isWing: false, isWearable: true, hasAncient: false, hasExcellent: false), Is.EqualTo("item-icons/items/item_13_37_0.png"));
            Assert.That(ItemExtensions.BuildIconPath(14, 13, 7, isWing: false, isWearable: false, hasAncient: false, hasExcellent: false), Is.EqualTo("item-icons/items/item_14_13_7.png"));
        });
    }

    /// <summary>Verifies null definitions fall back to item_0_0_0.png and live items forward ancient/excellent flags.</summary>
    [Test]
    public void ForItemHandlesNullDefinitionAndOptions()
    {
        var empty = new Item();
        Assert.That(empty.GetIconPath(), Is.EqualTo("item-icons/items/item_0_0_0.png"));
        Assert.That(empty.GetIconPath(leadingSlash: true), Is.EqualTo("/item-icons/items/item_0_0_0.png"));

        var def = new ItemDefinition
        {
            Group = 0,
            Number = 14,
            ItemSlot = new ItemSlotType(),
        };
        var item = new TestItem { Definition = def, Level = 8 };
        item.ItemOptions.Add(new ItemOptionLink { ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.Excellent } });
        Assert.That(item.GetIconPath(), Is.EqualTo("item-icons/items/item_0_14_7_e.png"));
    }

    private sealed class TestItem : Item
    {
        public override ICollection<ItemOptionLink> ItemOptions { get; protected set; } = [];
    }
}
