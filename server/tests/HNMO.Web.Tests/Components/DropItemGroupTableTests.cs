// <copyright file="DropItemGroupTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.Globalization;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Web.AdminPanel.Components.ItemDrops;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="DropItemGroupTable"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DropItemGroupTableTests
{
    private BunitContext _context = null!;
    private (CultureInfo Culture, CultureInfo UiCulture) _previousCulture;

    /// <summary>
    /// Creates the test context.
    /// </summary>
    [SetUp]
    public void Setup()
    {
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._previousCulture = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>
    /// Disposes the test context.
    /// </summary>
    [TearDown]
    public void Teardown()
    {
        this._context.Dispose();
        (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = this._previousCulture;
    }

    /// <summary>
    /// A group which is not assigned to any map doesn't drop, so it's marked in the list.
    /// </summary>
    [Test]
    public void MarksGroupWhichIsNotAssignedToAnyMap()
    {
        var cut = this._context.Render<DropItemGroupTable>(parameters => parameters
            .Add(p => p.Groups, [CreateGroup()])
            .Add(p => p.Maps, [])
            .Add(p => p.WarnWhenUnassigned, true));

        Assert.That(cut.Markup, Does.Contain("Not assigned to any map"));
    }

    /// <summary>
    /// A group which is assigned to a map is not marked.
    /// </summary>
    [Test]
    public void DoesNotMarkGroupWhichIsAssignedToAMap()
    {
        var group = CreateGroup();
        var map = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Name = "Test Map" };
        map.DropItemGroups.Add(group);

        var cut = this._context.Render<DropItemGroupTable>(parameters => parameters
            .Add(p => p.Groups, [group])
            .Add(p => p.Maps, [map])
            .Add(p => p.WarnWhenUnassigned, true));

        Assert.That(cut.Markup, Does.Not.Contain("Not assigned to any map"));
    }

    /// <summary>
    /// The marker is only shown where it's requested, e.g. not in the list of monster drops.
    /// </summary>
    [Test]
    public void DoesNotMarkWithoutTheParameter()
    {
        var cut = this._context.Render<DropItemGroupTable>(parameters => parameters
            .Add(p => p.Groups, [CreateGroup()]));

        Assert.That(cut.Markup, Does.Not.Contain("Not assigned to any map"));
    }

    /// <summary>The line says how often what drops, and from which monsters.</summary>
    [Test]
    public void TheLineSaysWhatDrops()
    {
        var group = CreateGroup();
        group.PossibleItems.Add(new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Name = "Jewel of Soul", Group = 14, Number = 14 });
        group.PossibleItems.Add(new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Name = "Jewel of Bless", Group = 14, Number = 13 });
        group.MinimumMonsterLevel = 20;
        group.MaximumMonsterLevel = 60;

        Assert.That(this.Detail(group, maps: []), Is.EqualTo("50%: Jewel of Bless or Jewel of Soul. From monsters of level 20 to 60."));

        // The limits don't count for the groups of a monster itself.
        Assert.That(this.Detail(group, maps: null), Is.EqualTo("50%: Jewel of Bless or Jewel of Soul."));
    }

    /// <summary>A group without items says what the game chooses, or that nothing drops.</summary>
    /// <param name="type">What drops.</param>
    /// <param name="expected">The line.</param>
    [TestCase(SpecialItemType.None, "50%: nothing, because no item is chosen.")]
    [TestCase(SpecialItemType.Money, "50%: Zen.")]
    [TestCase(SpecialItemType.RandomItem, "50%: a random item which fits the monster's level.")]
    [TestCase(SpecialItemType.Ancient, "50%: a random Ancient item.")]
    public void AGroupWithoutItems(SpecialItemType type, string expected)
    {
        var group = CreateGroup();
        group.ItemType = type;
        group.ItemLevel = 5;
        Assert.That(this.Detail(group, maps: null), Is.EqualTo(expected));
    }

    /// <summary>A box says its level, what is in it and which level the player needs.</summary>
    [Test]
    public void ABoxSaysItsLevel()
    {
        var box = new BasicModel.ItemDropItemGroup { Id = Guid.NewGuid(), Description = "Box", Chance = 0.25, SourceItemLevel = 8, ItemType = SpecialItemType.Money, MoneyAmount = 1_000_000, RequiredCharacterLevel = 50 };
        Assert.That(this.Detail(box, null, isBox: true), Is.EqualTo("Box +8, 25%: 1 million Zen. The player needs level 50."));

        box.ItemType = SpecialItemType.None;
        box.RequiredCharacterLevel = 0;
        box.MinimumLevel = 7;
        box.MaximumLevel = 9;
        box.PossibleItems.Add(new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Name = "Kris" });
        Assert.That(this.Detail(box, null, isBox: true), Is.EqualTo("Box +8, 25%: Kris +7 to +9."));
    }

    private string Detail(DropItemGroup group, IEnumerable<GameMapDefinition>? maps, bool isBox = false) =>
        this._context.Render<DropItemGroupTable>(parameters => parameters
            .Add(p => p.Groups, [group])
            .Add(p => p.Maps, maps)
            .Add(p => p.IsItemBoxDrop, isBox)).Find(".edit-row__text small").TextContent;

    private static BasicModel.DropItemGroup CreateGroup()
    {
        return new BasicModel.DropItemGroup
        {
            Id = Guid.NewGuid(),
            Description = "Test group",
            Chance = 0.5,
            ItemType = SpecialItemType.None,
        };
    }
}
