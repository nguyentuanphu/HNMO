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

    /// <summary>Gets the text <c>ChangeLanguageChatCommandPlugIn_Description</c>.</summary>
    public static string ChangeLanguageChatCommandPlugIn_Description => GetText(nameof(ChangeLanguageChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ChangeLanguageChatCommandPlugIn_Name</c>.</summary>
    public static string ChangeLanguageChatCommandPlugIn_Name => GetText(nameof(ChangeLanguageChatCommandPlugIn_Name));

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

    /// <summary>Gets the text <c>DisconnectChatCommandPlugIn_Description</c>.</summary>
    public static string DisconnectChatCommandPlugIn_Description => GetText(nameof(DisconnectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DisconnectChatCommandPlugIn_Name</c>.</summary>
    public static string DisconnectChatCommandPlugIn_Name => GetText(nameof(DisconnectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>DiscordChatCommandPlugIn_Description</c>.</summary>
    public static string DiscordChatCommandPlugIn_Description => GetText(nameof(DiscordChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DiscordChatCommandPlugIn_Name</c>.</summary>
    public static string DiscordChatCommandPlugIn_Name => GetText(nameof(DiscordChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>DurabilityDecayPlugIn_Description</c>.</summary>
    public static string DurabilityDecayPlugIn_Description => GetText(nameof(DurabilityDecayPlugIn_Description));

    /// <summary>Gets the text <c>DurabilityDecayPlugIn_Name</c>.</summary>
    public static string DurabilityDecayPlugIn_Name => GetText(nameof(DurabilityDecayPlugIn_Name));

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

    /// <summary>Gets the text <c>HappyHourPlugIn_Description</c>.</summary>
    public static string HappyHourPlugIn_Description => GetText(nameof(HappyHourPlugIn_Description));

    /// <summary>Gets the text <c>HappyHourPlugIn_Name</c>.</summary>
    public static string HappyHourPlugIn_Name => GetText(nameof(HappyHourPlugIn_Name));

    /// <summary>Gets the text <c>HelpCommand_Description</c>.</summary>
    public static string HelpCommand_Description => GetText(nameof(HelpCommand_Description));

    /// <summary>Gets the text <c>HelpCommand_Name</c>.</summary>
    public static string HelpCommand_Name => GetText(nameof(HelpCommand_Name));

    /// <summary>Gets the text <c>HideChatCommandPlugIn_Description</c>.</summary>
    public static string HideChatCommandPlugIn_Description => GetText(nameof(HideChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>HideChatCommandPlugIn_Name</c>.</summary>
    public static string HideChatCommandPlugIn_Name => GetText(nameof(HideChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>InspectInventoryChatCommandPlugIn_Description</c>.</summary>
    public static string InspectInventoryChatCommandPlugIn_Description => GetText(nameof(InspectInventoryChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>InspectInventoryChatCommandPlugIn_Name</c>.</summary>
    public static string InspectInventoryChatCommandPlugIn_Name => GetText(nameof(InspectInventoryChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ItemChatCommandPlugIn_Description</c>.</summary>
    public static string ItemChatCommandPlugIn_Description => GetText(nameof(ItemChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ItemChatCommandPlugIn_Name</c>.</summary>
    public static string ItemChatCommandPlugIn_Name => GetText(nameof(ItemChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>KickChatCommandPlugIn_Description</c>.</summary>
    public static string KickChatCommandPlugIn_Description => GetText(nameof(KickChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>KickChatCommandPlugIn_Name</c>.</summary>
    public static string KickChatCommandPlugIn_Name => GetText(nameof(KickChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>KillAllMonstersChatCommandPlugIn_Description</c>.</summary>
    public static string KillAllMonstersChatCommandPlugIn_Description => GetText(nameof(KillAllMonstersChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>KillAllMonstersChatCommandPlugIn_Name</c>.</summary>
    public static string KillAllMonstersChatCommandPlugIn_Name => GetText(nameof(KillAllMonstersChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ListCommand_Description</c>.</summary>
    public static string ListCommand_Description => GetText(nameof(ListCommand_Description));

    /// <summary>Gets the text <c>ListCommand_Name</c>.</summary>
    public static string ListCommand_Name => GetText(nameof(ListCommand_Name));

    /// <summary>Gets the text <c>MoveChatCommandPlugIn_Description</c>.</summary>
    public static string MoveChatCommandPlugIn_Description => GetText(nameof(MoveChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MoveChatCommandPlugIn_Name</c>.</summary>
    public static string MoveChatCommandPlugIn_Name => GetText(nameof(MoveChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>MoveMonsterChatCommand_Description</c>.</summary>
    public static string MoveMonsterChatCommand_Description => GetText(nameof(MoveMonsterChatCommand_Description));

    /// <summary>Gets the text <c>MoveMonsterChatCommand_Name</c>.</summary>
    public static string MoveMonsterChatCommand_Name => GetText(nameof(MoveMonsterChatCommand_Name));

    /// <summary>Gets the text <c>MuteChatCommandPlugIn_Description</c>.</summary>
    public static string MuteChatCommandPlugIn_Description => GetText(nameof(MuteChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MuteChatCommandPlugIn_Name</c>.</summary>
    public static string MuteChatCommandPlugIn_Name => GetText(nameof(MuteChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>NoticeChatCommandPlugIn_Description</c>.</summary>
    public static string NoticeChatCommandPlugIn_Description => GetText(nameof(NoticeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>NoticeChatCommandPlugIn_Name</c>.</summary>
    public static string NoticeChatCommandPlugIn_Name => GetText(nameof(NoticeChatCommandPlugIn_Name));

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

    /// <summary>Gets the text <c>PkChatCommandPlugIn_Description</c>.</summary>
    public static string PkChatCommandPlugIn_Description => GetText(nameof(PkChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PkChatCommandPlugIn_Name</c>.</summary>
    public static string PkChatCommandPlugIn_Name => GetText(nameof(PkChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PkClearChatCommandPlugIn_Description</c>.</summary>
    public static string PkClearChatCommandPlugIn_Description => GetText(nameof(PkClearChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PkClearChatCommandPlugIn_Name</c>.</summary>
    public static string PkClearChatCommandPlugIn_Name => GetText(nameof(PkClearChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopCurrenciesFeaturePlugIn_Description</c>.</summary>
    public static string PlayerShopCurrenciesFeaturePlugIn_Description => GetText(nameof(PlayerShopCurrenciesFeaturePlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopCurrenciesFeaturePlugIn_Name</c>.</summary>
    public static string PlayerShopCurrenciesFeaturePlugIn_Name => GetText(nameof(PlayerShopCurrenciesFeaturePlugIn_Name));

    /// <summary>Gets the text <c>PostChatCommandPlugIn_Description</c>.</summary>
    public static string PostChatCommandPlugIn_Description => GetText(nameof(PostChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PostChatCommandPlugIn_Name</c>.</summary>
    public static string PostChatCommandPlugIn_Name => GetText(nameof(PostChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>RedDragonInvasionPlugIn_Description</c>.</summary>
    public static string RedDragonInvasionPlugIn_Description => GetText(nameof(RedDragonInvasionPlugIn_Description));

    /// <summary>Gets the text <c>RedDragonInvasionPlugIn_Name</c>.</summary>
    public static string RedDragonInvasionPlugIn_Name => GetText(nameof(RedDragonInvasionPlugIn_Name));

    /// <summary>Gets the text <c>RemoveNpcChatCommand_Description</c>.</summary>
    public static string RemoveNpcChatCommand_Description => GetText(nameof(RemoveNpcChatCommand_Description));

    /// <summary>Gets the text <c>RemoveNpcChatCommand_Name</c>.</summary>
    public static string RemoveNpcChatCommand_Name => GetText(nameof(RemoveNpcChatCommand_Name));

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

    /// <summary>Gets the text <c>ShopPriceChatCommandPlugIn_Description</c>.</summary>
    public static string ShopPriceChatCommandPlugIn_Description => GetText(nameof(ShopPriceChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ShopPriceChatCommandPlugIn_Name</c>.</summary>
    public static string ShopPriceChatCommandPlugIn_Name => GetText(nameof(ShopPriceChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ShowFireworksEffectChatCommandPlugIn_Description</c>.</summary>
    public static string ShowFireworksEffectChatCommandPlugIn_Description => GetText(nameof(ShowFireworksEffectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ShowFireworksEffectChatCommandPlugIn_Name</c>.</summary>
    public static string ShowFireworksEffectChatCommandPlugIn_Name => GetText(nameof(ShowFireworksEffectChatCommandPlugIn_Name));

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

    /// <summary>Gets the text <c>SummonPlayerChatCommandPlugIn_Description</c>.</summary>
    public static string SummonPlayerChatCommandPlugIn_Description => GetText(nameof(SummonPlayerChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>SummonPlayerChatCommandPlugIn_Name</c>.</summary>
    public static string SummonPlayerChatCommandPlugIn_Name => GetText(nameof(SummonPlayerChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TeleportChatCommandPlugIn_Description</c>.</summary>
    public static string TeleportChatCommandPlugIn_Description => GetText(nameof(TeleportChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TeleportChatCommandPlugIn_Name</c>.</summary>
    public static string TeleportChatCommandPlugIn_Name => GetText(nameof(TeleportChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TraceChatCommandPlugIn_Description</c>.</summary>
    public static string TraceChatCommandPlugIn_Description => GetText(nameof(TraceChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TraceChatCommandPlugIn_Name</c>.</summary>
    public static string TraceChatCommandPlugIn_Name => GetText(nameof(TraceChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TrackChatCommandPlugIn_Description</c>.</summary>
    public static string TrackChatCommandPlugIn_Description => GetText(nameof(TrackChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TrackChatCommandPlugIn_Name</c>.</summary>
    public static string TrackChatCommandPlugIn_Name => GetText(nameof(TrackChatCommandPlugIn_Name));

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

    /// <summary>Gets the text <c>UpdatePetCommandManagerOnItemMovePlugIn_Description</c>.</summary>
    public static string UpdatePetCommandManagerOnItemMovePlugIn_Description => GetText(nameof(UpdatePetCommandManagerOnItemMovePlugIn_Description));

    /// <summary>Gets the text <c>UpdatePetCommandManagerOnItemMovePlugIn_Name</c>.</summary>
    public static string UpdatePetCommandManagerOnItemMovePlugIn_Name => GetText(nameof(UpdatePetCommandManagerOnItemMovePlugIn_Name));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Description</c>.</summary>
    public static string WalkMonsterChatCommand_Description => GetText(nameof(WalkMonsterChatCommand_Description));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Name</c>.</summary>
    public static string WalkMonsterChatCommand_Name => GetText(nameof(WalkMonsterChatCommand_Name));

    /// <summary>Gets the text <c>WanderingMerchantsPlugIn_Description</c>.</summary>
    public static string WanderingMerchantsPlugIn_Description => GetText(nameof(WanderingMerchantsPlugIn_Description));

    /// <summary>Gets the text <c>WanderingMerchantsPlugIn_Name</c>.</summary>
    public static string WanderingMerchantsPlugIn_Name => GetText(nameof(WanderingMerchantsPlugIn_Name));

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
