// <copyright file="PlugInPages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.Discord;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.PlugIns.CatchupCap;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.MossMerchant;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Resets;

/// <summary>
/// Maps plug-ins that have dedicated AdminPanel pages besides the switch on <c>/plugins</c>,
/// so the Plugins list can link straight to each feature's page.
/// </summary>
public static class PlugInPages
{
    private static readonly IReadOnlyDictionary<Guid, string> Routes = new Dictionary<Guid, string>
    {
        // Generic <PlugInSettingsEditor>-backed pages
        [typeof(GoblinPointsForPlayTimePlugIn).GUID] = "coins-currencies",
        [typeof(PlayerShopCurrenciesFeaturePlugIn).GUID] = "coins-currencies",
        [typeof(StatResetFeaturePlugIn).GUID] = "stat-reset",
        [typeof(MonsterAttributeScaler).GUID] = "monster-strength",
        [typeof(ServerAnnouncementsPlugIn).GUID] = "server-announcements",
        [typeof(MaximumConnectionsPerIpPlugIn).GUID] = "connection-limits",
        [typeof(LoginTimeoutPlugIn).GUID] = "connection-limits",
        [typeof(MuHelperFeaturePlugIn).GUID] = "autoplay",

        // Consolidated Autoplay & Bots
        [typeof(UltimateAutoPlayPlugIn).GUID] = "autoplay",
        [typeof(OfflineLevelingChatCommandPlugIn).GUID] = "autoplay",
        [typeof(BotFeaturePlugIn).GUID] = "bots",

        // Dedicated custom AdminPanel pages
        [typeof(AccountSafetyPlugIn).GUID] = "account-safety",
        [typeof(ActivityLogPlugIn).GUID] = "activity-log",
        [typeof(AntiCheatPlugIn).GUID] = "anti-cheat",
        [typeof(ArenaPlugIn).GUID] = "arena",
        [typeof(ArenaShopPlugIn).GUID] = "arena",
        [typeof(BankTopUpPlugIn).GUID] = "bank-topups",
        [typeof(BannedWordsPlugIn).GUID] = "banned-words",
        [typeof(BonusEventsPlugIn).GUID] = "gameplay-rules",
        [typeof(BufferNpcPlugIn).GUID] = "buffer-npc",
        [typeof(BugReportsPlugIn).GUID] = "bug-reports",
        [typeof(CashShopFeaturePlugIn).GUID] = "cash-shop-catalog",
        [typeof(CatchupCapPlugIn).GUID] = "catchup",
        [typeof(ChaosRatesPlugIn).GUID] = "vault-chaos-rewards",
        [typeof(ChatSpamGuardPlugIn).GUID] = "banned-words",
        [typeof(ClearInventoryChatCommandPlugIn).GUID] = "chat-commands",
        [typeof(CombatLimitsPlugIn).GUID] = "gameplay-rules",
        [typeof(CombiningLeftoversPlugIn).GUID] = "leftovers",
        [typeof(CommunityPlugIn).GUID] = "community",
        [typeof(CrywolfPlugIn).GUID] = "s6-events",
        [typeof(CustomRanksPlugIn).GUID] = "custom-ranks",
        [typeof(DifficultyPlugIn).GUID] = "difficulty",
        [typeof(DiscordIntegrationFeaturePlugIn).GUID] = "discord",
        [typeof(DoppelgangerFeaturePlugIn).GUID] = "timetable",
        [typeof(DuplicateItemsPlugIn).GUID] = "duplicate-items",
        [typeof(EconomyDashboardPlugIn).GUID] = "economy-dashboard",
        [typeof(EscrowContractsPlugIn).GUID] = "escrow-contracts",
        [typeof(EventAlertsPlugIn).GUID] = "event-alerts",
        [typeof(FixedItemOptionsPlugIn).GUID] = "fixed-options",
        [typeof(GameEventPublisherPlugIn).GUID] = "discord",
        [typeof(GameNamePlugIn).GUID] = "brand",
        [typeof(GiftCodesPlugIn).GUID] = "gift-codes",
        [typeof(GuildLimitsPlugIn).GUID] = "gameplay-rules",
        [typeof(GuildsPlugIn).GUID] = "guilds-levels-ladder",
        [typeof(HnmoStateRetentionPlugIn).GUID] = "state-retention",
        [typeof(ImperialGuardianFeaturePlugIn).GUID] = "timetable",
        [typeof(ItemRegistrationFeaturePlugIn).GUID] = "item-definitions",
        [typeof(ItemStackPlugIn).GUID] = "item-definitions",
        [typeof(JewelBankPlugIn).GUID] = "jewel-bank",
        [typeof(KundunHealthRefillPlugIn).GUID] = "world-bosses-rankings",
        [typeof(LiveViewPlugIn).GUID] = "live-view",
        [typeof(LuckyNumberPlugIn).GUID] = "lucky-number",
        [typeof(MapRulesPlugIn).GUID] = "gameplay-rules",
        [typeof(MarketPlugIn).GUID] = "market",
        [typeof(ItemAuctionPlugIn).GUID] = "auction",
        [typeof(MarriagePlugIn).GUID] = "marriage",
        [typeof(MissionsPlugIn).GUID] = "missions-rewards",
        [typeof(MonsterAiPlugIn).GUID] = "gameplay-rules",
        [typeof(PlayerRulesPlugIn).GUID] = "gameplay-rules",
        [typeof(AbsentGuildMasterPlugIn).GUID] = "gameplay-rules",
        [typeof(MossGamblePlugIn).GUID] = "s6-events",
        [typeof(MountChainPlugIn).GUID] = "mounts",
        [typeof(MultiVaultPlugIn).GUID] = "vault-chaos-rewards",
        [typeof(NewsPlugIn).GUID] = "news",
        [typeof(NpcChatCommandPlugIn).GUID] = "chat-commands",
        [typeof(OfflineTradePlugIn).GUID] = "off-trade",
        [typeof(OfflineWhisperPlugIn).GUID] = "chat-log",
        [typeof(OnboardingPlugIn).GUID] = "onboarding-starter-kit",
        [typeof(OpenWarehouseChatCommandPlugIn).GUID] = "chat-commands",
        [typeof(PartyOptionsPlugIn).GUID] = "party-options",
        [typeof(PkClearChatCommandPlugIn).GUID] = "chat-commands",
        [typeof(PlayerRankingPlugIn).GUID] = "rankings-settings",
        [typeof(PostChatCommandPlugIn).GUID] = "chat-commands",
        [typeof(QolPlugIn).GUID] = "qol-settings",
        [typeof(RaklionPlugIn).GUID] = "timetable",
        [typeof(RateTuningPlugIn).GUID] = "rate-tuning",
        [typeof(ResetFeaturePlugIn).GUID] = "resets-relife",
        [typeof(ResetOptionsPlugIn).GUID] = "resets-relife",
        [typeof(S6EventsPlugIn).GUID] = "s6-events",
        [typeof(SeasonNineEventsPlugIn).GUID] = "s9-events",
        [typeof(SeasonNineSystemsPlugIn).GUID] = "s9-systems",
        [typeof(SeasonPlanPlugIn).GUID] = "season-plan",
        [typeof(TalismanPlugIn).GUID] = "talismans",
        [typeof(TeleportNpcPlugIn).GUID] = "teleport-npc",
        [typeof(TimetablePlugIn).GUID] = "timetable",
        [typeof(TopRacesPlugIn).GUID] = "top-races",
        [typeof(TopUpMilestonesPlugIn).GUID] = "topup-milestones",
        [typeof(VipPlugIn).GUID] = "vip",
        [typeof(WebsitePlugIn).GUID] = "website-appearance",
        [typeof(WorldBossesPlugIn).GUID] = "world-bosses-rankings",
    };

    /// <summary>
    /// Gets the plug-ins rendered directly with the auto-generated <c>PlugInSettingsEditor</c>
    /// whose configuration properties are checked for EN/VI captions.
    /// </summary>
    public static IReadOnlyList<Type> SettingsEditorPlugIns { get; } =
    [
        typeof(GoblinPointsForPlayTimePlugIn),
        typeof(PlayerShopCurrenciesFeaturePlugIn),
        typeof(StatResetFeaturePlugIn),
        typeof(MonsterAttributeScaler),
        typeof(ServerAnnouncementsPlugIn),
        typeof(MaximumConnectionsPerIpPlugIn),
        typeof(LoginTimeoutPlugIn),
        typeof(MuHelperFeaturePlugIn),
    ];

    /// <summary>Gets every plug-in with its own page and the page's route.</summary>
    public static IReadOnlyDictionary<Guid, string> All => Routes;

    /// <summary>Gets the route of a plug-in's own page.</summary>
    /// <param name="plugInTypeId">The plug-in's type id.</param>
    /// <returns>The route, or <c>null</c> when it has none.</returns>
    public static string? For(Guid plugInTypeId) => Routes.TryGetValue(plugInTypeId, out var route) ? route : null;
}
