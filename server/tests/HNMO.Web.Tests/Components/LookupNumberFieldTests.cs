// <copyright file="LookupNumberFieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ItemDefinition = HNMO.Persistence.BasicModel.ItemDefinition;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>Tests of the chooser for settings which store only a number, and of the pictures and the search behind it.</summary>
[TestFixture]
public sealed class LookupNumberFieldTests
{
    private CultureInfo _culture = null!;

    /// <summary>Remembers the language.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>The host sees the name and the picture; the number is only in the tooltip.</summary>
    [Test]
    public void ShowsTheNameAndThePictureInsteadOfTheNumber()
    {
        using var ctx = CreateContext();
        var cut = Render(ctx, GamePictureKind.Npc, 450);

        Assert.That(cut.Find(".lookup-number__name").TextContent, Does.Contain("Cherry Blossom Spirit").And.Not.Contain("450"));
        Assert.That(cut.FindAll(".game-picture__cell"), Has.Count.EqualTo(1));
        Assert.That(cut.Find(".lookup-number__value").GetAttribute("title"), Does.Contain("450"));
    }

    /// <summary>An unknown number of old settings is named as unknown and nothing is stored by looking at it.</summary>
    [Test]
    public void AnUnknownNumberIsShownAsUnknownAndStays()
    {
        using var ctx = CreateContext();
        var stored = new List<int>();
        var cut = Render(ctx, GamePictureKind.Npc, 9999, stored);
        Assert.That(cut.Find(".lookup-number__name").TextContent, Does.Contain("Unknown in this season"));

        cut.Find(".lookup-number__value").Click();
        cut.Find(".lookup-number__dialog button").Click();

        Assert.That(cut.FindAll(".lookup-number__dialog"), Is.Empty);
        Assert.That(stored, Is.Empty);
    }

    /// <summary>The search finds the English and the Vietnamese name, also without accents.</summary>
    /// <param name="search">The search text.</param>
    [TestCase("blossom")]
    [TestCase("Hoa Đào")]
    [TestCase("hoa dao")]
    public void TheSearchFindsBothLanguages(string search)
    {
        using var ctx = CreateContext();
        var stored = new List<int>();
        var cut = Render(ctx, GamePictureKind.Npc, 1, stored);
        cut.Find(".lookup-number__value").Click();
        cut.Find(".lookup-number__search").Input(search);

        var choice = cut.FindAll(".lookup-number__choice");
        Assert.That(choice, Has.Count.EqualTo(1));
        choice[0].Click();
        Assert.That(stored, Is.EqualTo(new[] { 450 }));
        Assert.That(cut.FindAll(".lookup-number__dialog"), Is.Empty);
    }

    /// <summary>Only what the season uses can be chosen, and monsters aren't offered as NPCs.</summary>
    [Test]
    public void OffersOnlyWhatTheSeasonHas()
    {
        using var ctx = CreateContext();
        var npcs = Render(ctx, GamePictureKind.Npc, 1);
        npcs.Find(".lookup-number__value").Click();
        Assert.That(npcs.FindAll(".lookup-number__choice").Select(c => c.TextContent), Has.Exactly(1).Contains("Cherry Blossom Spirit"));
        Assert.That(npcs.FindAll(".lookup-number__choice"), Has.Count.EqualTo(1), "a switched off NPC or a monster is offered");

        var monsters = Render(ctx, GamePictureKind.Monster, 3);
        monsters.Find(".lookup-number__value").Click();
        Assert.That(monsters.FindAll(".lookup-number__choice"), Has.Count.EqualTo(1));
        Assert.That(monsters.Find(".lookup-number__choice").TextContent, Does.Contain("Spider"));
    }

    /// <summary>The Shared Host has no game data: the numbers are shown and can be typed, and nothing is called unknown.</summary>
    [Test]
    [NonParallelizable]
    public void WithoutGameDataTheNumbersAreTyped()
    {
        var previous = Environment.GetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName, "shared");
        try
        {
            using var ctx = CreateContext();
            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
            ctx.Services.AddSingleton(source.Object);
            var stored = new List<string>();
            var cut = ctx.Render<LookupNumberField>(p => p
                .Add(f => f.Kind, GamePictureKind.Item)
                .Add(f => f.Group, 14)
                .Add(f => f.Number, 13)
                .Add(f => f.Chosen, choice => stored.Add($"{choice.Group}/{choice.Number}")));
            Assert.That(cut.Find(".lookup-number__name").TextContent, Does.Contain("14").And.Contain("13").And.Not.Contain("Unknown"));

            cut.Find(".lookup-number__value").Click();
            cut.FindAll(".lookup-number__typed input")[1].Change("9999");
            cut.Find(".lookup-number__typed button").Click();
            Assert.That(stored, Is.Empty, "a number which no item can have is taken");

            cut.FindAll(".lookup-number__typed input")[0].Change("12");
            cut.FindAll(".lookup-number__typed input")[1].Change("15");
            cut.Find(".lookup-number__typed button").Click();
            Assert.That(stored, Is.EqualTo(new[] { "12/15" }));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HNMO.Interfaces.HnmoHostModeParser.EnvironmentVariableName, previous);
        }
    }

    /// <summary>Items are first shown by group, and a choice stores the group and the number.</summary>
    [Test]
    public void ItemsAreGroupedAndStoreGroupAndNumber()
    {
        using var ctx = CreateContext();
        var stored = new List<string>();
        var cut = ctx.Render<LookupNumberField>(p => p
            .Add(c => c.Kind, GamePictureKind.Item).Add(c => c.Group, 14).Add(c => c.Number, 13)
            .Add(c => c.GroupChanged, EventCallback.Factory.Create<int>(this, value => stored.Add($"group {value}")))
            .Add(c => c.NumberChanged, EventCallback.Factory.Create<int>(this, value => stored.Add($"number {value}"))));
        Assert.That(cut.Find(".lookup-number__name").TextContent, Does.Contain("Jewel of Bless"));

        cut.Find(".lookup-number__value").Click();
        Assert.That(cut.FindAll(".lookup-number__choice"), Has.Count.EqualTo(2), "one button for each group");
        cut.FindAll(".lookup-number__choice")[0].Click();
        cut.Find(".lookup-number__choice").Click();

        Assert.That(stored, Is.EqualTo(new[] { "group 0", "number 1" }));
    }

    /// <summary>A number with a meaning of its own is shown in words and can be chosen.</summary>
    [Test]
    public void ASpecialNumberIsShownInWords()
    {
        using var ctx = CreateContext();
        var stored = new List<int>();
        var cut = Render(ctx, GamePictureKind.Monster, 0, stored, 0, "Any monster");
        Assert.That(cut.Find(".lookup-number__name").TextContent, Is.EqualTo("Any monster"));

        var other = Render(ctx, GamePictureKind.Monster, 3, stored, 0, "Any monster");
        other.Find(".lookup-number__value").Click();
        other.FindAll(".lookup-number__choice").Single(c => c.TextContent.Contains("Any monster")).Click();
        Assert.That(stored, Is.EqualTo(new[] { 0 }));
    }

    /// <summary>The lists of the pictures belong to their sheets.</summary>
    [Test]
    public void ThePictureListsFitTheSheets()
    {
        Assert.That(GamePictureSheets.Find(GamePictureKind.Monster, 0), Is.EqualTo((0, 0)));
        Assert.That(GamePictureSheets.Find(GamePictureKind.Npc, 450), Is.Not.Null);
        Assert.That(GamePictureSheets.Find(GamePictureKind.Skill, 1), Is.Not.Null);
        Assert.That(GamePictureSheets.Find(GamePictureKind.Map, 0), Is.Not.Null);
        Assert.That(GamePictureSheets.Find(GamePictureKind.Monster, 99999), Is.Null);
    }

    /// <summary>Every map of Classic 0.97d, Season 6.3, Arena, and Season 9 has a small map picture or is in the known exceptions.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryMapInAllFourSeasonsHasPictureOrKnownExceptionAsync()
    {
        var exceptions = new HashSet<int> { 5 }; // Exile: Data/World6 lacks .obj, height, light, and tile textures.

        var classicProvider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.Version097d.DataInitialization(
            classicProvider,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var classicCtx = classicProvider.CreateNewContext();
        var classicConfig = (await classicCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var classicMaps = classicConfig.Maps.Where(m => m.IsActive).Select(m => (int)m.Number).Distinct().ToList();

        var s6Provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(
            s6Provider,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var s6Ctx = s6Provider.CreateNewContext();
        var s6Config = (await s6Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var s6AndArenaMaps = s6Config.Maps.Select(m => (int)m.Number).Distinct().ToList();
        var s9Maps = s6AndArenaMaps.Concat([91, 92, 95, 96, 97, 98, 99, 100, 101, 102]).Distinct().ToList();

        var imgDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            NUnit.Framework.TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "src", "Web", "Shared", "wwwroot", "img", "game"));
        Assert.That(System.IO.Directory.Exists(imgDir), Is.True, $"Expected image directory at {imgDir}");

        foreach (var (season, maps) in new (string, List<int>)[]
        {
            ("Classic 0.97d", classicMaps),
            ("Season 6.3", s6AndArenaMaps),
            ("Arena", s6AndArenaMaps),
            ("Season 9", s9Maps),
        })
        {
            foreach (var mapNumber in maps)
            {
                if (exceptions.Contains(mapNumber))
                {
                    Assert.That(GamePictureSheets.MapFileNumber(mapNumber), Is.Null, $"{season} exception map {mapNumber} should not have a picture.");
                    continue;
                }

                var fileNumber = GamePictureSheets.MapFileNumber(mapNumber);
                Assert.That(fileNumber, Is.Not.Null, $"{season} map {mapNumber} is missing from maps.list.");
                var filePath = System.IO.Path.Combine(imgDir, $"map_{fileNumber}.webp");
                Assert.That(System.IO.File.Exists(filePath), Is.True, $"{season} map {mapNumber} points to missing file {filePath}.");
                Assert.That(new System.IO.FileInfo(filePath).Length, Is.LessThan(120 * 1024), $"{filePath} exceeds 120 KB.");
            }
        }

        Assert.That(GamePictureSheets.MapFileNumber(12), Is.EqualTo(11));
        Assert.That(GamePictureSheets.MapFileNumber(92), Is.EqualTo(91));
    }

    /// <summary>The existing lookups find Vietnamese names too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheExistingLookupFindsVietnameseNamesAsync()
    {
        var controller = new EnumerableLookupController(CreateConfiguration().Monsters);
        var found = await controller.GetSuggestionsAsync<DataModel.Configuration.MonsterDefinition>("tinh linh", null).ConfigureAwait(false);
        Assert.That(found.Select(monster => monster.Number), Is.EqualTo(new short[] { 450 }));
    }

    private static IRenderedComponent<LookupNumberField> Render(BunitContext ctx, GamePictureKind kind, int number, List<int>? stored = null, int? special = null, string specialText = "") =>
        ctx.Render<LookupNumberField>(p => p
            .Add(c => c.Kind, kind).Add(c => c.Number, number).Add(c => c.SpecialNumber, special).Add(c => c.SpecialText, specialText)
            .Add(c => c.NumberChanged, EventCallback.Factory.Create<int>(new object(), value => stored?.Add(value))));

    private static BunitContext CreateContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(CreateConfiguration());
        ctx.Services.AddSingleton(source.Object);
        return ctx;
    }

    private static GameConfiguration CreateConfiguration()
    {
        var configuration = new Persistence.BasicModel.GameConfiguration();
        configuration.Monsters.Add(new MonsterDefinition { Number = 450, Designation = "Cherry Blossom Spirit||vi=Tinh Linh Hoa Đào", ObjectKind = NpcObjectKind.PassiveNpc });
        configuration.Monsters.Add(new MonsterDefinition { Number = 478, Designation = "Delgado", ObjectKind = NpcObjectKind.PassiveNpc, IsActive = false });
        configuration.Monsters.Add(new MonsterDefinition { Number = 3, Designation = "Spider||vi=Nhện", ObjectKind = NpcObjectKind.Monster });
        configuration.Items.Add(new ItemDefinition { Group = 0, Number = 1, Name = "Short Sword" });
        configuration.Items.Add(new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" });
        return configuration;
    }
}
