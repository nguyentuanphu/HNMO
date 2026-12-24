// <copyright file="PlugInResources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>
/// The names and descriptions of the plug-ins.
/// </summary>
public class PlugInResources
{
    internal PlugInResources()
    {
    }

    /// <summary>Gets the manager of the texts.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameLogic.Properties.PlugInResources", typeof(PlugInResources).Assembly);

    /// <summary>Gets or sets the culture of the texts. Without one, that of the user interface is taken.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the text <c>AddAgilityStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddAgilityStatChatCommandPlugIn_Description => GetText(nameof(AddAgilityStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddAgilityStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddAgilityStatChatCommandPlugIn_Name => GetText(nameof(AddAgilityStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddCommandStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddCommandStatChatCommandPlugIn_Description => GetText(nameof(AddCommandStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddCommandStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddCommandStatChatCommandPlugIn_Name => GetText(nameof(AddCommandStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddEnergyStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddEnergyStatChatCommandPlugIn_Description => GetText(nameof(AddEnergyStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddEnergyStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddEnergyStatChatCommandPlugIn_Name => GetText(nameof(AddEnergyStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddStatChatCommandPlugIn_Description => GetText(nameof(AddStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddStatChatCommandPlugIn_Name => GetText(nameof(AddStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddStrengthStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddStrengthStatChatCommandPlugIn_Description => GetText(nameof(AddStrengthStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddStrengthStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddStrengthStatChatCommandPlugIn_Name => GetText(nameof(AddStrengthStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddVitalityStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddVitalityStatChatCommandPlugIn_Description => GetText(nameof(AddVitalityStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddVitalityStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddVitalityStatChatCommandPlugIn_Name => GetText(nameof(AddVitalityStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AlcoholConsumeHandlerPlugIn_Description</c>.</summary>
    public static string AlcoholConsumeHandlerPlugIn_Description => GetText(nameof(AlcoholConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AlcoholConsumeHandlerPlugIn_Name</c>.</summary>
    public static string AlcoholConsumeHandlerPlugIn_Name => GetText(nameof(AlcoholConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AntidoteConsumeHandlerPlugIn_Description</c>.</summary>
    public static string AntidoteConsumeHandlerPlugIn_Description => GetText(nameof(AntidoteConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AntidoteConsumeHandlerPlugIn_Name</c>.</summary>
    public static string AntidoteConsumeHandlerPlugIn_Name => GetText(nameof(AntidoteConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AppleConsumeHandlerPlugIn_Description</c>.</summary>
    public static string AppleConsumeHandlerPlugIn_Description => GetText(nameof(AppleConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AppleConsumeHandlerPlugIn_Name</c>.</summary>
    public static string AppleConsumeHandlerPlugIn_Name => GetText(nameof(AppleConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BanAccChatCommandPlugIn_Description</c>.</summary>
    public static string BanAccChatCommandPlugIn_Description => GetText(nameof(BanAccChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>BanAccChatCommandPlugIn_Name</c>.</summary>
    public static string BanAccChatCommandPlugIn_Name => GetText(nameof(BanAccChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>BanCharChatCommandPlugIn_Description</c>.</summary>
    public static string BanCharChatCommandPlugIn_Description => GetText(nameof(BanCharChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>BanCharChatCommandPlugIn_Name</c>.</summary>
    public static string BanCharChatCommandPlugIn_Name => GetText(nameof(BanCharChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>BaseInvasionPlugIn_DefaultStartMessage</c>.</summary>
    public static string BaseInvasionPlugIn_DefaultStartMessage => GetText(nameof(BaseInvasionPlugIn_DefaultStartMessage));

    /// <summary>Gets the text <c>BlessJewelConsumeHandlerPlugIn_Description</c>.</summary>
    public static string BlessJewelConsumeHandlerPlugIn_Description => GetText(nameof(BlessJewelConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BlessJewelConsumeHandlerPlugIn_Name</c>.</summary>
    public static string BlessJewelConsumeHandlerPlugIn_Name => GetText(nameof(BlessJewelConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BloodCastleArchangelTalkPlugIn_Description</c>.</summary>
    public static string BloodCastleArchangelTalkPlugIn_Description => GetText(nameof(BloodCastleArchangelTalkPlugIn_Description));

    /// <summary>Gets the text <c>BloodCastleArchangelTalkPlugIn_Name</c>.</summary>
    public static string BloodCastleArchangelTalkPlugIn_Name => GetText(nameof(BloodCastleArchangelTalkPlugIn_Name));

    /// <summary>Gets the text <c>BloodCastleStartPlugIn_Description</c>.</summary>
    public static string BloodCastleStartPlugIn_Description => GetText(nameof(BloodCastleStartPlugIn_Description));

    /// <summary>Gets the text <c>BloodCastleStartPlugIn_Name</c>.</summary>
    public static string BloodCastleStartPlugIn_Name => GetText(nameof(BloodCastleStartPlugIn_Name));

    /// <summary>Gets the text <c>BotFeaturePlugIn_Description</c>.</summary>
    public static string BotFeaturePlugIn_Description => GetText(nameof(BotFeaturePlugIn_Description));

    /// <summary>Gets the text <c>BotFeaturePlugIn_Name</c>.</summary>
    public static string BotFeaturePlugIn_Name => GetText(nameof(BotFeaturePlugIn_Name));

    /// <summary>Gets the text <c>BotRevengePlugIn_Description</c>.</summary>
    public static string BotRevengePlugIn_Description => GetText(nameof(BotRevengePlugIn_Description));

    /// <summary>Gets the text <c>BotRevengePlugIn_Name</c>.</summary>
    public static string BotRevengePlugIn_Name => GetText(nameof(BotRevengePlugIn_Name));

    /// <summary>Gets the text <c>BotSelfDefensePlugIn_Description</c>.</summary>
    public static string BotSelfDefensePlugIn_Description => GetText(nameof(BotSelfDefensePlugIn_Description));

    /// <summary>Gets the text <c>BotSelfDefensePlugIn_Name</c>.</summary>
    public static string BotSelfDefensePlugIn_Name => GetText(nameof(BotSelfDefensePlugIn_Name));

    /// <summary>Gets the text <c>BotSkillProgressionPlugIn_Description</c>.</summary>
    public static string BotSkillProgressionPlugIn_Description => GetText(nameof(BotSkillProgressionPlugIn_Description));

    /// <summary>Gets the text <c>BotSkillProgressionPlugIn_Name</c>.</summary>
    public static string BotSkillProgressionPlugIn_Name => GetText(nameof(BotSkillProgressionPlugIn_Name));

    /// <summary>Gets the text <c>CashShopFeaturePlugIn_Description</c>.</summary>
    public static string CashShopFeaturePlugIn_Description => GetText(nameof(CashShopFeaturePlugIn_Description));

    /// <summary>Gets the text <c>CashShopFeaturePlugIn_Name</c>.</summary>
    public static string CashShopFeaturePlugIn_Name => GetText(nameof(CashShopFeaturePlugIn_Name));

    /// <summary>Gets the text <c>CashShopVersionPlugIn_Description</c>.</summary>
    public static string CashShopVersionPlugIn_Description => GetText(nameof(CashShopVersionPlugIn_Description));

    /// <summary>Gets the text <c>CashShopVersionPlugIn_Name</c>.</summary>
    public static string CashShopVersionPlugIn_Name => GetText(nameof(CashShopVersionPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeLandOfTrialsGuardTalkPlugIn_Description</c>.</summary>
    public static string CastleSiegeLandOfTrialsGuardTalkPlugIn_Description => GetText(nameof(CastleSiegeLandOfTrialsGuardTalkPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeLandOfTrialsGuardTalkPlugIn_Name</c>.</summary>
    public static string CastleSiegeLandOfTrialsGuardTalkPlugIn_Name => GetText(nameof(CastleSiegeLandOfTrialsGuardTalkPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeLeverTalkPlugIn_Description</c>.</summary>
    public static string CastleSiegeLeverTalkPlugIn_Description => GetText(nameof(CastleSiegeLeverTalkPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeLeverTalkPlugIn_Name</c>.</summary>
    public static string CastleSiegeLeverTalkPlugIn_Name => GetText(nameof(CastleSiegeLeverTalkPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeLifeStoneConsumeHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeLifeStoneConsumeHandlerPlugIn_Description => GetText(nameof(CastleSiegeLifeStoneConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeLifeStoneConsumeHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeLifeStoneConsumeHandlerPlugIn_Name => GetText(nameof(CastleSiegeLifeStoneConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineTalkPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineTalkPlugIn_Description => GetText(nameof(CastleSiegeMachineTalkPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineTalkPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineTalkPlugIn_Name => GetText(nameof(CastleSiegeMachineTalkPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegePendingRewardPlugIn_Description</c>.</summary>
    public static string CastleSiegePendingRewardPlugIn_Description => GetText(nameof(CastleSiegePendingRewardPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegePendingRewardPlugIn_Name</c>.</summary>
    public static string CastleSiegePendingRewardPlugIn_Name => GetText(nameof(CastleSiegePendingRewardPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegePlugIn_Description</c>.</summary>
    public static string CastleSiegePlugIn_Description => GetText(nameof(CastleSiegePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegePlugIn_Name</c>.</summary>
    public static string CastleSiegePlugIn_Name => GetText(nameof(CastleSiegePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationGuardsmanTalkPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationGuardsmanTalkPlugIn_Description => GetText(nameof(CastleSiegeRegistrationGuardsmanTalkPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationGuardsmanTalkPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationGuardsmanTalkPlugIn_Name => GetText(nameof(CastleSiegeRegistrationGuardsmanTalkPlugIn_Name));

    /// <summary>Gets the text <c>ChainLightningSkillPlugIn_Description</c>.</summary>
    public static string ChainLightningSkillPlugIn_Description => GetText(nameof(ChainLightningSkillPlugIn_Description));

    /// <summary>Gets the text <c>ChainLightningSkillPlugIn_Name</c>.</summary>
    public static string ChainLightningSkillPlugIn_Name => GetText(nameof(ChainLightningSkillPlugIn_Name));

    /// <summary>Gets the text <c>ChangeLanguageChatCommandPlugIn_Description</c>.</summary>
    public static string ChangeLanguageChatCommandPlugIn_Description => GetText(nameof(ChangeLanguageChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ChangeLanguageChatCommandPlugIn_Name</c>.</summary>
    public static string ChangeLanguageChatCommandPlugIn_Name => GetText(nameof(ChangeLanguageChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ChaosCastleStartPlugIn_Description</c>.</summary>
    public static string ChaosCastleStartPlugIn_Description => GetText(nameof(ChaosCastleStartPlugIn_Description));

    /// <summary>Gets the text <c>ChaosCastleStartPlugIn_Name</c>.</summary>
    public static string ChaosCastleStartPlugIn_Name => GetText(nameof(ChaosCastleStartPlugIn_Name));

    /// <summary>Gets the text <c>CharInfoChatCommandPlugIn_Description</c>.</summary>
    public static string CharInfoChatCommandPlugIn_Description => GetText(nameof(CharInfoChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>CharInfoChatCommandPlugIn_Name</c>.</summary>
    public static string CharInfoChatCommandPlugIn_Name => GetText(nameof(CharInfoChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ChatBanCharChatCommandPlugIn_Description</c>.</summary>
    public static string ChatBanCharChatCommandPlugIn_Description => GetText(nameof(ChatBanCharChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ChatBanCharChatCommandPlugIn_Name</c>.</summary>
    public static string ChatBanCharChatCommandPlugIn_Name => GetText(nameof(ChatBanCharChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ChatUnbanCharChatCommandPlugIn_Description</c>.</summary>
    public static string ChatUnbanCharChatCommandPlugIn_Description => GetText(nameof(ChatUnbanCharChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ChatUnbanCharChatCommandPlugIn_Name</c>.</summary>
    public static string ChatUnbanCharChatCommandPlugIn_Name => GetText(nameof(ChatUnbanCharChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ClearInventoryChatCommandPlugIn_Description</c>.</summary>
    public static string ClearInventoryChatCommandPlugIn_Description => GetText(nameof(ClearInventoryChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ClearInventoryChatCommandPlugIn_Name</c>.</summary>
    public static string ClearInventoryChatCommandPlugIn_Name => GetText(nameof(ClearInventoryChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>CreateMonsterChatCommand_Description</c>.</summary>
    public static string CreateMonsterChatCommand_Description => GetText(nameof(CreateMonsterChatCommand_Description));

    /// <summary>Gets the text <c>CreateMonsterChatCommand_Name</c>.</summary>
    public static string CreateMonsterChatCommand_Name => GetText(nameof(CreateMonsterChatCommand_Name));

    /// <summary>Gets the text <c>CrywolfChatCommandPlugIn_Description</c>.</summary>
    public static string CrywolfChatCommandPlugIn_Description => GetText(nameof(CrywolfChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfChatCommandPlugIn_Name</c>.</summary>
    public static string CrywolfChatCommandPlugIn_Name => GetText(nameof(CrywolfChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfPlugIn_Description</c>.</summary>
    public static string CrywolfPlugIn_Description => GetText(nameof(CrywolfPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfPlugIn_Name</c>.</summary>
    public static string CrywolfPlugIn_Name => GetText(nameof(CrywolfPlugIn_Name));

    /// <summary>Gets the text <c>DevilSquareStartPlugIn_Description</c>.</summary>
    public static string DevilSquareStartPlugIn_Description => GetText(nameof(DevilSquareStartPlugIn_Description));

    /// <summary>Gets the text <c>DevilSquareStartPlugIn_Name</c>.</summary>
    public static string DevilSquareStartPlugIn_Name => GetText(nameof(DevilSquareStartPlugIn_Name));

    /// <summary>Gets the text <c>DisconnectChatCommandPlugIn_Description</c>.</summary>
    public static string DisconnectChatCommandPlugIn_Description => GetText(nameof(DisconnectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DisconnectChatCommandPlugIn_Name</c>.</summary>
    public static string DisconnectChatCommandPlugIn_Name => GetText(nameof(DisconnectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>DiscordChatCommandPlugIn_Description</c>.</summary>
    public static string DiscordChatCommandPlugIn_Description => GetText(nameof(DiscordChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DiscordChatCommandPlugIn_Name</c>.</summary>
    public static string DiscordChatCommandPlugIn_Name => GetText(nameof(DiscordChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>DoppelgangerFeaturePlugIn_Description</c>.</summary>
    public static string DoppelgangerFeaturePlugIn_Description => GetText(nameof(DoppelgangerFeaturePlugIn_Description));

    /// <summary>Gets the text <c>DoppelgangerFeaturePlugIn_Name</c>.</summary>
    public static string DoppelgangerFeaturePlugIn_Name => GetText(nameof(DoppelgangerFeaturePlugIn_Name));

    /// <summary>Gets the text <c>DoppelgangerRewardChestPlugIn_Description</c>.</summary>
    public static string DoppelgangerRewardChestPlugIn_Description => GetText(nameof(DoppelgangerRewardChestPlugIn_Description));

    /// <summary>Gets the text <c>DoppelgangerRewardChestPlugIn_Name</c>.</summary>
    public static string DoppelgangerRewardChestPlugIn_Name => GetText(nameof(DoppelgangerRewardChestPlugIn_Name));

    /// <summary>Gets the text <c>DragonRoarSkillPlugIn_Description</c>.</summary>
    public static string DragonRoarSkillPlugIn_Description => GetText(nameof(DragonRoarSkillPlugIn_Description));

    /// <summary>Gets the text <c>DragonRoarSkillPlugIn_Name</c>.</summary>
    public static string DragonRoarSkillPlugIn_Name => GetText(nameof(DragonRoarSkillPlugIn_Name));

    /// <summary>Gets the text <c>DrainLifeSkillPlugIn_Description</c>.</summary>
    public static string DrainLifeSkillPlugIn_Description => GetText(nameof(DrainLifeSkillPlugIn_Description));

    /// <summary>Gets the text <c>DrainLifeSkillPlugIn_Name</c>.</summary>
    public static string DrainLifeSkillPlugIn_Name => GetText(nameof(DrainLifeSkillPlugIn_Name));

    /// <summary>Gets the text <c>DuelSpawnGatePlugIn_Description</c>.</summary>
    public static string DuelSpawnGatePlugIn_Description => GetText(nameof(DuelSpawnGatePlugIn_Description));

    /// <summary>Gets the text <c>DuelSpawnGatePlugIn_Name</c>.</summary>
    public static string DuelSpawnGatePlugIn_Name => GetText(nameof(DuelSpawnGatePlugIn_Name));

    /// <summary>Gets the text <c>DurabilityDecayPlugIn_Description</c>.</summary>
    public static string DurabilityDecayPlugIn_Description => GetText(nameof(DurabilityDecayPlugIn_Description));

    /// <summary>Gets the text <c>DurabilityDecayPlugIn_Name</c>.</summary>
    public static string DurabilityDecayPlugIn_Name => GetText(nameof(DurabilityDecayPlugIn_Name));

    /// <summary>Gets the text <c>EarthShakeSkillPlugIn_Description</c>.</summary>
    public static string EarthShakeSkillPlugIn_Description => GetText(nameof(EarthShakeSkillPlugIn_Description));

    /// <summary>Gets the text <c>EarthShakeSkillPlugIn_Name</c>.</summary>
    public static string EarthShakeSkillPlugIn_Name => GetText(nameof(EarthShakeSkillPlugIn_Name));

    /// <summary>Gets the text <c>EndDuelWhenLeavingDuelMapPlugIn_Description</c>.</summary>
    public static string EndDuelWhenLeavingDuelMapPlugIn_Description => GetText(nameof(EndDuelWhenLeavingDuelMapPlugIn_Description));

    /// <summary>Gets the text <c>EndDuelWhenLeavingDuelMapPlugIn_Name</c>.</summary>
    public static string EndDuelWhenLeavingDuelMapPlugIn_Name => GetText(nameof(EndDuelWhenLeavingDuelMapPlugIn_Name));

    /// <summary>Gets the text <c>EvilSpiritAnimationCounterStrategy_Description</c>.</summary>
    public static string EvilSpiritAnimationCounterStrategy_Description => GetText(nameof(EvilSpiritAnimationCounterStrategy_Description));

    /// <summary>Gets the text <c>EvilSpiritAnimationCounterStrategy_Name</c>.</summary>
    public static string EvilSpiritAnimationCounterStrategy_Name => GetText(nameof(EvilSpiritAnimationCounterStrategy_Name));

    /// <summary>Gets the text <c>FireScreamSkillPlugIn_Description</c>.</summary>
    public static string FireScreamSkillPlugIn_Description => GetText(nameof(FireScreamSkillPlugIn_Description));

    /// <summary>Gets the text <c>FireScreamSkillPlugIn_Name</c>.</summary>
    public static string FireScreamSkillPlugIn_Name => GetText(nameof(FireScreamSkillPlugIn_Name));

    /// <summary>Gets the text <c>ForceSkillAction_Description</c>.</summary>
    public static string ForceSkillAction_Description => GetText(nameof(ForceSkillAction_Description));

    /// <summary>Gets the text <c>ForceSkillAction_Name</c>.</summary>
    public static string ForceSkillAction_Name => GetText(nameof(ForceSkillAction_Name));

    /// <summary>Gets the text <c>ForceWaveStrengSkillAction_Description</c>.</summary>
    public static string ForceWaveStrengSkillAction_Description => GetText(nameof(ForceWaveStrengSkillAction_Description));

    /// <summary>Gets the text <c>ForceWaveStrengSkillAction_Name</c>.</summary>
    public static string ForceWaveStrengSkillAction_Name => GetText(nameof(ForceWaveStrengSkillAction_Name));

    /// <summary>Gets the text <c>FruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string FruitConsumeHandlerPlugIn_Description => GetText(nameof(FruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>FruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string FruitConsumeHandlerPlugIn_Name => GetText(nameof(FruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_BossMonsterNumbers_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_BossMonsterNumbers_Name => GetText(nameof(GameEventPublisherConfiguration_BossMonsterNumbers_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_LevelMilestones_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_LevelMilestones_Name => GetText(nameof(GameEventPublisherConfiguration_LevelMilestones_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_MasterLevelMilestones_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_MasterLevelMilestones_Name => GetText(nameof(GameEventPublisherConfiguration_MasterLevelMilestones_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishAncientItemDrops_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishAncientItemDrops_Name => GetText(nameof(GameEventPublisherConfiguration_PublishAncientItemDrops_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishBossKills_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishBossKills_Name => GetText(nameof(GameEventPublisherConfiguration_PublishBossKills_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishCastleSiegeEvents_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishCastleSiegeEvents_Name => GetText(nameof(GameEventPublisherConfiguration_PublishCastleSiegeEvents_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishChatMessages_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishChatMessages_Name => GetText(nameof(GameEventPublisherConfiguration_PublishChatMessages_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishExcellentItemDrops_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishExcellentItemDrops_Name => GetText(nameof(GameEventPublisherConfiguration_PublishExcellentItemDrops_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishGlobalNotices_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishGlobalNotices_Name => GetText(nameof(GameEventPublisherConfiguration_PublishGlobalNotices_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishInvasionEvents_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishInvasionEvents_Name => GetText(nameof(GameEventPublisherConfiguration_PublishInvasionEvents_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishLevelMilestones_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishLevelMilestones_Name => GetText(nameof(GameEventPublisherConfiguration_PublishLevelMilestones_Name));

    /// <summary>Gets the text <c>GameEventPublisherConfiguration_PublishMiniGameEvents_Name</c>.</summary>
    public static string GameEventPublisherConfiguration_PublishMiniGameEvents_Name => GetText(nameof(GameEventPublisherConfiguration_PublishMiniGameEvents_Name));

    /// <summary>Gets the text <c>GameEventPublisherPlugIn_Description</c>.</summary>
    public static string GameEventPublisherPlugIn_Description => GetText(nameof(GameEventPublisherPlugIn_Description));

    /// <summary>Gets the text <c>GameEventPublisherPlugIn_Name</c>.</summary>
    public static string GameEventPublisherPlugIn_Name => GetText(nameof(GameEventPublisherPlugIn_Name));

    /// <summary>Gets the text <c>GensBattleZonePlugIn_Description</c>.</summary>
    public static string GensBattleZonePlugIn_Description => GetText(nameof(GensBattleZonePlugIn_Description));

    /// <summary>Gets the text <c>GensBattleZonePlugIn_Name</c>.</summary>
    public static string GensBattleZonePlugIn_Name => GetText(nameof(GensBattleZonePlugIn_Name));

    /// <summary>Gets the text <c>GensFeaturePlugIn_Description</c>.</summary>
    public static string GensFeaturePlugIn_Description => GetText(nameof(GensFeaturePlugIn_Description));

    /// <summary>Gets the text <c>GensFeaturePlugIn_Name</c>.</summary>
    public static string GensFeaturePlugIn_Name => GetText(nameof(GensFeaturePlugIn_Name));

    /// <summary>Gets the text <c>GensMembershipPlugIn_Description</c>.</summary>
    public static string GensMembershipPlugIn_Description => GetText(nameof(GensMembershipPlugIn_Description));

    /// <summary>Gets the text <c>GensMembershipPlugIn_Name</c>.</summary>
    public static string GensMembershipPlugIn_Name => GetText(nameof(GensMembershipPlugIn_Name));

    /// <summary>Gets the text <c>GensRankingPlugIn_Description</c>.</summary>
    public static string GensRankingPlugIn_Description => GetText(nameof(GensRankingPlugIn_Description));

    /// <summary>Gets the text <c>GensRankingPlugIn_Name</c>.</summary>
    public static string GensRankingPlugIn_Name => GetText(nameof(GensRankingPlugIn_Name));

    /// <summary>Gets the text <c>GensRelationshipRulesPlugIn_Description</c>.</summary>
    public static string GensRelationshipRulesPlugIn_Description => GetText(nameof(GensRelationshipRulesPlugIn_Description));

    /// <summary>Gets the text <c>GensRelationshipRulesPlugIn_Name</c>.</summary>
    public static string GensRelationshipRulesPlugIn_Name => GetText(nameof(GensRelationshipRulesPlugIn_Name));

    /// <summary>Gets the text <c>GetLevelChatCommandPlugIn_Description</c>.</summary>
    public static string GetLevelChatCommandPlugIn_Description => GetText(nameof(GetLevelChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetLevelChatCommandPlugIn_Name</c>.</summary>
    public static string GetLevelChatCommandPlugIn_Name => GetText(nameof(GetLevelChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetLevelUpPointsChatCommandPlugIn_Description</c>.</summary>
    public static string GetLevelUpPointsChatCommandPlugIn_Description => GetText(nameof(GetLevelUpPointsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetLevelUpPointsChatCommandPlugIn_Name</c>.</summary>
    public static string GetLevelUpPointsChatCommandPlugIn_Name => GetText(nameof(GetLevelUpPointsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetMasterLevelChatCommandPlugIn_Description</c>.</summary>
    public static string GetMasterLevelChatCommandPlugIn_Description => GetText(nameof(GetMasterLevelChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetMasterLevelChatCommandPlugIn_Name</c>.</summary>
    public static string GetMasterLevelChatCommandPlugIn_Name => GetText(nameof(GetMasterLevelChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetMasterLevelUpPointsChatCommandPlugIn_Description</c>.</summary>
    public static string GetMasterLevelUpPointsChatCommandPlugIn_Description => GetText(nameof(GetMasterLevelUpPointsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetMasterLevelUpPointsChatCommandPlugIn_Name</c>.</summary>
    public static string GetMasterLevelUpPointsChatCommandPlugIn_Name => GetText(nameof(GetMasterLevelUpPointsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetMoneyChatCommandPlugIn_Description</c>.</summary>
    public static string GetMoneyChatCommandPlugIn_Description => GetText(nameof(GetMoneyChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetMoneyChatCommandPlugIn_Name</c>.</summary>
    public static string GetMoneyChatCommandPlugIn_Name => GetText(nameof(GetMoneyChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetResetsChatCommandPlugIn_Description</c>.</summary>
    public static string GetResetsChatCommandPlugIn_Description => GetText(nameof(GetResetsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetResetsChatCommandPlugIn_Name</c>.</summary>
    public static string GetResetsChatCommandPlugIn_Name => GetText(nameof(GetResetsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GetStatChatCommandPlugIn_Description</c>.</summary>
    public static string GetStatChatCommandPlugIn_Description => GetText(nameof(GetStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GetStatChatCommandPlugIn_Name</c>.</summary>
    public static string GetStatChatCommandPlugIn_Name => GetText(nameof(GetStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GoToPlayerChatCommandPlugIn_Description</c>.</summary>
    public static string GoToPlayerChatCommandPlugIn_Description => GetText(nameof(GoToPlayerChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GoToPlayerChatCommandPlugIn_Name</c>.</summary>
    public static string GoToPlayerChatCommandPlugIn_Name => GetText(nameof(GoToPlayerChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GoblinPointsForPlayTimePlugIn_Description</c>.</summary>
    public static string GoblinPointsForPlayTimePlugIn_Description => GetText(nameof(GoblinPointsForPlayTimePlugIn_Description));

    /// <summary>Gets the text <c>GoblinPointsForPlayTimePlugIn_Name</c>.</summary>
    public static string GoblinPointsForPlayTimePlugIn_Name => GetText(nameof(GoblinPointsForPlayTimePlugIn_Name));

    /// <summary>Gets the text <c>GoldenInvasionPlugIn_Description</c>.</summary>
    public static string GoldenInvasionPlugIn_Description => GetText(nameof(GoldenInvasionPlugIn_Description));

    /// <summary>Gets the text <c>GoldenInvasionPlugIn_Name</c>.</summary>
    public static string GoldenInvasionPlugIn_Name => GetText(nameof(GoldenInvasionPlugIn_Name));

    /// <summary>Gets the text <c>GuildBattleSoccerChatCommandPlugIn_Description</c>.</summary>
    public static string GuildBattleSoccerChatCommandPlugIn_Description => GetText(nameof(GuildBattleSoccerChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GuildBattleSoccerChatCommandPlugIn_Name</c>.</summary>
    public static string GuildBattleSoccerChatCommandPlugIn_Name => GetText(nameof(GuildBattleSoccerChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GuildDisconnectChatCommandPlugIn_Description</c>.</summary>
    public static string GuildDisconnectChatCommandPlugIn_Description => GetText(nameof(GuildDisconnectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GuildDisconnectChatCommandPlugIn_Name</c>.</summary>
    public static string GuildDisconnectChatCommandPlugIn_Name => GetText(nameof(GuildDisconnectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GuildMoveChatCommandPlugIn_Description</c>.</summary>
    public static string GuildMoveChatCommandPlugIn_Description => GetText(nameof(GuildMoveChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GuildMoveChatCommandPlugIn_Name</c>.</summary>
    public static string GuildMoveChatCommandPlugIn_Name => GetText(nameof(GuildMoveChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GuildWarChatCommandPlugIn_Description</c>.</summary>
    public static string GuildWarChatCommandPlugIn_Description => GetText(nameof(GuildWarChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GuildWarChatCommandPlugIn_Name</c>.</summary>
    public static string GuildWarChatCommandPlugIn_Name => GetText(nameof(GuildWarChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GuildWarKillScorePlugIn_Description</c>.</summary>
    public static string GuildWarKillScorePlugIn_Description => GetText(nameof(GuildWarKillScorePlugIn_Description));

    /// <summary>Gets the text <c>GuildWarKillScorePlugIn_Name</c>.</summary>
    public static string GuildWarKillScorePlugIn_Name => GetText(nameof(GuildWarKillScorePlugIn_Name));

    /// <summary>Gets the text <c>HappyHourPlugIn_Description</c>.</summary>
    public static string HappyHourPlugIn_Description => GetText(nameof(HappyHourPlugIn_Description));

    /// <summary>Gets the text <c>HappyHourPlugIn_Name</c>.</summary>
    public static string HappyHourPlugIn_Name => GetText(nameof(HappyHourPlugIn_Name));

    /// <summary>Gets the text <c>HarmonyJewelConsumeHandlerPlugIn_Description</c>.</summary>
    public static string HarmonyJewelConsumeHandlerPlugIn_Description => GetText(nameof(HarmonyJewelConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HarmonyJewelConsumeHandlerPlugIn_Name</c>.</summary>
    public static string HarmonyJewelConsumeHandlerPlugIn_Name => GetText(nameof(HarmonyJewelConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HelpCommand_Description</c>.</summary>
    public static string HelpCommand_Description => GetText(nameof(HelpCommand_Description));

    /// <summary>Gets the text <c>HelpCommand_Name</c>.</summary>
    public static string HelpCommand_Name => GetText(nameof(HelpCommand_Name));

    /// <summary>Gets the text <c>HideChatCommandPlugIn_Description</c>.</summary>
    public static string HideChatCommandPlugIn_Description => GetText(nameof(HideChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>HideChatCommandPlugIn_Name</c>.</summary>
    public static string HideChatCommandPlugIn_Name => GetText(nameof(HideChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>HigherRefineStoneConsumeHandlerPlugIn_Description</c>.</summary>
    public static string HigherRefineStoneConsumeHandlerPlugIn_Description => GetText(nameof(HigherRefineStoneConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HigherRefineStoneConsumeHandlerPlugIn_Name</c>.</summary>
    public static string HigherRefineStoneConsumeHandlerPlugIn_Name => GetText(nameof(HigherRefineStoneConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleAllianceStorageTalkPlugIn_Description</c>.</summary>
    public static string IllusionTempleAllianceStorageTalkPlugIn_Description => GetText(nameof(IllusionTempleAllianceStorageTalkPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleAllianceStorageTalkPlugIn_Name</c>.</summary>
    public static string IllusionTempleAllianceStorageTalkPlugIn_Name => GetText(nameof(IllusionTempleAllianceStorageTalkPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleIllusionStorageTalkPlugIn_Description</c>.</summary>
    public static string IllusionTempleIllusionStorageTalkPlugIn_Description => GetText(nameof(IllusionTempleIllusionStorageTalkPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleIllusionStorageTalkPlugIn_Name</c>.</summary>
    public static string IllusionTempleIllusionStorageTalkPlugIn_Name => GetText(nameof(IllusionTempleIllusionStorageTalkPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleStartPlugIn_Description</c>.</summary>
    public static string IllusionTempleStartPlugIn_Description => GetText(nameof(IllusionTempleStartPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleStartPlugIn_Name</c>.</summary>
    public static string IllusionTempleStartPlugIn_Name => GetText(nameof(IllusionTempleStartPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleStoneStatueTalkPlugIn_Description</c>.</summary>
    public static string IllusionTempleStoneStatueTalkPlugIn_Description => GetText(nameof(IllusionTempleStoneStatueTalkPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleStoneStatueTalkPlugIn_Name</c>.</summary>
    public static string IllusionTempleStoneStatueTalkPlugIn_Name => GetText(nameof(IllusionTempleStoneStatueTalkPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianFeaturePlugIn_Description</c>.</summary>
    public static string ImperialGuardianFeaturePlugIn_Description => GetText(nameof(ImperialGuardianFeaturePlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianFeaturePlugIn_Name</c>.</summary>
    public static string ImperialGuardianFeaturePlugIn_Name => GetText(nameof(ImperialGuardianFeaturePlugIn_Name));

    /// <summary>Gets the text <c>InspectInventoryChatCommandPlugIn_Description</c>.</summary>
    public static string InspectInventoryChatCommandPlugIn_Description => GetText(nameof(InspectInventoryChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>InspectInventoryChatCommandPlugIn_Name</c>.</summary>
    public static string InspectInventoryChatCommandPlugIn_Name => GetText(nameof(InspectInventoryChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>InventoryExtensionDeliveryPlugIn_Description</c>.</summary>
    public static string InventoryExtensionDeliveryPlugIn_Description => GetText(nameof(InventoryExtensionDeliveryPlugIn_Description));

    /// <summary>Gets the text <c>InventoryExtensionDeliveryPlugIn_Name</c>.</summary>
    public static string InventoryExtensionDeliveryPlugIn_Name => GetText(nameof(InventoryExtensionDeliveryPlugIn_Name));

    /// <summary>Gets the text <c>ItemBoxDroppedPlugIn_Description</c>.</summary>
    public static string ItemBoxDroppedPlugIn_Description => GetText(nameof(ItemBoxDroppedPlugIn_Description));

    /// <summary>Gets the text <c>ItemBoxDroppedPlugIn_Name</c>.</summary>
    public static string ItemBoxDroppedPlugIn_Name => GetText(nameof(ItemBoxDroppedPlugIn_Name));

    /// <summary>Gets the text <c>ItemChatCommandPlugIn_Description</c>.</summary>
    public static string ItemChatCommandPlugIn_Description => GetText(nameof(ItemChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ItemChatCommandPlugIn_Name</c>.</summary>
    public static string ItemChatCommandPlugIn_Name => GetText(nameof(ItemChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>KanturuGatewayPlugIn_Description</c>.</summary>
    public static string KanturuGatewayPlugIn_Description => GetText(nameof(KanturuGatewayPlugIn_Description));

    /// <summary>Gets the text <c>KanturuGatewayPlugIn_Name</c>.</summary>
    public static string KanturuGatewayPlugIn_Name => GetText(nameof(KanturuGatewayPlugIn_Name));

    /// <summary>Gets the text <c>KanturuStartPlugIn_Description</c>.</summary>
    public static string KanturuStartPlugIn_Description => GetText(nameof(KanturuStartPlugIn_Description));

    /// <summary>Gets the text <c>KanturuStartPlugIn_Name</c>.</summary>
    public static string KanturuStartPlugIn_Name => GetText(nameof(KanturuStartPlugIn_Name));

    /// <summary>Gets the text <c>KickChatCommandPlugIn_Description</c>.</summary>
    public static string KickChatCommandPlugIn_Description => GetText(nameof(KickChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>KickChatCommandPlugIn_Name</c>.</summary>
    public static string KickChatCommandPlugIn_Name => GetText(nameof(KickChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>KillAllMonstersChatCommandPlugIn_Description</c>.</summary>
    public static string KillAllMonstersChatCommandPlugIn_Description => GetText(nameof(KillAllMonstersChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>KillAllMonstersChatCommandPlugIn_Name</c>.</summary>
    public static string KillAllMonstersChatCommandPlugIn_Name => GetText(nameof(KillAllMonstersChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>KundunHealthRefillPlugIn_Description</c>.</summary>
    public static string KundunHealthRefillPlugIn_Description => GetText(nameof(KundunHealthRefillPlugIn_Description));

    /// <summary>Gets the text <c>KundunHealthRefillPlugIn_Name</c>.</summary>
    public static string KundunHealthRefillPlugIn_Name => GetText(nameof(KundunHealthRefillPlugIn_Name));

    /// <summary>Gets the text <c>LargeComplexPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LargeComplexPotionConsumeHandlerPlugIn_Description => GetText(nameof(LargeComplexPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LargeComplexPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LargeComplexPotionConsumeHandlerPlugIn_Name => GetText(nameof(LargeComplexPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LargeHealthPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LargeHealthPotionConsumeHandlerPlugIn_Description => GetText(nameof(LargeHealthPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LargeHealthPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LargeHealthPotionConsumeHandlerPlugIn_Name => GetText(nameof(LargeHealthPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LargeManaPotionConsumeHandler_Description</c>.</summary>
    public static string LargeManaPotionConsumeHandler_Description => GetText(nameof(LargeManaPotionConsumeHandler_Description));

    /// <summary>Gets the text <c>LargeManaPotionConsumeHandler_Name</c>.</summary>
    public static string LargeManaPotionConsumeHandler_Name => GetText(nameof(LargeManaPotionConsumeHandler_Name));

    /// <summary>Gets the text <c>LargeShieldPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LargeShieldPotionConsumeHandlerPlugIn_Description => GetText(nameof(LargeShieldPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LargeShieldPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LargeShieldPotionConsumeHandlerPlugIn_Name => GetText(nameof(LargeShieldPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LearnSkillsByLevelPlugIn_Description</c>.</summary>
    public static string LearnSkillsByLevelPlugIn_Description => GetText(nameof(LearnSkillsByLevelPlugIn_Description));

    /// <summary>Gets the text <c>LearnSkillsByLevelPlugIn_Name</c>.</summary>
    public static string LearnSkillsByLevelPlugIn_Name => GetText(nameof(LearnSkillsByLevelPlugIn_Name));

    /// <summary>Gets the text <c>LearnablesConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LearnablesConsumeHandlerPlugIn_Description => GetText(nameof(LearnablesConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LearnablesConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LearnablesConsumeHandlerPlugIn_Name => GetText(nameof(LearnablesConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LifeJewelConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LifeJewelConsumeHandlerPlugIn_Description => GetText(nameof(LifeJewelConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LifeJewelConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LifeJewelConsumeHandlerPlugIn_Name => GetText(nameof(LifeJewelConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ListCommand_Description</c>.</summary>
    public static string ListCommand_Description => GetText(nameof(ListCommand_Description));

    /// <summary>Gets the text <c>ListCommand_Name</c>.</summary>
    public static string ListCommand_Name => GetText(nameof(ListCommand_Name));

    /// <summary>Gets the text <c>LoginTimeoutPlugIn_Description</c>.</summary>
    public static string LoginTimeoutPlugIn_Description => GetText(nameof(LoginTimeoutPlugIn_Description));

    /// <summary>Gets the text <c>LoginTimeoutPlugIn_Name</c>.</summary>
    public static string LoginTimeoutPlugIn_Name => GetText(nameof(LoginTimeoutPlugIn_Name));

    /// <summary>Gets the text <c>LostConnectionDetectionPlugIn_Description</c>.</summary>
    public static string LostConnectionDetectionPlugIn_Description => GetText(nameof(LostConnectionDetectionPlugIn_Description));

    /// <summary>Gets the text <c>LostConnectionDetectionPlugIn_Name</c>.</summary>
    public static string LostConnectionDetectionPlugIn_Name => GetText(nameof(LostConnectionDetectionPlugIn_Name));

    /// <summary>Gets the text <c>LostMapDroppedPlugIn_Description</c>.</summary>
    public static string LostMapDroppedPlugIn_Description => GetText(nameof(LostMapDroppedPlugIn_Description));

    /// <summary>Gets the text <c>LostMapDroppedPlugIn_Name</c>.</summary>
    public static string LostMapDroppedPlugIn_Name => GetText(nameof(LostMapDroppedPlugIn_Name));

    /// <summary>Gets the text <c>LowerRefineStoneConsumeHandlerPlugIn_Description</c>.</summary>
    public static string LowerRefineStoneConsumeHandlerPlugIn_Description => GetText(nameof(LowerRefineStoneConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LowerRefineStoneConsumeHandlerPlugIn_Name</c>.</summary>
    public static string LowerRefineStoneConsumeHandlerPlugIn_Name => GetText(nameof(LowerRefineStoneConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MaximumConnectionsPerIpPlugIn_Description</c>.</summary>
    public static string MaximumConnectionsPerIpPlugIn_Description => GetText(nameof(MaximumConnectionsPerIpPlugIn_Description));

    /// <summary>Gets the text <c>MaximumConnectionsPerIpPlugIn_Name</c>.</summary>
    public static string MaximumConnectionsPerIpPlugIn_Name => GetText(nameof(MaximumConnectionsPerIpPlugIn_Name));

    /// <summary>Gets the text <c>MediumComplexPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string MediumComplexPotionConsumeHandlerPlugIn_Description => GetText(nameof(MediumComplexPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MediumComplexPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string MediumComplexPotionConsumeHandlerPlugIn_Name => GetText(nameof(MediumComplexPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MediumHealthPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string MediumHealthPotionConsumeHandlerPlugIn_Description => GetText(nameof(MediumHealthPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MediumHealthPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string MediumHealthPotionConsumeHandlerPlugIn_Name => GetText(nameof(MediumHealthPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MediumManaPotionConsumeHandler_Description</c>.</summary>
    public static string MediumManaPotionConsumeHandler_Description => GetText(nameof(MediumManaPotionConsumeHandler_Description));

    /// <summary>Gets the text <c>MediumManaPotionConsumeHandler_Name</c>.</summary>
    public static string MediumManaPotionConsumeHandler_Name => GetText(nameof(MediumManaPotionConsumeHandler_Name));

    /// <summary>Gets the text <c>MediumShieldPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string MediumShieldPotionConsumeHandlerPlugIn_Description => GetText(nameof(MediumShieldPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MediumShieldPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string MediumShieldPotionConsumeHandlerPlugIn_Name => GetText(nameof(MediumShieldPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MonsterAmountPlugIn_Description</c>.</summary>
    public static string MonsterAmountPlugIn_Description => GetText(nameof(MonsterAmountPlugIn_Description));

    /// <summary>Gets the text <c>MonsterAmountPlugIn_Name</c>.</summary>
    public static string MonsterAmountPlugIn_Name => GetText(nameof(MonsterAmountPlugIn_Name));

    /// <summary>Gets the text <c>MonsterAttributeScaler_Description</c>.</summary>
    public static string MonsterAttributeScaler_Description => GetText(nameof(MonsterAttributeScaler_Description));

    /// <summary>Gets the text <c>MonsterAttributeScaler_Name</c>.</summary>
    public static string MonsterAttributeScaler_Name => GetText(nameof(MonsterAttributeScaler_Name));

    /// <summary>Gets the text <c>MoveChatCommandPlugIn_Description</c>.</summary>
    public static string MoveChatCommandPlugIn_Description => GetText(nameof(MoveChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MoveChatCommandPlugIn_Name</c>.</summary>
    public static string MoveChatCommandPlugIn_Name => GetText(nameof(MoveChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>MoveMonsterChatCommand_Description</c>.</summary>
    public static string MoveMonsterChatCommand_Description => GetText(nameof(MoveMonsterChatCommand_Description));

    /// <summary>Gets the text <c>MoveMonsterChatCommand_Name</c>.</summary>
    public static string MoveMonsterChatCommand_Name => GetText(nameof(MoveMonsterChatCommand_Name));

    /// <summary>Gets the text <c>MuHelperFeaturePlugIn_Description</c>.</summary>
    public static string MuHelperFeaturePlugIn_Description => GetText(nameof(MuHelperFeaturePlugIn_Description));

    /// <summary>Gets the text <c>MuHelperFeaturePlugIn_Name</c>.</summary>
    public static string MuHelperFeaturePlugIn_Name => GetText(nameof(MuHelperFeaturePlugIn_Name));

    /// <summary>Gets the text <c>MultiShotAnimationCounterStrategy_Description</c>.</summary>
    public static string MultiShotAnimationCounterStrategy_Description => GetText(nameof(MultiShotAnimationCounterStrategy_Description));

    /// <summary>Gets the text <c>MultiShotAnimationCounterStrategy_Name</c>.</summary>
    public static string MultiShotAnimationCounterStrategy_Name => GetText(nameof(MultiShotAnimationCounterStrategy_Name));

    /// <summary>Gets the text <c>MuteChatCommandPlugIn_Description</c>.</summary>
    public static string MuteChatCommandPlugIn_Description => GetText(nameof(MuteChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MuteChatCommandPlugIn_Name</c>.</summary>
    public static string MuteChatCommandPlugIn_Name => GetText(nameof(MuteChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>NoticeChatCommandPlugIn_Description</c>.</summary>
    public static string NoticeChatCommandPlugIn_Description => GetText(nameof(NoticeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>NoticeChatCommandPlugIn_Name</c>.</summary>
    public static string NoticeChatCommandPlugIn_Name => GetText(nameof(NoticeChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>NovaSkillStartPlugin_Description</c>.</summary>
    public static string NovaSkillStartPlugin_Description => GetText(nameof(NovaSkillStartPlugin_Description));

    /// <summary>Gets the text <c>NovaSkillStartPlugin_Name</c>.</summary>
    public static string NovaSkillStartPlugin_Name => GetText(nameof(NovaSkillStartPlugin_Name));

    /// <summary>Gets the text <c>NovaSkillStopPlugin_Description</c>.</summary>
    public static string NovaSkillStopPlugin_Description => GetText(nameof(NovaSkillStopPlugin_Description));

    /// <summary>Gets the text <c>NovaSkillStopPlugin_Name</c>.</summary>
    public static string NovaSkillStopPlugin_Name => GetText(nameof(NovaSkillStopPlugin_Name));

    /// <summary>Gets the text <c>NpcChatCommandPlugIn_Description</c>.</summary>
    public static string NpcChatCommandPlugIn_Description => GetText(nameof(NpcChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>NpcChatCommandPlugIn_Name</c>.</summary>
    public static string NpcChatCommandPlugIn_Name => GetText(nameof(NpcChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OfflineLevelingChatCommandPlugIn_Description</c>.</summary>
    public static string OfflineLevelingChatCommandPlugIn_Description => GetText(nameof(OfflineLevelingChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OfflineLevelingChatCommandPlugIn_Name</c>.</summary>
    public static string OfflineLevelingChatCommandPlugIn_Name => GetText(nameof(OfflineLevelingChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OnlineChatCommandPlugIn_Description</c>.</summary>
    public static string OnlineChatCommandPlugIn_Description => GetText(nameof(OnlineChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OnlineChatCommandPlugIn_Name</c>.</summary>
    public static string OnlineChatCommandPlugIn_Name => GetText(nameof(OnlineChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandPlugIn_Description</c>.</summary>
    public static string OpenWarehouseChatCommandPlugIn_Description => GetText(nameof(OpenWarehouseChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandPlugIn_Name</c>.</summary>
    public static string OpenWarehouseChatCommandPlugIn_Name => GetText(nameof(OpenWarehouseChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PeriodicSaveProgressPlugIn_Description</c>.</summary>
    public static string PeriodicSaveProgressPlugIn_Description => GetText(nameof(PeriodicSaveProgressPlugIn_Description));

    /// <summary>Gets the text <c>PeriodicSaveProgressPlugIn_Name</c>.</summary>
    public static string PeriodicSaveProgressPlugIn_Name => GetText(nameof(PeriodicSaveProgressPlugIn_Name));

    /// <summary>Gets the text <c>PetExperiencePlugIn_Description</c>.</summary>
    public static string PetExperiencePlugIn_Description => GetText(nameof(PetExperiencePlugIn_Description));

    /// <summary>Gets the text <c>PetExperiencePlugIn_Name</c>.</summary>
    public static string PetExperiencePlugIn_Name => GetText(nameof(PetExperiencePlugIn_Name));

    /// <summary>Gets the text <c>PhoenixShotSkillPlugIn_Description</c>.</summary>
    public static string PhoenixShotSkillPlugIn_Description => GetText(nameof(PhoenixShotSkillPlugIn_Description));

    /// <summary>Gets the text <c>PhoenixShotSkillPlugIn_Name</c>.</summary>
    public static string PhoenixShotSkillPlugIn_Name => GetText(nameof(PhoenixShotSkillPlugIn_Name));

    /// <summary>Gets the text <c>PkChatCommandPlugIn_Description</c>.</summary>
    public static string PkChatCommandPlugIn_Description => GetText(nameof(PkChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PkChatCommandPlugIn_Name</c>.</summary>
    public static string PkChatCommandPlugIn_Name => GetText(nameof(PkChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PkClearChatCommandPlugIn_Description</c>.</summary>
    public static string PkClearChatCommandPlugIn_Description => GetText(nameof(PkClearChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PkClearChatCommandPlugIn_Name</c>.</summary>
    public static string PkClearChatCommandPlugIn_Name => GetText(nameof(PkClearChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugIn_Description</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugIn_Description => GetText(nameof(PlayerLosesExperienceAfterDeathPlugIn_Description));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugIn_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugIn_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugIn_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugIn_Description</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugIn_Description => GetText(nameof(PlayerLosesMoneyAfterDeathPlugIn_Description));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugIn_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugIn_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopCurrenciesFeaturePlugIn_Description</c>.</summary>
    public static string PlayerShopCurrenciesFeaturePlugIn_Description => GetText(nameof(PlayerShopCurrenciesFeaturePlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopCurrenciesFeaturePlugIn_Name</c>.</summary>
    public static string PlayerShopCurrenciesFeaturePlugIn_Name => GetText(nameof(PlayerShopCurrenciesFeaturePlugIn_Name));

    /// <summary>Gets the text <c>PollutionSkillPlugIn_Description</c>.</summary>
    public static string PollutionSkillPlugIn_Description => GetText(nameof(PollutionSkillPlugIn_Description));

    /// <summary>Gets the text <c>PollutionSkillPlugIn_Name</c>.</summary>
    public static string PollutionSkillPlugIn_Name => GetText(nameof(PollutionSkillPlugIn_Name));

    /// <summary>Gets the text <c>PostChatCommandPlugIn_Description</c>.</summary>
    public static string PostChatCommandPlugIn_Description => GetText(nameof(PostChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PostChatCommandPlugIn_Name</c>.</summary>
    public static string PostChatCommandPlugIn_Name => GetText(nameof(PostChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>QuestMonsterKillCountPlugIn_Description</c>.</summary>
    public static string QuestMonsterKillCountPlugIn_Description => GetText(nameof(QuestMonsterKillCountPlugIn_Description));

    /// <summary>Gets the text <c>QuestMonsterKillCountPlugIn_Name</c>.</summary>
    public static string QuestMonsterKillCountPlugIn_Name => GetText(nameof(QuestMonsterKillCountPlugIn_Name));

    /// <summary>Gets the text <c>RageFighterCharacterCardDeliveryPlugIn_Description</c>.</summary>
    public static string RageFighterCharacterCardDeliveryPlugIn_Description => GetText(nameof(RageFighterCharacterCardDeliveryPlugIn_Description));

    /// <summary>Gets the text <c>RageFighterCharacterCardDeliveryPlugIn_Name</c>.</summary>
    public static string RageFighterCharacterCardDeliveryPlugIn_Name => GetText(nameof(RageFighterCharacterCardDeliveryPlugIn_Name));

    /// <summary>Gets the text <c>RaklionPlugIn_Description</c>.</summary>
    public static string RaklionPlugIn_Description => GetText(nameof(RaklionPlugIn_Description));

    /// <summary>Gets the text <c>RaklionPlugIn_Name</c>.</summary>
    public static string RaklionPlugIn_Name => GetText(nameof(RaklionPlugIn_Name));

    /// <summary>Gets the text <c>RedDragonInvasionPlugIn_Description</c>.</summary>
    public static string RedDragonInvasionPlugIn_Description => GetText(nameof(RedDragonInvasionPlugIn_Description));

    /// <summary>Gets the text <c>RedDragonInvasionPlugIn_Name</c>.</summary>
    public static string RedDragonInvasionPlugIn_Name => GetText(nameof(RedDragonInvasionPlugIn_Name));

    /// <summary>Gets the text <c>RemoveNpcChatCommand_Description</c>.</summary>
    public static string RemoveNpcChatCommand_Description => GetText(nameof(RemoveNpcChatCommand_Description));

    /// <summary>Gets the text <c>RemoveNpcChatCommand_Name</c>.</summary>
    public static string RemoveNpcChatCommand_Name => GetText(nameof(RemoveNpcChatCommand_Name));

    /// <summary>Gets the text <c>RequiemSkillPlugIn_Description</c>.</summary>
    public static string RequiemSkillPlugIn_Description => GetText(nameof(RequiemSkillPlugIn_Description));

    /// <summary>Gets the text <c>RequiemSkillPlugIn_Name</c>.</summary>
    public static string RequiemSkillPlugIn_Name => GetText(nameof(RequiemSkillPlugIn_Name));

    /// <summary>Gets the text <c>ResetChatCommandPlugIn_Description</c>.</summary>
    public static string ResetChatCommandPlugIn_Description => GetText(nameof(ResetChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetChatCommandPlugIn_Name</c>.</summary>
    public static string ResetChatCommandPlugIn_Name => GetText(nameof(ResetChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ResetFeaturePlugIn_Description</c>.</summary>
    public static string ResetFeaturePlugIn_Description => GetText(nameof(ResetFeaturePlugIn_Description));

    /// <summary>Gets the text <c>ResetFeaturePlugIn_Name</c>.</summary>
    public static string ResetFeaturePlugIn_Name => GetText(nameof(ResetFeaturePlugIn_Name));

    /// <summary>Gets the text <c>ResetInfoChatCommandPlugIn_Description</c>.</summary>
    public static string ResetInfoChatCommandPlugIn_Description => GetText(nameof(ResetInfoChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetInfoChatCommandPlugIn_Name</c>.</summary>
    public static string ResetInfoChatCommandPlugIn_Name => GetText(nameof(ResetInfoChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ResetStatsChatCommandPlugIn_Description</c>.</summary>
    public static string ResetStatsChatCommandPlugIn_Description => GetText(nameof(ResetStatsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetStatsChatCommandPlugIn_Name</c>.</summary>
    public static string ResetStatsChatCommandPlugIn_Name => GetText(nameof(ResetStatsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SelfDefensePlugIn_Description</c>.</summary>
    public static string SelfDefensePlugIn_Description => GetText(nameof(SelfDefensePlugIn_Description));

    /// <summary>Gets the text <c>SelfDefensePlugIn_Name</c>.</summary>
    public static string SelfDefensePlugIn_Name => GetText(nameof(SelfDefensePlugIn_Name));

    /// <summary>Gets the text <c>ServerAnnouncementsPlugIn_Description</c>.</summary>
    public static string ServerAnnouncementsPlugIn_Description => GetText(nameof(ServerAnnouncementsPlugIn_Description));

    /// <summary>Gets the text <c>ServerAnnouncementsPlugIn_Name</c>.</summary>
    public static string ServerAnnouncementsPlugIn_Name => GetText(nameof(ServerAnnouncementsPlugIn_Name));

    /// <summary>Gets the text <c>SetLevelChatCommandPlugIn_Description</c>.</summary>
    public static string SetLevelChatCommandPlugIn_Description => GetText(nameof(SetLevelChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetLevelChatCommandPlugIn_Name</c>.</summary>
    public static string SetLevelChatCommandPlugIn_Name => GetText(nameof(SetLevelChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetLevelUpPointsChatCommandPlugIn_Description</c>.</summary>
    public static string SetLevelUpPointsChatCommandPlugIn_Description => GetText(nameof(SetLevelUpPointsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetLevelUpPointsChatCommandPlugIn_Name</c>.</summary>
    public static string SetLevelUpPointsChatCommandPlugIn_Name => GetText(nameof(SetLevelUpPointsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetMasterLevelChatCommandPlugIn_Description</c>.</summary>
    public static string SetMasterLevelChatCommandPlugIn_Description => GetText(nameof(SetMasterLevelChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetMasterLevelChatCommandPlugIn_Name</c>.</summary>
    public static string SetMasterLevelChatCommandPlugIn_Name => GetText(nameof(SetMasterLevelChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetMasterLevelUpPointsChatCommandPlugIn_Description</c>.</summary>
    public static string SetMasterLevelUpPointsChatCommandPlugIn_Description => GetText(nameof(SetMasterLevelUpPointsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetMasterLevelUpPointsChatCommandPlugIn_Name</c>.</summary>
    public static string SetMasterLevelUpPointsChatCommandPlugIn_Name => GetText(nameof(SetMasterLevelUpPointsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetMoneyChatCommandPlugIn_Description</c>.</summary>
    public static string SetMoneyChatCommandPlugIn_Description => GetText(nameof(SetMoneyChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetMoneyChatCommandPlugIn_Name</c>.</summary>
    public static string SetMoneyChatCommandPlugIn_Name => GetText(nameof(SetMoneyChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetResetsChatCommandPlugIn_Description</c>.</summary>
    public static string SetResetsChatCommandPlugIn_Description => GetText(nameof(SetResetsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetResetsChatCommandPlugIn_Name</c>.</summary>
    public static string SetResetsChatCommandPlugIn_Name => GetText(nameof(SetResetsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SetStatChatCommandPlugIn_Description</c>.</summary>
    public static string SetStatChatCommandPlugIn_Description => GetText(nameof(SetStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SetStatChatCommandPlugIn_Name</c>.</summary>
    public static string SetStatChatCommandPlugIn_Name => GetText(nameof(SetStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ShieldRecoveryHiatusPlugIn_Description</c>.</summary>
    public static string ShieldRecoveryHiatusPlugIn_Description => GetText(nameof(ShieldRecoveryHiatusPlugIn_Description));

    /// <summary>Gets the text <c>ShieldRecoveryHiatusPlugIn_Name</c>.</summary>
    public static string ShieldRecoveryHiatusPlugIn_Name => GetText(nameof(ShieldRecoveryHiatusPlugIn_Name));

    /// <summary>Gets the text <c>ShopPriceChatCommandPlugIn_Description</c>.</summary>
    public static string ShopPriceChatCommandPlugIn_Description => GetText(nameof(ShopPriceChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ShopPriceChatCommandPlugIn_Name</c>.</summary>
    public static string ShopPriceChatCommandPlugIn_Name => GetText(nameof(ShopPriceChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ShowFireworksEffectChatCommandPlugIn_Description</c>.</summary>
    public static string ShowFireworksEffectChatCommandPlugIn_Description => GetText(nameof(ShowFireworksEffectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ShowFireworksEffectChatCommandPlugIn_Name</c>.</summary>
    public static string ShowFireworksEffectChatCommandPlugIn_Name => GetText(nameof(ShowFireworksEffectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Description</c>.</summary>
    public static string ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Description => GetText(nameof(ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Description));

    /// <summary>Gets the text <c>ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Name</c>.</summary>
    public static string ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Name => GetText(nameof(ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Name));

    /// <summary>Gets the text <c>ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Description</c>.</summary>
    public static string ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Description => GetText(nameof(ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Description));

    /// <summary>Gets the text <c>ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Name</c>.</summary>
    public static string ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Name => GetText(nameof(ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Name));

    /// <summary>Gets the text <c>ShowShopCurrenciesAfterEnterWorldPlugIn_Description</c>.</summary>
    public static string ShowShopCurrenciesAfterEnterWorldPlugIn_Description => GetText(nameof(ShowShopCurrenciesAfterEnterWorldPlugIn_Description));

    /// <summary>Gets the text <c>ShowShopCurrenciesAfterEnterWorldPlugIn_Name</c>.</summary>
    public static string ShowShopCurrenciesAfterEnterWorldPlugIn_Name => GetText(nameof(ShowShopCurrenciesAfterEnterWorldPlugIn_Name));

    /// <summary>Gets the text <c>ShowXmasFireworksEffectChatCommandPlugIn_Description</c>.</summary>
    public static string ShowXmasFireworksEffectChatCommandPlugIn_Description => GetText(nameof(ShowXmasFireworksEffectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ShowXmasFireworksEffectChatCommandPlugIn_Name</c>.</summary>
    public static string ShowXmasFireworksEffectChatCommandPlugIn_Name => GetText(nameof(ShowXmasFireworksEffectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SignOfDimensionsStackedPlugIn_Description</c>.</summary>
    public static string SignOfDimensionsStackedPlugIn_Description => GetText(nameof(SignOfDimensionsStackedPlugIn_Description));

    /// <summary>Gets the text <c>SignOfDimensionsStackedPlugIn_Name</c>.</summary>
    public static string SignOfDimensionsStackedPlugIn_Name => GetText(nameof(SignOfDimensionsStackedPlugIn_Name));

    /// <summary>Gets the text <c>SkinChatCommandPlugIn_Description</c>.</summary>
    public static string SkinChatCommandPlugIn_Description => GetText(nameof(SkinChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SkinChatCommandPlugIn_Name</c>.</summary>
    public static string SkinChatCommandPlugIn_Name => GetText(nameof(SkinChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SkipMiniGameWaitChatCommandPlugIn_Description</c>.</summary>
    public static string SkipMiniGameWaitChatCommandPlugIn_Description => GetText(nameof(SkipMiniGameWaitChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SkipMiniGameWaitChatCommandPlugIn_Name</c>.</summary>
    public static string SkipMiniGameWaitChatCommandPlugIn_Name => GetText(nameof(SkipMiniGameWaitChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SlideNoticeChatCommandPlugIn_Description</c>.</summary>
    public static string SlideNoticeChatCommandPlugIn_Description => GetText(nameof(SlideNoticeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SlideNoticeChatCommandPlugIn_Name</c>.</summary>
    public static string SlideNoticeChatCommandPlugIn_Name => GetText(nameof(SlideNoticeChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SmallComplexPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SmallComplexPotionConsumeHandlerPlugIn_Description => GetText(nameof(SmallComplexPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SmallComplexPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SmallComplexPotionConsumeHandlerPlugIn_Name => GetText(nameof(SmallComplexPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SmallHealthPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SmallHealthPotionConsumeHandlerPlugIn_Description => GetText(nameof(SmallHealthPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SmallHealthPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SmallHealthPotionConsumeHandlerPlugIn_Name => GetText(nameof(SmallHealthPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SmallManaPotionConsumeHandler_Description</c>.</summary>
    public static string SmallManaPotionConsumeHandler_Description => GetText(nameof(SmallManaPotionConsumeHandler_Description));

    /// <summary>Gets the text <c>SmallManaPotionConsumeHandler_Name</c>.</summary>
    public static string SmallManaPotionConsumeHandler_Name => GetText(nameof(SmallManaPotionConsumeHandler_Name));

    /// <summary>Gets the text <c>SmallShieldPotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SmallShieldPotionConsumeHandlerPlugIn_Description => GetText(nameof(SmallShieldPotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SmallShieldPotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SmallShieldPotionConsumeHandlerPlugIn_Name => GetText(nameof(SmallShieldPotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SoccerSpawnGatePlugIn_Description</c>.</summary>
    public static string SoccerSpawnGatePlugIn_Description => GetText(nameof(SoccerSpawnGatePlugIn_Description));

    /// <summary>Gets the text <c>SoccerSpawnGatePlugIn_Name</c>.</summary>
    public static string SoccerSpawnGatePlugIn_Name => GetText(nameof(SoccerSpawnGatePlugIn_Name));

    /// <summary>Gets the text <c>SoulBarrierProficieSkillAction_Description</c>.</summary>
    public static string SoulBarrierProficieSkillAction_Description => GetText(nameof(SoulBarrierProficieSkillAction_Description));

    /// <summary>Gets the text <c>SoulBarrierProficieSkillAction_Name</c>.</summary>
    public static string SoulBarrierProficieSkillAction_Name => GetText(nameof(SoulBarrierProficieSkillAction_Name));

    /// <summary>Gets the text <c>SoulBarrierStrengSkillAction_Description</c>.</summary>
    public static string SoulBarrierStrengSkillAction_Description => GetText(nameof(SoulBarrierStrengSkillAction_Description));

    /// <summary>Gets the text <c>SoulBarrierStrengSkillAction_Name</c>.</summary>
    public static string SoulBarrierStrengSkillAction_Name => GetText(nameof(SoulBarrierStrengSkillAction_Name));

    /// <summary>Gets the text <c>SoulJewelConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SoulJewelConsumeHandlerPlugIn_Description => GetText(nameof(SoulJewelConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SoulJewelConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SoulJewelConsumeHandlerPlugIn_Name => GetText(nameof(SoulJewelConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SpawnMonsterChatCommandPlugIn_Description</c>.</summary>
    public static string SpawnMonsterChatCommandPlugIn_Description => GetText(nameof(SpawnMonsterChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SpawnMonsterChatCommandPlugIn_Name</c>.</summary>
    public static string SpawnMonsterChatCommandPlugIn_Name => GetText(nameof(SpawnMonsterChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SpeedHackDetectPlugIn_Description</c>.</summary>
    public static string SpeedHackDetectPlugIn_Description => GetText(nameof(SpeedHackDetectPlugIn_Description));

    /// <summary>Gets the text <c>SpeedHackDetectPlugIn_Name</c>.</summary>
    public static string SpeedHackDetectPlugIn_Name => GetText(nameof(SpeedHackDetectPlugIn_Name));

    /// <summary>Gets the text <c>StartBloodCastleEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartBloodCastleEventChatCommandPlugIn_Description => GetText(nameof(StartBloodCastleEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartBloodCastleEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartBloodCastleEventChatCommandPlugIn_Name => GetText(nameof(StartBloodCastleEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartChaosCastleEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartChaosCastleEventChatCommandPlugIn_Description => GetText(nameof(StartChaosCastleEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartChaosCastleEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartChaosCastleEventChatCommandPlugIn_Name => GetText(nameof(StartChaosCastleEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartDevilSquareEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartDevilSquareEventChatCommandPlugIn_Description => GetText(nameof(StartDevilSquareEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartDevilSquareEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartDevilSquareEventChatCommandPlugIn_Name => GetText(nameof(StartDevilSquareEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartEventChatCommandPlugIn_Description => GetText(nameof(StartEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartEventChatCommandPlugIn_Name => GetText(nameof(StartEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartIllusionTempleEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartIllusionTempleEventChatCommandPlugIn_Description => GetText(nameof(StartIllusionTempleEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartIllusionTempleEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartIllusionTempleEventChatCommandPlugIn_Name => GetText(nameof(StartIllusionTempleEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartKanturuEventChatCommandPlugIn_Description</c>.</summary>
    public static string StartKanturuEventChatCommandPlugIn_Description => GetText(nameof(StartKanturuEventChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartKanturuEventChatCommandPlugIn_Name</c>.</summary>
    public static string StartKanturuEventChatCommandPlugIn_Name => GetText(nameof(StartKanturuEventChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StatResetFeaturePlugIn_Description</c>.</summary>
    public static string StatResetFeaturePlugIn_Description => GetText(nameof(StatResetFeaturePlugIn_Description));

    /// <summary>Gets the text <c>StatResetFeaturePlugIn_Name</c>.</summary>
    public static string StatResetFeaturePlugIn_Name => GetText(nameof(StatResetFeaturePlugIn_Name));

    /// <summary>Gets the text <c>SummonPartySkillPlugin_Description</c>.</summary>
    public static string SummonPartySkillPlugin_Description => GetText(nameof(SummonPartySkillPlugin_Description));

    /// <summary>Gets the text <c>SummonPartySkillPlugin_Name</c>.</summary>
    public static string SummonPartySkillPlugin_Name => GetText(nameof(SummonPartySkillPlugin_Name));

    /// <summary>Gets the text <c>SummonPlayerChatCommandPlugIn_Description</c>.</summary>
    public static string SummonPlayerChatCommandPlugIn_Description => GetText(nameof(SummonPlayerChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SummonPlayerChatCommandPlugIn_Name</c>.</summary>
    public static string SummonPlayerChatCommandPlugIn_Name => GetText(nameof(SummonPlayerChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SummonerCharacterCardDeliveryPlugIn_Description</c>.</summary>
    public static string SummonerCharacterCardDeliveryPlugIn_Description => GetText(nameof(SummonerCharacterCardDeliveryPlugIn_Description));

    /// <summary>Gets the text <c>SummonerCharacterCardDeliveryPlugIn_Name</c>.</summary>
    public static string SummonerCharacterCardDeliveryPlugIn_Name => GetText(nameof(SummonerCharacterCardDeliveryPlugIn_Name));

    /// <summary>Gets the text <c>SummoningOrbConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SummoningOrbConsumeHandlerPlugIn_Description => GetText(nameof(SummoningOrbConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SummoningOrbConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SummoningOrbConsumeHandlerPlugIn_Name => GetText(nameof(SummoningOrbConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SuspiciousScrapOfPaperStackedPlugIn_Description</c>.</summary>
    public static string SuspiciousScrapOfPaperStackedPlugIn_Description => GetText(nameof(SuspiciousScrapOfPaperStackedPlugIn_Description));

    /// <summary>Gets the text <c>SuspiciousScrapOfPaperStackedPlugIn_Name</c>.</summary>
    public static string SuspiciousScrapOfPaperStackedPlugIn_Name => GetText(nameof(SuspiciousScrapOfPaperStackedPlugIn_Name));

    /// <summary>Gets the text <c>SymbolOfKundunStackedPlugIn_Description</c>.</summary>
    public static string SymbolOfKundunStackedPlugIn_Description => GetText(nameof(SymbolOfKundunStackedPlugIn_Description));

    /// <summary>Gets the text <c>SymbolOfKundunStackedPlugIn_Name</c>.</summary>
    public static string SymbolOfKundunStackedPlugIn_Name => GetText(nameof(SymbolOfKundunStackedPlugIn_Name));

    /// <summary>Gets the text <c>TargetedSkillDefaultPlugin_Description</c>.</summary>
    public static string TargetedSkillDefaultPlugin_Description => GetText(nameof(TargetedSkillDefaultPlugin_Description));

    /// <summary>Gets the text <c>TargetedSkillDefaultPlugin_Name</c>.</summary>
    public static string TargetedSkillDefaultPlugin_Name => GetText(nameof(TargetedSkillDefaultPlugin_Name));

    /// <summary>Gets the text <c>TeleportChatCommandPlugIn_Description</c>.</summary>
    public static string TeleportChatCommandPlugIn_Description => GetText(nameof(TeleportChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TeleportChatCommandPlugIn_Name</c>.</summary>
    public static string TeleportChatCommandPlugIn_Name => GetText(nameof(TeleportChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TownPortalScrollConsumeHandlerPlugIn_Description</c>.</summary>
    public static string TownPortalScrollConsumeHandlerPlugIn_Description => GetText(nameof(TownPortalScrollConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TownPortalScrollConsumeHandlerPlugIn_Name</c>.</summary>
    public static string TownPortalScrollConsumeHandlerPlugIn_Name => GetText(nameof(TownPortalScrollConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TraceChatCommandPlugIn_Description</c>.</summary>
    public static string TraceChatCommandPlugIn_Description => GetText(nameof(TraceChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TraceChatCommandPlugIn_Name</c>.</summary>
    public static string TraceChatCommandPlugIn_Name => GetText(nameof(TraceChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TrackChatCommandPlugIn_Description</c>.</summary>
    public static string TrackChatCommandPlugIn_Description => GetText(nameof(TrackChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TrackChatCommandPlugIn_Name</c>.</summary>
    public static string TrackChatCommandPlugIn_Name => GetText(nameof(TrackChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TwisterAnimationCounterStrategy_Description</c>.</summary>
    public static string TwisterAnimationCounterStrategy_Description => GetText(nameof(TwisterAnimationCounterStrategy_Description));

    /// <summary>Gets the text <c>TwisterAnimationCounterStrategy_Name</c>.</summary>
    public static string TwisterAnimationCounterStrategy_Name => GetText(nameof(TwisterAnimationCounterStrategy_Name));

    /// <summary>Gets the text <c>TwistingSlashMasterySkillPlugIn_Description</c>.</summary>
    public static string TwistingSlashMasterySkillPlugIn_Description => GetText(nameof(TwistingSlashMasterySkillPlugIn_Description));

    /// <summary>Gets the text <c>TwistingSlashMasterySkillPlugIn_Name</c>.</summary>
    public static string TwistingSlashMasterySkillPlugIn_Name => GetText(nameof(TwistingSlashMasterySkillPlugIn_Name));

    /// <summary>Gets the text <c>UnBanAccChatCommandPlugIn_Description</c>.</summary>
    public static string UnBanAccChatCommandPlugIn_Description => GetText(nameof(UnBanAccChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>UnBanAccChatCommandPlugIn_Name</c>.</summary>
    public static string UnBanAccChatCommandPlugIn_Name => GetText(nameof(UnBanAccChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>UnBanCharChatCommandPlugIn_Description</c>.</summary>
    public static string UnBanCharChatCommandPlugIn_Description => GetText(nameof(UnBanCharChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>UnBanCharChatCommandPlugIn_Name</c>.</summary>
    public static string UnBanCharChatCommandPlugIn_Name => GetText(nameof(UnBanCharChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>UnHideChatCommandPlugIn_Description</c>.</summary>
    public static string UnHideChatCommandPlugIn_Description => GetText(nameof(UnHideChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>UnHideChatCommandPlugIn_Name</c>.</summary>
    public static string UnHideChatCommandPlugIn_Name => GetText(nameof(UnHideChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>UnlockDarkLordAtLevel250_Description</c>.</summary>
    public static string UnlockDarkLordAtLevel250_Description => GetText(nameof(UnlockDarkLordAtLevel250_Description));

    /// <summary>Gets the text <c>UnlockDarkLordAtLevel250_Name</c>.</summary>
    public static string UnlockDarkLordAtLevel250_Name => GetText(nameof(UnlockDarkLordAtLevel250_Name));

    /// <summary>Gets the text <c>UnlockMagicGladiatorAtLevel220_Description</c>.</summary>
    public static string UnlockMagicGladiatorAtLevel220_Description => GetText(nameof(UnlockMagicGladiatorAtLevel220_Description));

    /// <summary>Gets the text <c>UnlockMagicGladiatorAtLevel220_Name</c>.</summary>
    public static string UnlockMagicGladiatorAtLevel220_Name => GetText(nameof(UnlockMagicGladiatorAtLevel220_Name));

    /// <summary>Gets the text <c>UnlockRageFighterAtLevel150_Description</c>.</summary>
    public static string UnlockRageFighterAtLevel150_Description => GetText(nameof(UnlockRageFighterAtLevel150_Description));

    /// <summary>Gets the text <c>UnlockRageFighterAtLevel150_Name</c>.</summary>
    public static string UnlockRageFighterAtLevel150_Name => GetText(nameof(UnlockRageFighterAtLevel150_Name));

    /// <summary>Gets the text <c>UnlockSummonerAtLevel1_Description</c>.</summary>
    public static string UnlockSummonerAtLevel1_Description => GetText(nameof(UnlockSummonerAtLevel1_Description));

    /// <summary>Gets the text <c>UnlockSummonerAtLevel1_Name</c>.</summary>
    public static string UnlockSummonerAtLevel1_Name => GetText(nameof(UnlockSummonerAtLevel1_Name));

    /// <summary>Gets the text <c>UpdateDuelScorePlugIn_Description</c>.</summary>
    public static string UpdateDuelScorePlugIn_Description => GetText(nameof(UpdateDuelScorePlugIn_Description));

    /// <summary>Gets the text <c>UpdateDuelScorePlugIn_Name</c>.</summary>
    public static string UpdateDuelScorePlugIn_Name => GetText(nameof(UpdateDuelScorePlugIn_Name));

    /// <summary>Gets the text <c>UpdateIsInSafezoneAfterPlayerMoved_Description</c>.</summary>
    public static string UpdateIsInSafezoneAfterPlayerMoved_Description => GetText(nameof(UpdateIsInSafezoneAfterPlayerMoved_Description));

    /// <summary>Gets the text <c>UpdateIsInSafezoneAfterPlayerMoved_Name</c>.</summary>
    public static string UpdateIsInSafezoneAfterPlayerMoved_Name => GetText(nameof(UpdateIsInSafezoneAfterPlayerMoved_Name));

    /// <summary>Gets the text <c>UpdatePetCommandManagerOnItemMovePlugIn_Description</c>.</summary>
    public static string UpdatePetCommandManagerOnItemMovePlugIn_Description => GetText(nameof(UpdatePetCommandManagerOnItemMovePlugIn_Description));

    /// <summary>Gets the text <c>UpdatePetCommandManagerOnItemMovePlugIn_Name</c>.</summary>
    public static string UpdatePetCommandManagerOnItemMovePlugIn_Name => GetText(nameof(UpdatePetCommandManagerOnItemMovePlugIn_Name));

    /// <summary>Gets the text <c>VaultExtensionDeliveryPlugIn_Description</c>.</summary>
    public static string VaultExtensionDeliveryPlugIn_Description => GetText(nameof(VaultExtensionDeliveryPlugIn_Description));

    /// <summary>Gets the text <c>VaultExtensionDeliveryPlugIn_Name</c>.</summary>
    public static string VaultExtensionDeliveryPlugIn_Name => GetText(nameof(VaultExtensionDeliveryPlugIn_Name));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Description</c>.</summary>
    public static string WalkMonsterChatCommand_Description => GetText(nameof(WalkMonsterChatCommand_Description));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Name</c>.</summary>
    public static string WalkMonsterChatCommand_Name => GetText(nameof(WalkMonsterChatCommand_Name));

    /// <summary>Gets the text <c>WanderingMerchantsPlugIn_Description</c>.</summary>
    public static string WanderingMerchantsPlugIn_Description => GetText(nameof(WanderingMerchantsPlugIn_Description));

    /// <summary>Gets the text <c>WanderingMerchantsPlugIn_Name</c>.</summary>
    public static string WanderingMerchantsPlugIn_Name => GetText(nameof(WanderingMerchantsPlugIn_Name));

    /// <summary>Gets the text <c>WeatherUpdatePlugIn_Description</c>.</summary>
    public static string WeatherUpdatePlugIn_Description => GetText(nameof(WeatherUpdatePlugIn_Description));

    /// <summary>Gets the text <c>WeatherUpdatePlugIn_Name</c>.</summary>
    public static string WeatherUpdatePlugIn_Name => GetText(nameof(WeatherUpdatePlugIn_Name));

    /// <summary>Gets the text <c>WhiteWizardInvasionPlugIn_Description</c>.</summary>
    public static string WhiteWizardInvasionPlugIn_Description => GetText(nameof(WhiteWizardInvasionPlugIn_Description));

    /// <summary>Gets the text <c>WhiteWizardInvasionPlugIn_Name</c>.</summary>
    public static string WhiteWizardInvasionPlugIn_Name => GetText(nameof(WhiteWizardInvasionPlugIn_Name));

    /// <summary>Gets the text <c>WorldChatChatCommandPlugIn_Description</c>.</summary>
    public static string WorldChatChatCommandPlugIn_Description => GetText(nameof(WorldChatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>WorldChatChatCommandPlugIn_Name</c>.</summary>
    public static string WorldChatChatCommandPlugIn_Name => GetText(nameof(WorldChatChatCommandPlugIn_Name));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
