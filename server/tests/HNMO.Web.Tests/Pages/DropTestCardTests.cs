// <copyright file="DropTestCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.ItemDrops;
using HNMO.Web.Shared.Components.Form;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="DropTestCard"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DropTestCardTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly Mock<IRandomizer> _randomizer = new();
    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private BasicModel.GameConfiguration _game = null!;
    private BasicModel.GameMapDefinition _map = null!;

    /// <summary>Sets up a game with one monster, which drops a jewel in 30 % and Zen in 50 % of the kills.</summary>
    [SetUp]
    public void Setup()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var calls = 0;
        this._randomizer.Reset();
        this._randomizer.Setup(r => r.NextDouble()).Returns(() => ((calls++ % 10) / 10.0) + 0.05);
        this._randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int min, int _) => min);

        this._game = new BasicModel.GameConfiguration { MaximumLevel = 400 };
        var jewel = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Durability = 1 };
        this._game.Items.Add(jewel);
        this._map = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 1, Name = "Dungeon", ExpMultiplier = 1 };
        this._map.DropItemGroups.Add(new BasicModel.DropItemGroup { Id = Guid.NewGuid(), Chance = 0.5, ItemType = SpecialItemType.Money });
        this._game.Maps.Add(this._map);
        var jewels = new BasicModel.DropItemGroup { Id = Guid.NewGuid(), Chance = 0.3, ItemType = SpecialItemType.Jewel };
        jewels.PossibleItems.Add(jewel);
        this.AddMonster(5, "Hell Hound").DropItemGroups.Add(jewels);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>Restores the culture and disposes the test context.</summary>
    [TearDown]
    public void Teardown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>The result names everything with its number and share, the most frequent first.</summary>
    [Test]
    public void ShowsWhatDrops()
    {
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();

        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);

        var rows = cut.FindAll("#drop-test-result li").Select(row => row.TextContent).ToList();
        Assert.That(rows, Has.Count.EqualTo(3));
        Assert.That(rows[0], Does.Contain("Zen").And.Contain("76,000 Zen in total").And.Contain("500").And.Contain("50%"));
        Assert.That(rows[1], Does.Contain("Jewel of Bless").And.Contain("300").And.Contain("30%"));
        Assert.That(rows[2], Does.Contain("Nothing").And.Contain("200").And.Contain("20%"));
        Assert.That(cut.Find("#drop-test-summary").TextContent, Does.Contain("1,000 kills of Hell Hound: 300 items"));
        Assert.That(cut.FindAll("#drop-test-unsaved"), Is.Empty);
        Assert.That(cut.FindAll("button").Where(button => string.IsNullOrEmpty(button.GetAttribute("title"))), Is.Empty);
    }

    /// <summary>The card is in Vietnamese, too.</summary>
    [Test]
    public void IsInVietnamese()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();
        Assert.That(cut.Find("#drop-test-run").TextContent, Does.Contain("Thử 1.000 lần hạ"));

        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);

        Assert.That(cut.Find("#drop-test-result").TextContent, Does.Contain("Không rơi gì").And.Contain("Tổng cộng 76.000 Zen"));
    }

    /// <summary>Changes on the page which aren't saved are not part of the result, and the card says so.</summary>
    [Test]
    public void TellsAboutUnsavedChanges()
    {
        this.AddServer();
        var cut = this._context.Render<DropTestCard>(parameters => parameters.Add(card => card.HasUnsavedChanges, () => true));

        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);

        Assert.That(cut.Find("#drop-test-unsaved").TextContent, Does.Contain("not saved yet"));
    }

    /// <summary>Without a running server the card explains it, and has no button.</summary>
    [Test]
    public void ExplainsAMissingServer()
    {
        var cut = this._context.Render<DropTestCard>();

        Assert.That(cut.Find("#drop-test-no-server").TextContent, Does.Contain("No game server is running"));
        Assert.That(cut.FindAll("button"), Is.Empty);
    }

    /// <summary>An error shows a plain message without the technical text, and the test can be started again.</summary>
    [Test]
    public void AnErrorShowsAPlainMessage()
    {
        this._randomizer.Setup(r => r.NextDouble()).Throws(new InvalidOperationException("technical text"));
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();

        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-error").Count > 0, Timeout);

        Assert.That(cut.Find("#drop-test-error").TextContent, Does.Contain("Nothing was changed").And.Not.Contain("technical text"));
        Assert.That(cut.Find("#drop-test-run").HasAttribute("disabled"), Is.False);
    }

    /// <summary>While a test runs, the button is off, and a second click starts nothing.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task CannotBeStartedTwice()
    {
        using var gate = new ManualResetEventSlim();
        var calls = 0;
        this._randomizer.Setup(r => r.NextDouble()).Returns(() =>
        {
            Interlocked.Increment(ref calls);
            gate.Wait(Timeout);
            return 0.99;
        });
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();

        var first = cut.Find("#drop-test-run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        cut.WaitForState(() => cut.Find("#drop-test-run").HasAttribute("disabled"), Timeout);
        await cut.Find("#drop-test-run").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        gate.Set();
        await first.ConfigureAwait(false);
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);

        Assert.That(calls, Is.EqualTo(1000), "one random number for each kill of one test");
    }

    /// <summary>Chaos Castle gives a fixed number of jewels for a round, so the card says that it can't be tried.</summary>
    [Test]
    public void ExplainsChaosCastle()
    {
        this._game.MiniGameDefinitions.Add(new BasicModel.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.ChaosCastle, Entrance = new BasicModel.ExitGate { Map = this._map } });
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();

        cut.Find("#drop-test-run").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("#drop-test-error").TextContent, Does.Contain("Chaos Castle")), Timeout);
    }

    /// <summary>The monster is chosen by its name; another choice takes the old result away.</summary>
    [Test]
    public void AnotherMonsterTakesTheResultAway()
    {
        this.AddMonster(6, "Poison Bull");
        this.AddServer();
        var cut = this._context.Render<DropTestCard>();
        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);

        var field = cut.FindComponent<LookupNumberField>();
        field.Find("button").Click();
        field.WaitForState(() => field.FindAll(".lookup-number__search").Count > 0, Timeout);
        field.Find(".lookup-number__search").Input("Poison");
        field.WaitForState(() => field.FindAll(".lookup-number__choice").Count > 0, Timeout);
        field.Find(".lookup-number__choice").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count == 0, Timeout);
        Assert.That(cut.FindAll("#drop-test-result"), Is.Empty);

        cut.Find("#drop-test-run").Click();
        cut.WaitForState(() => cut.FindAll("#drop-test-result").Count > 0, Timeout);
        Assert.That(cut.Find("#drop-test-summary").TextContent, Does.Contain("Poison Bull: 0 items"));
    }

    private BasicModel.MonsterDefinition AddMonster(short number, string name)
    {
        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = name, ObjectKind = NpcObjectKind.Monster, NumberOfMaximumItemDrops = 1 };
        monster.Attributes.Add(new BasicModel.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.Level, Value = 10 });
        this._game.Monsters.Add(monster);
        this._map.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = monster });
        return monster;
    }

    private void AddServer()
    {
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var context = new Mock<IGameServerContext>();
        context.SetupGet(c => c.Configuration).Returns(this._game);
        context.SetupGet(c => c.PlugInManager).Returns(plugIns);
        context.SetupGet(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(plugIns));
        context.SetupGet(c => c.ExperienceRate).Returns(1);
        context.SetupGet(c => c.Id).Returns(251);
        var server = new Mock<IManageableServer>();
        server.SetupGet(s => s.Description).Returns("Server 1");
        server.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(context.Object);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._game);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(this._randomizer.Object);
        this._context.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer> { server.Object });
    }
}
