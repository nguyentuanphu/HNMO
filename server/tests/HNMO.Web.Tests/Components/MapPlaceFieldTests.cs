// <copyright file="MapPlaceFieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.EasyForm;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using BasicMap = HNMO.Persistence.BasicModel.GameMapDefinition;
using BasicMonster = HNMO.Persistence.BasicModel.MonsterDefinition;
using BasicSpawn = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>Tests of the field which chooses a place on the picture of a map.</summary>
[TestFixture]
public sealed class MapPlaceFieldTests
{
    private const string ModulePath = "./_content/HNMO.Web.Shared/Components/EasyForm/MapPlaceField.razor.js";

    private CultureInfo _culture = null!;
    private BunitContext _context = null!;
    private JSRuntimeInvocationHandler<int[]?> _fieldAt = null!;
    private List<MapPlace> _stored = null!;

    /// <summary>Remembers the language and sets up a map with a wall, water, a hole and a safe zone.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._stored = [];
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        var module = this._context.JSInterop.SetupModule(ModulePath);
        module.Mode = JSRuntimeMode.Loose;
        this._fieldAt = module.Setup<int[]?>("fieldAt", _ => true);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(CreateConfiguration());
        this._context.Services.AddSingleton(source.Object);
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._culture;
    }

    /// <summary>The button names the map and the place, and shows a part of the map.</summary>
    [Test]
    public void ShowsThePlaceInWords()
    {
        var cut = this.Render(3, 30, 40);
        Assert.That(cut.Find(".map-place__name").TextContent, Is.EqualTo("Noria, 30 / 40"));
        Assert.That(cut.Find(".map-place__part img").GetAttribute("src"), Is.EqualTo("_content/HNMO.Web.Shared/img/game/map_3.webp"));
        Assert.That(cut.FindAll(".map-place__warning"), Is.Empty);
    }

    /// <summary>A map without a generated map picture falls back to the walkability PNG.</summary>
    [Test]
    public void ShowsTerrainFallbackWhenMapHasNoPicture()
    {
        var cut = this.Render(5, 30, 40);
        Assert.That(cut.Find(".map-place__part img").GetAttribute("src"), Does.StartWith("data:image/png"));
    }

    /// <summary>A click on the map stores the place at once, and the map stays open.</summary>
    [Test]
    public void AClickSetsThePlace()
    {
        var cut = this.Render(3, 30, 40);
        cut.Find(".map-place__value").Click();
        Assert.That(cut.Find(".map-place__map img").GetAttribute("src"), Is.EqualTo("_content/HNMO.Web.Shared/img/game/map_3.webp"));
        this.ClickField(cut, 50, 60);
        Assert.That(this._stored, Is.EqualTo(new[] { new MapPlace(50, 60) }));
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("Noria, 50 / 60").And.Contain("Free"));
    }

    /// <summary>A blocked place isn't taken, and the host reads why.</summary>
    /// <param name="language">The language.</param>
    /// <param name="x">The first number.</param>
    /// <param name="reason">A part of the reason.</param>
    [TestCase("en", 10, "There is a wall here")]
    [TestCase("en", 11, "There is water here")]
    [TestCase("en", 12, "There is no ground here")]
    [TestCase("vi", 10, "Chỗ này là tường")]
    [TestCase("vi", 11, "Chỗ này là nước")]
    [TestCase("vi", 12, "Chỗ này không có mặt đất")]
    public void ABlockedPlaceIsRefused(string language, int x, string reason)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this.Render(3, 30, 40);
        cut.Find(".map-place__value").Click();
        this.ClickField(cut, x, 10);
        Assert.That(cut.Find(".map-place__note").TextContent, Does.Contain(reason).And.Contain($"{x} / 10"));
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("30 / 40"), "the mark stays where it was");
        Assert.That(this._stored, Is.Empty);
    }

    /// <summary>Whether the safe zone can be chosen depends on the use.</summary>
    /// <param name="isAllowed">Whether it is allowed.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void TheSafeZoneDependsOnTheUse(bool isAllowed)
    {
        var cut = this.Render(3, 30, 40, p => p.Add(c => c.AllowSafeZone, isAllowed));
        cut.Find(".map-place__value").Click();
        this.ClickField(cut, 20, 20);
        Assert.That(this._stored, Has.Count.EqualTo(isAllowed ? 1 : 0));
        Assert.That(cut.FindAll(".map-place__note"), Has.Count.EqualTo(isAllowed ? 0 : 1));
    }

    /// <summary>The arrow keys move the mark by one field, with Shift by ten, and Enter takes the place.</summary>
    [Test]
    public void TheKeyboardChooses()
    {
        var cut = this.Render(3, 30, 40);
        cut.Find(".map-place__value").Click();
        Press(cut, "ArrowDown");
        Press(cut, "ArrowRight", true);
        Press(cut, "ArrowUp", true);
        Press(cut, "ArrowLeft");
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("21 / 49"));
        Assert.That(this._stored, Is.Empty, "moving alone stores nothing");

        Press(cut, "Enter");
        Assert.That(this._stored, Is.EqualTo(new[] { new MapPlace(21, 49) }));
        Assert.That(cut.FindAll(".map-place__dialog"), Is.Empty);
    }

    /// <summary>Enter on a blocked place says why, and Escape closes without a change.</summary>
    [Test]
    public void EnterRefusesABlockedPlaceAndEscapeCloses()
    {
        var cut = this.Render(3, 9, 10);
        cut.Find(".map-place__value").Click();
        Press(cut, "ArrowDown");
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("Blocked"));
        Press(cut, "Enter");
        Assert.That(cut.Find(".map-place__note").TextContent, Does.Contain("There is a wall here"));

        Press(cut, "Escape");
        Assert.That(cut.FindAll(".map-place__dialog"), Is.Empty);
        Assert.That(this._stored, Is.Empty);
    }

    /// <summary>The mark stops at the edge of the map.</summary>
    [Test]
    public void TheMarkStaysOnTheMap()
    {
        var cut = this.Render(3, 3, 255);
        cut.Find(".map-place__value").Click();
        Press(cut, "ArrowUp", true);
        Press(cut, "ArrowRight");
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("0 / 255"));
    }

    /// <summary>A stored place which is blocked is shown with a warning and stays, also when the map is opened and closed.</summary>
    /// <param name="language">The language.</param>
    /// <param name="warning">A part of the warning.</param>
    [TestCase("en", "The saved place stays")]
    [TestCase("vi", "Vị trí đã lưu được giữ")]
    public void AStoredBlockedPlaceStays(string language, string warning)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this.Render(3, 10, 10);
        Assert.That(cut.Find(".map-place__name").TextContent, Does.Contain("10 / 10"));
        Assert.That(cut.Find(".map-place__warning").TextContent, Does.Contain(warning));

        cut.Find(".map-place__value").Click();
        Press(cut, "Enter");
        Assert.That(cut.FindAll(".map-place__dialog"), Is.Empty);
        Assert.That(this._stored, Is.Empty);
    }

    /// <summary>A place on a map which this season doesn't have stays, and its numbers can still be typed.</summary>
    [Test]
    public void AnUnknownMapHasNoPicture()
    {
        var cut = this.Render(99, 7, 8);
        Assert.That(cut.Find(".map-place__name").TextContent, Is.EqualTo("Unknown in this season, 7 / 8"));
        Assert.That(cut.Find(".map-place__warning").TextContent, Does.Contain("This season doesn't have this map."));

        cut.Find(".map-place__value").Click();
        Assert.That(cut.FindAll(".map-place__map"), Is.Empty);
        Assert.That(cut.FindAll(".map-place__no-picture"), Has.Count.EqualTo(1));
        cut.Find("#place-x").Change("300");
        Assert.That(this._stored, Is.EqualTo(new[] { new MapPlace(255, 8) }));
    }

    /// <summary>What stands on the map is marked and named; monsters aren't.</summary>
    [Test]
    public void WhatStandsThereIsNamed()
    {
        var cut = this.Render(3, 30, 40);
        cut.Find(".map-place__value").Click();
        Assert.That(cut.FindAll(".map-place__mark").Select(mark => mark.GetAttribute("title")), Is.EqualTo(new[] { "Lumen" }));
        this.ClickField(cut, 72, 80);
        Assert.That(cut.Find(".map-place__status").TextContent, Does.Contain("Near: Lumen."));
        cut.Find(".map-place__bigger").Click();
        Assert.That(cut.Find(".map-place__mark-name").TextContent, Is.EqualTo("Lumen"));
    }

    /// <summary>An area is chosen by two corners, which can be blocked; it comes with the smaller numbers first.</summary>
    [Test]
    public void AnAreaHasTwoCorners()
    {
        var cut = this.Render(3, 0, 0, p => p.Add(c => c.IsArea, true).Add(c => c.X2, (byte)255).Add(c => c.Y2, (byte)255));
        Assert.That(cut.Find(".map-place__name").TextContent, Is.EqualTo("Noria, the whole map"));
        cut.Find(".map-place__value").Click();
        this.ClickField(cut, 50, 60);
        this.ClickField(cut, 10, 10);
        Assert.That(this._stored[^1], Is.EqualTo(new MapPlace(10, 10, 50, 60)));

        this._stored.Clear();
        this.ClickField(cut, 10, 10);
        Assert.That(this._stored, Is.Empty, "the area is only one wall");
        Assert.That(cut.Find(".map-place__note").TextContent, Does.Contain("Nobody can stand anywhere in this area."));
        cut.Find(".map-place__whole").Click();
        Assert.That(cut.FindAll(".map-place__dialog"), Is.Empty);
    }

    /// <summary>A place which is used on several maps must be free on all of them.</summary>
    [Test]
    public void ThePlaceIsCheckedOnEveryMap()
    {
        var cut = this.Render(3, 30, 40, p => p.Add(c => c.OtherMapNumbers, new[] { 4 }));
        cut.Find(".map-place__value").Click();
        this.ClickField(cut, 70, 70);
        Assert.That(cut.Find(".map-place__note").TextContent, Does.Contain("Devias: There is a wall here"));
        Assert.That(this._stored, Is.Empty);
    }

    /// <summary>Where no certain place is needed, it is shown in words and can be chosen again.</summary>
    [Test]
    public void NoCertainPlaceIsPossible()
    {
        var cleared = 0;
        var cut = this.Render(3, 0, 0, p => p.Add(c => c.EmptyText, "Anywhere").Add(c => c.IsEmpty, true).Add(c => c.Cleared, EventCallback.Factory.Create(new object(), () => cleared++)));
        Assert.That(cut.Find(".map-place__name").TextContent, Is.EqualTo("Anywhere"));
        cut.Find(".map-place__value").Click();
        cut.Find(".map-place__empty").Click();
        Assert.That(cleared, Is.EqualTo(1));
        Assert.That(this._stored, Is.Empty);
    }

    /// <summary>The button for a list adds the clicked place once and closes the map.</summary>
    [Test]
    public void TheAddButtonAddsOnePlace()
    {
        var cut = this.Render(3, 0, 0, p => p.Add(c => c.ButtonText, "Add a place"));
        cut.Find(".map-place__add").Click();
        cut.Find("#place-x").Change("33");
        Assert.That(this._stored, Is.Empty, "one number alone adds nothing");
        this.ClickField(cut, 50, 60);
        Assert.That(this._stored, Is.EqualTo(new[] { new MapPlace(50, 60) }));
        Assert.That(cut.FindAll(".map-place__dialog"), Is.Empty);
    }

    /// <summary>Every button says what it does.</summary>
    [Test]
    public void EveryButtonHasAHint()
    {
        var cut = this.Render(3, 0, 0, p => p.Add(c => c.IsArea, true).Add(c => c.EmptyText, "Anywhere"));
        cut.Find(".map-place__value").Click();
        Assert.That(cut.FindAll("button").Where(button => string.IsNullOrWhiteSpace(button.GetAttribute("title"))), Is.Empty);
    }

    /// <summary>The generic settings form shows the numbers of a place as one field with the map which belongs to it, and leaves other numbers alone.</summary>
    [Test]
    public void TheSettingsFormShowsPlacesAsOneField()
    {
        this._context.Services.AddLogging();
        this._context.Services.AddSingleton(Mock.Of<IChangeNotificationService>());
        this._context.Services.AddSingleton(Mock.Of<IModalService>());
        var settings = new PlaceSettings { MapNumber = 4, HomeX1 = 1, HomeY1 = 2, HomeX2 = 3, HomeY2 = 4, LmsArenaMapNumber = 3, LmsArenaX = 30, LmsArenaY = 40, Level = 5 };
        var cut = this._context.Render<AutoForm<PlaceSettings>>(p => p.Add(f => f.Model, settings));

        Assert.That(cut.FindAll(".map-place__name").Select(name => name.TextContent), Is.EquivalentTo(new[] { "Devias, 1 / 2 – 3 / 4", "Noria, 30 / 40" }));
        Assert.That(cut.FindAll("#HomeX1, #LmsArenaX"), Is.Empty);
        Assert.That(cut.FindAll("#Level"), Has.Count.EqualTo(1));

        cut.Find("#place-LmsArenaX .map-place__value").Click();
        cut.Find("#place-LmsArenaX-y").Change("41");
        cut.Find(".map-place__close").Click();
        cut.Find("#place-HomeX1 .map-place__value").Click();
        cut.Find("#place-HomeX1-x2").Change("9");
        Assert.That((settings.LmsArenaX, settings.LmsArenaY), Is.EqualTo(((byte)30, (byte)41)));
        Assert.That((settings.HomeX1, settings.HomeY1, settings.HomeX2, settings.HomeY2), Is.EqualTo(((byte)1, (byte)2, (byte)9, (byte)4)));
        Assert.That((settings.MapNumber, settings.LmsArenaMapNumber, settings.Level), Is.EqualTo(((short)4, (short)3, (byte)5)));

        cut.Find("#MapNumber").Change("3");
        cut.WaitForAssertion(() => Assert.That(cut.Find("#place-HomeX1 .map-place__name").TextContent, Does.StartWith("Noria")));
    }

    private static void Press(IRenderedComponent<MapPlaceField> cut, string key, bool shift = false) =>
        cut.Find(".map-place__map").KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift });

    private static GameConfiguration CreateConfiguration()
    {
        var noria = new BasicMap { Number = 3, Name = "Noria", TerrainData = CreateTerrain((10, 10, 4), (11, 10, 16), (12, 10, 8), (20, 20, 1)) };
        noria.MonsterSpawns.Add(new BasicSpawn { MonsterDefinition = new BasicMonster { Number = 255, Designation = "Lumen", ObjectKind = NpcObjectKind.PassiveNpc }, X1 = 70, X2 = 70, Y1 = 80, Y2 = 80 });
        noria.MonsterSpawns.Add(new BasicSpawn { MonsterDefinition = new BasicMonster { Number = 3, Designation = "Spider", ObjectKind = NpcObjectKind.Monster }, X1 = 90, X2 = 95, Y1 = 90, Y2 = 95 });
        var configuration = new Persistence.BasicModel.GameConfiguration();
        configuration.Maps.Add(noria);
        configuration.Maps.Add(new BasicMap { Number = 4, Name = "Devias", TerrainData = CreateTerrain((70, 70, 4)) });
        configuration.Maps.Add(new BasicMap { Number = 5, Name = "Exile", TerrainData = CreateTerrain((70, 70, 4)) });
        return configuration;
    }

    private static byte[] CreateTerrain(params (int X, int Y, byte Attributes)[] fields)
    {
        // Three bytes of a header, then the rows of the second number.
        var terrain = new byte[3 + (256 * 256)];
        foreach (var (x, y, attributes) in fields)
        {
            terrain[3 + x + (y * 256)] = attributes;
        }

        return terrain;
    }

    private IRenderedComponent<MapPlaceField> Render(int map, byte x, byte y, Action<ComponentParameterCollectionBuilder<MapPlaceField>>? more = null) =>
        this._context.Render<MapPlaceField>(p =>
        {
            p.Add(c => c.Id, "place").Add(c => c.Label, "Place").Add(c => c.MapNumber, map).Add(c => c.X, x).Add(c => c.Y, y)
                .Add(c => c.Chosen, EventCallback.Factory.Create<MapPlace>(new object(), place => this._stored.Add(place)));
            more?.Invoke(p);
        });

    private void ClickField(IRenderedComponent<MapPlaceField> cut, int x, int y)
    {
        this._fieldAt.SetResult([x, y]);
        cut.Find(".map-place__map").Click(new MouseEventArgs());
    }

    /// <summary>Settings with places as the game's plug-ins have them.</summary>
    public sealed class PlaceSettings
    {
        /// <summary>Gets or sets the map.</summary>
        public short MapNumber { get; set; }

        /// <summary>Gets or sets the first number of the first corner.</summary>
        public byte HomeX1 { get; set; }

        /// <summary>Gets or sets the second number of the first corner.</summary>
        public byte HomeY1 { get; set; }

        /// <summary>Gets or sets the first number of the other corner.</summary>
        public byte HomeX2 { get; set; }

        /// <summary>Gets or sets the second number of the other corner.</summary>
        public byte HomeY2 { get; set; }

        /// <summary>Gets or sets the map of the fight.</summary>
        public short LmsArenaMapNumber { get; set; }

        /// <summary>Gets or sets the first number of the fight's place.</summary>
        public byte LmsArenaX { get; set; }

        /// <summary>Gets or sets the second number of the fight's place.</summary>
        public byte LmsArenaY { get; set; }

        /// <summary>Gets or sets a number which is no place.</summary>
        public byte Level { get; set; }
    }
}
