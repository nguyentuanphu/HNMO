// <copyright file="AdminTooltipNamesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.BasicModel;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Components.ItemPicker;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Verifies AdminPanel and Shared tooltips display human-readable names rather than raw numbers or IDs.</summary>
[TestFixture]
public class AdminTooltipNamesTests
{
    private CultureInfo _culture = null!;

    /// <summary>Uses English texts by default.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>MapsField shows the map's human-readable name in its tooltip instead of "Map number {0}".</summary>
    [Test]
    public void MapsFieldTooltipShowsMapNameInsteadOfRawNumber()
    {
        var config = new GameConfiguration();
        config.Maps.Add(new GameMapDefinition { Number = 0, Name = "Lorencia" });

        var source = new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(source.Object);

        var cut = ctx.Render<MapsField>(p => p
            .Add(x => x.Label, "Maps")
            .Add(x => x.Maps, new List<short> { 0, 99 }));

        var chips = cut.FindAll(".maps-field__map");
        Assert.That(chips, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(chips[0].GetAttribute("title"), Is.EqualTo("Lorencia"));
            Assert.That(chips[0].GetAttribute("title"), Does.Not.Contain("Map number"));
            Assert.That(chips[1].GetAttribute("title"), Is.EqualTo("Unknown in this season"));
        });
    }

    /// <summary>ObjectsField shows item and monster/NPC names in its tooltip instead of raw group/number.</summary>
    [Test]
    public void ObjectsFieldTooltipShowsObjectNameInsteadOfRawNumbers()
    {
        var config = new GameConfiguration();
        config.Items.Add(new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" });
        config.Monsters.Add(new MonsterDefinition { Number = 240, Designation = "Safety Guardian" });

        var source = new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(source.Object);

        var itemField = ctx.Render<ObjectsField>(p => p
            .Add(x => x.Kind, GamePictureKind.Item)
            .Add(x => x.Objects, new List<(int Group, int Number)> { (14, 13) }));

        var npcField = ctx.Render<ObjectsField>(p => p
            .Add(x => x.Kind, GamePictureKind.Npc)
            .Add(x => x.Objects, new List<(int Group, int Number)> { (0, 240) }));

        Assert.Multiple(() =>
        {
            var itemTitle = itemField.Find(".objects-field__one").GetAttribute("title");
            Assert.That(itemTitle, Is.EqualTo("Jewel of Bless"));
            Assert.That(itemTitle, Does.Not.Contain("Item group"));

            var npcTitle = npcField.Find(".objects-field__one").GetAttribute("title");
            Assert.That(npcTitle, Is.EqualTo("Safety Guardian"));
            Assert.That(npcTitle, Does.Not.Contain("Number"));
        });
    }

    /// <summary>ItemPicker shows the item's human-readable name on the level line tooltip instead of "Group:Number".</summary>
    [Test]
    public void ItemPickerTooltipShowsItemNameInsteadOfGroupAndNumber()
    {
        var item = new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", DropLevel = 25 };

        using var ctx = new BunitContext();
        var cut = ctx.Render<ItemPicker>(p => p
            .Add(x => x.Definitions, new[] { item })
            .Add(x => x.Classes, Array.Empty<HNMO.DataModel.Configuration.CharacterClass>()));

        var smallTitle = cut.Find(".picker-add small[title]").GetAttribute("title");
        Assert.Multiple(() =>
        {
            Assert.That(smallTitle, Is.EqualTo("Jewel of Bless"));
            Assert.That(smallTitle, Does.Not.EqualTo("14:13"));
        });
    }

    /// <summary>The list of items puts the name in the language of the page first.</summary>
    /// <param name="language">The language of the page.</param>
    /// <param name="first">The name in bold letters.</param>
    /// <param name="second">The name below it.</param>
    [TestCase("en", "Jewel of Bless", "Ngọc Ước Nguyện")]
    [TestCase("vi", "Ngọc Ước Nguyện", "Jewel of Bless")]
    public void ItemPickerPutsTheNameOfThePagesLanguageFirst(string language, string first, string second)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var name = new LocalizedString("Jewel of Bless").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Ngọc Ước Nguyện");
            using var ctx = new BunitContext();
            var cut = ctx.Render<ItemPicker>(p => p
                .Add(x => x.Definitions, new[] { new ItemDefinition { Group = 14, Number = 13, Name = name } })
                .Add(x => x.Classes, Array.Empty<HNMO.DataModel.Configuration.CharacterClass>()));

            Assert.That(cut.Find(".picker-add strong").TextContent.Trim(), Is.EqualTo(first));
            Assert.That(cut.Find(".picker-add small").TextContent, Is.EqualTo(second));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
