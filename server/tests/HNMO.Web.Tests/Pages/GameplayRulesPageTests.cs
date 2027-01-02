// <copyright file="GameplayRulesPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// bUnit tests for the admin panel Gameplay Rules page (<c>/gameplay-rules</c>).
/// </summary>
[TestFixture]
public sealed class GameplayRulesPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private PlugInConfiguration _mapPlugin = null!;
    private PlugInConfiguration _bonusPlugin = null!;
    private PlugInConfiguration _combatPlugin = null!;
    private PlugInConfiguration _guildLimitsPlugin = null!;
    private PlugInConfiguration _playerRulesPlugin = null!;
    private Mock<IServerProvider> _serverProvider = null!;

    /// <summary>Sets up bUnit context and plugin configurations.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            this._mapPlugin = setup.CreateNew<PlugInConfiguration>();
            this._mapPlugin.TypeId = typeof(MapRulesPlugIn).GUID;
            this._mapPlugin.IsActive = true;

            this._bonusPlugin = setup.CreateNew<PlugInConfiguration>();
            this._bonusPlugin.TypeId = typeof(BonusEventsPlugIn).GUID;
            this._bonusPlugin.IsActive = true;

            this._combatPlugin = setup.CreateNew<PlugInConfiguration>();
            this._combatPlugin.TypeId = typeof(CombatLimitsPlugIn).GUID;
            this._combatPlugin.IsActive = true;

            this._guildLimitsPlugin = setup.CreateNew<PlugInConfiguration>();
            this._guildLimitsPlugin.TypeId = typeof(GuildLimitsPlugIn).GUID;
            this._guildLimitsPlugin.IsActive = true;

            this._playerRulesPlugin = setup.CreateNew<PlugInConfiguration>();
            this._playerRulesPlugin.TypeId = typeof(PlayerRulesPlugIn).GUID;
            this._playerRulesPlugin.IsActive = true;
            this._playerRulesPlugin.SetConfiguration(new PlayerRulesConfiguration { DisabledSkills = [41] }, null);

            config.PlugInConfigurations.Add(this._playerRulesPlugin);
            config.PlugInConfigurations.Add(this._mapPlugin);
            config.PlugInConfigurations.Add(this._bonusPlugin);
            config.PlugInConfigurations.Add(this._combatPlugin);
            config.PlugInConfigurations.Add(this._guildLimitsPlugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var manager = new PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerAttackRestrictionPlugIn, MapRulesPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, BonusEventsPlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, CombatLimitsPlugIn>();
        manager.RegisterPlugIn<IGuildCreatingPlugIn, GuildLimitsPlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, PlayerRulesPlugIn>();
        var writes = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        this._serverProvider = new Mock<IServerProvider>();
        this._serverProvider.SetupGet(p => p.Servers).Returns([]);
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(this._serverProvider.Object);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<GameplayRules>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores culture and disposes bUnit.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>The wait after a death is 3 seconds until the host changes it; the skills which are switched off stay.</summary>
    [Test]
    public void SavesTheWaitAfterADeath()
    {
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-respawn-seconds").GetAttribute("value"), Is.EqualTo("3")), LoadTimeout);

        cut.Find("#gr-respawn-seconds").Change(12);
        cut.Find("#gr-player-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = this._playerRulesPlugin.GetConfiguration<PlayerRulesConfiguration>(null)!;
            Assert.That(saved.RespawnSeconds, Is.EqualTo(12));
            Assert.That(saved.DisabledSkills, Is.EqualTo(new short[] { 41 }));
        }, LoadTimeout);
    }

    /// <summary>The functions for players are off until the host switches them on, each for itself.</summary>
    [Test]
    public void SavesTheSwitchesOfThePlayerFunctions()
    {
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-qol-killstreak").HasAttribute("checked"), Is.False), LoadTimeout);
        Assert.That(cut.Find("#gr-qol-lowprice").HasAttribute("checked"), Is.False);
        Assert.That(cut.Find("#gr-qol-pkcount").HasAttribute("checked"), Is.False);

        cut.Find("#gr-qol-killstreak").Change(true);
        cut.Find("#gr-qol-pkcount").Change(true);
        cut.Find("#gr-player-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = this._playerRulesPlugin.GetConfiguration<PlayerRulesConfiguration>(null)!;
            Assert.That(saved.KillStreakExperienceEnabled, Is.True);
            Assert.That(saved.LowStorePriceWarningEnabled, Is.False);
            Assert.That(saved.DefeatCountCommandEnabled, Is.True);
        }, LoadTimeout);
    }

    /// <summary>Verifies toggling help, adding map/bonus rules, configuring combat limits, and saving all three plug-ins.</summary>
    [Test]
    public void ConfiguresAndSavesMapBonusAndCombatRules()
    {
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-map-card"), Is.Not.Null), LoadTimeout);

        Assert.That(cut.Find("details.page-help").TextContent, Contains.Substring("time zone chosen there"));

        cut.Find("#gr-map-enabled").Change(true);
        cut.Find("#gr-map-add").Click();
        cut.Find("#gr-map-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = JsonSerializer.Deserialize<MapRulesConfiguration>(this._mapPlugin.CustomConfiguration ?? "{}");
            Assert.That(saved?.Enabled, Is.True);
            Assert.That(saved?.Rules, Has.Count.EqualTo(1));
        }, LoadTimeout);

        cut.Find("#gr-bonus-enabled").Change(true);
        cut.Find("#gr-bonus-add").Click();
        cut.Find("#gr-bonus-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = JsonSerializer.Deserialize<BonusEventsConfiguration>(this._bonusPlugin.CustomConfiguration ?? "{}");
            Assert.That(saved?.Enabled, Is.True);
            Assert.That(saved?.Events, Has.Count.EqualTo(1));
        }, LoadTimeout);

        cut.Find("#gr-combat-enabled").Change(true);
        cut.Find("#gr-max-dmg").Change("15000");
        cut.Find("#gr-pvp-red").Change("35");
        cut.Find("#gr-combat-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = JsonSerializer.Deserialize<CombatLimitsConfiguration>(this._combatPlugin.CustomConfiguration ?? "{}");
            Assert.That(saved?.Enabled, Is.True);
            Assert.That(saved?.MaxDamagePerHit, Is.EqualTo(15000));
            Assert.That(saved?.PvpDamageReductionPercent, Is.EqualTo(35));
        }, LoadTimeout);

        cut.Find("#gr-guild-create-level").Change("200");
        cut.Find("#gr-guild-max-members").Change("60");
        cut.Find("#gr-guild-min-alliance").Change("15");
        cut.Find("#gr-guild-limits-save").Click();
        cut.WaitForAssertion(() =>
        {
            var saved = JsonSerializer.Deserialize<GuildLimitsConfiguration>(this._guildLimitsPlugin.CustomConfiguration ?? "{}");
            Assert.That(saved?.MinimumCreateLevel, Is.EqualTo(200));
            Assert.That(saved?.MaximumMembers, Is.EqualTo(60));
            Assert.That(saved?.MinimumAllianceGuildMembers, Is.EqualTo(15));
        }, LoadTimeout);
    }

    /// <summary>Saving one part keeps what was changed in the others and isn't saved yet.</summary>
    [Test]
    public void SavingOnePartKeepsTheOthers()
    {
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-map-card"), Is.Not.Null), LoadTimeout);
        cut.Find("#gr-map-add").Click();
        cut.Find("#gr-bonus-add").Click();
        cut.Find("#gr-guild-max-members").Change("60");
        cut.Find("#gr-max-dmg").Change("15000");
        cut.Find("#gr-combat-save").Click();
        cut.WaitForAssertion(() => Assert.That(this._combatPlugin.CustomConfiguration, Does.Contain("15000")), LoadTimeout);
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-combat-save").HasAttribute("disabled"), Is.False), LoadTimeout);

        Assert.That(cut.FindAll("#gr-map-table tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#gr-bonus-table tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#gr-guild-max-members").GetAttribute("value"), Is.EqualTo("60"));
        Assert.That(this._mapPlugin.CustomConfiguration, Is.Null.Or.Empty, "the map rules weren't saved yet");
    }

    /// <summary>A start time is chosen, and one which was stored as 8:00 is shown as well.</summary>
    [Test]
    public void ShowsAndSavesTheStartTime()
    {
        this._bonusPlugin.CustomConfiguration = JsonSerializer.Serialize(new BonusEventsConfiguration { Enabled = true, Events = [new BonusEventEntry { StartTimeSydney = "8:00" }] });
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find(".gr-bonus-start").GetAttribute("value"), Is.EqualTo("08:00")), LoadTimeout);
        Assert.That(cut.Find("#gr-bonus-table").TextContent, Does.Contain("All maps"));
        cut.Find(".gr-bonus-start").Change("21:30");
        cut.Find("#gr-bonus-save").Click();
        cut.WaitForAssertion(() => Assert.That(JsonSerializer.Deserialize<BonusEventsConfiguration>(this._bonusPlugin.CustomConfiguration!)!.Events.Single().StartTimeSydney, Is.EqualTo("21:30")), LoadTimeout);
    }

    /// <summary>Verifies Vietnamese localization renders properly.</summary>
    [Test]
    public void RendersVietnameseLabels()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Luật bản đồ, Giờ vàng & Giới hạn chiến đấu")), LoadTimeout);
    }

    /// <summary>Saving per-map rules applies them to running game servers exposed by <see cref="IServerProvider"/>.</summary>
    [Test]
    public void SavingMapRulesCallsRunningServers()
    {
        var serverMock = new Mock<IGameServerContext>();
        serverMock.Setup(s => s.GetMapsAsync()).ReturnsAsync([]);
        var manageMock = serverMock.As<IManageableServer>();
        this._serverProvider.SetupGet(p => p.Servers).Returns([manageMock.Object]);

        var cut = this._context.Render<GameplayRules>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#gr-map-card"), Is.Not.Null), LoadTimeout);

        cut.Find("#gr-map-enabled").Change(true);
        cut.Find("#gr-map-save").Click();
        cut.WaitForAssertion(() =>
        {
            this._serverProvider.VerifyGet(p => p.Servers, Times.AtLeastOnce);
            serverMock.Verify(s => s.GetMapsAsync(), Times.AtLeastOnce);
        }, LoadTimeout);
    }
}
