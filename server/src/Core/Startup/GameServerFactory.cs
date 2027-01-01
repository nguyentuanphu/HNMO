// <copyright file="GameServerFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.AntiDupe;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer.Archive;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Makes game servers with a listener for each of their ports.</summary>
/// <param name="guildServer">The guild server.</param>
/// <param name="eventPublisher">Tells other servers what happens.</param>
/// <param name="loginServer">The login server.</param>
/// <param name="friendServer">The friend server.</param>
/// <param name="persistenceContextProvider">Gives access to the data.</param>
/// <param name="plugInManager">The plug-ins.</param>
/// <param name="registrations">Get to know the servers. Each endpoint is only told to the connect servers of its own client version.</param>
/// <param name="addressResolver">Finds the address for the clients.</param>
/// <param name="mapHostLocator">Finds maps on other servers.</param>
/// <param name="hostSettings">What the host decides.</param>
/// <param name="loggerFactory">Makes loggers.</param>
/// <param name="realm">The realm.</param>
/// <param name="changeMediator">Tells about changed settings.</param>
/// <param name="packetArchive">Keeps the packets of the players.</param>
/// <param name="restrictions">What players may not do.</param>
/// <param name="loginRules">The login lockout rules.</param>
/// <param name="accountBlocks">The account/character/address/device block list.</param>
/// <param name="giftItemRegistry">The gift-bound item registry (ensures startup default configuration runs).</param>
/// <param name="arenaBattleService">Optional Arena battle service wired into active <see cref="ArenaTeamRulesPlugIn"/> instances.</param>
/// <param name="featureStateCache">Optional 1.0.9 feature-state cache wired into active <see cref="MultiVaultPlugIn"/> and <see cref="AccountSafetyPlugIn"/> instances.</param>
/// <param name="stateStore">Optional state store wired into <see cref="MiniGameRefundStore"/>, <see cref="ExtraEventPrizesPlugIn"/>, <see cref="MarketPlugIn"/>, and <see cref="JewelBankPlugIn"/>.</param>
/// <param name="miniGameRefundStore">Optional shared mini-game refund store configured on each created game context.</param>
/// <param name="gmPermissionStore">Optional persistent staff permission and audit store wired into <see cref="GameContext.GmGiftGate"/>.</param>
public sealed class GameServerFactory(
    IGuildServer guildServer,
    IEventPublisher eventPublisher,
    ILoginServer loginServer,
    IFriendServer friendServer,
    IPersistenceContextProvider persistenceContextProvider,
    PlugInManager plugInManager,
    GameServerRegistrations registrations,
    IIpAddressResolver addressResolver,
    IMapHostLocator mapHostLocator,
    IServerHostSettings hostSettings,
    ILoggerFactory loggerFactory,
    RealmKind realm = RealmKind.SeasonSix,
    IConfigurationChangeMediator? changeMediator = null,
    IPacketArchive? packetArchive = null,
    IPlayerRestrictions? restrictions = null,
    ILoginRules? loginRules = null,
    IAccountBlocks? accountBlocks = null,
    GiftItemRegistry? giftItemRegistry = null,
    ArenaBattleService? arenaBattleService = null,
    HnmoFeatureStateCache? featureStateCache = null,
    IHnmoStateStore? stateStore = null,
    MiniGameRefundStore? miniGameRefundStore = null,
    GmPermissionStore? gmPermissionStore = null)
    : IGameServerFactory
{
    private readonly GiftItemRegistry? _giftItemRegistry = giftItemRegistry;

    /// <inheritdoc />
    public IGameServer Create(GameServerDefinition definition)
    {
        _ = this._giftItemRegistry;
        var startupLogger = loggerFactory.CreateLogger<GameServerFactory>();
        featureStateCache?.WirePlugIns(plugInManager);
        if (stateStore is not null)
        {
            GuildWarPendingVictoryStore.ConfigureFor(guildServer, new GuildWarPendingVictoryStore(stateStore, HnmoSaveFolder.DefaultStateFileName), startupLogger);
            foreach (var extraPrizes in plugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<ExtraEventPrizesPlugIn>())
            {
                extraPrizes.StateStore = stateStore;
                extraPrizes.StateFileName = HnmoSaveFolder.DefaultStateFileName;
            }
        }

        if (arenaBattleService is not null)
        {
            foreach (var rules in plugInManager.GetActivePlugInsOf<IPlayerAttackRestrictionPlugIn>().OfType<ArenaTeamRulesPlugIn>())
            {
                rules.BattleService = arenaBattleService;
            }

            try
            {
                var refunded = arenaBattleService.RankingStore.RefundAllPendingPurchases(DateTime.UtcNow);
                if (refunded > 0)
                {
                    startupLogger.LogInformation("Refunded {Count} unresolved Arena Honor Shop purchase(s) on startup.", refunded);
                }
            }
#pragma warning disable CA1031 // Startup continues even if a transient store error delays Arena refund recovery.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                startupLogger.LogWarning(ex, "Could not refund unresolved Arena Honor Shop purchases on startup.");
            }

            try
            {
                var flushed = arenaBattleService.FlushPendingResults();
                if (flushed > 0)
                {
                    startupLogger.LogInformation("Flushed {Count} pending Arena match result(s) on startup.", flushed);
                }
            }
#pragma warning disable CA1031 // Startup continues even if a transient store error delays pending match replay.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                startupLogger.LogWarning(ex, "Could not flush pending Arena match results on startup.");
            }
        }

        var server = new GameServer(
            definition,
            guildServer,
            eventPublisher,
            loginServer,
            persistenceContextProvider,
            friendServer,
            loggerFactory,
            plugInManager,
            changeMediator,
            mapHostLocator,
            realm,
            packetArchive: packetArchive,
            restrictions: restrictions,
            loginRules: loginRules,
            accountBlocks: accountBlocks);
        if (accountBlocks is not null)
        {
            server.Context.AccountBlocks.RegisterSessionKicker(async issued =>
            {
                var players = await server.Context.GetPlayersAsync().ConfigureAwait(false);
                var notice = server.Context.AccountBlocks.CreateNotice(issued.Block);
                foreach (var online in players)
                {
                    var matched = issued.Kind switch
                    {
                        BlockKind.Account => issued.MatchesValue(online.Account?.LoginName),
                        BlockKind.Character => issued.MatchesValue(online.SelectedCharacter?.Name),
                        BlockKind.Address => issued.MatchesValue((online as IHasIpAddress)?.IpAddress),
                        BlockKind.Device => issued.MatchesValue((online as IHasClientMachineId)?.ClientMachineId),
                        _ => false,
                    };

                    if (!matched)
                    {
                        continue;
                    }

                    try
                    {
                        await online.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(notice.Json)).ConfigureAwait(false);
                        await online.InvokeViewPlugInAsync<IShowMessagePlugIn>(v => v.ShowMessageAsync(online.GetText(notice.Text, notice.VietnameseText), MessageType.BlueNormal)).ConfigureAwait(false);
                    }
#pragma warning disable CA1031 // Best effort notice before disconnecting banned session.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        startupLogger.LogWarning(ex, "Could not deliver ban notice before disconnecting session.");
                    }

                    await online.DisconnectAsync().ConfigureAwait(false);
                }
            });
        }

        if (miniGameRefundStore is not null)
        {
            MiniGameRefundStore.ConfigureForContext(server.Context, miniGameRefundStore);
        }
        else if (stateStore is not null)
        {
            MiniGameRefundStore.ConfigureForContext(server.Context, new MiniGameRefundStore(stateStore, HnmoSaveFolder.DefaultStateFileName));
        }

        if (stateStore is not null)
        {
            ExtraEventPrizesPlugIn.ConfigureForContext(server.Context, stateStore, HnmoSaveFolder.DefaultStateFileName);
            DuplicateItemDetector.ConfigureForContext(
                server.Context,
                new DuplicateItemDetector(
                    stateStore,
                    new DuplicateItemDetectorOptions { FileName = HnmoSaveFolder.DefaultStateFileName },
                    loggerFactory.CreateLogger<DuplicateItemDetector>()));
            ItemAuctionService.ConfigureForContext(
                server.Context,
                new ItemAuctionService(
                    stateStore,
                    new ItemAuctionConfiguration { FileName = HnmoSaveFolder.DefaultStateFileName },
                    loggerFactory.CreateLogger<ItemAuctionService>()));
            if (server.Context is GameContext activityGameContext)
            {
                activityGameContext.ActivityLog.ConfigurePersistence(
                    new HNMO.GameLogic.ActivityLog.HnmoStateStoreActivityLogPersistence(stateStore, HnmoSaveFolder.DefaultStateFileName));
            }
        }

        HostFeatureSwitches.SetFor(server.Context, hostSettings.PlanFeatureSwitches);
        if (gmPermissionStore is not null && server.Context is GameContext gameContext)
        {
            gameContext.GmGiftGate = new GmGiftCommandGate(gmPermissionStore, this._giftItemRegistry);
        }

        if (MarketPlugIn.Find(server.Context) is { } market)
        {
            market.WireDefaultHooks(persistenceContextProvider, server.Context.Configuration, server.Context.Clock, realm, loggerFactory, stateStore);
        }

        if (JewelBankPlugIn.Find(server.Context) is { } jewelBank)
        {
            jewelBank.Logger ??= loggerFactory.CreateLogger<JewelBankPlugIn>();
            if (stateStore is not null && ReferenceEquals(jewelBank.StateStore, HnmoStateStore.Shared))
            {
                jewelBank.StateStore = stateStore;
            }
        }

        var engagementSettingsPath = Environment.GetEnvironmentVariable("HNMO_ENGAGEMENT_SETTINGS_PATH");
        if (!string.IsNullOrWhiteSpace(engagementSettingsPath)
            && EngagementPlugIn.Find(server.Context) is { } engagement)
        {
            try
            {
                var json = System.IO.File.Exists(engagementSettingsPath)
                    ? System.IO.File.ReadAllText(engagementSettingsPath)
                    : null;
                engagement.TryApplySettingsJson(json, startupLogger);
            }
#pragma warning disable CA1031 // Optional startup engagement JSON must fall back cleanly to disabled defaults.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                startupLogger.LogWarning(ex, "Could not load engagement settings JSON from '{Path}'; falling back to disabled defaults.", engagementSettingsPath);
                engagement.TryApplySettingsJson(null, startupLogger);
            }
        }

        if (server.Context is GameContext customModulesContext)
        {
            _ = HNMO.GameLogic.CustomModules.CustomModuleHostLoader.TryLoadFromEnvironment(customModulesContext, startupLogger);
        }

        foreach (var endpoint in definition.Endpoints)
        {
            // Without this, every client would count as the default version after its login.
            if (endpoint.Client is { Version: { Length: > 0 } version } client)
            {
                ClientVersionResolver.Register(version, new(client.Season, client.Episode, client.Language));
            }

            server.AddListener(new DefaultTcpGameServerListener(
                endpoint,
                server.CreateServerInfo(),
                server.Context,
                registrations.Get(endpoint.Client),
                addressResolver,
                loggerFactory,
                null,
                hostSettings.ConnectionIdleTimeout,
                hostSettings.PreAuthGate));
        }

        return server;
    }
}
