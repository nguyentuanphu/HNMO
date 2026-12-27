// <copyright file="NoticeLocalizationRegressionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MiniGames.Kanturu;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests verifying localized server notices resolve per recipient player culture.
/// </summary>
[TestFixture]
public class NoticeLocalizationRegressionTests
{
    private readonly List<IAsyncDisposable> _teardowns = new();

    /// <summary>
    /// Disposes test contexts and mini-games after each test.
    /// </summary>
    /// <returns>A task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var item in this._teardowns)
        {
            await item.DisposeAsync().ConfigureAwait(false);
        }

        this._teardowns.Clear();
    }

    /// <summary>
    /// Verifies <see cref="MiniGameContext"/> golden countdown messages translate <see cref="MiniGameDefinition.Name"/> per player culture.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MiniGameContext_ShowGoldenMessage_TranslatesDefinitionNamePerPlayerCultureAsync()
    {
        var enPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        enPlayer.Culture = CultureInfo.GetCultureInfo("en");
        enPlayer.SelectedCharacter!.Id = Guid.NewGuid();
        enPlayer.SelectedCharacter.Name = "EnHero";
        var viPlayer = await PlayerTestHelper.CreatePlayerAsync(enPlayer.GameContext).ConfigureAwait(false);
        viPlayer.Culture = CultureInfo.GetCultureInfo("vi");
        viPlayer.SelectedCharacter!.Id = Guid.NewGuid();
        viPlayer.SelectedCharacter.Name = "ViHero";

        var map = enPlayer.GameContext.Configuration.Maps.First(m => m.Number == 0);
        var defMock = new Mock<MiniGameDefinition>();
        defMock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        defMock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        defMock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        defMock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = map, X1 = 10, Y1 = 10, X2 = 12, Y2 = 12 });
        var def = defMock.Object;
        def.Type = MiniGameType.BloodCastle;
        def.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        def.EnterDuration = TimeSpan.FromMinutes(2);
        def.GameDuration = TimeSpan.FromMinutes(5);
        def.ExitDuration = TimeSpan.FromMinutes(1);
        def.MaximumPlayerCount = 10;
        def.Name = LocalizedString.WithVietnamese("Blood Castle", "Huyết Lâu");

        var mapInit = new Mock<IMapInitializer>();
        mapInit.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns<GameMapDefinition>(m => new GameMap(m, TimeSpan.FromMinutes(1), 16));

        var game = new TestMiniGameContext(new MiniGameMapKey(0, 0, string.Empty), def, enPlayer.GameContext, mapInit.Object);
        this._teardowns.Add(game);
        game.EnsureGameLoopRunning();
        Assert.That(await game.TryEnterAsync(enPlayer).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        Assert.That(await game.TryEnterAsync(viPlayer).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));

        await game.AnnounceStartsInAsync(5).ConfigureAwait(false);

        Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Blood Castle") && !m.Contains("Huyết Lâu")), MessageType.GoldenCenter), Times.Once);
        Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Huyết Lâu") && !m.Contains("Blood Castle")), MessageType.GoldenCenter), Times.Once);
    }

    /// <summary>
    /// Verifies GM mini-game start commands resolve the event definition name in the GM's culture.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task StartMiniGameCommand_TranslatesMiniGameNameForVietnameseGmAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("vi");
        var def = new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            Name = LocalizedString.WithVietnamese("Blood Castle", "Huyết Lâu"),
        };
        Mock.Get(player.GameContext.Configuration).Setup(c => c.MiniGameDefinitions).Returns(new List<MiniGameDefinition> { def });

        var strategy = new Mock<IPeriodicMiniGameStartPlugIn>();
        strategy.SetupGet(s => s.Key).Returns(MiniGameType.BloodCastle);
        strategy.Setup(s => s.IsEnabledOn(It.IsAny<IGameContext>())).Returns(false);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(strategy.Object);

        await new StartBloodCastleEventChatCommandPlugIn().HandleCommandAsync(player, "/startbc").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Huyết Lâu") && !m.Contains("Blood Castle")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Verifies <see cref="KanturuContext"/> translates destroyed required item names per player culture.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KanturuContext_RequiredItemDestroyed_TranslatesItemNamePerPlayerCultureAsync()
    {
        var enPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        enPlayer.Culture = CultureInfo.GetCultureInfo("en");
        var viPlayer = await PlayerTestHelper.CreatePlayerAsync(enPlayer.GameContext).ConfigureAwait(false);
        viPlayer.Culture = CultureInfo.GetCultureInfo("vi");

        var item = enPlayer.PersistenceContext.CreateNew<Item>();
        item.Definition = new BasicModel.ItemDefinition
        {
            Name = LocalizedString.WithVietnamese("Moonstone Pendant", "Dây chuyền Đá Mặt Trăng"),
            Group = 13,
            Number = 38,
            Width = 1,
            Height = 1,
            Durability = 1,
        };

        await KanturuContext.NotifyRequiredItemDestroyedAsync(enPlayer, nameof(PlayerMessage.KanturuRequiredItemDestroyed), item).ConfigureAwait(false);
        await KanturuContext.NotifyRequiredItemDestroyedAsync(viPlayer, nameof(PlayerMessage.KanturuRequiredItemDestroyed), item).ConfigureAwait(false);

        Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Moonstone Pendant") && !m.Contains("Dây chuyền")), MessageType.BlueNormal), Times.Once);
        Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Dây chuyền Đá Mặt Trăng") && !m.Contains("Moonstone Pendant")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Verifies <see cref="PeriodicInvasionConfiguration"/> and <see cref="BaseInvasionPlugIn{TConfiguration}"/> resolve invasion notices in player culture.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PeriodicInvasion_DefaultsAndFallbackUsePlayerCultureAsync()
    {
        var defaults = new PeriodicInvasionConfiguration();
        var vi = CultureInfo.GetCultureInfo("vi");
        var en = CultureInfo.GetCultureInfo("en");

        Assert.Multiple(() =>
        {
            Assert.That(defaults.StartMessage.GetTranslation(en), Is.EqualTo("Invasion has started!"));
            Assert.That(defaults.StartMessage.GetTranslation(vi), Is.Not.EqualTo("Invasion has started!"));
            Assert.That(defaults.StartMessage.GetTranslation(vi), Does.Contain("xâm lăng"));
            Assert.That(defaults.EndMessage.GetTranslation(en), Is.EqualTo("Invasion has ended!"));
            Assert.That(defaults.EndMessage.GetTranslation(vi), Is.Not.EqualTo("Invasion has ended!"));
        });

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = vi;
        var map = player.GameContext.Configuration.Maps.First();
        map.Name = LocalizedString.WithVietnamese("Lorencia", "Lorencia");

        var invasion = new TestInvasionPlugIn
        {
            Configuration = new PeriodicInvasionConfiguration { StartMessage = default },
        };
        var state = new InvasionGameServerState(player.GameContext);
        state.RegisterMap((ushort)map.Number);
        state.SetAnnouncedMaps([(ushort)map.Number]);

        var prevUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = en;
            await invasion.SendStartMessageForTestAsync(player, state).ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUiCulture;
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync("[Lorencia] Xâm lăng!", MessageType.GoldenCenter), Times.Once);
    }

    /// <summary>
    /// Verifies locked class creation error uses localized player message and class name instead of slash-bilingual literals.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CreateCharacterAction_LockedClassMessage_LocalizesWithoutSlashBilingualAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext([]);
        ctx.Configuration.MaximumCharactersPerAccount = 5;
        var home = ctx.Configuration.Maps.Single();
        home.IsActive = true;
        var lockedClass = new BasicModel.CharacterClass
        {
            Number = 16,
            CanGetCreated = true,
            IsActive = true,
            HomeMap = home,
            LevelRequirementByCreation = 250,
            Name = LocalizedString.WithVietnamese("Dark Lord", "Chúa Tể"),
        };
        ctx.Configuration.CharacterClasses.Add(lockedClass);

        var enPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        Mock.Get(enPlayer.Account!).Setup(a => a.Characters).Returns(new List<Character>());
        await enPlayer.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await enPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        enPlayer.Culture = CultureInfo.GetCultureInfo("en");

        var viPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        Mock.Get(viPlayer.Account!).Setup(a => a.Characters).Returns(new List<Character>());
        await viPlayer.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await viPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        viPlayer.Culture = CultureInfo.GetCultureInfo("vi");

        var action = new CreateCharacterAction();
        await action.CreateCharacterAsync(enPlayer, "DlHeroEn", lockedClass.Number).ConfigureAwait(false);
        await action.CreateCharacterAsync(viPlayer, "DlHeroVi", lockedClass.Number).ConfigureAwait(false);

        Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Dark Lord") && m.Contains("250") && !m.Contains(" / ") && !m.Contains("nhân vật")), MessageType.BlueNormal), Times.Once);
        Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Chúa Tể") && m.Contains("250") && !m.Contains(" / ") && !m.Contains("needed first")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Verifies Gremory Case listing and eviction notices translate item names for the player's culture.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GremoryCaseService_ListJsonAndNotifyEvicted_LocalizeItemNamesForPlayerCultureAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("vi");
        var def = new BasicModel.ItemDefinition
        {
            Name = LocalizedString.WithVietnamese("Jewel of Bless", "Ngọc Ước Nguyện"),
            Group = 14,
            Number = 13,
            Width = 1,
            Height = 1,
            Durability = 1,
        };
        player.GameContext.Configuration.Items.Add(def);

        var selected = player.SelectedCharacter!;
        var entry = new GremoryCaseEntry(
            Guid.NewGuid(),
            new GremoryCaseReward
            {
                Realm = "s9",
                Storage = GremoryCaseStorage.Character,
                CharacterId = selected.Id,
                CharacterName = selected.Name,
                Source = GremoryCaseSource.BloodCastle,
                AuthCode = 123456,
                Item = new GremoryCaseItem { Group = 14, Number = 13, Durability = 1 },
            },
            DateTime.UtcNow);

        var listJson = GremoryCaseService.ListJson(player, [entry]);
        using var listDoc = JsonDocument.Parse(listJson);
        var listedName = listDoc.RootElement.GetProperty("rewards")[0].GetProperty("name").GetString();
        Assert.That(listedName, Is.EqualTo("Ngọc Ước Nguyện"));

        await GremoryCaseService.NotifyEvictedAsync(player, [entry]).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!)
            .Verify(
                v => v.ShowGremoryCaseNoticeAsync(It.Is<string>(j => NoticeMessageContains(j, "Ngọc Ước Nguyện") && !NoticeMessageContains(j, "Jewel of Bless"))),
                Times.Once);
    }

    /// <summary>
    /// Verifies <c>/language</c> listing localizes language descriptions without leaking English names in Vietnamese.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ChangeLanguageChatCommand_AvailableLanguages_OmitsEnglishNamesForVietnamesePlayerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("vi");

        await new ChangeLanguageChatCommandPlugIn().HandleCommandAsync(player, "/language invalid").ConfigureAwait(false);

        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Invocations
            .Where(i => i.Method.Name == nameof(IShowMessagePlugIn.ShowMessageAsync))
            .Select(i => (string)i.Arguments[0]!)
            .ToList();

        Assert.That(messages, Has.Some.Contains("Tiếng Anh"));
        Assert.That(messages, Has.Some.Contains("vi - Tiếng Việt"));
        Assert.That(messages, Has.None.Contains("/ Vietnamese"));
        Assert.That(messages, Has.None.Contains("/ German"));
        Assert.That(messages, Has.None.Contains("/ English"));

        var enLineForEn = ChangeLanguageChatCommandPlugIn.FormatLanguageLine(CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("en"));
        Assert.That(enLineForEn.Trim(), Is.EqualTo("en - English"));
    }

    /// <summary>
    /// Verifies audited Vietnamese <see cref="PlayerMessage"/> entries say <c>server</c> instead of <c>máy chủ</c>.
    /// </summary>
    [Test]
    public void PlayerMessageVi_AuditedKeys_UseServerInsteadOfMayChu()
    {
        var vi = CultureInfo.GetCultureInfo("vi");
        var keys = new[]
        {
            nameof(PlayerMessage.MiniGameNotConfigured),
            nameof(PlayerMessage.GuildWarIsOff),
            nameof(PlayerMessage.CrywolfBattleOnOtherServer),
            nameof(PlayerMessage.PentagramSystemIsOff),
            nameof(PlayerMessage.HostUpdateRestartInMinutes),
            nameof(PlayerMessage.HostUpdateRestartNow),
            nameof(PlayerMessage.CashShopHigherPriceThanShown),
        };

        foreach (var key in keys)
        {
            var value = PlayerMessage.ResourceManager.GetString(key, vi);
            Assert.That(value, Is.Not.Null.And.Not.Empty, key);
            Assert.That(value!, Does.Not.Contain("máy chủ").IgnoreCase, key);
            Assert.That(value!, Does.Contain("server").IgnoreCase, key);
        }
    }

    private static bool NoticeMessageContains(string json, string substring)
    {
        using var doc = JsonDocument.Parse(json);
        var message = doc.RootElement.GetProperty("message").GetString() ?? string.Empty;
        return message.Contains(substring, StringComparison.Ordinal);
    }

    private sealed class TestMiniGameContext(MiniGameMapKey key, MiniGameDefinition definition, IGameContext gameContext, IMapInitializer mapInitializer)
        : MiniGameContext(key, definition, gameContext, mapInitializer)
    {
        public ValueTask AnnounceStartsInAsync(int minutes)
            => this.ShowGoldenMessageAsync(nameof(PlayerMessage.MiniGameStartsInMinutesFormat), this.Definition.Name, minutes);
    }

    private sealed class TestInvasionPlugIn : BaseInvasionPlugIn<PeriodicInvasionConfiguration>
    {
        public Task SendStartMessageForTestAsync(Player player, InvasionGameServerState state)
            => this.TrySendStartMessageAsync(player, state);
    }
}
