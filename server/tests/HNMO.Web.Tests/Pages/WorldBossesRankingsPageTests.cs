// <copyright file="WorldBossesRankingsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the admin panel's "World bosses and rankings" page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WorldBossesRankingsPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _plugin = null!;
    private Mock<IToastService> _toasts = null!;
    private string _file = null!;

    /// <summary>
    /// Sets up the page with the default world bosses configuration and a kill in its store.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-bosses-page-{Guid.NewGuid():N}.json");
        var configuration = new WorldBossesConfiguration { FileName = this._file };

        // A kill with a damage table.
        var engine = new WorldBossEngine(configuration, WorldBossStore.Open(this._file));
        var boss = configuration.Bosses.First();
        var alive = engine.RegisterSpawn(boss, 0, 10, 20, 100_000, DateTime.UtcNow.AddMinutes(-5));
        engine.RecordDamage(alive.InstanceId, "c1", "Hero", "test1", null, 6000);
        engine.RecordDamage(alive.InstanceId, "c2", "Helper", "test2", null, 4000);
        engine.Kill(alive.InstanceId, "c2", DateTime.UtcNow);

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = typeof(WorldBossesPlugIn).GUID;
        this._plugin.IsActive = true;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(configuration);
        config.PlugInConfigurations.Add(this._plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, WorldBossesPlugIn>();
        var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        this._toasts = new Mock<IToastService>();
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(this._toasts.Object);
        this._context.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<WorldBossesRankings>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>
    /// Restores the culture and disposes the test context.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        File.Delete(this._file);
    }

    /// <summary>
    /// The page lists the bosses; edits of a schedule, a reward, a ranking and a new boss are saved into the plug-in's configuration.
    /// </summary>
    [Test]
    public void EditsAreSavedIntoThePlugInConfiguration()
    {
        var cut = this._context.Render<WorldBossesRankings>();
        cut.WaitForState(() => cut.FindAll(".wb-boss").Count == 3, LoadTimeout);
        Assert.That(cut.Markup, Does.Contain("Red Dragon").And.Contain("Rồng Đỏ"));
        Assert.That(cut.FindAll("#rank-bloodcastle-ranks .coin-steps__coins").Select(i => i.GetAttribute("value")), Is.EqualTo(new[] { "200", "120", "80", "30", "30", "30", "30", "30", "30", "30" }));

        while (cut.FindAll("#wb-1-times .daily-times__remove").Count > 2)
        {
            cut.FindAll("#wb-1-times .daily-times__remove")[^1].Click();
        }

        while (cut.FindAll("#wb-1-times input").Count < 2)
        {
            cut.Find("#wb-1-times .btn-outline-secondary").Click();
        }

        cut.FindAll("#wb-1-times input")[0].Change("08:00");
        cut.FindAll("#wb-1-times input")[1].Change("21:30");
        foreach (var other in new[] { 0, 1, 2, 3, 4, 6 })
        {
            cut.FindAll("#wb-1-days .days-field__day")[other].Click();
        }

        cut.Find("#wb-1-points").Change("25");
        cut.FindAll("#rank-bosshunt-ranks .coin-steps__coins")[0].Change("500");
        cut.FindAll("#rank-bosshunt-ranks .coin-steps__remove")[2].Click();
        cut.Find("#rank-castlesiege-coins").Change("150");
        cut.Find("#wb-add").Click();
        cut.Find("#wb-save").Click();

        cut.WaitForState(() => this._plugin.CustomConfiguration?.Contains("boss-4", StringComparison.Ordinal) is true, LoadTimeout);
        var saved = JsonSerializer.Deserialize<WorldBossesConfiguration>(this._plugin.CustomConfiguration!)!;
        var dragon = saved.Bosses.Single(b => b.Id == "red-dragon");
        Assert.That(dragon.FixedTimes, Is.EqualTo("08:00, 21:30"));
        Assert.That(dragon.Days, Is.EqualTo(new[] { DayOfWeek.Saturday }));
        Assert.That(dragon.HuntPoints, Is.EqualTo(25));
        Assert.That(dragon.Top1.Items.Single().Number, Is.EqualTo(14), "The reward items survive the round trip.");
        Assert.That(saved.Bosses, Has.Count.EqualTo(4));
        Assert.That(saved.BossHunt.CoinsOf(1), Is.EqualTo(500));
        Assert.That(saved.BossHunt.CoinsOf(3), Is.Zero, "Rank 3 was taken out.");
        Assert.That(saved.CastleSiege.CoinsPerMember, Is.EqualTo(150));
    }

    /// <summary>
    /// Saving without another change keeps every value, also what this season doesn't have.
    /// </summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        var before = JsonSerializer.Deserialize<WorldBossesConfiguration>(this._plugin.CustomConfiguration ?? "{}")!;
        var boss = before.Bosses.First();
        boss.MonsterNumber = 9999;
        boss.GameServerId = 77;
        boss.SpawnSpots = "10,20; 30,40";
        boss.Days = [DayOfWeek.Monday, DayOfWeek.Sunday];
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(before);
        var cut = this._context.Render<WorldBossesRankings>();
        cut.WaitForState(() => cut.FindAll(".wb-boss").Count == before.Bosses.Count, LoadTimeout);
        cut.Find("#rank-castlesiege-coins").Change("151");
        cut.Find("#wb-save").Click();
        before.CastleSiege.CoinsPerMember = 151;
        cut.WaitForState(() => this._plugin.CustomConfiguration!.Contains("151", StringComparison.Ordinal), LoadTimeout);
        var saved = JsonSerializer.Deserialize<WorldBossesConfiguration>(this._plugin.CustomConfiguration!)!;
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(JsonSerializer.Serialize(before)));
    }

    /// <summary>
    /// The places and the area of a boss are chosen on the map; they are saved in the format which the game reads, and nothing else changes.
    /// </summary>
    [Test]
    public void PlacesKeepTheirFormat()
    {
        var before = JsonSerializer.Deserialize<WorldBossesConfiguration>(this._plugin.CustomConfiguration ?? "{}")!;
        before.Bosses.ElementAt(0).SpawnSpots = "10,20; 30,40";
        before.Bosses.ElementAt(1).SpawnSpots = string.Empty;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(before);
        var cut = this._context.Render<WorldBossesRankings>();
        cut.WaitForState(() => cut.FindAll(".wb-boss").Count == before.Bosses.Count, LoadTimeout);

        cut.Find("#wb-0-spots-1 .map-place__value").Click();
        cut.Find("#wb-0-spots-1-y").Change("41");
        cut.Find(".map-place__close").Click();
        cut.Find("#wb-0-spots-add button").Click();
        cut.Find("#wb-0-spots-add-x").Change("50");
        cut.Find("#wb-0-spots-add-y").Change("60");
        cut.Find(".map-place__take").Click();
        cut.Find("#wb-1-area .map-place__value").Click();
        cut.Find("#wb-1-area-x2").Change("99");
        cut.Find(".map-place__close").Click();
        cut.Find("#wb-save").Click();

        before.Bosses.ElementAt(0).SpawnSpots = "10,20; 30,41; 50,60";
        before.Bosses.ElementAt(1).AreaX2 = 99;
        cut.WaitForState(() => this._plugin.CustomConfiguration!.Contains("30,41", StringComparison.Ordinal), LoadTimeout);
        var saved = JsonSerializer.Deserialize<WorldBossesConfiguration>(this._plugin.CustomConfiguration!)!;
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(JsonSerializer.Serialize(before)));
    }

    /// <summary>
    /// Invalid entries are listed and nothing is saved.
    /// </summary>
    [Test]
    public void InvalidEntriesAreNotSaved()
    {
        var before = this._plugin.CustomConfiguration;
        var cut = this._context.Render<WorldBossesRankings>();
        cut.WaitForState(() => cut.FindAll(".wb-boss").Count == 3, LoadTimeout);
        while (cut.FindAll("#wb-1-times .daily-times__remove").Count > 0)
        {
            cut.Find("#wb-1-times .daily-times__remove").Click();
        }

        cut.Find("#wb-0-id").Change("not valid");
        cut.Find("#wb-save").Click();
        cut.WaitForState(() => cut.FindAll("#wb-errors li").Count >= 2, LoadTimeout);
        Assert.That(cut.Find("#wb-errors").TextContent, Does.Contain(string.Format(CultureInfo.CurrentCulture, Resources.WorldBossesErrorTimes, "red-dragon")));
        Assert.That(this._plugin.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>
    /// The recent kills show the damage table; "spawn now" without a running game server says so.
    /// </summary>
    [Test]
    public void KillsAreListedAndSpawnNowNeedsAServer()
    {
        var cut = this._context.Render<WorldBossesRankings>();
        cut.WaitForState(() => cut.FindAll(".wb-kill").Count == 1, LoadTimeout);
        var kill = cut.Find(".wb-kill").TextContent;
        Assert.That(kill, Does.Contain("Ice Queen").And.Contain("Hero").And.Contain("6,000").And.Contain("60%").And.Contain("Last hit: Helper"));

        cut.Find(".wb-boss[data-boss='ice-queen'] .wb-spawn").Click();
        cut.WaitForAssertion(() => this._toasts.Verify(t => t.ShowError(It.Is<string>(m => m.Contains("No running game server", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once), LoadTimeout);
    }
}
