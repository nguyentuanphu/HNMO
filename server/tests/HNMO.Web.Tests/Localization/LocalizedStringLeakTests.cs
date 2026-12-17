// <copyright file="LocalizedStringLeakTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.ItemPicker;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests verifying U3: Admin Panel pages, pickers, search, and read operations never leak raw
/// <see cref="LocalizedString"/> segments (<c>||</c>, <c>@src=</c>, <c>@stamp=</c>) through implicit string
/// conversions or unformatted DTO serialization, including Classic <c>0.97d</c> data.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LocalizedStringLeakTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Runs each test with an explicit English UI culture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the previous UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary><see cref="WorldEditor"/> renders Classic <c>0.97d</c> maps, spawns, and gates without raw metadata.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task WorldEditorRendersClassic097dMapsMonstersSpawnsAndGatesWithoutRawLeakAsync()
    {
        var (provider, config) = await CreateClassic097dWorldAsync().ConfigureAwait(false);
        var source = CreateConfigSource(provider, config);

        using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddSingleton<IDataSource<GameConfiguration>>(source);
        ui.Services.AddSingleton(new WorldEditorDataService());
        ui.Services.AddSingleton(Mock.Of<IToastService>());
        ui.Services.AddSingleton<ILogger<WorldEditor>>(NullLogger<WorldEditor>.Instance);
        ui.ComponentFactories.AddStub<Breadcrumb>();

        var cut = ui.Render<WorldEditor>();
        cut.WaitForState(() => cut.FindAll("#we-map-select").Count > 0, TimeSpan.FromSeconds(5));

        Assert.That(cut.Markup, Does.Contain("Lorencia"));
        Assert.That(cut.Markup, Does.Contain("Budge Dragon"));
        AssertNoRawMetadata(cut.Markup, "WorldEditor initial spawns tab");

        var enterGatesButton = cut.FindAll("button").First(b => b.TextContent.Contains("Enter Gates", StringComparison.Ordinal));
        await enterGatesButton.ClickAsync().ConfigureAwait(false);
        AssertNoRawMetadata(cut.Markup, "WorldEditor enter gates tab");

        Assert.That(cut.Markup, Does.Contain("Lorencia"));
        Assert.That(cut.Markup, Does.Contain("Devias"));

        var setMapInvocation = ui.JSInterop.Invocations.FirstOrDefault(i => i.Identifier == "setMap");
        if (setMapInvocation.Arguments is { Count: >= 3 })
        {
            var jsPayload = JsonSerializer.Serialize(setMapInvocation.Arguments[2]);
            AssertNoRawMetadata(jsPayload, "WorldEditor JS setMap spawns payload");
        }
    }

    /// <summary><see cref="BotsSettings"/> renders Classic <c>0.97d</c> forbidden-map labels cleanly.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BotsSettingsRendersClassicMapsWithoutRawLeakAsync()
    {
        var (provider, config) = await CreateClassic097dWorldAsync().ConfigureAwait(false);
        var source = CreateConfigSource(provider, config);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(
            provider,
            source,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        using var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ui.Services.AddSingleton<IDataSource<GameConfiguration>>(source);
        ui.Services.AddSingleton(writes);
        ui.Services.AddSingleton(Mock.Of<IToastService>());
        ui.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        ui.ComponentFactories.AddStub<Breadcrumb>();

        var cut = ui.Render<BotsSettings>();
        cut.WaitForState(() => cut.FindAll("#bots-map-0").Count > 0, TimeSpan.FromSeconds(5));

        Assert.That(cut.Markup, Does.Contain("Lorencia"));
        AssertNoRawMetadata(cut.Markup, "BotsSettings");
    }

    /// <summary><see cref="CharacterTools"/> renders Classic <c>0.97d</c> town, buff, and class options cleanly.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CharacterToolsRendersClassicTownsBuffsAndClassesWithoutRawLeakAsync()
    {
        var (provider, config) = await CreateClassic097dWorldAsync().ConfigureAwait(false);
        await SeedOfflineClassicCharacterAsync(provider, config).ConfigureAwait(false);
        var source = CreateConfigSource(provider, config);

        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);

        using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<Breadcrumb>();
        ui.Services.AddSingleton(new CharacterToolsOperations(
            provider,
            source,
            login.Object,
            servers.Object,
            AdminOperationTestServices.CreateExecutor(),
            new AdminWriteSettings { ReadOnly = false }));

        var cut = ui.Render<CharacterTools>();
        cut.Find("#charToolsLookupName").Change("ClassicAnn");
        cut.FindAll("button").First(b => b.TextContent.Contains("Load character", StringComparison.Ordinal)).Click();
        cut.WaitForState(() => cut.FindAll("#charToolsTown").Count > 0, TimeSpan.FromSeconds(5));

        Assert.That(cut.Markup, Does.Contain("Lorencia"));
        Assert.That(cut.Markup, Does.Contain("Greater Damage"));
        Assert.That(cut.Markup, Does.Contain("Dark Wizard"));
        AssertNoRawMetadata(cut.Markup, "CharacterTools");
    }

    /// <summary><see cref="ItemPicker"/> renders class filter options without raw <see cref="LocalizedString"/> metadata.</summary>
    [Test]
    public void ItemPickerRendersCharacterClassesWithoutRawLeak()
    {
        var dk = new HNMO.Persistence.BasicModel.CharacterClass
        {
            Id = Guid.NewGuid(),
            Number = 16,
            Name = new LocalizedString("Dark Knight||de=Dunkler Ritter||vi=Chiến Binh||@src=Classic/097d||@stamp=5"),
        };
        var item = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 4,
            IsActive = true,
            IntroducedIn = GameVersion.Version097d,
            Name = new LocalizedString("Sword of Assassin||de=Schwert des Assassinen||vi=Kiếm Sát Thủ||@src=Classic/097d||@stamp=8"),
        };

        using var ui = new BunitContext();
        var cut = ui.Render<ItemPicker>(p => p
            .Add(c => c.Classes, new CharacterClass[] { dk })
            .Add(c => c.Definitions, new ItemDefinition[] { item }));

        Assert.That(cut.Find("select.picker-class").TextContent, Does.Contain("Dark Knight"));
        AssertNoRawMetadata(cut.Markup, "ItemPicker");
    }

    /// <summary><see cref="ConfigurationSearch"/> resolves localized item names cleanly.</summary>
    [Test]
    public void ConfigurationSearchRendersItemMatchesWithoutRawLeak()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var item = setup.CreateNew<ItemDefinition>();
            item.Group = 0;
            item.Number = 4;
            item.IsActive = true;
            item.IntroducedIn = GameVersion.Version097d;
            item.Name = new LocalizedString("Sword of Assassin||de=Schwert des Assassinen||vi=Kiếm Sát Thủ||@src=Classic/097d||@stamp=8");
            config.Items.Add(item);
            setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        }

        var source = CreateConfigSource(provider, config);
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var setupService = new SetupService(contextProvider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        using var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = ui.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.Viewer);
        ui.Services.AddSingleton(setupService);
        ui.Services.AddSingleton<IDataSource<GameConfiguration>>(source);
        ui.Services.AddSingleton(new ConfigurationSearchIndexCache(contextProvider.Object, source, NullLogger<ConfigurationSearchIndexCache>.Instance, setupService));
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
        ui.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", isInteractive: true));

        var cut = ui.Render<ConfigurationSearch>();
        cut.WaitForState(() => cut.FindAll(".spinner-border").Count == 0, TimeSpan.FromSeconds(5));
        cut.Find("#admin-global-search-input").Input("Assassin");
        cut.Find("#admin-global-search-input").Focus();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".configuration-search__result"), Is.Not.Empty), TimeSpan.FromSeconds(5));

        var captions = string.Join("\n", cut.FindAll(".configuration-search__result-caption").Select(e => e.TextContent));
        Assert.That(captions, Does.Contain("[Item] Sword of Assassin"));
        AssertNoRawMetadata(cut.Markup, "ConfigurationSearch");
    }

    /// <summary>Admin read/task operations do not serialize raw <see cref="LocalizedString"/> metadata strings.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OperationsSerializeLocalizedFieldsWithoutRawLeakAsync()
    {
        var (provider, config) = await CreateClassic097dWorldAsync().ConfigureAwait(false);
        await SeedOfflineClassicCharacterAsync(provider, config).ConfigureAwait(false);
        var source = CreateConfigSource(provider, config);
        var audit = new InMemoryAdminAuditRepository();
        var executor = AdminOperationTestServices.CreateExecutor(audit: audit);
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var settings = new AdminWriteSettings { ReadOnly = false };
        var plugins = new PluginWriteOperations(provider, source, new PlugInManager([], NullLoggerFactory.Instance, null, null), executor, confirmations, settings);
        var writes = new ConfigurationWriteOperations(provider, source, executor, confirmations, settings, audit, plugins);
        var tasks = new ConfigurationTaskOperations(source, writes, executor, provider);

        var spawnsJson = (await tasks.SpawnsListAsync(0, 0, 20, CancellationToken.None).ConfigureAwait(false)).ToJsonString();
        Assert.That(spawnsJson, Does.Contain("Budge Dragon"));
        AssertNoRawMetadata(spawnsJson, "ConfigurationTaskOperations.SpawnsListAsync");

        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var accounts = new AccountReadOperations(provider, source, login.Object);
        var characterJson = (await accounts.GetCharacterAsync("ClassicAnn", CancellationToken.None).ConfigureAwait(false)).ToJsonString();
        Assert.That(characterJson, Does.Contain("Sword of Assassin"));
        Assert.That(characterJson, Does.Contain("Evil Spirit"));
        Assert.That(characterJson, Does.Contain("Dark Wizard"));
        AssertNoRawMetadata(characterJson, "AccountReadOperations.GetCharacterAsync");
    }

    private static async Task<(InMemoryPersistenceContextProvider Provider, GameConfiguration Config)> CreateClassic097dWorldAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<GameConfiguration>();
        config.MaximumLevel = 350;

        var lorencia = ctx.CreateNew<GameMapDefinition>();
        lorencia.Number = 0;
        lorencia.IsActive = true;
        lorencia.Name = new LocalizedString("Lorencia||de=LorenciaDE||vi=Lục Địa Lorencia||@src=Classic/097d||@stamp=1");
        lorencia.TerrainData = new byte[3 + (256 * 256)];

        var devias = ctx.CreateNew<GameMapDefinition>();
        devias.Number = 2;
        devias.IsActive = true;
        devias.Name = new LocalizedString("Devias||de=DeviasDE||vi=Thành Tuyết Devias||@src=Classic/097d||@stamp=2");
        devias.TerrainData = new byte[3 + (256 * 256)];

        var budgeDragon = ctx.CreateNew<MonsterDefinition>();
        budgeDragon.Number = 2;
        budgeDragon.Designation = new LocalizedString("Budge Dragon||de=Knospendrache||vi=Rồng Nhỏ||@src=Classic/097d||@stamp=3");
        config.Monsters.Add(budgeDragon);

        var spawn = ctx.CreateNew<MonsterSpawnArea>();
        spawn.MonsterDefinition = budgeDragon;
        spawn.X1 = 120;
        spawn.Y1 = 120;
        spawn.X2 = 130;
        spawn.Y2 = 130;
        spawn.Quantity = 5;
        spawn.SpawnTrigger = SpawnTrigger.Automatic;
        lorencia.MonsterSpawns.Add(spawn);

        var nullMonsterSpawn = ctx.CreateNew<MonsterSpawnArea>();
        nullMonsterSpawn.MonsterDefinition = null;
        nullMonsterSpawn.X1 = 140;
        nullMonsterSpawn.Y1 = 140;
        nullMonsterSpawn.X2 = 145;
        nullMonsterSpawn.Y2 = 145;
        nullMonsterSpawn.Quantity = 1;
        lorencia.MonsterSpawns.Add(nullMonsterSpawn);

        var exitGate = ctx.CreateNew<ExitGate>();
        exitGate.Map = devias;
        exitGate.X1 = 210;
        exitGate.Y1 = 40;
        exitGate.X2 = 212;
        exitGate.Y2 = 42;
        exitGate.Direction = Direction.South;
        devias.ExitGates.Add(exitGate);

        var lorenciaSpawnGate = ctx.CreateNew<ExitGate>();
        lorenciaSpawnGate.Map = lorencia;
        lorenciaSpawnGate.IsSpawnGate = true;
        lorenciaSpawnGate.X1 = 125;
        lorenciaSpawnGate.Y1 = 125;
        lorenciaSpawnGate.X2 = 130;
        lorenciaSpawnGate.Y2 = 130;
        lorenciaSpawnGate.Direction = Direction.South;
        lorencia.ExitGates.Add(lorenciaSpawnGate);

        var enterGate = ctx.CreateNew<EnterGate>();
        enterGate.Number = 1;
        enterGate.X1 = 10;
        enterGate.Y1 = 10;
        enterGate.X2 = 12;
        enterGate.Y2 = 12;
        enterGate.TargetGate = exitGate;
        lorencia.EnterGates.Add(enterGate);

        config.Maps.Add(lorencia);
        config.Maps.Add(devias);

        var dw = ctx.CreateNew<CharacterClass>();
        dw.Number = 0;
        dw.IsActive = true;
        dw.CanGetCreated = true;
        dw.Name = new LocalizedString("Dark Wizard||de=Zauberer||vi=Phù Thủy||@src=Classic/097d||@stamp=4");
        config.CharacterClasses.Add(dw);

        var dk = ctx.CreateNew<CharacterClass>();
        dk.Number = 16;
        dk.IsActive = true;
        dk.CanGetCreated = true;
        dk.Name = new LocalizedString("Dark Knight||de=Dunkler Ritter||vi=Chiến Binh||@src=Classic/097d||@stamp=5");
        config.CharacterClasses.Add(dk);

        var buff = ctx.CreateNew<MagicEffectDefinition>();
        buff.Number = 3;
        buff.Name = new LocalizedString("Greater Damage||de=Erhöhter Schaden||vi=Tăng Sát Thương||@src=Classic/097d||@stamp=6");
        var buffDuration = ctx.CreateNew<PowerUpDefinitionValue>();
        buffDuration.ConstantValue.Value = 60f;
        buff.Duration = buffDuration;
        var powerUp = ctx.CreateNew<PowerUpDefinition>();
        powerUp.TargetAttribute = Stats.MinimumPhysBaseDmg;
        var boost = ctx.CreateNew<PowerUpDefinitionValue>();
        boost.ConstantValue.Value = 15f;
        powerUp.Boost = boost;
        buff.PowerUpDefinitions.Add(powerUp);
        config.MagicEffects.Add(buff);

        var skill = ctx.CreateNew<Skill>();
        skill.Number = 9;
        skill.Name = new LocalizedString("Evil Spirit||de=Böser Geist||vi=Ma Pháp Hồn Ma||@src=Classic/097d||@stamp=7");
        config.Skills.Add(skill);

        var item = ctx.CreateNew<ItemDefinition>();
        item.Group = 0;
        item.Number = 4;
        item.IsActive = true;
        item.IntroducedIn = GameVersion.Version097d;
        item.Name = new LocalizedString("Sword of Assassin||de=Schwert des Assassinen||vi=Kiếm Sát Thủ||@src=Classic/097d||@stamp=8");
        config.Items.Add(item);

        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return (provider, config);
    }

    private static async Task SeedOfflineClassicCharacterAsync(InMemoryPersistenceContextProvider provider, GameConfiguration config)
    {
        using var pctx = provider.CreateNewPlayerContext(config);
        var account = pctx.CreateNew<Account>();
        account.LoginName = "classic_ann";

        var character = pctx.CreateNew<Character>();
        character.Name = "ClassicAnn";
        character.CurrentMap = config.Maps.First(m => m.Number == 0);
        character.CharacterClass = config.CharacterClasses.First(c => c.Number == 0);
        character.Inventory = pctx.CreateNew<ItemStorage>();
        character.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.Level, 150f));

        var sword = pctx.CreateNew<Item>();
        sword.ItemSlot = 0;
        sword.Definition = config.Items.First();
        sword.Durability = 30;
        character.Inventory.Items.Add(sword);

        var entry = pctx.CreateNew<SkillEntry>();
        entry.Skill = config.Skills.First();
        entry.Level = 1;
        character.LearnedSkills.Add(entry);

        account.Characters.Add(character);
        await pctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static IDataSource<GameConfiguration> CreateConfigSource(InMemoryPersistenceContextProvider provider, GameConfiguration config)
    {
        var mock = new Mock<IDataSource<GameConfiguration>>();
        mock.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        mock.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
        return mock.Object;
    }

    private static void AssertNoRawMetadata(string content, string surface)
    {
        Assert.That(content, Does.Not.Contain("||"), $"{surface} leaked raw LocalizedString delimiter '||'");
        Assert.That(content, Does.Not.Contain("@src="), $"{surface} leaked raw LocalizedString '@src='");
        Assert.That(content, Does.Not.Contain("@stamp="), $"{surface} leaked raw LocalizedString '@stamp='");
    }
}
