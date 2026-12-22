// <copyright file="ItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the serial number of items and taking over the values of another item.
/// </summary>
[TestFixture]
internal class ItemTests
{
    private static readonly string[] KeptProperties =
    [
        nameof(Item.ItemSlot),
        nameof(Item.StorePrice),
        nameof(Item.StorePriceItemDefinition),
        nameof(Item.StorePriceCoinType),
    ];

    /// <summary>DM-025.</summary>
    /// <param name="serial">The serial number before.</param>
    /// <param name="isKept">Whether it stays.</param>
    [TestCase(null, false)]
    [TestCase("00000000-0000-0000-0000-000000000000", false)]
    [TestCase("0193ec00-1111-7000-8000-222233334444", true)]
    public void ItemGetsOneSerial(string? serial, bool isKept)
    {
        var before = serial is null ? (Guid?)null : Guid.Parse(serial);
        var item = new Item { Serial = before };
        var result = item.EnsureSerial();

        Assert.That(result, Is.Not.EqualTo(Guid.Empty));
        Assert.That(result == before, Is.EqualTo(isKept));
        Assert.That(item.Serial, Is.EqualTo(result));
        Assert.That(item.EnsureSerial(), Is.EqualTo(result));
    }

    [Test]
    public void SerialsDiffer()
    {
        Assert.That(Enumerable.Range(0, 100).Select(_ => new Item().EnsureSerial()), Is.Unique);
    }

    /// <summary>DM-026.</summary>
    [Test]
    public void AssigningKeepsSlotAndStorePrice()
    {
        var definition = new ItemDefinition();
        var target = new TestItem { ItemSlot = 15, StorePrice = 50000, StorePriceCoinType = CashShopCoinType.WCoinC };
        var source = new TestItem
        {
            Definition = definition,
            ItemSlot = 3,
            Level = 13,
            Durability = 120.5,
            HasSkill = true,
            SocketCount = 3,
            PetExperience = 4200,
            PentagramElement = 2,
            PentagramErrtels = "221=2=0:1||||",
            StorePrice = 99999,
        };

        target.AssignValues(source);

        Assert.That(target.ItemSlot, Is.EqualTo(15));
        Assert.That(target.Definition, Is.SameAs(definition));
        Assert.That(target.Level, Is.EqualTo(13));
        Assert.That(target.Durability, Is.EqualTo(120.5));
        Assert.That(target.HasSkill, Is.True);
        Assert.That(target.SocketCount, Is.EqualTo(3));
        Assert.That(target.PetExperience, Is.EqualTo(4200));
        Assert.That(target.PentagramElement, Is.EqualTo(2));
        Assert.That(target.PentagramErrtels, Is.EqualTo("221=2=0:1||||"));
        Assert.That(target.StorePrice, Is.EqualTo(50000));
        Assert.That(target.StorePriceCoinType, Is.EqualTo(CashShopCoinType.WCoinC));
    }

    [Test]
    public void AssigningTakesOverEveryOtherProperty()
    {
        var input = new Random(21);
        var properties = typeof(Item).GetProperties().Where(x => x.SetMethod is { IsPublic: true }).ToList();
        for (var i = 0; i < 200; i++)
        {
            var target = CreateItem(input);
            var source = CreateItem(input);
            var before = properties.ToDictionary(x => x.Name, x => x.GetValue(target));

            target.AssignValues(source);

            foreach (var property in properties)
            {
                var expected = KeptProperties.Contains(property.Name) ? before[property.Name] : property.GetValue(source);
                Assert.That(property.GetValue(target), Is.EqualTo(expected), property.Name);
            }
        }
    }

    [Test]
    public void AssigningCopiesOptionsAndSharesSets()
    {
        var target = new TestItem();
        target.ItemOptions.Add(new());
        target.ItemOptions.Add(new());
        target.ItemSetGroups.Add(new());
        var source = new TestItem();
        source.ItemOptions.Add(new() { ItemOption = new(), Level = 3, Index = 1 });
        source.ItemSetGroups.Add(new());
        source.ItemSetGroups.Add(new());

        target.AssignValues(source);

        var copy = target.ItemOptions.Single();
        var original = source.ItemOptions.Single();
        Assert.That(copy, Is.Not.SameAs(original));
        Assert.That(copy.ItemOption, Is.SameAs(original.ItemOption));
        Assert.That((copy.Level, copy.Index), Is.EqualTo((3, 1)));
        Assert.That(target.ItemSetGroups, Is.EqualTo(source.ItemSetGroups));
    }

    [Test]
    public void AssigningKeepsTheOrderOfTheOptions()
    {
        var source = new TestItem();
        int[] levels = [2, 5, 1, 4];
        Array.ForEach(levels, x => source.ItemOptions.Add(new() { Level = x }));
        var target = new TestItem();

        target.AssignValues(source);

        Assert.That(target.ItemOptions.Select(x => x.Level), Is.EqualTo(levels));
    }

    /// <summary>DM-027. Each collection is decided on its own.</summary>
    /// <param name="hasOptions">Whether the other item has an option.</param>
    /// <param name="hasSets">Whether the other item belongs to a set.</param>
    [Test]
    public void AssigningNothingKeepsOptionsAndSets([Values] bool hasOptions, [Values] bool hasSets)
    {
        var target = new TestItem();
        ItemOptionLink[] options = [new(), new()];
        var set = new ItemOfItemSet();
        Array.ForEach(options, target.ItemOptions.Add);
        target.ItemSetGroups.Add(set);
        var source = new TestItem();
        if (hasOptions)
        {
            source.ItemOptions.Add(new());
        }

        if (hasSets)
        {
            source.ItemSetGroups.Add(new());
        }

        target.AssignValues(source);

        Assert.That(target.ItemOptions.SequenceEqual(options), Is.EqualTo(!hasOptions));
        Assert.That(target.ItemOptions, Has.Count.EqualTo(hasOptions ? 1 : 2));
        Assert.That(target.ItemSetGroups.Contains(set), Is.EqualTo(!hasSets));
        Assert.That(target.ItemSetGroups, Has.Count.EqualTo(1));
    }

    [Test]
    public void AssigningFromItemWithoutCollectionsKeepsThem()
    {
        var target = new TestItem();
        target.ItemOptions.Add(new());
        target.ItemSetGroups.Add(new());

        target.AssignValues(new Item { Level = 4 });

        Assert.That(target.Level, Is.EqualTo(4));
        Assert.That(target.ItemOptions, Has.Count.EqualTo(1));
        Assert.That(target.ItemSetGroups, Has.Count.EqualTo(1));
    }

    [Test]
    public void InheritedItemsDecideHowOptionsAreCopied()
    {
        var target = new ItemWithOwnLinks();
        var source = new TestItem();
        source.ItemOptions.Add(new() { Level = 2 });

        target.AssignValues(source);

        Assert.That(target.ItemOptions.Single(), Is.TypeOf<OwnLink>().And.Property(nameof(ItemOptionLink.Level)).EqualTo(2));
    }

    /// <summary>DM-033, except for the clone and the 5 slots of a pentagram. This project does not split the text.</summary>
    /// <param name="errtels">The text of a pentagram or errtel.</param>
    [TestCase("0:1,1:3,2:5")]
    [TestCase("221=1=0:1,1:2|231=1=0:3|||")]
    public void PentagramTextIsTakenOverAsItIs(string errtels)
    {
        var target = new TestItem();
        target.AssignValues(new TestItem { PentagramElement = 1, PentagramErrtels = errtels });

        Assert.That(target.PentagramElement, Is.EqualTo(1));
        Assert.That(target.PentagramErrtels, Is.EqualTo(errtels));
    }

    private static TestItem CreateItem(Random input) => new()
    {
        ItemSlot = (byte)input.Next(256),
        Definition = new(),
        Durability = input.NextDouble() * 255,
        Level = (byte)input.Next(16),
        HasSkill = input.Next(2) == 0,
        SocketCount = input.Next(6),
        StorePrice = input.Next(3) == 0 ? null : input.Next(),
        StorePriceItemDefinition = input.Next(3) == 0 ? null : new(),
        StorePriceCoinType = input.Next(3) == 0 ? null : (CashShopCoinType)input.Next(3),
        PetExperience = input.Next(),
        Serial = input.Next(3) == 0 ? null : Guid.NewGuid(),
        PentagramElement = (byte)input.Next(6),
        PentagramErrtels = input.Next(3) == 0 ? null : input.Next().ToString(),
    };

    private class OwnLink : ItemOptionLink;

    private class ItemWithOwnLinks : TestItem
    {
        protected override ItemOptionLink CloneItemOptionLink(ItemOptionLink link)
        {
            var copy = new OwnLink();
            copy.AssignValues(link);
            return copy;
        }
    }
}
