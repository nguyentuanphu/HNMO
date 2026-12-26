// <copyright file="HnmoAccountLanguageHandlerPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests for <see cref="HnmoAccountLanguageHandlerPlugIn"/>, <see cref="AccountLanguagePreferences"/>,
/// and bilingual per-player event notices and answers.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HnmoAccountLanguageHandlerPlugInTests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Saves the active shared account store before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousStore = SharedAccountStore.Current;

    /// <summary>Restores the active shared account store after each test.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previousStore;

    private static byte[] BuildAccountLanguagePacket(string code)
    {
        var packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = 12;
        packet[2] = 0xF5;
        packet[3] = HnmoAccountLanguage.SubCode;
        var bytes = Encoding.ASCII.GetBytes(code);
        Array.Copy(bytes, 0, packet, 4, Math.Min(bytes.Length, 8));
        return packet;
    }

    /// <summary>
    /// Verifies that receiving <see cref="HnmoAccountLanguage"/> updates session culture, local account,
    /// and shared account store across locales such as <c>vi</c>, <c>vi-VN</c>, and <c>en</c>.
    /// </summary>
    [Test]
    public async ValueTask PacketUpdatesSessionCultureLocalAccountAndSharedStoreAsync()
    {
        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync("vnplayer", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        SharedAccountStore.Current = sharedStore.Object;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = "vnplayer";
        player.Account.LanguageIsoCode = "en";
        player.Culture = CultureInfo.GetCultureInfo("en");

        var handler = new HnmoAccountLanguageHandlerPlugIn();
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi-VN")).ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("vi"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("vnplayer", "vi", It.IsAny<CancellationToken>()), Times.Once);

        // Switching back to English works as well.
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("en")).ConfigureAwait(false);
        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
        sharedStore.Verify(s => s.SetAccountLanguageAsync("vnplayer", "en", It.IsAny<CancellationToken>()), Times.Once);

        // Unsupported language codes leave state unchanged.
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("xx")).ConfigureAwait(false);
        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));

        // When ISharedAccountStore.SetAccountLanguageAsync returns false, IPersistenceContextProvider fallback updates shared DB.
        var sharedProvider = new InMemoryPersistenceContextProvider();
        using (var seedCtx = sharedProvider.CreateNewPlayerContext(player.GameContext.Configuration))
        {
            var seeded = seedCtx.CreateNew<HNMO.DataModel.Entities.Account>();
            seeded.LoginName = "vnplayer";
            seeded.LanguageIsoCode = "en";
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var fallbackStore = new Mock<ISharedAccountStore>();
        fallbackStore.Setup(s => s.SetAccountLanguageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var fallbackComposite = fallbackStore.As<IPersistenceContextProvider>();
        fallbackComposite.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Returns(() => sharedProvider.CreateNewPlayerContext(player.GameContext.Configuration));
        SharedAccountStore.Current = fallbackStore.Object;

        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);
        using (var verifyCtx = sharedProvider.CreateNewPlayerContext(player.GameContext.Configuration))
        {
            var sharedAcc = await verifyCtx.GetAccountByLoginNameAsync("vnplayer").ConfigureAwait(false);
            Assert.That(sharedAcc!.LanguageIsoCode, Is.EqualTo("vi"));
        }
    }

    /// <summary>
    /// Verifies that unauthenticated sessions cannot mutate culture or database state via <see cref="HnmoAccountLanguage"/>.
    /// </summary>
    [Test]
    public async ValueTask UnauthenticatedSessionIsIgnoredAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = null;
        player.Culture = CultureInfo.GetCultureInfo("en");

        var handler = new HnmoAccountLanguageHandlerPlugIn();
        await handler.HandlePacketAsync(player, BuildAccountLanguagePacket("vi")).ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("en"));
    }

    /// <summary>
    /// Verifies that event announcements (e.g. Chaos Castle open notice) and gameplay answers reach
    /// English and Vietnamese players simultaneously in each player's own account language.
    /// </summary>
    [Test]
    public async ValueTask EventNoticesAndAnswersUseEachPlayersCultureAsync()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var enPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var viPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(enPlayer).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(viPlayer).ConfigureAwait(false);
        enPlayer.Culture = CultureInfo.GetCultureInfo("en");
        viPlayer.Culture = CultureInfo.GetCultureInfo("vi");

        await gameContext.SendGlobalNotificationAsync(ChaosCastleStartConfiguration.Default.EntranceOpenedMessage, 5).ConfigureAwait(false);

        var enView = Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        var viView = Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        enView.Verify(v => v.ShowMessageAsync("Chaos Castle entrance is open and closes in 5 minute(s).", MessageType.GoldenCenter), Times.Once);
        viView.Verify(v => v.ShowMessageAsync("Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau 5 phút.", MessageType.GoldenCenter), Times.Once);

        // Verify GuildLimitsPlugIn per-player answers.
        var guildPlugIn = new GuildLimitsPlugIn { Configuration = new GuildLimitsConfiguration { MinimumCreateLevel = 200 } };
        viPlayer.Attributes![Stats.Level] = 100;
        var cancel = new CancelEventArgs();
        await guildPlugIn.GuildCreatingAsync(viPlayer, cancel).ConfigureAwait(false);
        Assert.That(cancel.Cancel, Is.True);
        viView.Verify(v => v.ShowMessageAsync("Cần cấp 200 để lập bang hội.", MessageType.BlueNormal), Times.Once);

        enPlayer.Attributes![Stats.Level] = 100;
        var cancelEn = new CancelEventArgs();
        await guildPlugIn.GuildCreatingAsync(enPlayer, cancelEn).ConfigureAwait(false);
        Assert.That(cancelEn.Cancel, Is.True);
        enView.Verify(v => v.ShowMessageAsync("A guild can be created from level 200.", MessageType.BlueNormal), Times.Once);

        // Verify ServerAnnouncementsPlugIn produces bilingual defaults regardless of host OS culture.
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var cfg = (ServerAnnouncementsConfiguration)new ServerAnnouncementsPlugIn().CreateDefaultConfig();
            Assert.That(cfg.Messages.First().Text.GetTranslation(CultureInfo.GetCultureInfo("en")), Is.EqualTo("Our team will never ask you for your password."));
            Assert.That(cfg.Messages.First().Text.GetTranslation(CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Đội ngũ quản trị sẽ không bao giờ hỏi mật khẩu của bạn."));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }
    }
}
