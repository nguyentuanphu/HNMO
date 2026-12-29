// <copyright file="PlugInResources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Properties;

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
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameServer.Properties.PlugInResources", typeof(PlugInResources).Assembly);

    /// <summary>Gets or sets the culture of the texts. Without one, that of the user interface is taken.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets the text <c>ActiveQuestListRequestHandlerPlugIn_Description</c>.</summary>
    public static string ActiveQuestListRequestHandlerPlugIn_Description => GetText(nameof(ActiveQuestListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ActiveQuestListRequestHandlerPlugIn_Name</c>.</summary>
    public static string ActiveQuestListRequestHandlerPlugIn_Name => GetText(nameof(ActiveQuestListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AddExperienceExtendedPlugIn_Description</c>.</summary>
    public static string AddExperienceExtendedPlugIn_Description => GetText(nameof(AddExperienceExtendedPlugIn_Description));

    /// <summary>Gets the text <c>AddExperienceExtendedPlugIn_Name</c>.</summary>
    public static string AddExperienceExtendedPlugIn_Name => GetText(nameof(AddExperienceExtendedPlugIn_Name));

    /// <summary>Gets the text <c>AddExperiencePlugIn_Description</c>.</summary>
    public static string AddExperiencePlugIn_Description => GetText(nameof(AddExperiencePlugIn_Description));

    /// <summary>Gets the text <c>AddExperiencePlugIn_Name</c>.</summary>
    public static string AddExperiencePlugIn_Name => GetText(nameof(AddExperiencePlugIn_Name));

    /// <summary>Gets the text <c>AddFriendHandlerPlugIn_Description</c>.</summary>
    public static string AddFriendHandlerPlugIn_Description => GetText(nameof(AddFriendHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AddFriendHandlerPlugIn_Name</c>.</summary>
    public static string AddFriendHandlerPlugIn_Name => GetText(nameof(AddFriendHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AddToLetterListPlugIn_Description</c>.</summary>
    public static string AddToLetterListPlugIn_Description => GetText(nameof(AddToLetterListPlugIn_Description));

    /// <summary>Gets the text <c>AddToLetterListPlugIn_Name</c>.</summary>
    public static string AddToLetterListPlugIn_Name => GetText(nameof(AddToLetterListPlugIn_Name));

    /// <summary>Gets the text <c>AllianceGroupHandlerPlugIn_Description</c>.</summary>
    public static string AllianceGroupHandlerPlugIn_Description => GetText(nameof(AllianceGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AllianceGroupHandlerPlugIn_Name</c>.</summary>
    public static string AllianceGroupHandlerPlugIn_Name => GetText(nameof(AllianceGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AllianceListRequestHandlerPlugIn_Description</c>.</summary>
    public static string AllianceListRequestHandlerPlugIn_Description => GetText(nameof(AllianceListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AllianceListRequestHandlerPlugIn_Name</c>.</summary>
    public static string AllianceListRequestHandlerPlugIn_Name => GetText(nameof(AllianceListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AnimationHandlerPlugIn_Description</c>.</summary>
    public static string AnimationHandlerPlugIn_Description => GetText(nameof(AnimationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AnimationHandlerPlugIn_Name</c>.</summary>
    public static string AnimationHandlerPlugIn_Name => GetText(nameof(AnimationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AppearanceChangedExtendedPlugIn_Description</c>.</summary>
    public static string AppearanceChangedExtendedPlugIn_Description => GetText(nameof(AppearanceChangedExtendedPlugIn_Description));

    /// <summary>Gets the text <c>AppearanceChangedExtendedPlugIn_Name</c>.</summary>
    public static string AppearanceChangedExtendedPlugIn_Name => GetText(nameof(AppearanceChangedExtendedPlugIn_Name));

    /// <summary>Gets the text <c>AppearanceChangedPlugIn_Description</c>.</summary>
    public static string AppearanceChangedPlugIn_Description => GetText(nameof(AppearanceChangedPlugIn_Description));

    /// <summary>Gets the text <c>AppearanceChangedPlugIn_Name</c>.</summary>
    public static string AppearanceChangedPlugIn_Name => GetText(nameof(AppearanceChangedPlugIn_Name));

    /// <summary>Gets the text <c>AppearanceSerializer075_Description</c>.</summary>
    public static string AppearanceSerializer075_Description => GetText(nameof(AppearanceSerializer075_Description));

    /// <summary>Gets the text <c>AppearanceSerializer075_Name</c>.</summary>
    public static string AppearanceSerializer075_Name => GetText(nameof(AppearanceSerializer075_Name));

    /// <summary>Gets the text <c>AppearanceSerializer095_Description</c>.</summary>
    public static string AppearanceSerializer095_Description => GetText(nameof(AppearanceSerializer095_Description));

    /// <summary>Gets the text <c>AppearanceSerializer095_Name</c>.</summary>
    public static string AppearanceSerializer095_Name => GetText(nameof(AppearanceSerializer095_Name));

    /// <summary>Gets the text <c>AppearanceSerializerExtended_Description</c>.</summary>
    public static string AppearanceSerializerExtended_Description => GetText(nameof(AppearanceSerializerExtended_Description));

    /// <summary>Gets the text <c>AppearanceSerializerExtended_Name</c>.</summary>
    public static string AppearanceSerializerExtended_Name => GetText(nameof(AppearanceSerializerExtended_Name));

    /// <summary>Gets the text <c>AppearanceSerializer_Description</c>.</summary>
    public static string AppearanceSerializer_Description => GetText(nameof(AppearanceSerializer_Description));

    /// <summary>Gets the text <c>AppearanceSerializer_Name</c>.</summary>
    public static string AppearanceSerializer_Name => GetText(nameof(AppearanceSerializer_Name));

    /// <summary>Gets the text <c>ApplyKeyConfigurationPlugIn_Description</c>.</summary>
    public static string ApplyKeyConfigurationPlugIn_Description => GetText(nameof(ApplyKeyConfigurationPlugIn_Description));

    /// <summary>Gets the text <c>ApplyKeyConfigurationPlugIn_Name</c>.</summary>
    public static string ApplyKeyConfigurationPlugIn_Name => GetText(nameof(ApplyKeyConfigurationPlugIn_Name));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn075_Description</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn075_Description => GetText(nameof(AreaSkillAttackHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn075_Name</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn075_Name => GetText(nameof(AreaSkillAttackHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn095_Description</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn095_Description => GetText(nameof(AreaSkillAttackHandlerPlugIn095_Description));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn095_Name</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn095_Name => GetText(nameof(AreaSkillAttackHandlerPlugIn095_Name));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn_Description</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn_Description => GetText(nameof(AreaSkillAttackHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AreaSkillAttackHandlerPlugIn_Name</c>.</summary>
    public static string AreaSkillAttackHandlerPlugIn_Name => GetText(nameof(AreaSkillAttackHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn075_Description</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn075_Description => GetText(nameof(AreaSkillHitHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn075_Name</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn075_Name => GetText(nameof(AreaSkillHitHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn095_Description</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn095_Description => GetText(nameof(AreaSkillHitHandlerPlugIn095_Description));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn095_Name</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn095_Name => GetText(nameof(AreaSkillHitHandlerPlugIn095_Name));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn_Description</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn_Description => GetText(nameof(AreaSkillHitHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AreaSkillHitHandlerPlugIn_Name</c>.</summary>
    public static string AreaSkillHitHandlerPlugIn_Name => GetText(nameof(AreaSkillHitHandlerPlugIn_Name));

    /// <summary>Gets the text <c>AssignPlayersToGensPlugIn_Description</c>.</summary>
    public static string AssignPlayersToGensPlugIn_Description => GetText(nameof(AssignPlayersToGensPlugIn_Description));

    /// <summary>Gets the text <c>AssignPlayersToGensPlugIn_Name</c>.</summary>
    public static string AssignPlayersToGensPlugIn_Name => GetText(nameof(AssignPlayersToGensPlugIn_Name));

    /// <summary>Gets the text <c>AssignPlayersToGuildPlugIn075_Description</c>.</summary>
    public static string AssignPlayersToGuildPlugIn075_Description => GetText(nameof(AssignPlayersToGuildPlugIn075_Description));

    /// <summary>Gets the text <c>AssignPlayersToGuildPlugIn075_Name</c>.</summary>
    public static string AssignPlayersToGuildPlugIn075_Name => GetText(nameof(AssignPlayersToGuildPlugIn075_Name));

    /// <summary>Gets the text <c>AssignPlayersToGuildPlugIn_Description</c>.</summary>
    public static string AssignPlayersToGuildPlugIn_Description => GetText(nameof(AssignPlayersToGuildPlugIn_Description));

    /// <summary>Gets the text <c>AssignPlayersToGuildPlugIn_Name</c>.</summary>
    public static string AssignPlayersToGuildPlugIn_Name => GetText(nameof(AssignPlayersToGuildPlugIn_Name));

    /// <summary>Gets the text <c>AvailableQuestsRequestHandlerPlugIn_Description</c>.</summary>
    public static string AvailableQuestsRequestHandlerPlugIn_Description => GetText(nameof(AvailableQuestsRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AvailableQuestsRequestHandlerPlugIn_Name</c>.</summary>
    public static string AvailableQuestsRequestHandlerPlugIn_Name => GetText(nameof(AvailableQuestsRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BloodCastleEnterHandlerPlugIn_Description</c>.</summary>
    public static string BloodCastleEnterHandlerPlugIn_Description => GetText(nameof(BloodCastleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BloodCastleEnterHandlerPlugIn_Name</c>.</summary>
    public static string BloodCastleEnterHandlerPlugIn_Name => GetText(nameof(BloodCastleEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BloodCastleScoreTableViewPlugin_Description</c>.</summary>
    public static string BloodCastleScoreTableViewPlugin_Description => GetText(nameof(BloodCastleScoreTableViewPlugin_Description));

    /// <summary>Gets the text <c>BloodCastleScoreTableViewPlugin_Name</c>.</summary>
    public static string BloodCastleScoreTableViewPlugin_Name => GetText(nameof(BloodCastleScoreTableViewPlugin_Name));

    /// <summary>Gets the text <c>BloodCastleStateViewPlugIn_Description</c>.</summary>
    public static string BloodCastleStateViewPlugIn_Description => GetText(nameof(BloodCastleStateViewPlugIn_Description));

    /// <summary>Gets the text <c>BloodCastleStateViewPlugIn_Name</c>.</summary>
    public static string BloodCastleStateViewPlugIn_Name => GetText(nameof(BloodCastleStateViewPlugIn_Name));

    /// <summary>Gets the text <c>BuffRequestHandlerPlugIn_Description</c>.</summary>
    public static string BuffRequestHandlerPlugIn_Description => GetText(nameof(BuffRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BuffRequestHandlerPlugIn_Name</c>.</summary>
    public static string BuffRequestHandlerPlugIn_Name => GetText(nameof(BuffRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BuyNpcItemFailedPlugIn_Description</c>.</summary>
    public static string BuyNpcItemFailedPlugIn_Description => GetText(nameof(BuyNpcItemFailedPlugIn_Description));

    /// <summary>Gets the text <c>BuyNpcItemFailedPlugIn_Name</c>.</summary>
    public static string BuyNpcItemFailedPlugIn_Name => GetText(nameof(BuyNpcItemFailedPlugIn_Name));

    /// <summary>Gets the text <c>BuyNpcItemHandlerPlugIn_Description</c>.</summary>
    public static string BuyNpcItemHandlerPlugIn_Description => GetText(nameof(BuyNpcItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BuyNpcItemHandlerPlugIn_Name</c>.</summary>
    public static string BuyNpcItemHandlerPlugIn_Name => GetText(nameof(BuyNpcItemHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CancelGuildCreationHandlerPlugIn_Description</c>.</summary>
    public static string CancelGuildCreationHandlerPlugIn_Description => GetText(nameof(CancelGuildCreationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CancelGuildCreationHandlerPlugIn_Name</c>.</summary>
    public static string CancelGuildCreationHandlerPlugIn_Name => GetText(nameof(CancelGuildCreationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopGroupHandlerPlugIn_Description</c>.</summary>
    public static string CashShopGroupHandlerPlugIn_Description => GetText(nameof(CashShopGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopGroupHandlerPlugIn_Name</c>.</summary>
    public static string CashShopGroupHandlerPlugIn_Name => GetText(nameof(CashShopGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopItemBuyRequestHandlerPlugIn_Description</c>.</summary>
    public static string CashShopItemBuyRequestHandlerPlugIn_Description => GetText(nameof(CashShopItemBuyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopItemBuyRequestHandlerPlugIn_Name</c>.</summary>
    public static string CashShopItemBuyRequestHandlerPlugIn_Name => GetText(nameof(CashShopItemBuyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopItemGiftRequestHandlerPlugIn_Description</c>.</summary>
    public static string CashShopItemGiftRequestHandlerPlugIn_Description => GetText(nameof(CashShopItemGiftRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopItemGiftRequestHandlerPlugIn_Name</c>.</summary>
    public static string CashShopItemGiftRequestHandlerPlugIn_Name => GetText(nameof(CashShopItemGiftRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopOpenStateHandlerPlugIn_Description</c>.</summary>
    public static string CashShopOpenStateHandlerPlugIn_Description => GetText(nameof(CashShopOpenStateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopOpenStateHandlerPlugIn_Name</c>.</summary>
    public static string CashShopOpenStateHandlerPlugIn_Name => GetText(nameof(CashShopOpenStateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopPointInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string CashShopPointInfoRequestHandlerPlugIn_Description => GetText(nameof(CashShopPointInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopPointInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string CashShopPointInfoRequestHandlerPlugIn_Name => GetText(nameof(CashShopPointInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopStorageItemConsumeRequestHandlerPlugIn_Description</c>.</summary>
    public static string CashShopStorageItemConsumeRequestHandlerPlugIn_Description => GetText(nameof(CashShopStorageItemConsumeRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopStorageItemConsumeRequestHandlerPlugIn_Name</c>.</summary>
    public static string CashShopStorageItemConsumeRequestHandlerPlugIn_Name => GetText(nameof(CashShopStorageItemConsumeRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopStorageListRequestHandlerPlugIn_Description</c>.</summary>
    public static string CashShopStorageListRequestHandlerPlugIn_Description => GetText(nameof(CashShopStorageListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopStorageListRequestHandlerPlugIn_Name</c>.</summary>
    public static string CashShopStorageListRequestHandlerPlugIn_Name => GetText(nameof(CashShopStorageListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CashShopViewPlugIn_Description</c>.</summary>
    public static string CashShopViewPlugIn_Description => GetText(nameof(CashShopViewPlugIn_Description));

    /// <summary>Gets the text <c>CashShopViewPlugIn_Name</c>.</summary>
    public static string CashShopViewPlugIn_Name => GetText(nameof(CashShopViewPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeCommandHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeCommandHandlerPlugIn_Description => GetText(nameof(CastleSiegeCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeCommandHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeCommandHandlerPlugIn_Name => GetText(nameof(CastleSiegeCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeCommandPlugIn_Description</c>.</summary>
    public static string CastleSiegeCommandPlugIn_Description => GetText(nameof(CastleSiegeCommandPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeCommandPlugIn_Name</c>.</summary>
    public static string CastleSiegeCommandPlugIn_Name => GetText(nameof(CastleSiegeCommandPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeCrownAccessStatePlugIn_Description</c>.</summary>
    public static string CastleSiegeCrownAccessStatePlugIn_Description => GetText(nameof(CastleSiegeCrownAccessStatePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeCrownAccessStatePlugIn_Name</c>.</summary>
    public static string CastleSiegeCrownAccessStatePlugIn_Name => GetText(nameof(CastleSiegeCrownAccessStatePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeCrownStatePlugIn_Description</c>.</summary>
    public static string CastleSiegeCrownStatePlugIn_Description => GetText(nameof(CastleSiegeCrownStatePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeCrownStatePlugIn_Name</c>.</summary>
    public static string CastleSiegeCrownStatePlugIn_Name => GetText(nameof(CastleSiegeCrownStatePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeDefenseBuyHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeDefenseBuyHandlerPlugIn_Description => GetText(nameof(CastleSiegeDefenseBuyHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeDefenseBuyHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeDefenseBuyHandlerPlugIn_Name => GetText(nameof(CastleSiegeDefenseBuyHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeDefenseRepairHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeDefenseRepairHandlerPlugIn_Description => GetText(nameof(CastleSiegeDefenseRepairHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeDefenseRepairHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeDefenseRepairHandlerPlugIn_Name => GetText(nameof(CastleSiegeDefenseRepairHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeDefenseUpgradeHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeDefenseUpgradeHandlerPlugIn_Description => GetText(nameof(CastleSiegeDefenseUpgradeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeDefenseUpgradeHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeDefenseUpgradeHandlerPlugIn_Name => GetText(nameof(CastleSiegeDefenseUpgradeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeGateListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeGateListHandlerPlugIn_Description => GetText(nameof(CastleSiegeGateListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeGateListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeGateListHandlerPlugIn_Name => GetText(nameof(CastleSiegeGateListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeGateOperateHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeGateOperateHandlerPlugIn_Description => GetText(nameof(CastleSiegeGateOperateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeGateOperateHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeGateOperateHandlerPlugIn_Name => GetText(nameof(CastleSiegeGateOperateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeGuildListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeGuildListHandlerPlugIn_Description => GetText(nameof(CastleSiegeGuildListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeGuildListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeGuildListHandlerPlugIn_Name => GetText(nameof(CastleSiegeGuildListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeGuildListPlugIn_Description</c>.</summary>
    public static string CastleSiegeGuildListPlugIn_Description => GetText(nameof(CastleSiegeGuildListPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeGuildListPlugIn_Name</c>.</summary>
    public static string CastleSiegeGuildListPlugIn_Name => GetText(nameof(CastleSiegeGuildListPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneEnterHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneEnterHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneEnterHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneEnterHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGuardInfoPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneGuardInfoPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneGuardInfoPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGuardInfoPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneGuardInfoPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneGuardInfoPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneResultPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneResultPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneToggleHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneToggleHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneToggleHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneToggleHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneToggleHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneToggleHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeJoinSidePlugIn_Description</c>.</summary>
    public static string CastleSiegeJoinSidePlugIn_Description => GetText(nameof(CastleSiegeJoinSidePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeJoinSidePlugIn_Name</c>.</summary>
    public static string CastleSiegeJoinSidePlugIn_Name => GetText(nameof(CastleSiegeJoinSidePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeLifeStoneStatePlugIn_Description</c>.</summary>
    public static string CastleSiegeLifeStoneStatePlugIn_Description => GetText(nameof(CastleSiegeLifeStoneStatePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeLifeStoneStatePlugIn_Name</c>.</summary>
    public static string CastleSiegeLifeStoneStatePlugIn_Name => GetText(nameof(CastleSiegeLifeStoneStatePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeMachineGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeMachineGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineInterfacePlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineInterfacePlugIn_Description => GetText(nameof(CastleSiegeMachineInterfacePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineInterfacePlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineInterfacePlugIn_Name => GetText(nameof(CastleSiegeMachineInterfacePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineRegionNotifyPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineRegionNotifyPlugIn_Description => GetText(nameof(CastleSiegeMachineRegionNotifyPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineRegionNotifyPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineRegionNotifyPlugIn_Name => GetText(nameof(CastleSiegeMachineRegionNotifyPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineUseHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineUseHandlerPlugIn_Description => GetText(nameof(CastleSiegeMachineUseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineUseHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineUseHandlerPlugIn_Name => GetText(nameof(CastleSiegeMachineUseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineUseResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineUseResultPlugIn_Description => GetText(nameof(CastleSiegeMachineUseResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineUseResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineUseResultPlugIn_Name => GetText(nameof(CastleSiegeMachineUseResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMarkRegistrationHandlerPlugIn_Description => GetText(nameof(CastleSiegeMarkRegistrationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMarkRegistrationHandlerPlugIn_Name => GetText(nameof(CastleSiegeMarkRegistrationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeMarkRegistrationResultPlugIn_Description => GetText(nameof(CastleSiegeMarkRegistrationResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeMarkRegistrationResultPlugIn_Name => GetText(nameof(CastleSiegeMarkRegistrationResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMiniMapPlugIn_Description</c>.</summary>
    public static string CastleSiegeMiniMapPlugIn_Description => GetText(nameof(CastleSiegeMiniMapPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMiniMapPlugIn_Name</c>.</summary>
    public static string CastleSiegeMiniMapPlugIn_Name => GetText(nameof(CastleSiegeMiniMapPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeNpcGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeNpcGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeNpcGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeNpcGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeNpcGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeNpcGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeNpcListPlugIn_Description</c>.</summary>
    public static string CastleSiegeNpcListPlugIn_Description => GetText(nameof(CastleSiegeNpcListPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeNpcListPlugIn_Name</c>.</summary>
    public static string CastleSiegeNpcListPlugIn_Name => GetText(nameof(CastleSiegeNpcListPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeNpcOperationResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeNpcOperationResultPlugIn_Description => GetText(nameof(CastleSiegeNpcOperationResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeNpcOperationResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeNpcOperationResultPlugIn_Name => GetText(nameof(CastleSiegeNpcOperationResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeOwnerLogoHandlerPlugIn_Description => GetText(nameof(CastleSiegeOwnerLogoHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeOwnerLogoHandlerPlugIn_Name => GetText(nameof(CastleSiegeOwnerLogoHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoPlugIn_Description</c>.</summary>
    public static string CastleSiegeOwnerLogoPlugIn_Description => GetText(nameof(CastleSiegeOwnerLogoPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoPlugIn_Name</c>.</summary>
    public static string CastleSiegeOwnerLogoPlugIn_Name => GetText(nameof(CastleSiegeOwnerLogoPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeOwnershipChangePlugIn_Description</c>.</summary>
    public static string CastleSiegeOwnershipChangePlugIn_Description => GetText(nameof(CastleSiegeOwnershipChangePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeOwnershipChangePlugIn_Name</c>.</summary>
    public static string CastleSiegeOwnershipChangePlugIn_Name => GetText(nameof(CastleSiegeOwnershipChangePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegisteredGuildListHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegisteredGuildListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegisteredGuildListHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegisteredGuildListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegisteredGuildListPlugIn_Description => GetText(nameof(CastleSiegeRegisteredGuildListPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegisteredGuildListPlugIn_Name => GetText(nameof(CastleSiegeRegisteredGuildListPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegistrationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegistrationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationResultPlugIn_Description => GetText(nameof(CastleSiegeRegistrationResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationResultPlugIn_Name => GetText(nameof(CastleSiegeRegistrationResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStateHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationStateHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegistrationStateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStateHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationStateHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegistrationStateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStatePlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationStatePlugIn_Description => GetText(nameof(CastleSiegeRegistrationStatePlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStatePlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationStatePlugIn_Name => GetText(nameof(CastleSiegeRegistrationStatePlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeStatueListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeStatueListHandlerPlugIn_Description => GetText(nameof(CastleSiegeStatueListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeStatueListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeStatueListHandlerPlugIn_Name => GetText(nameof(CastleSiegeStatueListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeStatusHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeStatusHandlerPlugIn_Description => GetText(nameof(CastleSiegeStatusHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeStatusHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeStatusHandlerPlugIn_Name => GetText(nameof(CastleSiegeStatusHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeStatusPlugIn_Description</c>.</summary>
    public static string CastleSiegeStatusPlugIn_Description => GetText(nameof(CastleSiegeStatusPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeStatusPlugIn_Name</c>.</summary>
    public static string CastleSiegeStatusPlugIn_Name => GetText(nameof(CastleSiegeStatusPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeSwitchInfoPlugIn_Description</c>.</summary>
    public static string CastleSiegeSwitchInfoPlugIn_Description => GetText(nameof(CastleSiegeSwitchInfoPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeSwitchInfoPlugIn_Name</c>.</summary>
    public static string CastleSiegeSwitchInfoPlugIn_Name => GetText(nameof(CastleSiegeSwitchInfoPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxChangeHandlerPlugIn_Description => GetText(nameof(CastleSiegeTaxChangeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxChangeHandlerPlugIn_Name => GetText(nameof(CastleSiegeTaxChangeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxChangeResultPlugIn_Description => GetText(nameof(CastleSiegeTaxChangeResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxChangeResultPlugIn_Name => GetText(nameof(CastleSiegeTaxChangeResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxInfoHandlerPlugIn_Description => GetText(nameof(CastleSiegeTaxInfoHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxInfoHandlerPlugIn_Name => GetText(nameof(CastleSiegeTaxInfoHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxInfoPlugIn_Description => GetText(nameof(CastleSiegeTaxInfoPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxInfoPlugIn_Name => GetText(nameof(CastleSiegeTaxInfoPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTributeWithdrawHandlerPlugIn_Description => GetText(nameof(CastleSiegeTributeWithdrawHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTributeWithdrawHandlerPlugIn_Name => GetText(nameof(CastleSiegeTributeWithdrawHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawResultPlugIn_Description</c>.</summary>
    public static string CastleSiegeTributeWithdrawResultPlugIn_Description => GetText(nameof(CastleSiegeTributeWithdrawResultPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawResultPlugIn_Name</c>.</summary>
    public static string CastleSiegeTributeWithdrawResultPlugIn_Name => GetText(nameof(CastleSiegeTributeWithdrawResultPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeUnregisterHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeUnregisterHandlerPlugIn_Description => GetText(nameof(CastleSiegeUnregisterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeUnregisterHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeUnregisterHandlerPlugIn_Name => GetText(nameof(CastleSiegeUnregisterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeWeaponExplosionHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeWeaponExplosionHandlerPlugIn_Description => GetText(nameof(CastleSiegeWeaponExplosionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeWeaponExplosionHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeWeaponExplosionHandlerPlugIn_Name => GetText(nameof(CastleSiegeWeaponExplosionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChangeOnlineStateHandlerPlugIn_Description</c>.</summary>
    public static string ChangeOnlineStateHandlerPlugIn_Description => GetText(nameof(ChangeOnlineStateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChangeOnlineStateHandlerPlugIn_Name</c>.</summary>
    public static string ChangeOnlineStateHandlerPlugIn_Name => GetText(nameof(ChangeOnlineStateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChangeTerrainAttributesViewPlugIn_Description</c>.</summary>
    public static string ChangeTerrainAttributesViewPlugIn_Description => GetText(nameof(ChangeTerrainAttributesViewPlugIn_Description));

    /// <summary>Gets the text <c>ChangeTerrainAttributesViewPlugIn_Name</c>.</summary>
    public static string ChangeTerrainAttributesViewPlugIn_Name => GetText(nameof(ChangeTerrainAttributesViewPlugIn_Name));

    /// <summary>Gets the text <c>ChangeTradeButtonStatePlugIn_Description</c>.</summary>
    public static string ChangeTradeButtonStatePlugIn_Description => GetText(nameof(ChangeTradeButtonStatePlugIn_Description));

    /// <summary>Gets the text <c>ChangeTradeButtonStatePlugIn_Name</c>.</summary>
    public static string ChangeTradeButtonStatePlugIn_Name => GetText(nameof(ChangeTradeButtonStatePlugIn_Name));

    /// <summary>Gets the text <c>ChaosCastleEnterHandlerPlugIn_Description</c>.</summary>
    public static string ChaosCastleEnterHandlerPlugIn_Description => GetText(nameof(ChaosCastleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChaosCastleEnterHandlerPlugIn_Name</c>.</summary>
    public static string ChaosCastleEnterHandlerPlugIn_Name => GetText(nameof(ChaosCastleEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChaosCastleScoreTableViewPlugin_Description</c>.</summary>
    public static string ChaosCastleScoreTableViewPlugin_Description => GetText(nameof(ChaosCastleScoreTableViewPlugin_Description));

    /// <summary>Gets the text <c>ChaosCastleScoreTableViewPlugin_Name</c>.</summary>
    public static string ChaosCastleScoreTableViewPlugin_Name => GetText(nameof(ChaosCastleScoreTableViewPlugin_Name));

    /// <summary>Gets the text <c>ChaosCastleStateViewPlugIn_Description</c>.</summary>
    public static string ChaosCastleStateViewPlugIn_Description => GetText(nameof(ChaosCastleStateViewPlugIn_Description));

    /// <summary>Gets the text <c>ChaosCastleStateViewPlugIn_Name</c>.</summary>
    public static string ChaosCastleStateViewPlugIn_Name => GetText(nameof(ChaosCastleStateViewPlugIn_Name));

    /// <summary>Gets the text <c>ChaosMixHandlerPlugIn_Description</c>.</summary>
    public static string ChaosMixHandlerPlugIn_Description => GetText(nameof(ChaosMixHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChaosMixHandlerPlugIn_Name</c>.</summary>
    public static string ChaosMixHandlerPlugIn_Name => GetText(nameof(ChaosMixHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterAddMasterPointPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterAddMasterPointPacketHandlerPlugIn_Description => GetText(nameof(CharacterAddMasterPointPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterAddMasterPointPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterAddMasterPointPacketHandlerPlugIn_Name => GetText(nameof(CharacterAddMasterPointPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterClientReadyPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterClientReadyPacketHandlerPlugIn_Description => GetText(nameof(CharacterClientReadyPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterClientReadyPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterClientReadyPacketHandlerPlugIn_Name => GetText(nameof(CharacterClientReadyPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterCreatePacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterCreatePacketHandlerPlugIn_Description => GetText(nameof(CharacterCreatePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterCreatePacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterCreatePacketHandlerPlugIn_Name => GetText(nameof(CharacterCreatePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterDeletePacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterDeletePacketHandlerPlugIn_Description => GetText(nameof(CharacterDeletePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterDeletePacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterDeletePacketHandlerPlugIn_Name => GetText(nameof(CharacterDeletePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterFocusPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterFocusPacketHandlerPlugIn_Description => GetText(nameof(CharacterFocusPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterFocusPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterFocusPacketHandlerPlugIn_Name => GetText(nameof(CharacterFocusPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterFocusedPlugIn_Description</c>.</summary>
    public static string CharacterFocusedPlugIn_Description => GetText(nameof(CharacterFocusedPlugIn_Description));

    /// <summary>Gets the text <c>CharacterFocusedPlugIn_Name</c>.</summary>
    public static string CharacterFocusedPlugIn_Name => GetText(nameof(CharacterFocusedPlugIn_Name));

    /// <summary>Gets the text <c>CharacterGroupHandlerPlugIn_Description</c>.</summary>
    public static string CharacterGroupHandlerPlugIn_Description => GetText(nameof(CharacterGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterGroupHandlerPlugIn_Name</c>.</summary>
    public static string CharacterGroupHandlerPlugIn_Name => GetText(nameof(CharacterGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterKeyConfigurationPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterKeyConfigurationPacketHandlerPlugIn_Description => GetText(nameof(CharacterKeyConfigurationPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterKeyConfigurationPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterKeyConfigurationPacketHandlerPlugIn_Name => GetText(nameof(CharacterKeyConfigurationPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterListRequestPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterListRequestPacketHandlerPlugIn_Description => GetText(nameof(CharacterListRequestPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterListRequestPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterListRequestPacketHandlerPlugIn_Name => GetText(nameof(CharacterListRequestPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterMoveHandlerPlugIn075_Description</c>.</summary>
    public static string CharacterMoveHandlerPlugIn075_Description => GetText(nameof(CharacterMoveHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>CharacterMoveHandlerPlugIn075_Name</c>.</summary>
    public static string CharacterMoveHandlerPlugIn075_Name => GetText(nameof(CharacterMoveHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>CharacterMoveHandlerPlugIn_Description</c>.</summary>
    public static string CharacterMoveHandlerPlugIn_Description => GetText(nameof(CharacterMoveHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterMoveHandlerPlugIn_Name</c>.</summary>
    public static string CharacterMoveHandlerPlugIn_Name => GetText(nameof(CharacterMoveHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterSelectPacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterSelectPacketHandlerPlugIn_Description => GetText(nameof(CharacterSelectPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterSelectPacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterSelectPacketHandlerPlugIn_Name => GetText(nameof(CharacterSelectPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterStatIncreasePacketHandlerPlugIn_Description</c>.</summary>
    public static string CharacterStatIncreasePacketHandlerPlugIn_Description => GetText(nameof(CharacterStatIncreasePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterStatIncreasePacketHandlerPlugIn_Name</c>.</summary>
    public static string CharacterStatIncreasePacketHandlerPlugIn_Name => GetText(nameof(CharacterStatIncreasePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CharacterWalkHandlerPlugIn075_Description</c>.</summary>
    public static string CharacterWalkHandlerPlugIn075_Description => GetText(nameof(CharacterWalkHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>CharacterWalkHandlerPlugIn075_Name</c>.</summary>
    public static string CharacterWalkHandlerPlugIn075_Name => GetText(nameof(CharacterWalkHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>CharacterWalkHandlerPlugIn_Description</c>.</summary>
    public static string CharacterWalkHandlerPlugIn_Description => GetText(nameof(CharacterWalkHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CharacterWalkHandlerPlugIn_Name</c>.</summary>
    public static string CharacterWalkHandlerPlugIn_Name => GetText(nameof(CharacterWalkHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatCommandGroupHandlerPlugIn_Description</c>.</summary>
    public static string ChatCommandGroupHandlerPlugIn_Description => GetText(nameof(ChatCommandGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatCommandGroupHandlerPlugIn_Name</c>.</summary>
    public static string ChatCommandGroupHandlerPlugIn_Name => GetText(nameof(ChatCommandGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatCommandListRequestHandlerPlugIn_Description</c>.</summary>
    public static string ChatCommandListRequestHandlerPlugIn_Description => GetText(nameof(ChatCommandListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatCommandListRequestHandlerPlugIn_Name</c>.</summary>
    public static string ChatCommandListRequestHandlerPlugIn_Name => GetText(nameof(ChatCommandListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatCommandListViewPlugIn_Description</c>.</summary>
    public static string ChatCommandListViewPlugIn_Description => GetText(nameof(ChatCommandListViewPlugIn_Description));

    /// <summary>Gets the text <c>ChatCommandListViewPlugIn_Name</c>.</summary>
    public static string ChatCommandListViewPlugIn_Name => GetText(nameof(ChatCommandListViewPlugIn_Name));

    /// <summary>Gets the text <c>ChatMessageHandlerPlugIn_Description</c>.</summary>
    public static string ChatMessageHandlerPlugIn_Description => GetText(nameof(ChatMessageHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatMessageHandlerPlugIn_Name</c>.</summary>
    public static string ChatMessageHandlerPlugIn_Name => GetText(nameof(ChatMessageHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatRequestHandlerPlugIn_Description</c>.</summary>
    public static string ChatRequestHandlerPlugIn_Description => GetText(nameof(ChatRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatRequestHandlerPlugIn_Name</c>.</summary>
    public static string ChatRequestHandlerPlugIn_Name => GetText(nameof(ChatRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatRoomCreatedPlugIn_Description</c>.</summary>
    public static string ChatRoomCreatedPlugIn_Description => GetText(nameof(ChatRoomCreatedPlugIn_Description));

    /// <summary>Gets the text <c>ChatRoomCreatedPlugIn_Name</c>.</summary>
    public static string ChatRoomCreatedPlugIn_Name => GetText(nameof(ChatRoomCreatedPlugIn_Name));

    /// <summary>Gets the text <c>ChatRoomInvitationRequestPlugIn_Description</c>.</summary>
    public static string ChatRoomInvitationRequestPlugIn_Description => GetText(nameof(ChatRoomInvitationRequestPlugIn_Description));

    /// <summary>Gets the text <c>ChatRoomInvitationRequestPlugIn_Name</c>.</summary>
    public static string ChatRoomInvitationRequestPlugIn_Name => GetText(nameof(ChatRoomInvitationRequestPlugIn_Name));

    /// <summary>Gets the text <c>ChatViewPlugIn_Description</c>.</summary>
    public static string ChatViewPlugIn_Description => GetText(nameof(ChatViewPlugIn_Description));

    /// <summary>Gets the text <c>ChatViewPlugIn_Name</c>.</summary>
    public static string ChatViewPlugIn_Name => GetText(nameof(ChatViewPlugIn_Name));

    /// <summary>Gets the text <c>CloseNpcDialogHandlerPlugIn_Description</c>.</summary>
    public static string CloseNpcDialogHandlerPlugIn_Description => GetText(nameof(CloseNpcDialogHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CloseNpcDialogHandlerPlugIn_Name</c>.</summary>
    public static string CloseNpcDialogHandlerPlugIn_Name => GetText(nameof(CloseNpcDialogHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CloseVaultPlugIn_Description</c>.</summary>
    public static string CloseVaultPlugIn_Description => GetText(nameof(CloseVaultPlugIn_Description));

    /// <summary>Gets the text <c>CloseVaultPlugIn_Name</c>.</summary>
    public static string CloseVaultPlugIn_Name => GetText(nameof(CloseVaultPlugIn_Name));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn075_Description</c>.</summary>
    public static string ConsumeItemHandlerPlugIn075_Description => GetText(nameof(ConsumeItemHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn075_Name</c>.</summary>
    public static string ConsumeItemHandlerPlugIn075_Name => GetText(nameof(ConsumeItemHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn_Description</c>.</summary>
    public static string ConsumeItemHandlerPlugIn_Description => GetText(nameof(ConsumeItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn_Name</c>.</summary>
    public static string ConsumeItemHandlerPlugIn_Name => GetText(nameof(ConsumeItemHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ConsumeSpecialItemPlugIn_Description</c>.</summary>
    public static string ConsumeSpecialItemPlugIn_Description => GetText(nameof(ConsumeSpecialItemPlugIn_Description));

    /// <summary>Gets the text <c>ConsumeSpecialItemPlugIn_Name</c>.</summary>
    public static string ConsumeSpecialItemPlugIn_Name => GetText(nameof(ConsumeSpecialItemPlugIn_Name));

    /// <summary>Gets the text <c>CraftingDialogCloseRequestHandlerPlugIn_Description</c>.</summary>
    public static string CraftingDialogCloseRequestHandlerPlugIn_Description => GetText(nameof(CraftingDialogCloseRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CraftingDialogCloseRequestHandlerPlugIn_Name</c>.</summary>
    public static string CraftingDialogCloseRequestHandlerPlugIn_Name => GetText(nameof(CraftingDialogCloseRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfChaosRateBenefitRequestHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfChaosRateBenefitRequestHandlerPlugIn_Description => GetText(nameof(CrywolfChaosRateBenefitRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfChaosRateBenefitRequestHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfChaosRateBenefitRequestHandlerPlugIn_Name => GetText(nameof(CrywolfChaosRateBenefitRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfContractRequestHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfContractRequestHandlerPlugIn_Description => GetText(nameof(CrywolfContractRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfContractRequestHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfContractRequestHandlerPlugIn_Name => GetText(nameof(CrywolfContractRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfEventViewPlugIn_Description</c>.</summary>
    public static string CrywolfEventViewPlugIn_Description => GetText(nameof(CrywolfEventViewPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfEventViewPlugIn_Name</c>.</summary>
    public static string CrywolfEventViewPlugIn_Name => GetText(nameof(CrywolfEventViewPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfGroupHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfGroupHandlerPlugIn_Description => GetText(nameof(CrywolfGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfGroupHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfGroupHandlerPlugIn_Name => GetText(nameof(CrywolfGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfInfoRequestHandlerPlugIn_Description => GetText(nameof(CrywolfInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfInfoRequestHandlerPlugIn_Name => GetText(nameof(CrywolfInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CurrentlyActiveQuestsPlugIn_Description</c>.</summary>
    public static string CurrentlyActiveQuestsPlugIn_Description => GetText(nameof(CurrentlyActiveQuestsPlugIn_Description));

    /// <summary>Gets the text <c>CurrentlyActiveQuestsPlugIn_Name</c>.</summary>
    public static string CurrentlyActiveQuestsPlugIn_Name => GetText(nameof(CurrentlyActiveQuestsPlugIn_Name));

    /// <summary>Gets the text <c>DeActivateMagicEffectPlugIn075_Description</c>.</summary>
    public static string DeActivateMagicEffectPlugIn075_Description => GetText(nameof(DeActivateMagicEffectPlugIn075_Description));

    /// <summary>Gets the text <c>DeActivateMagicEffectPlugIn075_Name</c>.</summary>
    public static string DeActivateMagicEffectPlugIn075_Name => GetText(nameof(DeActivateMagicEffectPlugIn075_Name));

    /// <summary>Gets the text <c>DeActivateMagicEffectPlugIn_Description</c>.</summary>
    public static string DeActivateMagicEffectPlugIn_Description => GetText(nameof(DeActivateMagicEffectPlugIn_Description));

    /// <summary>Gets the text <c>DeActivateMagicEffectPlugIn_Name</c>.</summary>
    public static string DeActivateMagicEffectPlugIn_Name => GetText(nameof(DeActivateMagicEffectPlugIn_Name));

    /// <summary>Gets the text <c>DeleteFriendHandlerPlugIn_Description</c>.</summary>
    public static string DeleteFriendHandlerPlugIn_Description => GetText(nameof(DeleteFriendHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DeleteFriendHandlerPlugIn_Name</c>.</summary>
    public static string DeleteFriendHandlerPlugIn_Name => GetText(nameof(DeleteFriendHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DevilSquareEnterHandlerPlugIn_Description</c>.</summary>
    public static string DevilSquareEnterHandlerPlugIn_Description => GetText(nameof(DevilSquareEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DevilSquareEnterHandlerPlugIn_Name</c>.</summary>
    public static string DevilSquareEnterHandlerPlugIn_Name => GetText(nameof(DevilSquareEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DiscordIntegrationInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string DiscordIntegrationInfoRequestHandlerPlugIn_Description => GetText(nameof(DiscordIntegrationInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DiscordIntegrationInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string DiscordIntegrationInfoRequestHandlerPlugIn_Name => GetText(nameof(DiscordIntegrationInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DiscordIntegrationViewPlugIn_Description</c>.</summary>
    public static string DiscordIntegrationViewPlugIn_Description => GetText(nameof(DiscordIntegrationViewPlugIn_Description));

    /// <summary>Gets the text <c>DiscordIntegrationViewPlugIn_Name</c>.</summary>
    public static string DiscordIntegrationViewPlugIn_Name => GetText(nameof(DiscordIntegrationViewPlugIn_Name));

    /// <summary>Gets the text <c>DiscordLinkCodeRequestHandlerPlugIn_Description</c>.</summary>
    public static string DiscordLinkCodeRequestHandlerPlugIn_Description => GetText(nameof(DiscordLinkCodeRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DiscordLinkCodeRequestHandlerPlugIn_Name</c>.</summary>
    public static string DiscordLinkCodeRequestHandlerPlugIn_Name => GetText(nameof(DiscordLinkCodeRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DiscordUnlinkRequestHandlerPlugIn_Description</c>.</summary>
    public static string DiscordUnlinkRequestHandlerPlugIn_Description => GetText(nameof(DiscordUnlinkRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DiscordUnlinkRequestHandlerPlugIn_Name</c>.</summary>
    public static string DiscordUnlinkRequestHandlerPlugIn_Name => GetText(nameof(DiscordUnlinkRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DoppelgangerEnterRequestHandlerPlugIn_Description</c>.</summary>
    public static string DoppelgangerEnterRequestHandlerPlugIn_Description => GetText(nameof(DoppelgangerEnterRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DoppelgangerEnterRequestHandlerPlugIn_Name</c>.</summary>
    public static string DoppelgangerEnterRequestHandlerPlugIn_Name => GetText(nameof(DoppelgangerEnterRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DoppelgangerEventViewPlugIn_Description</c>.</summary>
    public static string DoppelgangerEventViewPlugIn_Description => GetText(nameof(DoppelgangerEventViewPlugIn_Description));

    /// <summary>Gets the text <c>DoppelgangerEventViewPlugIn_Name</c>.</summary>
    public static string DoppelgangerEventViewPlugIn_Name => GetText(nameof(DoppelgangerEventViewPlugIn_Name));

    /// <summary>Gets the text <c>DropItemHandlerPlugIn_Description</c>.</summary>
    public static string DropItemHandlerPlugIn_Description => GetText(nameof(DropItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DropItemHandlerPlugIn_Name</c>.</summary>
    public static string DropItemHandlerPlugIn_Name => GetText(nameof(DropItemHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DroppedItemsDisappearedPlugIn_Description</c>.</summary>
    public static string DroppedItemsDisappearedPlugIn_Description => GetText(nameof(DroppedItemsDisappearedPlugIn_Description));

    /// <summary>Gets the text <c>DroppedItemsDisappearedPlugIn_Name</c>.</summary>
    public static string DroppedItemsDisappearedPlugIn_Name => GetText(nameof(DroppedItemsDisappearedPlugIn_Name));

    /// <summary>Gets the text <c>DuelChannelJoinRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelChannelJoinRequestHandlerPlugIn_Description => GetText(nameof(DuelChannelJoinRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelChannelJoinRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelChannelJoinRequestHandlerPlugIn_Name => GetText(nameof(DuelChannelJoinRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelChannelQuitRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelChannelQuitRequestHandlerPlugIn_Description => GetText(nameof(DuelChannelQuitRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelChannelQuitRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelChannelQuitRequestHandlerPlugIn_Name => GetText(nameof(DuelChannelQuitRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelEndedPlugIn_Description</c>.</summary>
    public static string DuelEndedPlugIn_Description => GetText(nameof(DuelEndedPlugIn_Description));

    /// <summary>Gets the text <c>DuelEndedPlugIn_Name</c>.</summary>
    public static string DuelEndedPlugIn_Name => GetText(nameof(DuelEndedPlugIn_Name));

    /// <summary>Gets the text <c>DuelFinishedPlugIn_Description</c>.</summary>
    public static string DuelFinishedPlugIn_Description => GetText(nameof(DuelFinishedPlugIn_Description));

    /// <summary>Gets the text <c>DuelFinishedPlugIn_Name</c>.</summary>
    public static string DuelFinishedPlugIn_Name => GetText(nameof(DuelFinishedPlugIn_Name));

    /// <summary>Gets the text <c>DuelGroupHandlerPlugIn_Description</c>.</summary>
    public static string DuelGroupHandlerPlugIn_Description => GetText(nameof(DuelGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelGroupHandlerPlugIn_Name</c>.</summary>
    public static string DuelGroupHandlerPlugIn_Name => GetText(nameof(DuelGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelHealthUpdatePlugIn_Description</c>.</summary>
    public static string DuelHealthUpdatePlugIn_Description => GetText(nameof(DuelHealthUpdatePlugIn_Description));

    /// <summary>Gets the text <c>DuelHealthUpdatePlugIn_Name</c>.</summary>
    public static string DuelHealthUpdatePlugIn_Name => GetText(nameof(DuelHealthUpdatePlugIn_Name));

    /// <summary>Gets the text <c>DuelSpectatorAddedPlugIn_Description</c>.</summary>
    public static string DuelSpectatorAddedPlugIn_Description => GetText(nameof(DuelSpectatorAddedPlugIn_Description));

    /// <summary>Gets the text <c>DuelSpectatorAddedPlugIn_Name</c>.</summary>
    public static string DuelSpectatorAddedPlugIn_Name => GetText(nameof(DuelSpectatorAddedPlugIn_Name));

    /// <summary>Gets the text <c>DuelSpectatorListUpdatePlugIn_Description</c>.</summary>
    public static string DuelSpectatorListUpdatePlugIn_Description => GetText(nameof(DuelSpectatorListUpdatePlugIn_Description));

    /// <summary>Gets the text <c>DuelSpectatorListUpdatePlugIn_Name</c>.</summary>
    public static string DuelSpectatorListUpdatePlugIn_Name => GetText(nameof(DuelSpectatorListUpdatePlugIn_Name));

    /// <summary>Gets the text <c>DuelSpectatorRemovedPlugIn_Description</c>.</summary>
    public static string DuelSpectatorRemovedPlugIn_Description => GetText(nameof(DuelSpectatorRemovedPlugIn_Description));

    /// <summary>Gets the text <c>DuelSpectatorRemovedPlugIn_Name</c>.</summary>
    public static string DuelSpectatorRemovedPlugIn_Name => GetText(nameof(DuelSpectatorRemovedPlugIn_Name));

    /// <summary>Gets the text <c>DuelStartRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelStartRequestHandlerPlugIn_Description => GetText(nameof(DuelStartRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelStartRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelStartRequestHandlerPlugIn_Name => GetText(nameof(DuelStartRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelStartResponseHandlerPlugIn_Description</c>.</summary>
    public static string DuelStartResponseHandlerPlugIn_Description => GetText(nameof(DuelStartResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelStartResponseHandlerPlugIn_Name</c>.</summary>
    public static string DuelStartResponseHandlerPlugIn_Name => GetText(nameof(DuelStartResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelStatusUpdatePlugIn_Description</c>.</summary>
    public static string DuelStatusUpdatePlugIn_Description => GetText(nameof(DuelStatusUpdatePlugIn_Description));

    /// <summary>Gets the text <c>DuelStatusUpdatePlugIn_Name</c>.</summary>
    public static string DuelStatusUpdatePlugIn_Name => GetText(nameof(DuelStatusUpdatePlugIn_Name));

    /// <summary>Gets the text <c>DuelStopResponseHandlerPlugIn_Description</c>.</summary>
    public static string DuelStopResponseHandlerPlugIn_Description => GetText(nameof(DuelStopResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelStopResponseHandlerPlugIn_Name</c>.</summary>
    public static string DuelStopResponseHandlerPlugIn_Name => GetText(nameof(DuelStopResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>EnterMarketPlace_Description</c>.</summary>
    public static string EnterMarketPlace_Description => GetText(nameof(EnterMarketPlace_Description));

    /// <summary>Gets the text <c>EnterMarketPlace_Name</c>.</summary>
    public static string EnterMarketPlace_Name => GetText(nameof(EnterMarketPlace_Name));

    /// <summary>Gets the text <c>EnterOnGatekeeperHandlerPlugIn_Description</c>.</summary>
    public static string EnterOnGatekeeperHandlerPlugIn_Description => GetText(nameof(EnterOnGatekeeperHandlerPlugIn_Description));

    /// <summary>Gets the text <c>EnterOnGatekeeperHandlerPlugIn_Name</c>.</summary>
    public static string EnterOnGatekeeperHandlerPlugIn_Name => GetText(nameof(EnterOnGatekeeperHandlerPlugIn_Name));

    /// <summary>Gets the text <c>EnterOnWerewolfHandlerPlugIn_Description</c>.</summary>
    public static string EnterOnWerewolfHandlerPlugIn_Description => GetText(nameof(EnterOnWerewolfHandlerPlugIn_Description));

    /// <summary>Gets the text <c>EnterOnWerewolfHandlerPlugIn_Name</c>.</summary>
    public static string EnterOnWerewolfHandlerPlugIn_Name => GetText(nameof(EnterOnWerewolfHandlerPlugIn_Name));

    /// <summary>Gets the text <c>EventQuestStateRequestHandlerPlugIn_Description</c>.</summary>
    public static string EventQuestStateRequestHandlerPlugIn_Description => GetText(nameof(EventQuestStateRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>EventQuestStateRequestHandlerPlugIn_Name</c>.</summary>
    public static string EventQuestStateRequestHandlerPlugIn_Name => GetText(nameof(EventQuestStateRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>FriendAddResponseHandlerPlugIn_Description</c>.</summary>
    public static string FriendAddResponseHandlerPlugIn_Description => GetText(nameof(FriendAddResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>FriendAddResponseHandlerPlugIn_Name</c>.</summary>
    public static string FriendAddResponseHandlerPlugIn_Name => GetText(nameof(FriendAddResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>FriendAddedPlugIn_Description</c>.</summary>
    public static string FriendAddedPlugIn_Description => GetText(nameof(FriendAddedPlugIn_Description));

    /// <summary>Gets the text <c>FriendAddedPlugIn_Name</c>.</summary>
    public static string FriendAddedPlugIn_Name => GetText(nameof(FriendAddedPlugIn_Name));

    /// <summary>Gets the text <c>FriendDeletedPlugIn_Description</c>.</summary>
    public static string FriendDeletedPlugIn_Description => GetText(nameof(FriendDeletedPlugIn_Description));

    /// <summary>Gets the text <c>FriendDeletedPlugIn_Name</c>.</summary>
    public static string FriendDeletedPlugIn_Name => GetText(nameof(FriendDeletedPlugIn_Name));

    /// <summary>Gets the text <c>FriendStateUpdatePlugIn_Description</c>.</summary>
    public static string FriendStateUpdatePlugIn_Description => GetText(nameof(FriendStateUpdatePlugIn_Description));

    /// <summary>Gets the text <c>FriendStateUpdatePlugIn_Name</c>.</summary>
    public static string FriendStateUpdatePlugIn_Name => GetText(nameof(FriendStateUpdatePlugIn_Name));

    /// <summary>Gets the text <c>FruitConsumptionResultPlugIn_Description</c>.</summary>
    public static string FruitConsumptionResultPlugIn_Description => GetText(nameof(FruitConsumptionResultPlugIn_Description));

    /// <summary>Gets the text <c>FruitConsumptionResultPlugIn_Name</c>.</summary>
    public static string FruitConsumptionResultPlugIn_Name => GetText(nameof(FruitConsumptionResultPlugIn_Name));

    /// <summary>Gets the text <c>GensGroupHandlerPlugIn_Description</c>.</summary>
    public static string GensGroupHandlerPlugIn_Description => GetText(nameof(GensGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GensGroupHandlerPlugIn_Name</c>.</summary>
    public static string GensGroupHandlerPlugIn_Name => GetText(nameof(GensGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GensJoinRequestHandlerPlugIn_Description</c>.</summary>
    public static string GensJoinRequestHandlerPlugIn_Description => GetText(nameof(GensJoinRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GensJoinRequestHandlerPlugIn_Name</c>.</summary>
    public static string GensJoinRequestHandlerPlugIn_Name => GetText(nameof(GensJoinRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GensLeaveRequestHandlerPlugIn_Description</c>.</summary>
    public static string GensLeaveRequestHandlerPlugIn_Description => GetText(nameof(GensLeaveRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GensLeaveRequestHandlerPlugIn_Name</c>.</summary>
    public static string GensLeaveRequestHandlerPlugIn_Name => GetText(nameof(GensLeaveRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GensRankingRequestHandlerPlugIn_Description</c>.</summary>
    public static string GensRankingRequestHandlerPlugIn_Description => GetText(nameof(GensRankingRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GensRankingRequestHandlerPlugIn_Name</c>.</summary>
    public static string GensRankingRequestHandlerPlugIn_Name => GetText(nameof(GensRankingRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GensRewardRequestHandlerPlugIn_Description</c>.</summary>
    public static string GensRewardRequestHandlerPlugIn_Description => GetText(nameof(GensRewardRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GensRewardRequestHandlerPlugIn_Name</c>.</summary>
    public static string GensRewardRequestHandlerPlugIn_Name => GetText(nameof(GensRewardRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GensViewPlugIn_Description</c>.</summary>
    public static string GensViewPlugIn_Description => GetText(nameof(GensViewPlugIn_Description));

    /// <summary>Gets the text <c>GensViewPlugIn_Name</c>.</summary>
    public static string GensViewPlugIn_Name => GetText(nameof(GensViewPlugIn_Name));

    /// <summary>Gets the text <c>GoldenArcherWindowExitHandlerPlugIn_Description</c>.</summary>
    public static string GoldenArcherWindowExitHandlerPlugIn_Description => GetText(nameof(GoldenArcherWindowExitHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GoldenArcherWindowExitHandlerPlugIn_Name</c>.</summary>
    public static string GoldenArcherWindowExitHandlerPlugIn_Name => GetText(nameof(GoldenArcherWindowExitHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GoldenArcherWindowHandlerPlugIn_Description</c>.</summary>
    public static string GoldenArcherWindowHandlerPlugIn_Description => GetText(nameof(GoldenArcherWindowHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GoldenArcherWindowHandlerPlugIn_Name</c>.</summary>
    public static string GoldenArcherWindowHandlerPlugIn_Name => GetText(nameof(GoldenArcherWindowHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildCreateHandlerPlugIn075_Description</c>.</summary>
    public static string GuildCreateHandlerPlugIn075_Description => GetText(nameof(GuildCreateHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>GuildCreateHandlerPlugIn075_Name</c>.</summary>
    public static string GuildCreateHandlerPlugIn075_Name => GetText(nameof(GuildCreateHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>GuildCreateHandlerPlugIn_Description</c>.</summary>
    public static string GuildCreateHandlerPlugIn_Description => GetText(nameof(GuildCreateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildCreateHandlerPlugIn_Name</c>.</summary>
    public static string GuildCreateHandlerPlugIn_Name => GetText(nameof(GuildCreateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string GuildInfoRequestHandlerPlugIn_Description => GetText(nameof(GuildInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string GuildInfoRequestHandlerPlugIn_Name => GetText(nameof(GuildInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildJoinResponsePlugIn_Description</c>.</summary>
    public static string GuildJoinResponsePlugIn_Description => GetText(nameof(GuildJoinResponsePlugIn_Description));

    /// <summary>Gets the text <c>GuildJoinResponsePlugIn_Name</c>.</summary>
    public static string GuildJoinResponsePlugIn_Name => GetText(nameof(GuildJoinResponsePlugIn_Name));

    /// <summary>Gets the text <c>GuildKickPlayerHandlerPlugIn_Description</c>.</summary>
    public static string GuildKickPlayerHandlerPlugIn_Description => GetText(nameof(GuildKickPlayerHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildKickPlayerHandlerPlugIn_Name</c>.</summary>
    public static string GuildKickPlayerHandlerPlugIn_Name => GetText(nameof(GuildKickPlayerHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildKickResultPlugIn_Description</c>.</summary>
    public static string GuildKickResultPlugIn_Description => GetText(nameof(GuildKickResultPlugIn_Description));

    /// <summary>Gets the text <c>GuildKickResultPlugIn_Name</c>.</summary>
    public static string GuildKickResultPlugIn_Name => GetText(nameof(GuildKickResultPlugIn_Name));

    /// <summary>Gets the text <c>GuildListRequestHandlerPlugIn_Description</c>.</summary>
    public static string GuildListRequestHandlerPlugIn_Description => GetText(nameof(GuildListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildListRequestHandlerPlugIn_Name</c>.</summary>
    public static string GuildListRequestHandlerPlugIn_Name => GetText(nameof(GuildListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildMasterAnswerHandlerPlugIn_Description</c>.</summary>
    public static string GuildMasterAnswerHandlerPlugIn_Description => GetText(nameof(GuildMasterAnswerHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildMasterAnswerHandlerPlugIn_Name</c>.</summary>
    public static string GuildMasterAnswerHandlerPlugIn_Name => GetText(nameof(GuildMasterAnswerHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildRelationshipChangeHandlerPlugIn_Description</c>.</summary>
    public static string GuildRelationshipChangeHandlerPlugIn_Description => GetText(nameof(GuildRelationshipChangeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildRelationshipChangeHandlerPlugIn_Name</c>.</summary>
    public static string GuildRelationshipChangeHandlerPlugIn_Name => GetText(nameof(GuildRelationshipChangeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildRelationshipChangeResponseHandlerPlugIn_Description</c>.</summary>
    public static string GuildRelationshipChangeResponseHandlerPlugIn_Description => GetText(nameof(GuildRelationshipChangeResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildRelationshipChangeResponseHandlerPlugIn_Name</c>.</summary>
    public static string GuildRelationshipChangeResponseHandlerPlugIn_Name => GetText(nameof(GuildRelationshipChangeResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildRequestAnswerHandlerPlugIn_Description</c>.</summary>
    public static string GuildRequestAnswerHandlerPlugIn_Description => GetText(nameof(GuildRequestAnswerHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildRequestAnswerHandlerPlugIn_Name</c>.</summary>
    public static string GuildRequestAnswerHandlerPlugIn_Name => GetText(nameof(GuildRequestAnswerHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildRequestHandlerPlugIn_Description</c>.</summary>
    public static string GuildRequestHandlerPlugIn_Description => GetText(nameof(GuildRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildRequestHandlerPlugIn_Name</c>.</summary>
    public static string GuildRequestHandlerPlugIn_Name => GetText(nameof(GuildRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildRoleAssignHandlerPlugIn_Description</c>.</summary>
    public static string GuildRoleAssignHandlerPlugIn_Description => GetText(nameof(GuildRoleAssignHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildRoleAssignHandlerPlugIn_Name</c>.</summary>
    public static string GuildRoleAssignHandlerPlugIn_Name => GetText(nameof(GuildRoleAssignHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildWarResponseHandlerPlugIn_Description</c>.</summary>
    public static string GuildWarResponseHandlerPlugIn_Description => GetText(nameof(GuildWarResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildWarResponseHandlerPlugIn_Name</c>.</summary>
    public static string GuildWarResponseHandlerPlugIn_Name => GetText(nameof(GuildWarResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>GuildWarScoreUpdatePlugIn_Description</c>.</summary>
    public static string GuildWarScoreUpdatePlugIn_Description => GetText(nameof(GuildWarScoreUpdatePlugIn_Description));

    /// <summary>Gets the text <c>GuildWarScoreUpdatePlugIn_Name</c>.</summary>
    public static string GuildWarScoreUpdatePlugIn_Name => GetText(nameof(GuildWarScoreUpdatePlugIn_Name));

    /// <summary>Gets the text <c>HitHandlerPlugIn075_Description</c>.</summary>
    public static string HitHandlerPlugIn075_Description => GetText(nameof(HitHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>HitHandlerPlugIn075_Name</c>.</summary>
    public static string HitHandlerPlugIn075_Name => GetText(nameof(HitHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>HitHandlerPlugIn_Description</c>.</summary>
    public static string HitHandlerPlugIn_Description => GetText(nameof(HitHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HitHandlerPlugIn_Name</c>.</summary>
    public static string HitHandlerPlugIn_Name => GetText(nameof(HitHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoBanNoticeViewPlugIn_Description</c>.</summary>
    public static string HnmoBanNoticeViewPlugIn_Description => GetText(nameof(HnmoBanNoticeViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoBanNoticeViewPlugIn_Name</c>.</summary>
    public static string HnmoBanNoticeViewPlugIn_Name => GetText(nameof(HnmoBanNoticeViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoAccountSafetyActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoAccountSafetyActionHandlerPlugIn_Description => GetText(nameof(HnmoAccountSafetyActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoAccountSafetyActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoAccountSafetyActionHandlerPlugIn_Name => GetText(nameof(HnmoAccountSafetyActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoAccountSafetyRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoAccountSafetyRequestHandlerPlugIn_Description => GetText(nameof(HnmoAccountSafetyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoAccountSafetyRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoAccountSafetyRequestHandlerPlugIn_Name => GetText(nameof(HnmoAccountSafetyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoAccountSafetyViewPlugIn_Description</c>.</summary>
    public static string HnmoAccountSafetyViewPlugIn_Description => GetText(nameof(HnmoAccountSafetyViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoAccountSafetyViewPlugIn_Name</c>.</summary>
    public static string HnmoAccountSafetyViewPlugIn_Name => GetText(nameof(HnmoAccountSafetyViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoArenaTravelRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoArenaTravelRequestHandlerPlugIn_Description => GetText(nameof(HnmoArenaTravelRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoArenaTravelRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoArenaTravelRequestHandlerPlugIn_Name => GetText(nameof(HnmoArenaTravelRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoArenaTravelViewPlugIn_Description</c>.</summary>
    public static string HnmoArenaTravelViewPlugIn_Description => GetText(nameof(HnmoArenaTravelViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoArenaTravelViewPlugIn_Name</c>.</summary>
    public static string HnmoArenaTravelViewPlugIn_Name => GetText(nameof(HnmoArenaTravelViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoBugReportCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoBugReportCommandHandlerPlugIn_Description => GetText(nameof(HnmoBugReportCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoBugReportCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoBugReportCommandHandlerPlugIn_Name => GetText(nameof(HnmoBugReportCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoBugReportViewPlugIn_Description</c>.</summary>
    public static string HnmoBugReportViewPlugIn_Description => GetText(nameof(HnmoBugReportViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoBugReportViewPlugIn_Name</c>.</summary>
    public static string HnmoBugReportViewPlugIn_Name => GetText(nameof(HnmoBugReportViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCatchupCapRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoCatchupCapRequestHandlerPlugIn_Description => GetText(nameof(HnmoCatchupCapRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCatchupCapRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoCatchupCapRequestHandlerPlugIn_Name => GetText(nameof(HnmoCatchupCapRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCatchupCapViewPlugIn_Description</c>.</summary>
    public static string HnmoCatchupCapViewPlugIn_Description => GetText(nameof(HnmoCatchupCapViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCatchupCapViewPlugIn_Name</c>.</summary>
    public static string HnmoCatchupCapViewPlugIn_Name => GetText(nameof(HnmoCatchupCapViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCommunityActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoCommunityActionHandlerPlugIn_Description => GetText(nameof(HnmoCommunityActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCommunityActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoCommunityActionHandlerPlugIn_Name => GetText(nameof(HnmoCommunityActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCommunityRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoCommunityRequestHandlerPlugIn_Description => GetText(nameof(HnmoCommunityRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCommunityRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoCommunityRequestHandlerPlugIn_Name => GetText(nameof(HnmoCommunityRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCommunityViewPlugIn_Description</c>.</summary>
    public static string HnmoCommunityViewPlugIn_Description => GetText(nameof(HnmoCommunityViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCommunityViewPlugIn_Name</c>.</summary>
    public static string HnmoCommunityViewPlugIn_Name => GetText(nameof(HnmoCommunityViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCustomRanksCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoCustomRanksCommandHandlerPlugIn_Description => GetText(nameof(HnmoCustomRanksCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCustomRanksCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoCustomRanksCommandHandlerPlugIn_Name => GetText(nameof(HnmoCustomRanksCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCustomRanksViewPlugIn_Description</c>.</summary>
    public static string HnmoCustomRanksViewPlugIn_Description => GetText(nameof(HnmoCustomRanksViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCustomRanksViewPlugIn_Name</c>.</summary>
    public static string HnmoCustomRanksViewPlugIn_Name => GetText(nameof(HnmoCustomRanksViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoEscrowCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoEscrowCommandHandlerPlugIn_Description => GetText(nameof(HnmoEscrowCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoEscrowCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoEscrowCommandHandlerPlugIn_Name => GetText(nameof(HnmoEscrowCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoEscrowViewPlugIn_Description</c>.</summary>
    public static string HnmoEscrowViewPlugIn_Description => GetText(nameof(HnmoEscrowViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoEscrowViewPlugIn_Name</c>.</summary>
    public static string HnmoEscrowViewPlugIn_Name => GetText(nameof(HnmoEscrowViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftBoxRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGiftBoxRequestHandlerPlugIn_Description => GetText(nameof(HnmoGiftBoxRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftBoxRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGiftBoxRequestHandlerPlugIn_Name => GetText(nameof(HnmoGiftBoxRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftBoxViewPlugIn_Description</c>.</summary>
    public static string HnmoGiftBoxViewPlugIn_Description => GetText(nameof(HnmoGiftBoxViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftBoxViewPlugIn_Name</c>.</summary>
    public static string HnmoGiftBoxViewPlugIn_Name => GetText(nameof(HnmoGiftBoxViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftCodeRedeemExtendedHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGiftCodeRedeemExtendedHandlerPlugIn_Description => GetText(nameof(HnmoGiftCodeRedeemExtendedHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftCodeRedeemExtendedHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGiftCodeRedeemExtendedHandlerPlugIn_Name => GetText(nameof(HnmoGiftCodeRedeemExtendedHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftCodesActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGiftCodesActionHandlerPlugIn_Description => GetText(nameof(HnmoGiftCodesActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftCodesActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGiftCodesActionHandlerPlugIn_Name => GetText(nameof(HnmoGiftCodesActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftCodesRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGiftCodesRequestHandlerPlugIn_Description => GetText(nameof(HnmoGiftCodesRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftCodesRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGiftCodesRequestHandlerPlugIn_Name => GetText(nameof(HnmoGiftCodesRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGiftCodesViewPlugIn_Description</c>.</summary>
    public static string HnmoGiftCodesViewPlugIn_Description => GetText(nameof(HnmoGiftCodesViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGiftCodesViewPlugIn_Name</c>.</summary>
    public static string HnmoGiftCodesViewPlugIn_Name => GetText(nameof(HnmoGiftCodesViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGuildsActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGuildsActionHandlerPlugIn_Description => GetText(nameof(HnmoGuildsActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGuildsActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGuildsActionHandlerPlugIn_Name => GetText(nameof(HnmoGuildsActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGuildsRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGuildsRequestHandlerPlugIn_Description => GetText(nameof(HnmoGuildsRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGuildsRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGuildsRequestHandlerPlugIn_Name => GetText(nameof(HnmoGuildsRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGuildsViewPlugIn_Description</c>.</summary>
    public static string HnmoGuildsViewPlugIn_Description => GetText(nameof(HnmoGuildsViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGuildsViewPlugIn_Name</c>.</summary>
    public static string HnmoGuildsViewPlugIn_Name => GetText(nameof(HnmoGuildsViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoItemStackCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoItemStackCommandHandlerPlugIn_Description => GetText(nameof(HnmoItemStackCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoItemStackCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoItemStackCommandHandlerPlugIn_Name => GetText(nameof(HnmoItemStackCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoItemStackViewPlugIn_Description</c>.</summary>
    public static string HnmoItemStackViewPlugIn_Description => GetText(nameof(HnmoItemStackViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoItemStackViewPlugIn_Name</c>.</summary>
    public static string HnmoItemStackViewPlugIn_Name => GetText(nameof(HnmoItemStackViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoJewelBankCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoJewelBankCommandHandlerPlugIn_Description => GetText(nameof(HnmoJewelBankCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoJewelBankCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoJewelBankCommandHandlerPlugIn_Name => GetText(nameof(HnmoJewelBankCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoJewelBankViewPlugIn_Description</c>.</summary>
    public static string HnmoJewelBankViewPlugIn_Description => GetText(nameof(HnmoJewelBankViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoJewelBankViewPlugIn_Name</c>.</summary>
    public static string HnmoJewelBankViewPlugIn_Name => GetText(nameof(HnmoJewelBankViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoLeftoversCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoLeftoversCommandHandlerPlugIn_Description => GetText(nameof(HnmoLeftoversCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoLeftoversCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoLeftoversCommandHandlerPlugIn_Name => GetText(nameof(HnmoLeftoversCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoLeftoversViewPlugIn_Description</c>.</summary>
    public static string HnmoLeftoversViewPlugIn_Description => GetText(nameof(HnmoLeftoversViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoLeftoversViewPlugIn_Name</c>.</summary>
    public static string HnmoLeftoversViewPlugIn_Name => GetText(nameof(HnmoLeftoversViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoLuckyNumberCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoLuckyNumberCommandHandlerPlugIn_Description => GetText(nameof(HnmoLuckyNumberCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoLuckyNumberCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoLuckyNumberCommandHandlerPlugIn_Name => GetText(nameof(HnmoLuckyNumberCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoLuckyNumberViewPlugIn_Description</c>.</summary>
    public static string HnmoLuckyNumberViewPlugIn_Description => GetText(nameof(HnmoLuckyNumberViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoLuckyNumberViewPlugIn_Name</c>.</summary>
    public static string HnmoLuckyNumberViewPlugIn_Name => GetText(nameof(HnmoLuckyNumberViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMarketCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMarketCommandHandlerPlugIn_Description => GetText(nameof(HnmoMarketCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMarketCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMarketCommandHandlerPlugIn_Name => GetText(nameof(HnmoMarketCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMarketViewPlugIn_Description</c>.</summary>
    public static string HnmoMarketViewPlugIn_Description => GetText(nameof(HnmoMarketViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMarketViewPlugIn_Name</c>.</summary>
    public static string HnmoMarketViewPlugIn_Name => GetText(nameof(HnmoMarketViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMarriageCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMarriageCommandHandlerPlugIn_Description => GetText(nameof(HnmoMarriageCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMarriageCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMarriageCommandHandlerPlugIn_Name => GetText(nameof(HnmoMarriageCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMarriageViewPlugIn_Description</c>.</summary>
    public static string HnmoMarriageViewPlugIn_Description => GetText(nameof(HnmoMarriageViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMarriageViewPlugIn_Name</c>.</summary>
    public static string HnmoMarriageViewPlugIn_Name => GetText(nameof(HnmoMarriageViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMissionsActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMissionsActionHandlerPlugIn_Description => GetText(nameof(HnmoMissionsActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMissionsActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMissionsActionHandlerPlugIn_Name => GetText(nameof(HnmoMissionsActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMissionsRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMissionsRequestHandlerPlugIn_Description => GetText(nameof(HnmoMissionsRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMissionsRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMissionsRequestHandlerPlugIn_Name => GetText(nameof(HnmoMissionsRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMissionsViewPlugIn_Description</c>.</summary>
    public static string HnmoMissionsViewPlugIn_Description => GetText(nameof(HnmoMissionsViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMissionsViewPlugIn_Name</c>.</summary>
    public static string HnmoMissionsViewPlugIn_Name => GetText(nameof(HnmoMissionsViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMountChainCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMountChainCommandHandlerPlugIn_Description => GetText(nameof(HnmoMountChainCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMountChainCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMountChainCommandHandlerPlugIn_Name => GetText(nameof(HnmoMountChainCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMountChainViewPlugIn_Description</c>.</summary>
    public static string HnmoMountChainViewPlugIn_Description => GetText(nameof(HnmoMountChainViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMountChainViewPlugIn_Name</c>.</summary>
    public static string HnmoMountChainViewPlugIn_Name => GetText(nameof(HnmoMountChainViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleEnterHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleEnterHandlerPlugIn_Description => GetText(nameof(IllusionTempleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleEnterHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleEnterHandlerPlugIn_Name => GetText(nameof(IllusionTempleEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleEventStateViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleEventStateViewPlugIn_Description => GetText(nameof(IllusionTempleEventStateViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleEventStateViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleEventStateViewPlugIn_Name => GetText(nameof(IllusionTempleEventStateViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleHolyItemRelicsViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleHolyItemRelicsViewPlugIn_Description => GetText(nameof(IllusionTempleHolyItemRelicsViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleHolyItemRelicsViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleHolyItemRelicsViewPlugIn_Name => GetText(nameof(IllusionTempleHolyItemRelicsViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleRewardRequestHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleRewardRequestHandlerPlugIn_Description => GetText(nameof(IllusionTempleRewardRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleRewardRequestHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleRewardRequestHandlerPlugIn_Name => GetText(nameof(IllusionTempleRewardRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleScoreTableViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleScoreTableViewPlugIn_Description => GetText(nameof(IllusionTempleScoreTableViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleScoreTableViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleScoreTableViewPlugIn_Name => GetText(nameof(IllusionTempleScoreTableViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleSkillEndedViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleSkillEndedViewPlugIn_Description => GetText(nameof(IllusionTempleSkillEndedViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleSkillEndedViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleSkillEndedViewPlugIn_Name => GetText(nameof(IllusionTempleSkillEndedViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleSkillPointUpdateViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleSkillPointUpdateViewPlugIn_Description => GetText(nameof(IllusionTempleSkillPointUpdateViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleSkillPointUpdateViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleSkillPointUpdateViewPlugIn_Name => GetText(nameof(IllusionTempleSkillPointUpdateViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleSkillRequestHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleSkillRequestHandlerPlugIn_Description => GetText(nameof(IllusionTempleSkillRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleSkillRequestHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleSkillRequestHandlerPlugIn_Name => GetText(nameof(IllusionTempleSkillRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleSkillUsageResultViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleSkillUsageResultViewPlugIn_Description => GetText(nameof(IllusionTempleSkillUsageResultViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleSkillUsageResultViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleSkillUsageResultViewPlugIn_Name => GetText(nameof(IllusionTempleSkillUsageResultViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleStateViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleStateViewPlugIn_Description => GetText(nameof(IllusionTempleStateViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleStateViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleStateViewPlugIn_Name => GetText(nameof(IllusionTempleStateViewPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleUserCountViewPlugIn_Description</c>.</summary>
    public static string IllusionTempleUserCountViewPlugIn_Description => GetText(nameof(IllusionTempleUserCountViewPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleUserCountViewPlugIn_Name</c>.</summary>
    public static string IllusionTempleUserCountViewPlugIn_Name => GetText(nameof(IllusionTempleUserCountViewPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianEnterRequestHandlerPlugIn_Description</c>.</summary>
    public static string ImperialGuardianEnterRequestHandlerPlugIn_Description => GetText(nameof(ImperialGuardianEnterRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianEnterRequestHandlerPlugIn_Name</c>.</summary>
    public static string ImperialGuardianEnterRequestHandlerPlugIn_Name => GetText(nameof(ImperialGuardianEnterRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianGroupHandlerPlugIn_Description</c>.</summary>
    public static string ImperialGuardianGroupHandlerPlugIn_Description => GetText(nameof(ImperialGuardianGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianGroupHandlerPlugIn_Name</c>.</summary>
    public static string ImperialGuardianGroupHandlerPlugIn_Name => GetText(nameof(ImperialGuardianGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianViewPlugIn_Description</c>.</summary>
    public static string ImperialGuardianViewPlugIn_Description => GetText(nameof(ImperialGuardianViewPlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianViewPlugIn_Name</c>.</summary>
    public static string ImperialGuardianViewPlugIn_Name => GetText(nameof(ImperialGuardianViewPlugIn_Name));

    /// <summary>Gets the text <c>InitializeDuelPlugIn_Description</c>.</summary>
    public static string InitializeDuelPlugIn_Description => GetText(nameof(InitializeDuelPlugIn_Description));

    /// <summary>Gets the text <c>InitializeDuelPlugIn_Name</c>.</summary>
    public static string InitializeDuelPlugIn_Name => GetText(nameof(InitializeDuelPlugIn_Name));

    /// <summary>Gets the text <c>InitializeMessengerPlugIn_Description</c>.</summary>
    public static string InitializeMessengerPlugIn_Description => GetText(nameof(InitializeMessengerPlugIn_Description));

    /// <summary>Gets the text <c>InitializeMessengerPlugIn_Name</c>.</summary>
    public static string InitializeMessengerPlugIn_Name => GetText(nameof(InitializeMessengerPlugIn_Name));

    /// <summary>Gets the text <c>ItemAppearPlugIn_Description</c>.</summary>
    public static string ItemAppearPlugIn_Description => GetText(nameof(ItemAppearPlugIn_Description));

    /// <summary>Gets the text <c>ItemAppearPlugIn_Name</c>.</summary>
    public static string ItemAppearPlugIn_Name => GetText(nameof(ItemAppearPlugIn_Name));

    /// <summary>Gets the text <c>ItemDropResultPlugIn_Description</c>.</summary>
    public static string ItemDropResultPlugIn_Description => GetText(nameof(ItemDropResultPlugIn_Description));

    /// <summary>Gets the text <c>ItemDropResultPlugIn_Name</c>.</summary>
    public static string ItemDropResultPlugIn_Name => GetText(nameof(ItemDropResultPlugIn_Name));

    /// <summary>Gets the text <c>ItemDurabilityChangedPlugIn_Description</c>.</summary>
    public static string ItemDurabilityChangedPlugIn_Description => GetText(nameof(ItemDurabilityChangedPlugIn_Description));

    /// <summary>Gets the text <c>ItemDurabilityChangedPlugIn_Name</c>.</summary>
    public static string ItemDurabilityChangedPlugIn_Name => GetText(nameof(ItemDurabilityChangedPlugIn_Name));

    /// <summary>Gets the text <c>ItemMoveExtendedHandlerPlugIn_Description</c>.</summary>
    public static string ItemMoveExtendedHandlerPlugIn_Description => GetText(nameof(ItemMoveExtendedHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemMoveExtendedHandlerPlugIn_Name</c>.</summary>
    public static string ItemMoveExtendedHandlerPlugIn_Name => GetText(nameof(ItemMoveExtendedHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemMoveFailedPlugIn_Description</c>.</summary>
    public static string ItemMoveFailedPlugIn_Description => GetText(nameof(ItemMoveFailedPlugIn_Description));

    /// <summary>Gets the text <c>ItemMoveFailedPlugIn_Name</c>.</summary>
    public static string ItemMoveFailedPlugIn_Name => GetText(nameof(ItemMoveFailedPlugIn_Name));

    /// <summary>Gets the text <c>ItemMoveHandlerPlugIn_Description</c>.</summary>
    public static string ItemMoveHandlerPlugIn_Description => GetText(nameof(ItemMoveHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemMoveHandlerPlugIn_Name</c>.</summary>
    public static string ItemMoveHandlerPlugIn_Name => GetText(nameof(ItemMoveHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemMovedPlugIn_Description</c>.</summary>
    public static string ItemMovedPlugIn_Description => GetText(nameof(ItemMovedPlugIn_Description));

    /// <summary>Gets the text <c>ItemMovedPlugIn_Name</c>.</summary>
    public static string ItemMovedPlugIn_Name => GetText(nameof(ItemMovedPlugIn_Name));

    /// <summary>Gets the text <c>ItemPickUpFailedPlugIn_Description</c>.</summary>
    public static string ItemPickUpFailedPlugIn_Description => GetText(nameof(ItemPickUpFailedPlugIn_Description));

    /// <summary>Gets the text <c>ItemPickUpFailedPlugIn_Name</c>.</summary>
    public static string ItemPickUpFailedPlugIn_Name => GetText(nameof(ItemPickUpFailedPlugIn_Name));

    /// <summary>Gets the text <c>ItemPriceSetResponsePlugIn_Description</c>.</summary>
    public static string ItemPriceSetResponsePlugIn_Description => GetText(nameof(ItemPriceSetResponsePlugIn_Description));

    /// <summary>Gets the text <c>ItemPriceSetResponsePlugIn_Name</c>.</summary>
    public static string ItemPriceSetResponsePlugIn_Name => GetText(nameof(ItemPriceSetResponsePlugIn_Name));

    /// <summary>Gets the text <c>ItemRegistrationResultPlugIn_Description</c>.</summary>
    public static string ItemRegistrationResultPlugIn_Description => GetText(nameof(ItemRegistrationResultPlugIn_Description));

    /// <summary>Gets the text <c>ItemRegistrationResultPlugIn_Name</c>.</summary>
    public static string ItemRegistrationResultPlugIn_Name => GetText(nameof(ItemRegistrationResultPlugIn_Name));

    /// <summary>Gets the text <c>ItemRemovedPlugIn_Description</c>.</summary>
    public static string ItemRemovedPlugIn_Description => GetText(nameof(ItemRemovedPlugIn_Description));

    /// <summary>Gets the text <c>ItemRemovedPlugIn_Name</c>.</summary>
    public static string ItemRemovedPlugIn_Name => GetText(nameof(ItemRemovedPlugIn_Name));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn075_Description</c>.</summary>
    public static string ItemRepairHandlerPlugIn075_Description => GetText(nameof(ItemRepairHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn075_Name</c>.</summary>
    public static string ItemRepairHandlerPlugIn075_Name => GetText(nameof(ItemRepairHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn_Description</c>.</summary>
    public static string ItemRepairHandlerPlugIn_Description => GetText(nameof(ItemRepairHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn_Name</c>.</summary>
    public static string ItemRepairHandlerPlugIn_Name => GetText(nameof(ItemRepairHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemSerializer075_Description</c>.</summary>
    public static string ItemSerializer075_Description => GetText(nameof(ItemSerializer075_Description));

    /// <summary>Gets the text <c>ItemSerializer075_Name</c>.</summary>
    public static string ItemSerializer075_Name => GetText(nameof(ItemSerializer075_Name));

    /// <summary>Gets the text <c>ItemSerializer095_Description</c>.</summary>
    public static string ItemSerializer095_Description => GetText(nameof(ItemSerializer095_Description));

    /// <summary>Gets the text <c>ItemSerializer095_Name</c>.</summary>
    public static string ItemSerializer095_Name => GetText(nameof(ItemSerializer095_Name));

    /// <summary>Gets the text <c>ItemSerializerExtended_Description</c>.</summary>
    public static string ItemSerializerExtended_Description => GetText(nameof(ItemSerializerExtended_Description));

    /// <summary>Gets the text <c>ItemSerializerExtended_Name</c>.</summary>
    public static string ItemSerializerExtended_Name => GetText(nameof(ItemSerializerExtended_Name));

    /// <summary>Gets the text <c>ItemSerializer_Description</c>.</summary>
    public static string ItemSerializer_Description => GetText(nameof(ItemSerializer_Description));

    /// <summary>Gets the text <c>ItemSerializer_Name</c>.</summary>
    public static string ItemSerializer_Name => GetText(nameof(ItemSerializer_Name));

    /// <summary>Gets the text <c>ItemSoldByPlayerShopPlugIn_Description</c>.</summary>
    public static string ItemSoldByPlayerShopPlugIn_Description => GetText(nameof(ItemSoldByPlayerShopPlugIn_Description));

    /// <summary>Gets the text <c>ItemSoldByPlayerShopPlugIn_Name</c>.</summary>
    public static string ItemSoldByPlayerShopPlugIn_Name => GetText(nameof(ItemSoldByPlayerShopPlugIn_Name));

    /// <summary>Gets the text <c>ItemSoldToNpcPlugIn_Description</c>.</summary>
    public static string ItemSoldToNpcPlugIn_Description => GetText(nameof(ItemSoldToNpcPlugIn_Description));

    /// <summary>Gets the text <c>ItemSoldToNpcPlugIn_Name</c>.</summary>
    public static string ItemSoldToNpcPlugIn_Name => GetText(nameof(ItemSoldToNpcPlugIn_Name));

    /// <summary>Gets the text <c>ItemUpgradedPlugIn_Description</c>.</summary>
    public static string ItemUpgradedPlugIn_Description => GetText(nameof(ItemUpgradedPlugIn_Description));

    /// <summary>Gets the text <c>ItemUpgradedPlugIn_Name</c>.</summary>
    public static string ItemUpgradedPlugIn_Name => GetText(nameof(ItemUpgradedPlugIn_Name));

    /// <summary>Gets the text <c>JewelMixHandlerPlugIn_Description</c>.</summary>
    public static string JewelMixHandlerPlugIn_Description => GetText(nameof(JewelMixHandlerPlugIn_Description));

    /// <summary>Gets the text <c>JewelMixHandlerPlugIn_Name</c>.</summary>
    public static string JewelMixHandlerPlugIn_Name => GetText(nameof(JewelMixHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuEnterRequestHandlerPlugIn_Description</c>.</summary>
    public static string KanturuEnterRequestHandlerPlugIn_Description => GetText(nameof(KanturuEnterRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuEnterRequestHandlerPlugIn_Name</c>.</summary>
    public static string KanturuEnterRequestHandlerPlugIn_Name => GetText(nameof(KanturuEnterRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuEventViewPlugIn_Description</c>.</summary>
    public static string KanturuEventViewPlugIn_Description => GetText(nameof(KanturuEventViewPlugIn_Description));

    /// <summary>Gets the text <c>KanturuEventViewPlugIn_Name</c>.</summary>
    public static string KanturuEventViewPlugIn_Name => GetText(nameof(KanturuEventViewPlugIn_Name));

    /// <summary>Gets the text <c>KanturuGroupHandlerPlugIn_Description</c>.</summary>
    public static string KanturuGroupHandlerPlugIn_Description => GetText(nameof(KanturuGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuGroupHandlerPlugIn_Name</c>.</summary>
    public static string KanturuGroupHandlerPlugIn_Name => GetText(nameof(KanturuGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string KanturuInfoRequestHandlerPlugIn_Description => GetText(nameof(KanturuInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string KanturuInfoRequestHandlerPlugIn_Name => GetText(nameof(KanturuInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LegacyQuestRewardPlugIn_Description</c>.</summary>
    public static string LegacyQuestRewardPlugIn_Description => GetText(nameof(LegacyQuestRewardPlugIn_Description));

    /// <summary>Gets the text <c>LegacyQuestRewardPlugIn_Name</c>.</summary>
    public static string LegacyQuestRewardPlugIn_Name => GetText(nameof(LegacyQuestRewardPlugIn_Name));

    /// <summary>Gets the text <c>LegacyQuestStateDialogPlugIn_Description</c>.</summary>
    public static string LegacyQuestStateDialogPlugIn_Description => GetText(nameof(LegacyQuestStateDialogPlugIn_Description));

    /// <summary>Gets the text <c>LegacyQuestStateDialogPlugIn_Name</c>.</summary>
    public static string LegacyQuestStateDialogPlugIn_Name => GetText(nameof(LegacyQuestStateDialogPlugIn_Name));

    /// <summary>Gets the text <c>LetterDeleteHandlerPlugIn_Description</c>.</summary>
    public static string LetterDeleteHandlerPlugIn_Description => GetText(nameof(LetterDeleteHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterDeleteHandlerPlugIn_Name</c>.</summary>
    public static string LetterDeleteHandlerPlugIn_Name => GetText(nameof(LetterDeleteHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterDeletedPlugIn_Description</c>.</summary>
    public static string LetterDeletedPlugIn_Description => GetText(nameof(LetterDeletedPlugIn_Description));

    /// <summary>Gets the text <c>LetterDeletedPlugIn_Name</c>.</summary>
    public static string LetterDeletedPlugIn_Name => GetText(nameof(LetterDeletedPlugIn_Name));

    /// <summary>Gets the text <c>LetterReadRequestHandlerPlugIn_Description</c>.</summary>
    public static string LetterReadRequestHandlerPlugIn_Description => GetText(nameof(LetterReadRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterReadRequestHandlerPlugIn_Name</c>.</summary>
    public static string LetterReadRequestHandlerPlugIn_Name => GetText(nameof(LetterReadRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterSendHandlerPlugIn_Description</c>.</summary>
    public static string LetterSendHandlerPlugIn_Description => GetText(nameof(LetterSendHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterSendHandlerPlugIn_Name</c>.</summary>
    public static string LetterSendHandlerPlugIn_Name => GetText(nameof(LetterSendHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterSendResultPlugIn_Description</c>.</summary>
    public static string LetterSendResultPlugIn_Description => GetText(nameof(LetterSendResultPlugIn_Description));

    /// <summary>Gets the text <c>LetterSendResultPlugIn_Name</c>.</summary>
    public static string LetterSendResultPlugIn_Name => GetText(nameof(LetterSendResultPlugIn_Name));

    /// <summary>Gets the text <c>LogInHandlerPlugIn_Description</c>.</summary>
    public static string LogInHandlerPlugIn_Description => GetText(nameof(LogInHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LogInHandlerPlugIn_Name</c>.</summary>
    public static string LogInHandlerPlugIn_Name => GetText(nameof(LogInHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LogInOutGroup_Description</c>.</summary>
    public static string LogInOutGroup_Description => GetText(nameof(LogInOutGroup_Description));

    /// <summary>Gets the text <c>LogInOutGroup_Name</c>.</summary>
    public static string LogInOutGroup_Name => GetText(nameof(LogInOutGroup_Name));

    /// <summary>Gets the text <c>LogOutByCheatDetectionHandlerPlugIn_Description</c>.</summary>
    public static string LogOutByCheatDetectionHandlerPlugIn_Description => GetText(nameof(LogOutByCheatDetectionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LogOutByCheatDetectionHandlerPlugIn_Name</c>.</summary>
    public static string LogOutByCheatDetectionHandlerPlugIn_Name => GetText(nameof(LogOutByCheatDetectionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LogOutHandlerPlugIn_Description</c>.</summary>
    public static string LogOutHandlerPlugIn_Description => GetText(nameof(LogOutHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LogOutHandlerPlugIn_Name</c>.</summary>
    public static string LogOutHandlerPlugIn_Name => GetText(nameof(LogOutHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LogoutPlugIn_Description</c>.</summary>
    public static string LogoutPlugIn_Description => GetText(nameof(LogoutPlugIn_Description));

    /// <summary>Gets the text <c>LogoutPlugIn_Name</c>.</summary>
    public static string LogoutPlugIn_Name => GetText(nameof(LogoutPlugIn_Name));

    /// <summary>Gets the text <c>MagicEffectCancelHandlerPlugIn_Description</c>.</summary>
    public static string MagicEffectCancelHandlerPlugIn_Description => GetText(nameof(MagicEffectCancelHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MagicEffectCancelHandlerPlugIn_Name</c>.</summary>
    public static string MagicEffectCancelHandlerPlugIn_Name => GetText(nameof(MagicEffectCancelHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MapChangeExtendedPlugIn_Description</c>.</summary>
    public static string MapChangeExtendedPlugIn_Description => GetText(nameof(MapChangeExtendedPlugIn_Description));

    /// <summary>Gets the text <c>MapChangeExtendedPlugIn_Name</c>.</summary>
    public static string MapChangeExtendedPlugIn_Name => GetText(nameof(MapChangeExtendedPlugIn_Name));

    /// <summary>Gets the text <c>MapChangePlugIn075_Description</c>.</summary>
    public static string MapChangePlugIn075_Description => GetText(nameof(MapChangePlugIn075_Description));

    /// <summary>Gets the text <c>MapChangePlugIn075_Name</c>.</summary>
    public static string MapChangePlugIn075_Name => GetText(nameof(MapChangePlugIn075_Name));

    /// <summary>Gets the text <c>MapChangePlugIn_Description</c>.</summary>
    public static string MapChangePlugIn_Description => GetText(nameof(MapChangePlugIn_Description));

    /// <summary>Gets the text <c>MapChangePlugIn_Name</c>.</summary>
    public static string MapChangePlugIn_Name => GetText(nameof(MapChangePlugIn_Name));

    /// <summary>Gets the text <c>MapEventStateUpdatePlugIn_Description</c>.</summary>
    public static string MapEventStateUpdatePlugIn_Description => GetText(nameof(MapEventStateUpdatePlugIn_Description));

    /// <summary>Gets the text <c>MapEventStateUpdatePlugIn_Name</c>.</summary>
    public static string MapEventStateUpdatePlugIn_Name => GetText(nameof(MapEventStateUpdatePlugIn_Name));

    /// <summary>Gets the text <c>MasterSkillLevelChangedPlugIn_Description</c>.</summary>
    public static string MasterSkillLevelChangedPlugIn_Description => GetText(nameof(MasterSkillLevelChangedPlugIn_Description));

    /// <summary>Gets the text <c>MasterSkillLevelChangedPlugIn_Name</c>.</summary>
    public static string MasterSkillLevelChangedPlugIn_Name => GetText(nameof(MasterSkillLevelChangedPlugIn_Name));

    /// <summary>Gets the text <c>MiniGameOpeningStateRequestHandlerPlugIn_Description</c>.</summary>
    public static string MiniGameOpeningStateRequestHandlerPlugIn_Description => GetText(nameof(MiniGameOpeningStateRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MiniGameOpeningStateRequestHandlerPlugIn_Name</c>.</summary>
    public static string MiniGameOpeningStateRequestHandlerPlugIn_Name => GetText(nameof(MiniGameOpeningStateRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MiniGameScoreTableViewPlugin_Description</c>.</summary>
    public static string MiniGameScoreTableViewPlugin_Description => GetText(nameof(MiniGameScoreTableViewPlugin_Description));

    /// <summary>Gets the text <c>MiniGameScoreTableViewPlugin_Name</c>.</summary>
    public static string MiniGameScoreTableViewPlugin_Name => GetText(nameof(MiniGameScoreTableViewPlugin_Name));

    /// <summary>Gets the text <c>MuHelperConfigurationUpdatePlugIn_Description</c>.</summary>
    public static string MuHelperConfigurationUpdatePlugIn_Description => GetText(nameof(MuHelperConfigurationUpdatePlugIn_Description));

    /// <summary>Gets the text <c>MuHelperConfigurationUpdatePlugIn_Name</c>.</summary>
    public static string MuHelperConfigurationUpdatePlugIn_Name => GetText(nameof(MuHelperConfigurationUpdatePlugIn_Name));

    /// <summary>Gets the text <c>MuHelperGroupHandler_Description</c>.</summary>
    public static string MuHelperGroupHandler_Description => GetText(nameof(MuHelperGroupHandler_Description));

    /// <summary>Gets the text <c>MuHelperGroupHandler_Name</c>.</summary>
    public static string MuHelperGroupHandler_Name => GetText(nameof(MuHelperGroupHandler_Name));

    /// <summary>Gets the text <c>MuHelperSaveDataRequestHandlerPlugin_Description</c>.</summary>
    public static string MuHelperSaveDataRequestHandlerPlugin_Description => GetText(nameof(MuHelperSaveDataRequestHandlerPlugin_Description));

    /// <summary>Gets the text <c>MuHelperSaveDataRequestHandlerPlugin_Name</c>.</summary>
    public static string MuHelperSaveDataRequestHandlerPlugin_Name => GetText(nameof(MuHelperSaveDataRequestHandlerPlugin_Name));

    /// <summary>Gets the text <c>MuHelperSettingsInitializationPlugIn_Description</c>.</summary>
    public static string MuHelperSettingsInitializationPlugIn_Description => GetText(nameof(MuHelperSettingsInitializationPlugIn_Description));

    /// <summary>Gets the text <c>MuHelperSettingsInitializationPlugIn_Name</c>.</summary>
    public static string MuHelperSettingsInitializationPlugIn_Name => GetText(nameof(MuHelperSettingsInitializationPlugIn_Name));

    /// <summary>Gets the text <c>MuHelperStatusChangeRequestHandlerPlugIn_Description</c>.</summary>
    public static string MuHelperStatusChangeRequestHandlerPlugIn_Description => GetText(nameof(MuHelperStatusChangeRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MuHelperStatusChangeRequestHandlerPlugIn_Name</c>.</summary>
    public static string MuHelperStatusChangeRequestHandlerPlugIn_Name => GetText(nameof(MuHelperStatusChangeRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MuHelperStatusUpdatePlugIn_Description</c>.</summary>
    public static string MuHelperStatusUpdatePlugIn_Description => GetText(nameof(MuHelperStatusUpdatePlugIn_Description));

    /// <summary>Gets the text <c>MuHelperStatusUpdatePlugIn_Name</c>.</summary>
    public static string MuHelperStatusUpdatePlugIn_Name => GetText(nameof(MuHelperStatusUpdatePlugIn_Name));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn075_Description</c>.</summary>
    public static string NewNpcsInScopePlugIn075_Description => GetText(nameof(NewNpcsInScopePlugIn075_Description));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn075_Name</c>.</summary>
    public static string NewNpcsInScopePlugIn075_Name => GetText(nameof(NewNpcsInScopePlugIn075_Name));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn095_Description</c>.</summary>
    public static string NewNpcsInScopePlugIn095_Description => GetText(nameof(NewNpcsInScopePlugIn095_Description));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn095_Name</c>.</summary>
    public static string NewNpcsInScopePlugIn095_Name => GetText(nameof(NewNpcsInScopePlugIn095_Name));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn_Description</c>.</summary>
    public static string NewNpcsInScopePlugIn_Description => GetText(nameof(NewNpcsInScopePlugIn_Description));

    /// <summary>Gets the text <c>NewNpcsInScopePlugIn_Name</c>.</summary>
    public static string NewNpcsInScopePlugIn_Name => GetText(nameof(NewNpcsInScopePlugIn_Name));

    /// <summary>Gets the text <c>NewPlayersInScopeExtendedPlugIn_Description</c>.</summary>
    public static string NewPlayersInScopeExtendedPlugIn_Description => GetText(nameof(NewPlayersInScopeExtendedPlugIn_Description));

    /// <summary>Gets the text <c>NewPlayersInScopeExtendedPlugIn_Name</c>.</summary>
    public static string NewPlayersInScopeExtendedPlugIn_Name => GetText(nameof(NewPlayersInScopeExtendedPlugIn_Name));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn075_Description</c>.</summary>
    public static string NewPlayersInScopePlugIn075_Description => GetText(nameof(NewPlayersInScopePlugIn075_Description));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn075_Name</c>.</summary>
    public static string NewPlayersInScopePlugIn075_Name => GetText(nameof(NewPlayersInScopePlugIn075_Name));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn095_Description</c>.</summary>
    public static string NewPlayersInScopePlugIn095_Description => GetText(nameof(NewPlayersInScopePlugIn095_Description));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn095_Name</c>.</summary>
    public static string NewPlayersInScopePlugIn095_Name => GetText(nameof(NewPlayersInScopePlugIn095_Name));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn_Description</c>.</summary>
    public static string NewPlayersInScopePlugIn_Description => GetText(nameof(NewPlayersInScopePlugIn_Description));

    /// <summary>Gets the text <c>NewPlayersInScopePlugIn_Name</c>.</summary>
    public static string NewPlayersInScopePlugIn_Name => GetText(nameof(NewPlayersInScopePlugIn_Name));

    /// <summary>Gets the text <c>NpcActionGroupHandlerPlugIn_Description</c>.</summary>
    public static string NpcActionGroupHandlerPlugIn_Description => GetText(nameof(NpcActionGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>NpcActionGroupHandlerPlugIn_Name</c>.</summary>
    public static string NpcActionGroupHandlerPlugIn_Name => GetText(nameof(NpcActionGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>NpcDialogClosedPlugIn075_Description</c>.</summary>
    public static string NpcDialogClosedPlugIn075_Description => GetText(nameof(NpcDialogClosedPlugIn075_Description));

    /// <summary>Gets the text <c>NpcDialogClosedPlugIn075_Name</c>.</summary>
    public static string NpcDialogClosedPlugIn075_Name => GetText(nameof(NpcDialogClosedPlugIn075_Name));

    /// <summary>Gets the text <c>NpcItemBoughtPlugIn_Description</c>.</summary>
    public static string NpcItemBoughtPlugIn_Description => GetText(nameof(NpcItemBoughtPlugIn_Description));

    /// <summary>Gets the text <c>NpcItemBoughtPlugIn_Name</c>.</summary>
    public static string NpcItemBoughtPlugIn_Name => GetText(nameof(NpcItemBoughtPlugIn_Name));

    /// <summary>Gets the text <c>ObjectGotKilledPlugIn_Description</c>.</summary>
    public static string ObjectGotKilledPlugIn_Description => GetText(nameof(ObjectGotKilledPlugIn_Description));

    /// <summary>Gets the text <c>ObjectGotKilledPlugIn_Name</c>.</summary>
    public static string ObjectGotKilledPlugIn_Name => GetText(nameof(ObjectGotKilledPlugIn_Name));

    /// <summary>Gets the text <c>ObjectMovedPlugIn075_Description</c>.</summary>
    public static string ObjectMovedPlugIn075_Description => GetText(nameof(ObjectMovedPlugIn075_Description));

    /// <summary>Gets the text <c>ObjectMovedPlugIn075_Name</c>.</summary>
    public static string ObjectMovedPlugIn075_Name => GetText(nameof(ObjectMovedPlugIn075_Name));

    /// <summary>Gets the text <c>ObjectMovedPlugInExtended_Description</c>.</summary>
    public static string ObjectMovedPlugInExtended_Description => GetText(nameof(ObjectMovedPlugInExtended_Description));

    /// <summary>Gets the text <c>ObjectMovedPlugInExtended_Name</c>.</summary>
    public static string ObjectMovedPlugInExtended_Name => GetText(nameof(ObjectMovedPlugInExtended_Name));

    /// <summary>Gets the text <c>ObjectMovedPlugIn_Description</c>.</summary>
    public static string ObjectMovedPlugIn_Description => GetText(nameof(ObjectMovedPlugIn_Description));

    /// <summary>Gets the text <c>ObjectMovedPlugIn_Name</c>.</summary>
    public static string ObjectMovedPlugIn_Name => GetText(nameof(ObjectMovedPlugIn_Name));

    /// <summary>Gets the text <c>ObjectsOutOfScopePlugIn_Description</c>.</summary>
    public static string ObjectsOutOfScopePlugIn_Description => GetText(nameof(ObjectsOutOfScopePlugIn_Description));

    /// <summary>Gets the text <c>ObjectsOutOfScopePlugIn_Name</c>.</summary>
    public static string ObjectsOutOfScopePlugIn_Name => GetText(nameof(ObjectsOutOfScopePlugIn_Name));

    /// <summary>Gets the text <c>OpenNpcWindowPlugIn_Description</c>.</summary>
    public static string OpenNpcWindowPlugIn_Description => GetText(nameof(OpenNpcWindowPlugIn_Description));

    /// <summary>Gets the text <c>OpenNpcWindowPlugIn_Name</c>.</summary>
    public static string OpenNpcWindowPlugIn_Name => GetText(nameof(OpenNpcWindowPlugIn_Name));

    /// <summary>Gets the text <c>PartyHealthViewPlugIn_Description</c>.</summary>
    public static string PartyHealthViewPlugIn_Description => GetText(nameof(PartyHealthViewPlugIn_Description));

    /// <summary>Gets the text <c>PartyHealthViewPlugIn_Name</c>.</summary>
    public static string PartyHealthViewPlugIn_Name => GetText(nameof(PartyHealthViewPlugIn_Name));

    /// <summary>Gets the text <c>PartyKickHandlerPlugIn_Description</c>.</summary>
    public static string PartyKickHandlerPlugIn_Description => GetText(nameof(PartyKickHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyKickHandlerPlugIn_Name</c>.</summary>
    public static string PartyKickHandlerPlugIn_Name => GetText(nameof(PartyKickHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyListRequestHandlerPlugIn_Description</c>.</summary>
    public static string PartyListRequestHandlerPlugIn_Description => GetText(nameof(PartyListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyListRequestHandlerPlugIn_Name</c>.</summary>
    public static string PartyListRequestHandlerPlugIn_Name => GetText(nameof(PartyListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyMemberRemovedPlugIn_Description</c>.</summary>
    public static string PartyMemberRemovedPlugIn_Description => GetText(nameof(PartyMemberRemovedPlugIn_Description));

    /// <summary>Gets the text <c>PartyMemberRemovedPlugIn_Name</c>.</summary>
    public static string PartyMemberRemovedPlugIn_Name => GetText(nameof(PartyMemberRemovedPlugIn_Name));

    /// <summary>Gets the text <c>PartyRequestHandlerPlugIn_Description</c>.</summary>
    public static string PartyRequestHandlerPlugIn_Description => GetText(nameof(PartyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyRequestHandlerPlugIn_Name</c>.</summary>
    public static string PartyRequestHandlerPlugIn_Name => GetText(nameof(PartyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyResponseHandlerPlugIn_Description</c>.</summary>
    public static string PartyResponseHandlerPlugIn_Description => GetText(nameof(PartyResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyResponseHandlerPlugIn_Name</c>.</summary>
    public static string PartyResponseHandlerPlugIn_Name => GetText(nameof(PartyResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PetAttackViewPlugIn_Description</c>.</summary>
    public static string PetAttackViewPlugIn_Description => GetText(nameof(PetAttackViewPlugIn_Description));

    /// <summary>Gets the text <c>PetAttackViewPlugIn_Name</c>.</summary>
    public static string PetAttackViewPlugIn_Name => GetText(nameof(PetAttackViewPlugIn_Name));

    /// <summary>Gets the text <c>PetBehaviourChangedViewPlugIn_Description</c>.</summary>
    public static string PetBehaviourChangedViewPlugIn_Description => GetText(nameof(PetBehaviourChangedViewPlugIn_Description));

    /// <summary>Gets the text <c>PetBehaviourChangedViewPlugIn_Name</c>.</summary>
    public static string PetBehaviourChangedViewPlugIn_Name => GetText(nameof(PetBehaviourChangedViewPlugIn_Name));

    /// <summary>Gets the text <c>PetCommandRequestHandlerPlugIn_Description</c>.</summary>
    public static string PetCommandRequestHandlerPlugIn_Description => GetText(nameof(PetCommandRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PetCommandRequestHandlerPlugIn_Name</c>.</summary>
    public static string PetCommandRequestHandlerPlugIn_Name => GetText(nameof(PetCommandRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PetInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string PetInfoRequestHandlerPlugIn_Description => GetText(nameof(PetInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PetInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string PetInfoRequestHandlerPlugIn_Name => GetText(nameof(PetInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PetInfoViewPlugIn_Description</c>.</summary>
    public static string PetInfoViewPlugIn_Description => GetText(nameof(PetInfoViewPlugIn_Description));

    /// <summary>Gets the text <c>PetInfoViewPlugIn_Name</c>.</summary>
    public static string PetInfoViewPlugIn_Name => GetText(nameof(PetInfoViewPlugIn_Name));

    /// <summary>Gets the text <c>PickupItemHandlerPlugIn075_Description</c>.</summary>
    public static string PickupItemHandlerPlugIn075_Description => GetText(nameof(PickupItemHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>PickupItemHandlerPlugIn075_Name</c>.</summary>
    public static string PickupItemHandlerPlugIn075_Name => GetText(nameof(PickupItemHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>PickupItemHandlerPlugIn_Description</c>.</summary>
    public static string PickupItemHandlerPlugIn_Description => GetText(nameof(PickupItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PickupItemHandlerPlugIn_Name</c>.</summary>
    public static string PickupItemHandlerPlugIn_Name => GetText(nameof(PickupItemHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PingHandlerPlugIn_Description</c>.</summary>
    public static string PingHandlerPlugIn_Description => GetText(nameof(PingHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PingHandlerPlugIn_Name</c>.</summary>
    public static string PingHandlerPlugIn_Name => GetText(nameof(PingHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PingResponseHandlerPlugIn_Description</c>.</summary>
    public static string PingResponseHandlerPlugIn_Description => GetText(nameof(PingResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PingResponseHandlerPlugIn_Name</c>.</summary>
    public static string PingResponseHandlerPlugIn_Name => GetText(nameof(PingResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerLeftGuildPlugIn_Description</c>.</summary>
    public static string PlayerLeftGuildPlugIn_Description => GetText(nameof(PlayerLeftGuildPlugIn_Description));

    /// <summary>Gets the text <c>PlayerLeftGuildPlugIn_Name</c>.</summary>
    public static string PlayerLeftGuildPlugIn_Name => GetText(nameof(PlayerLeftGuildPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopBuyRequestPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopBuyRequestPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopBuyRequestPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopBuyRequestPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopBuyRequestPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopBuyRequestPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopBuyRequestResultExtendedPlugIn_Description</c>.</summary>
    public static string PlayerShopBuyRequestResultExtendedPlugIn_Description => GetText(nameof(PlayerShopBuyRequestResultExtendedPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopBuyRequestResultExtendedPlugIn_Name</c>.</summary>
    public static string PlayerShopBuyRequestResultExtendedPlugIn_Name => GetText(nameof(PlayerShopBuyRequestResultExtendedPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopBuyRequestResultPlugIn_Description</c>.</summary>
    public static string PlayerShopBuyRequestResultPlugIn_Description => GetText(nameof(PlayerShopBuyRequestResultPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopBuyRequestResultPlugIn_Name</c>.</summary>
    public static string PlayerShopBuyRequestResultPlugIn_Name => GetText(nameof(PlayerShopBuyRequestResultPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopClosePacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopClosePacketHandlerPlugIn_Description => GetText(nameof(PlayerShopClosePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopClosePacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopClosePacketHandlerPlugIn_Name => GetText(nameof(PlayerShopClosePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopClosedPlugIn_Description</c>.</summary>
    public static string PlayerShopClosedPlugIn_Description => GetText(nameof(PlayerShopClosedPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopClosedPlugIn_Name</c>.</summary>
    public static string PlayerShopClosedPlugIn_Name => GetText(nameof(PlayerShopClosedPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopOpenPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopOpenPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopOpenPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopOpenPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopOpenPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopOpenPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopOpenedPlugIn_Description</c>.</summary>
    public static string PlayerShopOpenedPlugIn_Description => GetText(nameof(PlayerShopOpenedPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopOpenedPlugIn_Name</c>.</summary>
    public static string PlayerShopOpenedPlugIn_Name => GetText(nameof(PlayerShopOpenedPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopRequestItemListPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopRequestItemListPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopRequestItemListPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopRequestItemListPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopRequestItemListPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopRequestItemListPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopSetItemPricePacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopSetItemPricePacketHandlerPlugIn_Description => GetText(nameof(PlayerShopSetItemPricePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopSetItemPricePacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopSetItemPricePacketHandlerPlugIn_Name => GetText(nameof(PlayerShopSetItemPricePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestCancelRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestCancelRequestHandlerPlugIn_Description => GetText(nameof(QuestCancelRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestCancelRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestCancelRequestHandlerPlugIn_Name => GetText(nameof(QuestCancelRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestCancelledPlugIn_Description</c>.</summary>
    public static string QuestCancelledPlugIn_Description => GetText(nameof(QuestCancelledPlugIn_Description));

    /// <summary>Gets the text <c>QuestCancelledPlugIn_Name</c>.</summary>
    public static string QuestCancelledPlugIn_Name => GetText(nameof(QuestCancelledPlugIn_Name));

    /// <summary>Gets the text <c>QuestClientActionHandlerPlugIn_Description</c>.</summary>
    public static string QuestClientActionHandlerPlugIn_Description => GetText(nameof(QuestClientActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestClientActionHandlerPlugIn_Name</c>.</summary>
    public static string QuestClientActionHandlerPlugIn_Name => GetText(nameof(QuestClientActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestCompletionRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestCompletionRequestHandlerPlugIn_Description => GetText(nameof(QuestCompletionRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestCompletionRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestCompletionRequestHandlerPlugIn_Name => GetText(nameof(QuestCompletionRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestCompletionResponsePlugIn_Description</c>.</summary>
    public static string QuestCompletionResponsePlugIn_Description => GetText(nameof(QuestCompletionResponsePlugIn_Description));

    /// <summary>Gets the text <c>QuestCompletionResponsePlugIn_Name</c>.</summary>
    public static string QuestCompletionResponsePlugIn_Name => GetText(nameof(QuestCompletionResponsePlugIn_Name));

    /// <summary>Gets the text <c>QuestEventResponsePlugIn_Description</c>.</summary>
    public static string QuestEventResponsePlugIn_Description => GetText(nameof(QuestEventResponsePlugIn_Description));

    /// <summary>Gets the text <c>QuestEventResponsePlugIn_Name</c>.</summary>
    public static string QuestEventResponsePlugIn_Name => GetText(nameof(QuestEventResponsePlugIn_Name));

    /// <summary>Gets the text <c>QuestGroupHandlerPlugIn_Description</c>.</summary>
    public static string QuestGroupHandlerPlugIn_Description => GetText(nameof(QuestGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestGroupHandlerPlugIn_Name</c>.</summary>
    public static string QuestGroupHandlerPlugIn_Name => GetText(nameof(QuestGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestProceedRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestProceedRequestHandlerPlugIn_Description => GetText(nameof(QuestProceedRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestProceedRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestProceedRequestHandlerPlugIn_Name => GetText(nameof(QuestProceedRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestProgressExtendedPlugIn_Description</c>.</summary>
    public static string QuestProgressExtendedPlugIn_Description => GetText(nameof(QuestProgressExtendedPlugIn_Description));

    /// <summary>Gets the text <c>QuestProgressExtendedPlugIn_Name</c>.</summary>
    public static string QuestProgressExtendedPlugIn_Name => GetText(nameof(QuestProgressExtendedPlugIn_Name));

    /// <summary>Gets the text <c>QuestProgressPlugIn_Description</c>.</summary>
    public static string QuestProgressPlugIn_Description => GetText(nameof(QuestProgressPlugIn_Description));

    /// <summary>Gets the text <c>QuestProgressPlugIn_Name</c>.</summary>
    public static string QuestProgressPlugIn_Name => GetText(nameof(QuestProgressPlugIn_Name));

    /// <summary>Gets the text <c>QuestSelectRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestSelectRequestHandlerPlugIn_Description => GetText(nameof(QuestSelectRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestSelectRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestSelectRequestHandlerPlugIn_Name => GetText(nameof(QuestSelectRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStartedPlugIn_Description</c>.</summary>
    public static string QuestStartedPlugIn_Description => GetText(nameof(QuestStartedPlugIn_Description));

    /// <summary>Gets the text <c>QuestStartedPlugIn_Name</c>.</summary>
    public static string QuestStartedPlugIn_Name => GetText(nameof(QuestStartedPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateListLegacyRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateListLegacyRequestHandlerPlugIn_Description => GetText(nameof(QuestStateListLegacyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateListLegacyRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateListLegacyRequestHandlerPlugIn_Name => GetText(nameof(QuestStateListLegacyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateRequestHandlerPlugIn_Description => GetText(nameof(QuestStateRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateRequestHandlerPlugIn_Name => GetText(nameof(QuestStateRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateResponseExtendedPlugIn_Description</c>.</summary>
    public static string QuestStateResponseExtendedPlugIn_Description => GetText(nameof(QuestStateResponseExtendedPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateResponseExtendedPlugIn_Name</c>.</summary>
    public static string QuestStateResponseExtendedPlugIn_Name => GetText(nameof(QuestStateResponseExtendedPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateResponsePlugIn_Description</c>.</summary>
    public static string QuestStateResponsePlugIn_Description => GetText(nameof(QuestStateResponsePlugIn_Description));

    /// <summary>Gets the text <c>QuestStateResponsePlugIn_Name</c>.</summary>
    public static string QuestStateResponsePlugIn_Name => GetText(nameof(QuestStateResponsePlugIn_Name));

    /// <summary>Gets the text <c>QuestStateSetLegacyRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateSetLegacyRequestHandlerPlugIn_Description => GetText(nameof(QuestStateSetLegacyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateSetLegacyRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateSetLegacyRequestHandlerPlugIn_Name => GetText(nameof(QuestStateSetLegacyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStepInfoPlugIn_Description</c>.</summary>
    public static string QuestStepInfoPlugIn_Description => GetText(nameof(QuestStepInfoPlugIn_Description));

    /// <summary>Gets the text <c>QuestStepInfoPlugIn_Name</c>.</summary>
    public static string QuestStepInfoPlugIn_Name => GetText(nameof(QuestStepInfoPlugIn_Name));

    /// <summary>Gets the text <c>RageSkillAttackHandlerPlugIn_Description</c>.</summary>
    public static string RageSkillAttackHandlerPlugIn_Description => GetText(nameof(RageSkillAttackHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RageSkillAttackHandlerPlugIn_Name</c>.</summary>
    public static string RageSkillAttackHandlerPlugIn_Name => GetText(nameof(RageSkillAttackHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RageSkillAttackRequestHandlerPlugIn_Description</c>.</summary>
    public static string RageSkillAttackRequestHandlerPlugIn_Description => GetText(nameof(RageSkillAttackRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RageSkillAttackRequestHandlerPlugIn_Name</c>.</summary>
    public static string RageSkillAttackRequestHandlerPlugIn_Name => GetText(nameof(RageSkillAttackRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RaklionEventViewPlugIn_Description</c>.</summary>
    public static string RaklionEventViewPlugIn_Description => GetText(nameof(RaklionEventViewPlugIn_Description));

    /// <summary>Gets the text <c>RaklionEventViewPlugIn_Name</c>.</summary>
    public static string RaklionEventViewPlugIn_Name => GetText(nameof(RaklionEventViewPlugIn_Name));

    /// <summary>Gets the text <c>RaklionStateInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string RaklionStateInfoRequestHandlerPlugIn_Description => GetText(nameof(RaklionStateInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RaklionStateInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string RaklionStateInfoRequestHandlerPlugIn_Name => GetText(nameof(RaklionStateInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RemoveAllianceGuildHandlerPlugIn_Description</c>.</summary>
    public static string RemoveAllianceGuildHandlerPlugIn_Description => GetText(nameof(RemoveAllianceGuildHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RemoveAllianceGuildHandlerPlugIn_Name</c>.</summary>
    public static string RemoveAllianceGuildHandlerPlugIn_Name => GetText(nameof(RemoveAllianceGuildHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RemoveVaultPinPlugIn_Description</c>.</summary>
    public static string RemoveVaultPinPlugIn_Description => GetText(nameof(RemoveVaultPinPlugIn_Description));

    /// <summary>Gets the text <c>RemoveVaultPinPlugIn_Name</c>.</summary>
    public static string RemoveVaultPinPlugIn_Name => GetText(nameof(RemoveVaultPinPlugIn_Name));

    /// <summary>Gets the text <c>RequestedItemConsumptionFailedExtendedPlugIn_Description</c>.</summary>
    public static string RequestedItemConsumptionFailedExtendedPlugIn_Description => GetText(nameof(RequestedItemConsumptionFailedExtendedPlugIn_Description));

    /// <summary>Gets the text <c>RequestedItemConsumptionFailedExtendedPlugIn_Name</c>.</summary>
    public static string RequestedItemConsumptionFailedExtendedPlugIn_Name => GetText(nameof(RequestedItemConsumptionFailedExtendedPlugIn_Name));

    /// <summary>Gets the text <c>RequestedItemConsumptionFailedPlugIn_Description</c>.</summary>
    public static string RequestedItemConsumptionFailedPlugIn_Description => GetText(nameof(RequestedItemConsumptionFailedPlugIn_Description));

    /// <summary>Gets the text <c>RequestedItemConsumptionFailedPlugIn_Name</c>.</summary>
    public static string RequestedItemConsumptionFailedPlugIn_Name => GetText(nameof(RequestedItemConsumptionFailedPlugIn_Name));

    /// <summary>Gets the text <c>RequestedTradeMoneyHasBeenSetPlugIn_Description</c>.</summary>
    public static string RequestedTradeMoneyHasBeenSetPlugIn_Description => GetText(nameof(RequestedTradeMoneyHasBeenSetPlugIn_Description));

    /// <summary>Gets the text <c>RequestedTradeMoneyHasBeenSetPlugIn_Name</c>.</summary>
    public static string RequestedTradeMoneyHasBeenSetPlugIn_Name => GetText(nameof(RequestedTradeMoneyHasBeenSetPlugIn_Name));

    /// <summary>Gets the text <c>RespawnAfterDeathExtendedPlugIn_Description</c>.</summary>
    public static string RespawnAfterDeathExtendedPlugIn_Description => GetText(nameof(RespawnAfterDeathExtendedPlugIn_Description));

    /// <summary>Gets the text <c>RespawnAfterDeathExtendedPlugIn_Name</c>.</summary>
    public static string RespawnAfterDeathExtendedPlugIn_Name => GetText(nameof(RespawnAfterDeathExtendedPlugIn_Name));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn075_Description</c>.</summary>
    public static string RespawnAfterDeathPlugIn075_Description => GetText(nameof(RespawnAfterDeathPlugIn075_Description));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn075_Name</c>.</summary>
    public static string RespawnAfterDeathPlugIn075_Name => GetText(nameof(RespawnAfterDeathPlugIn075_Name));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn095_Description</c>.</summary>
    public static string RespawnAfterDeathPlugIn095_Description => GetText(nameof(RespawnAfterDeathPlugIn095_Description));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn095_Name</c>.</summary>
    public static string RespawnAfterDeathPlugIn095_Name => GetText(nameof(RespawnAfterDeathPlugIn095_Name));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn_Description</c>.</summary>
    public static string RespawnAfterDeathPlugIn_Description => GetText(nameof(RespawnAfterDeathPlugIn_Description));

    /// <summary>Gets the text <c>RespawnAfterDeathPlugIn_Name</c>.</summary>
    public static string RespawnAfterDeathPlugIn_Name => GetText(nameof(RespawnAfterDeathPlugIn_Name));

    /// <summary>Gets the text <c>SellItemToNpcHandlerPlugIn_Description</c>.</summary>
    public static string SellItemToNpcHandlerPlugIn_Description => GetText(nameof(SellItemToNpcHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SellItemToNpcHandlerPlugIn_Name</c>.</summary>
    public static string SellItemToNpcHandlerPlugIn_Name => GetText(nameof(SellItemToNpcHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SetTradeMoneyPlugIn_Description</c>.</summary>
    public static string SetTradeMoneyPlugIn_Description => GetText(nameof(SetTradeMoneyPlugIn_Description));

    /// <summary>Gets the text <c>SetTradeMoneyPlugIn_Name</c>.</summary>
    public static string SetTradeMoneyPlugIn_Name => GetText(nameof(SetTradeMoneyPlugIn_Name));

    /// <summary>Gets the text <c>SetVaultPinPlugIn_Description</c>.</summary>
    public static string SetVaultPinPlugIn_Description => GetText(nameof(SetVaultPinPlugIn_Description));

    /// <summary>Gets the text <c>SetVaultPinPlugIn_Name</c>.</summary>
    public static string SetVaultPinPlugIn_Name => GetText(nameof(SetVaultPinPlugIn_Name));

    /// <summary>Gets the text <c>ShowAllianceListPlugIn_Description</c>.</summary>
    public static string ShowAllianceListPlugIn_Description => GetText(nameof(ShowAllianceListPlugIn_Description));

    /// <summary>Gets the text <c>ShowAllianceListPlugIn_Name</c>.</summary>
    public static string ShowAllianceListPlugIn_Name => GetText(nameof(ShowAllianceListPlugIn_Name));

    /// <summary>Gets the text <c>ShowAnimationPlugIn075_Description</c>.</summary>
    public static string ShowAnimationPlugIn075_Description => GetText(nameof(ShowAnimationPlugIn075_Description));

    /// <summary>Gets the text <c>ShowAnimationPlugIn075_Name</c>.</summary>
    public static string ShowAnimationPlugIn075_Name => GetText(nameof(ShowAnimationPlugIn075_Name));

    /// <summary>Gets the text <c>ShowAnimationPlugIn_Description</c>.</summary>
    public static string ShowAnimationPlugIn_Description => GetText(nameof(ShowAnimationPlugIn_Description));

    /// <summary>Gets the text <c>ShowAnimationPlugIn_Name</c>.</summary>
    public static string ShowAnimationPlugIn_Name => GetText(nameof(ShowAnimationPlugIn_Name));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn075_Description</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn075_Description => GetText(nameof(ShowAreaSkillAnimationPlugIn075_Description));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn075_Name</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn075_Name => GetText(nameof(ShowAreaSkillAnimationPlugIn075_Name));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn095_Description</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn095_Description => GetText(nameof(ShowAreaSkillAnimationPlugIn095_Description));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn095_Name</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn095_Name => GetText(nameof(ShowAreaSkillAnimationPlugIn095_Name));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn_Description</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn_Description => GetText(nameof(ShowAreaSkillAnimationPlugIn_Description));

    /// <summary>Gets the text <c>ShowAreaSkillAnimationPlugIn_Name</c>.</summary>
    public static string ShowAreaSkillAnimationPlugIn_Name => GetText(nameof(ShowAreaSkillAnimationPlugIn_Name));

    /// <summary>Gets the text <c>ShowAvailableQuestsPlugIn_Description</c>.</summary>
    public static string ShowAvailableQuestsPlugIn_Description => GetText(nameof(ShowAvailableQuestsPlugIn_Description));

    /// <summary>Gets the text <c>ShowAvailableQuestsPlugIn_Name</c>.</summary>
    public static string ShowAvailableQuestsPlugIn_Name => GetText(nameof(ShowAvailableQuestsPlugIn_Name));

    /// <summary>Gets the text <c>ShowChainLightningPlugIn_Description</c>.</summary>
    public static string ShowChainLightningPlugIn_Description => GetText(nameof(ShowChainLightningPlugIn_Description));

    /// <summary>Gets the text <c>ShowChainLightningPlugIn_Name</c>.</summary>
    public static string ShowChainLightningPlugIn_Name => GetText(nameof(ShowChainLightningPlugIn_Name));

    /// <summary>Gets the text <c>ShowCharacterCreationFailedPlugIn_Description</c>.</summary>
    public static string ShowCharacterCreationFailedPlugIn_Description => GetText(nameof(ShowCharacterCreationFailedPlugIn_Description));

    /// <summary>Gets the text <c>ShowCharacterCreationFailedPlugIn_Name</c>.</summary>
    public static string ShowCharacterCreationFailedPlugIn_Name => GetText(nameof(ShowCharacterCreationFailedPlugIn_Name));

    /// <summary>Gets the text <c>ShowCharacterDeleteResponsePlugIn_Description</c>.</summary>
    public static string ShowCharacterDeleteResponsePlugIn_Description => GetText(nameof(ShowCharacterDeleteResponsePlugIn_Description));

    /// <summary>Gets the text <c>ShowCharacterDeleteResponsePlugIn_Name</c>.</summary>
    public static string ShowCharacterDeleteResponsePlugIn_Name => GetText(nameof(ShowCharacterDeleteResponsePlugIn_Name));

    /// <summary>Gets the text <c>ShowCharacterListExtendedPlugIn_Description</c>.</summary>
    public static string ShowCharacterListExtendedPlugIn_Description => GetText(nameof(ShowCharacterListExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowCharacterListExtendedPlugIn_Name</c>.</summary>
    public static string ShowCharacterListExtendedPlugIn_Name => GetText(nameof(ShowCharacterListExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn075_Description</c>.</summary>
    public static string ShowCharacterListPlugIn075_Description => GetText(nameof(ShowCharacterListPlugIn075_Description));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn075_Name</c>.</summary>
    public static string ShowCharacterListPlugIn075_Name => GetText(nameof(ShowCharacterListPlugIn075_Name));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn095_Description</c>.</summary>
    public static string ShowCharacterListPlugIn095_Description => GetText(nameof(ShowCharacterListPlugIn095_Description));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn095_Name</c>.</summary>
    public static string ShowCharacterListPlugIn095_Name => GetText(nameof(ShowCharacterListPlugIn095_Name));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn_Description</c>.</summary>
    public static string ShowCharacterListPlugIn_Description => GetText(nameof(ShowCharacterListPlugIn_Description));

    /// <summary>Gets the text <c>ShowCharacterListPlugIn_Name</c>.</summary>
    public static string ShowCharacterListPlugIn_Name => GetText(nameof(ShowCharacterListPlugIn_Name));

    /// <summary>Gets the text <c>ShowCreatedCharacterPlugIn_Description</c>.</summary>
    public static string ShowCreatedCharacterPlugIn_Description => GetText(nameof(ShowCreatedCharacterPlugIn_Description));

    /// <summary>Gets the text <c>ShowCreatedCharacterPlugIn_Name</c>.</summary>
    public static string ShowCreatedCharacterPlugIn_Name => GetText(nameof(ShowCreatedCharacterPlugIn_Name));

    /// <summary>Gets the text <c>ShowDialogPlugIn_Description</c>.</summary>
    public static string ShowDialogPlugIn_Description => GetText(nameof(ShowDialogPlugIn_Description));

    /// <summary>Gets the text <c>ShowDialogPlugIn_Name</c>.</summary>
    public static string ShowDialogPlugIn_Name => GetText(nameof(ShowDialogPlugIn_Name));

    /// <summary>Gets the text <c>ShowDroppedItemsPlugIn_Description</c>.</summary>
    public static string ShowDroppedItemsPlugIn_Description => GetText(nameof(ShowDroppedItemsPlugIn_Description));

    /// <summary>Gets the text <c>ShowDroppedItemsPlugIn_Name</c>.</summary>
    public static string ShowDroppedItemsPlugIn_Name => GetText(nameof(ShowDroppedItemsPlugIn_Name));

    /// <summary>Gets the text <c>ShowDuelRequestPlugIn_Description</c>.</summary>
    public static string ShowDuelRequestPlugIn_Description => GetText(nameof(ShowDuelRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowDuelRequestPlugIn_Name</c>.</summary>
    public static string ShowDuelRequestPlugIn_Name => GetText(nameof(ShowDuelRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowDuelRequestResultPlugIn_Description</c>.</summary>
    public static string ShowDuelRequestResultPlugIn_Description => GetText(nameof(ShowDuelRequestResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowDuelRequestResultPlugIn_Name</c>.</summary>
    public static string ShowDuelRequestResultPlugIn_Name => GetText(nameof(ShowDuelRequestResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowDuelScoreUpdatePlugIn_Description</c>.</summary>
    public static string ShowDuelScoreUpdatePlugIn_Description => GetText(nameof(ShowDuelScoreUpdatePlugIn_Description));

    /// <summary>Gets the text <c>ShowDuelScoreUpdatePlugIn_Name</c>.</summary>
    public static string ShowDuelScoreUpdatePlugIn_Name => GetText(nameof(ShowDuelScoreUpdatePlugIn_Name));

    /// <summary>Gets the text <c>ShowEffectPlugIn_Description</c>.</summary>
    public static string ShowEffectPlugIn_Description => GetText(nameof(ShowEffectPlugIn_Description));

    /// <summary>Gets the text <c>ShowEffectPlugIn_Name</c>.</summary>
    public static string ShowEffectPlugIn_Name => GetText(nameof(ShowEffectPlugIn_Name));

    /// <summary>Gets the text <c>ShowFriendInvitationResultPlugIn_Description</c>.</summary>
    public static string ShowFriendInvitationResultPlugIn_Description => GetText(nameof(ShowFriendInvitationResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowFriendInvitationResultPlugIn_Name</c>.</summary>
    public static string ShowFriendInvitationResultPlugIn_Name => GetText(nameof(ShowFriendInvitationResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowFriendRequestPlugIn_Description</c>.</summary>
    public static string ShowFriendRequestPlugIn_Description => GetText(nameof(ShowFriendRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowFriendRequestPlugIn_Name</c>.</summary>
    public static string ShowFriendRequestPlugIn_Name => GetText(nameof(ShowFriendRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildCreateResultPlugIn_Description</c>.</summary>
    public static string ShowGuildCreateResultPlugIn_Description => GetText(nameof(ShowGuildCreateResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildCreateResultPlugIn_Name</c>.</summary>
    public static string ShowGuildCreateResultPlugIn_Name => GetText(nameof(ShowGuildCreateResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildCreationDialogPlugIn_Description</c>.</summary>
    public static string ShowGuildCreationDialogPlugIn_Description => GetText(nameof(ShowGuildCreationDialogPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildCreationDialogPlugIn_Name</c>.</summary>
    public static string ShowGuildCreationDialogPlugIn_Name => GetText(nameof(ShowGuildCreationDialogPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildInfoPlugIn_Description</c>.</summary>
    public static string ShowGuildInfoPlugIn_Description => GetText(nameof(ShowGuildInfoPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildInfoPlugIn_Name</c>.</summary>
    public static string ShowGuildInfoPlugIn_Name => GetText(nameof(ShowGuildInfoPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildJoinRequestPlugIn_Description</c>.</summary>
    public static string ShowGuildJoinRequestPlugIn_Description => GetText(nameof(ShowGuildJoinRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildJoinRequestPlugIn_Name</c>.</summary>
    public static string ShowGuildJoinRequestPlugIn_Name => GetText(nameof(ShowGuildJoinRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildListPlugIn075_Description</c>.</summary>
    public static string ShowGuildListPlugIn075_Description => GetText(nameof(ShowGuildListPlugIn075_Description));

    /// <summary>Gets the text <c>ShowGuildListPlugIn075_Name</c>.</summary>
    public static string ShowGuildListPlugIn075_Name => GetText(nameof(ShowGuildListPlugIn075_Name));

    /// <summary>Gets the text <c>ShowGuildListPlugIn_Description</c>.</summary>
    public static string ShowGuildListPlugIn_Description => GetText(nameof(ShowGuildListPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildListPlugIn_Name</c>.</summary>
    public static string ShowGuildListPlugIn_Name => GetText(nameof(ShowGuildListPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildMasterDialogPlugIn_Description</c>.</summary>
    public static string ShowGuildMasterDialogPlugIn_Description => GetText(nameof(ShowGuildMasterDialogPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildMasterDialogPlugIn_Name</c>.</summary>
    public static string ShowGuildMasterDialogPlugIn_Name => GetText(nameof(ShowGuildMasterDialogPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildRelationshipChangeResultPlugIn_Description</c>.</summary>
    public static string ShowGuildRelationshipChangeResultPlugIn_Description => GetText(nameof(ShowGuildRelationshipChangeResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildRelationshipChangeResultPlugIn_Name</c>.</summary>
    public static string ShowGuildRelationshipChangeResultPlugIn_Name => GetText(nameof(ShowGuildRelationshipChangeResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildRelationshipRequestPlugIn_Description</c>.</summary>
    public static string ShowGuildRelationshipRequestPlugIn_Description => GetText(nameof(ShowGuildRelationshipRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildRelationshipRequestPlugIn_Name</c>.</summary>
    public static string ShowGuildRelationshipRequestPlugIn_Name => GetText(nameof(ShowGuildRelationshipRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildWarDeclaredPlugIn_Description</c>.</summary>
    public static string ShowGuildWarDeclaredPlugIn_Description => GetText(nameof(ShowGuildWarDeclaredPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildWarDeclaredPlugIn_Name</c>.</summary>
    public static string ShowGuildWarDeclaredPlugIn_Name => GetText(nameof(ShowGuildWarDeclaredPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildWarRequestPlugIn_Description</c>.</summary>
    public static string ShowGuildWarRequestPlugIn_Description => GetText(nameof(ShowGuildWarRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildWarRequestPlugIn_Name</c>.</summary>
    public static string ShowGuildWarRequestPlugIn_Name => GetText(nameof(ShowGuildWarRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowGuildWarResultPlugIn_Description</c>.</summary>
    public static string ShowGuildWarResultPlugIn_Description => GetText(nameof(ShowGuildWarResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowGuildWarResultPlugIn_Name</c>.</summary>
    public static string ShowGuildWarResultPlugIn_Name => GetText(nameof(ShowGuildWarResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowHitExtendedPlugIn_Description</c>.</summary>
    public static string ShowHitExtendedPlugIn_Description => GetText(nameof(ShowHitExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowHitExtendedPlugIn_Name</c>.</summary>
    public static string ShowHitExtendedPlugIn_Name => GetText(nameof(ShowHitExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowHitPlugIn_Description</c>.</summary>
    public static string ShowHitPlugIn_Description => GetText(nameof(ShowHitPlugIn_Description));

    /// <summary>Gets the text <c>ShowHitPlugIn_Name</c>.</summary>
    public static string ShowHitPlugIn_Name => GetText(nameof(ShowHitPlugIn_Name));

    /// <summary>Gets the text <c>ShowItemCraftingPreviewExtendedPlugIn_Description</c>.</summary>
    public static string ShowItemCraftingPreviewExtendedPlugIn_Description => GetText(nameof(ShowItemCraftingPreviewExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowItemCraftingPreviewExtendedPlugIn_Name</c>.</summary>
    public static string ShowItemCraftingPreviewExtendedPlugIn_Name => GetText(nameof(ShowItemCraftingPreviewExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowItemCraftingResultPlugIn_Description</c>.</summary>
    public static string ShowItemCraftingResultPlugIn_Description => GetText(nameof(ShowItemCraftingResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowItemCraftingResultPlugIn_Name</c>.</summary>
    public static string ShowItemCraftingResultPlugIn_Name => GetText(nameof(ShowItemCraftingResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowItemDropEffectPlugIn_Description</c>.</summary>
    public static string ShowItemDropEffectPlugIn_Description => GetText(nameof(ShowItemDropEffectPlugIn_Description));

    /// <summary>Gets the text <c>ShowItemDropEffectPlugIn_Name</c>.</summary>
    public static string ShowItemDropEffectPlugIn_Name => GetText(nameof(ShowItemDropEffectPlugIn_Name));

    /// <summary>Gets the text <c>ShowLetterExtendedPlugIn_Description</c>.</summary>
    public static string ShowLetterExtendedPlugIn_Description => GetText(nameof(ShowLetterExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowLetterExtendedPlugIn_Name</c>.</summary>
    public static string ShowLetterExtendedPlugIn_Name => GetText(nameof(ShowLetterExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowLetterPlugIn_Description</c>.</summary>
    public static string ShowLetterPlugIn_Description => GetText(nameof(ShowLetterPlugIn_Description));

    /// <summary>Gets the text <c>ShowLetterPlugIn_Name</c>.</summary>
    public static string ShowLetterPlugIn_Name => GetText(nameof(ShowLetterPlugIn_Name));

    /// <summary>Gets the text <c>ShowLoginResultPlugIn_Description</c>.</summary>
    public static string ShowLoginResultPlugIn_Description => GetText(nameof(ShowLoginResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowLoginResultPlugIn_Name</c>.</summary>
    public static string ShowLoginResultPlugIn_Name => GetText(nameof(ShowLoginResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowLoginWindowPlugIn_Description</c>.</summary>
    public static string ShowLoginWindowPlugIn_Description => GetText(nameof(ShowLoginWindowPlugIn_Description));

    /// <summary>Gets the text <c>ShowLoginWindowPlugIn_Name</c>.</summary>
    public static string ShowLoginWindowPlugIn_Name => GetText(nameof(ShowLoginWindowPlugIn_Name));

    /// <summary>Gets the text <c>ShowMerchantStoreItemListPlugIn_Description</c>.</summary>
    public static string ShowMerchantStoreItemListPlugIn_Description => GetText(nameof(ShowMerchantStoreItemListPlugIn_Description));

    /// <summary>Gets the text <c>ShowMerchantStoreItemListPlugIn_Name</c>.</summary>
    public static string ShowMerchantStoreItemListPlugIn_Name => GetText(nameof(ShowMerchantStoreItemListPlugIn_Name));

    /// <summary>Gets the text <c>ShowMessageOfObjectPlugIn_Description</c>.</summary>
    public static string ShowMessageOfObjectPlugIn_Description => GetText(nameof(ShowMessageOfObjectPlugIn_Description));

    /// <summary>Gets the text <c>ShowMessageOfObjectPlugIn_Name</c>.</summary>
    public static string ShowMessageOfObjectPlugIn_Name => GetText(nameof(ShowMessageOfObjectPlugIn_Name));

    /// <summary>Gets the text <c>ShowMessagePlugIn_Description</c>.</summary>
    public static string ShowMessagePlugIn_Description => GetText(nameof(ShowMessagePlugIn_Description));

    /// <summary>Gets the text <c>ShowMessagePlugIn_Name</c>.</summary>
    public static string ShowMessagePlugIn_Name => GetText(nameof(ShowMessagePlugIn_Name));

    /// <summary>Gets the text <c>ShowMiniGameEnterResultViewPlugIn_Description</c>.</summary>
    public static string ShowMiniGameEnterResultViewPlugIn_Description => GetText(nameof(ShowMiniGameEnterResultViewPlugIn_Description));

    /// <summary>Gets the text <c>ShowMiniGameEnterResultViewPlugIn_Name</c>.</summary>
    public static string ShowMiniGameEnterResultViewPlugIn_Name => GetText(nameof(ShowMiniGameEnterResultViewPlugIn_Name));

    /// <summary>Gets the text <c>ShowMiniGameOpeningStateViewPlugIn_Description</c>.</summary>
    public static string ShowMiniGameOpeningStateViewPlugIn_Description => GetText(nameof(ShowMiniGameOpeningStateViewPlugIn_Description));

    /// <summary>Gets the text <c>ShowMiniGameOpeningStateViewPlugIn_Name</c>.</summary>
    public static string ShowMiniGameOpeningStateViewPlugIn_Name => GetText(nameof(ShowMiniGameOpeningStateViewPlugIn_Name));

    /// <summary>Gets the text <c>ShowMoneyDrop075_Description</c>.</summary>
    public static string ShowMoneyDrop075_Description => GetText(nameof(ShowMoneyDrop075_Description));

    /// <summary>Gets the text <c>ShowMoneyDrop075_Name</c>.</summary>
    public static string ShowMoneyDrop075_Name => GetText(nameof(ShowMoneyDrop075_Name));

    /// <summary>Gets the text <c>ShowMoneyDropExtendedPlugIn_Description</c>.</summary>
    public static string ShowMoneyDropExtendedPlugIn_Description => GetText(nameof(ShowMoneyDropExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowMoneyDropExtendedPlugIn_Name</c>.</summary>
    public static string ShowMoneyDropExtendedPlugIn_Name => GetText(nameof(ShowMoneyDropExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowMoneyDropPlugIn_Description</c>.</summary>
    public static string ShowMoneyDropPlugIn_Description => GetText(nameof(ShowMoneyDropPlugIn_Description));

    /// <summary>Gets the text <c>ShowMoneyDropPlugIn_Name</c>.</summary>
    public static string ShowMoneyDropPlugIn_Name => GetText(nameof(ShowMoneyDropPlugIn_Name));

    /// <summary>Gets the text <c>ShowPartyRequestPlugIn_Description</c>.</summary>
    public static string ShowPartyRequestPlugIn_Description => GetText(nameof(ShowPartyRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowPartyRequestPlugIn_Name</c>.</summary>
    public static string ShowPartyRequestPlugIn_Name => GetText(nameof(ShowPartyRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowRageAttackPlugIn_Description</c>.</summary>
    public static string ShowRageAttackPlugIn_Description => GetText(nameof(ShowRageAttackPlugIn_Description));

    /// <summary>Gets the text <c>ShowRageAttackPlugIn_Name</c>.</summary>
    public static string ShowRageAttackPlugIn_Name => GetText(nameof(ShowRageAttackPlugIn_Name));

    /// <summary>Gets the text <c>ShowRageAttackRangePlugIn_Description</c>.</summary>
    public static string ShowRageAttackRangePlugIn_Description => GetText(nameof(ShowRageAttackRangePlugIn_Description));

    /// <summary>Gets the text <c>ShowRageAttackRangePlugIn_Name</c>.</summary>
    public static string ShowRageAttackRangePlugIn_Name => GetText(nameof(ShowRageAttackRangePlugIn_Name));

    /// <summary>Gets the text <c>ShowShopCurrenciesExtendedPlugIn_Description</c>.</summary>
    public static string ShowShopCurrenciesExtendedPlugIn_Description => GetText(nameof(ShowShopCurrenciesExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowShopCurrenciesExtendedPlugIn_Name</c>.</summary>
    public static string ShowShopCurrenciesExtendedPlugIn_Name => GetText(nameof(ShowShopCurrenciesExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowShopItemListExtendedPlugIn_Description</c>.</summary>
    public static string ShowShopItemListExtendedPlugIn_Description => GetText(nameof(ShowShopItemListExtendedPlugIn_Description));

    /// <summary>Gets the text <c>ShowShopItemListExtendedPlugIn_Name</c>.</summary>
    public static string ShowShopItemListExtendedPlugIn_Name => GetText(nameof(ShowShopItemListExtendedPlugIn_Name));

    /// <summary>Gets the text <c>ShowShopItemListPlugIn_Description</c>.</summary>
    public static string ShowShopItemListPlugIn_Description => GetText(nameof(ShowShopItemListPlugIn_Description));

    /// <summary>Gets the text <c>ShowShopItemListPlugIn_Name</c>.</summary>
    public static string ShowShopItemListPlugIn_Name => GetText(nameof(ShowShopItemListPlugIn_Name));

    /// <summary>Gets the text <c>ShowShopsOfPlayersPlugIn_Description</c>.</summary>
    public static string ShowShopsOfPlayersPlugIn_Description => GetText(nameof(ShowShopsOfPlayersPlugIn_Description));

    /// <summary>Gets the text <c>ShowShopsOfPlayersPlugIn_Name</c>.</summary>
    public static string ShowShopsOfPlayersPlugIn_Name => GetText(nameof(ShowShopsOfPlayersPlugIn_Name));

    /// <summary>Gets the text <c>ShowShowGuildWarRequestResultPlugIn_Description</c>.</summary>
    public static string ShowShowGuildWarRequestResultPlugIn_Description => GetText(nameof(ShowShowGuildWarRequestResultPlugIn_Description));

    /// <summary>Gets the text <c>ShowShowGuildWarRequestResultPlugIn_Name</c>.</summary>
    public static string ShowShowGuildWarRequestResultPlugIn_Name => GetText(nameof(ShowShowGuildWarRequestResultPlugIn_Name));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn075_Description</c>.</summary>
    public static string ShowSkillAnimationPlugIn075_Description => GetText(nameof(ShowSkillAnimationPlugIn075_Description));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn075_Name</c>.</summary>
    public static string ShowSkillAnimationPlugIn075_Name => GetText(nameof(ShowSkillAnimationPlugIn075_Name));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn095_Description</c>.</summary>
    public static string ShowSkillAnimationPlugIn095_Description => GetText(nameof(ShowSkillAnimationPlugIn095_Description));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn095_Name</c>.</summary>
    public static string ShowSkillAnimationPlugIn095_Name => GetText(nameof(ShowSkillAnimationPlugIn095_Name));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn_Description</c>.</summary>
    public static string ShowSkillAnimationPlugIn_Description => GetText(nameof(ShowSkillAnimationPlugIn_Description));

    /// <summary>Gets the text <c>ShowSkillAnimationPlugIn_Name</c>.</summary>
    public static string ShowSkillAnimationPlugIn_Name => GetText(nameof(ShowSkillAnimationPlugIn_Name));

    /// <summary>Gets the text <c>ShowTradeRequestAnswerPlugIn_Description</c>.</summary>
    public static string ShowTradeRequestAnswerPlugIn_Description => GetText(nameof(ShowTradeRequestAnswerPlugIn_Description));

    /// <summary>Gets the text <c>ShowTradeRequestAnswerPlugIn_Name</c>.</summary>
    public static string ShowTradeRequestAnswerPlugIn_Name => GetText(nameof(ShowTradeRequestAnswerPlugIn_Name));

    /// <summary>Gets the text <c>ShowTradeRequestPlugIn_Description</c>.</summary>
    public static string ShowTradeRequestPlugIn_Description => GetText(nameof(ShowTradeRequestPlugIn_Description));

    /// <summary>Gets the text <c>ShowTradeRequestPlugIn_Name</c>.</summary>
    public static string ShowTradeRequestPlugIn_Name => GetText(nameof(ShowTradeRequestPlugIn_Name));

    /// <summary>Gets the text <c>ShowVaultLockChangeResponsePlugIn_Description</c>.</summary>
    public static string ShowVaultLockChangeResponsePlugIn_Description => GetText(nameof(ShowVaultLockChangeResponsePlugIn_Description));

    /// <summary>Gets the text <c>ShowVaultLockChangeResponsePlugIn_Name</c>.</summary>
    public static string ShowVaultLockChangeResponsePlugIn_Name => GetText(nameof(ShowVaultLockChangeResponsePlugIn_Name));

    /// <summary>Gets the text <c>ShowVaultPlugIn_Description</c>.</summary>
    public static string ShowVaultPlugIn_Description => GetText(nameof(ShowVaultPlugIn_Description));

    /// <summary>Gets the text <c>ShowVaultPlugIn_Name</c>.</summary>
    public static string ShowVaultPlugIn_Name => GetText(nameof(ShowVaultPlugIn_Name));

    /// <summary>Gets the text <c>SkillListViewPlugIn075_Description</c>.</summary>
    public static string SkillListViewPlugIn075_Description => GetText(nameof(SkillListViewPlugIn075_Description));

    /// <summary>Gets the text <c>SkillListViewPlugIn075_Name</c>.</summary>
    public static string SkillListViewPlugIn075_Name => GetText(nameof(SkillListViewPlugIn075_Name));

    /// <summary>Gets the text <c>SkillListViewPlugIn095_Description</c>.</summary>
    public static string SkillListViewPlugIn095_Description => GetText(nameof(SkillListViewPlugIn095_Description));

    /// <summary>Gets the text <c>SkillListViewPlugIn095_Name</c>.</summary>
    public static string SkillListViewPlugIn095_Name => GetText(nameof(SkillListViewPlugIn095_Name));

    /// <summary>Gets the text <c>SkillListViewPlugIn_Description</c>.</summary>
    public static string SkillListViewPlugIn_Description => GetText(nameof(SkillListViewPlugIn_Description));

    /// <summary>Gets the text <c>SkillListViewPlugIn_Name</c>.</summary>
    public static string SkillListViewPlugIn_Name => GetText(nameof(SkillListViewPlugIn_Name));

    /// <summary>Gets the text <c>SkillStageUpdatePlugInPlugIn_Description</c>.</summary>
    public static string SkillStageUpdatePlugInPlugIn_Description => GetText(nameof(SkillStageUpdatePlugInPlugIn_Description));

    /// <summary>Gets the text <c>SkillStageUpdatePlugInPlugIn_Name</c>.</summary>
    public static string SkillStageUpdatePlugInPlugIn_Name => GetText(nameof(SkillStageUpdatePlugInPlugIn_Name));

    /// <summary>Gets the text <c>StatIncreaseResultExtendedPlugIn_Description</c>.</summary>
    public static string StatIncreaseResultExtendedPlugIn_Description => GetText(nameof(StatIncreaseResultExtendedPlugIn_Description));

    /// <summary>Gets the text <c>StatIncreaseResultExtendedPlugIn_Name</c>.</summary>
    public static string StatIncreaseResultExtendedPlugIn_Name => GetText(nameof(StatIncreaseResultExtendedPlugIn_Name));

    /// <summary>Gets the text <c>StatIncreaseResultPlugIn_Description</c>.</summary>
    public static string StatIncreaseResultPlugIn_Description => GetText(nameof(StatIncreaseResultPlugIn_Description));

    /// <summary>Gets the text <c>StatIncreaseResultPlugIn_Name</c>.</summary>
    public static string StatIncreaseResultPlugIn_Name => GetText(nameof(StatIncreaseResultPlugIn_Name));

    /// <summary>Gets the text <c>StoreHandlerGroupPlugIn_Description</c>.</summary>
    public static string StoreHandlerGroupPlugIn_Description => GetText(nameof(StoreHandlerGroupPlugIn_Description));

    /// <summary>Gets the text <c>StoreHandlerGroupPlugIn_Name</c>.</summary>
    public static string StoreHandlerGroupPlugIn_Name => GetText(nameof(StoreHandlerGroupPlugIn_Name));

    /// <summary>Gets the text <c>TalkNpcHandlerPlugIn075_Description</c>.</summary>
    public static string TalkNpcHandlerPlugIn075_Description => GetText(nameof(TalkNpcHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>TalkNpcHandlerPlugIn075_Name</c>.</summary>
    public static string TalkNpcHandlerPlugIn075_Name => GetText(nameof(TalkNpcHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>TalkNpcHandlerPlugIn_Description</c>.</summary>
    public static string TalkNpcHandlerPlugIn_Description => GetText(nameof(TalkNpcHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TalkNpcHandlerPlugIn_Name</c>.</summary>
    public static string TalkNpcHandlerPlugIn_Name => GetText(nameof(TalkNpcHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn075_Description</c>.</summary>
    public static string TargetedSkillHandlerPlugIn075_Description => GetText(nameof(TargetedSkillHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn075_Name</c>.</summary>
    public static string TargetedSkillHandlerPlugIn075_Name => GetText(nameof(TargetedSkillHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn095_Description</c>.</summary>
    public static string TargetedSkillHandlerPlugIn095_Description => GetText(nameof(TargetedSkillHandlerPlugIn095_Description));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn095_Name</c>.</summary>
    public static string TargetedSkillHandlerPlugIn095_Name => GetText(nameof(TargetedSkillHandlerPlugIn095_Name));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn_Description</c>.</summary>
    public static string TargetedSkillHandlerPlugIn_Description => GetText(nameof(TargetedSkillHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TargetedSkillHandlerPlugIn_Name</c>.</summary>
    public static string TargetedSkillHandlerPlugIn_Name => GetText(nameof(TargetedSkillHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TeleportExtendedPlugIn_Description</c>.</summary>
    public static string TeleportExtendedPlugIn_Description => GetText(nameof(TeleportExtendedPlugIn_Description));

    /// <summary>Gets the text <c>TeleportExtendedPlugIn_Name</c>.</summary>
    public static string TeleportExtendedPlugIn_Name => GetText(nameof(TeleportExtendedPlugIn_Name));

    /// <summary>Gets the text <c>TeleportPlugIn075_Description</c>.</summary>
    public static string TeleportPlugIn075_Description => GetText(nameof(TeleportPlugIn075_Description));

    /// <summary>Gets the text <c>TeleportPlugIn075_Name</c>.</summary>
    public static string TeleportPlugIn075_Name => GetText(nameof(TeleportPlugIn075_Name));

    /// <summary>Gets the text <c>TeleportPlugIn_Description</c>.</summary>
    public static string TeleportPlugIn_Description => GetText(nameof(TeleportPlugIn_Description));

    /// <summary>Gets the text <c>TeleportPlugIn_Name</c>.</summary>
    public static string TeleportPlugIn_Name => GetText(nameof(TeleportPlugIn_Name));

    /// <summary>Gets the text <c>TeleportTargetHandlerPlugIn_Description</c>.</summary>
    public static string TeleportTargetHandlerPlugIn_Description => GetText(nameof(TeleportTargetHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TeleportTargetHandlerPlugIn_Name</c>.</summary>
    public static string TeleportTargetHandlerPlugIn_Name => GetText(nameof(TeleportTargetHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TradeAcceptHandlerPlugIn_Description</c>.</summary>
    public static string TradeAcceptHandlerPlugIn_Description => GetText(nameof(TradeAcceptHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TradeAcceptHandlerPlugIn_Name</c>.</summary>
    public static string TradeAcceptHandlerPlugIn_Name => GetText(nameof(TradeAcceptHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TradeButtonHandlerPlugIn_Description</c>.</summary>
    public static string TradeButtonHandlerPlugIn_Description => GetText(nameof(TradeButtonHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TradeButtonHandlerPlugIn_Name</c>.</summary>
    public static string TradeButtonHandlerPlugIn_Name => GetText(nameof(TradeButtonHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TradeCancelHandlerPlugIn_Description</c>.</summary>
    public static string TradeCancelHandlerPlugIn_Description => GetText(nameof(TradeCancelHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TradeCancelHandlerPlugIn_Name</c>.</summary>
    public static string TradeCancelHandlerPlugIn_Name => GetText(nameof(TradeCancelHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TradeFinishedPlugIn_Description</c>.</summary>
    public static string TradeFinishedPlugIn_Description => GetText(nameof(TradeFinishedPlugIn_Description));

    /// <summary>Gets the text <c>TradeFinishedPlugIn_Name</c>.</summary>
    public static string TradeFinishedPlugIn_Name => GetText(nameof(TradeFinishedPlugIn_Name));

    /// <summary>Gets the text <c>TradeItemAppearPlugIn_Description</c>.</summary>
    public static string TradeItemAppearPlugIn_Description => GetText(nameof(TradeItemAppearPlugIn_Description));

    /// <summary>Gets the text <c>TradeItemAppearPlugIn_Name</c>.</summary>
    public static string TradeItemAppearPlugIn_Name => GetText(nameof(TradeItemAppearPlugIn_Name));

    /// <summary>Gets the text <c>TradeItemDisappearPlugIn_Description</c>.</summary>
    public static string TradeItemDisappearPlugIn_Description => GetText(nameof(TradeItemDisappearPlugIn_Description));

    /// <summary>Gets the text <c>TradeItemDisappearPlugIn_Name</c>.</summary>
    public static string TradeItemDisappearPlugIn_Name => GetText(nameof(TradeItemDisappearPlugIn_Name));

    /// <summary>Gets the text <c>TradeMoneyHandlerPlugIn_Description</c>.</summary>
    public static string TradeMoneyHandlerPlugIn_Description => GetText(nameof(TradeMoneyHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TradeMoneyHandlerPlugIn_Name</c>.</summary>
    public static string TradeMoneyHandlerPlugIn_Name => GetText(nameof(TradeMoneyHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TradeRequestHandlerPlugIn_Description</c>.</summary>
    public static string TradeRequestHandlerPlugIn_Description => GetText(nameof(TradeRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TradeRequestHandlerPlugIn_Name</c>.</summary>
    public static string TradeRequestHandlerPlugIn_Name => GetText(nameof(TradeRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>UnlockVaultPlugIn_Description</c>.</summary>
    public static string UnlockVaultPlugIn_Description => GetText(nameof(UnlockVaultPlugIn_Description));

    /// <summary>Gets the text <c>UnlockVaultPlugIn_Name</c>.</summary>
    public static string UnlockVaultPlugIn_Name => GetText(nameof(UnlockVaultPlugIn_Name));

    /// <summary>Gets the text <c>UpdateCharacterBaseStatsExtendedPlugIn_Description</c>.</summary>
    public static string UpdateCharacterBaseStatsExtendedPlugIn_Description => GetText(nameof(UpdateCharacterBaseStatsExtendedPlugIn_Description));

    /// <summary>Gets the text <c>UpdateCharacterBaseStatsExtendedPlugIn_Name</c>.</summary>
    public static string UpdateCharacterBaseStatsExtendedPlugIn_Name => GetText(nameof(UpdateCharacterBaseStatsExtendedPlugIn_Name));

    /// <summary>Gets the text <c>UpdateCharacterHeroStatePlugIn_Description</c>.</summary>
    public static string UpdateCharacterHeroStatePlugIn_Description => GetText(nameof(UpdateCharacterHeroStatePlugIn_Description));

    /// <summary>Gets the text <c>UpdateCharacterHeroStatePlugIn_Name</c>.</summary>
    public static string UpdateCharacterHeroStatePlugIn_Name => GetText(nameof(UpdateCharacterHeroStatePlugIn_Name));

    /// <summary>Gets the text <c>UpdateCharacterStatsExtendedPlugIn_Description</c>.</summary>
    public static string UpdateCharacterStatsExtendedPlugIn_Description => GetText(nameof(UpdateCharacterStatsExtendedPlugIn_Description));

    /// <summary>Gets the text <c>UpdateCharacterStatsExtendedPlugIn_Name</c>.</summary>
    public static string UpdateCharacterStatsExtendedPlugIn_Name => GetText(nameof(UpdateCharacterStatsExtendedPlugIn_Name));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn075_Description</c>.</summary>
    public static string UpdateCharacterStatsPlugIn075_Description => GetText(nameof(UpdateCharacterStatsPlugIn075_Description));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn075_Name</c>.</summary>
    public static string UpdateCharacterStatsPlugIn075_Name => GetText(nameof(UpdateCharacterStatsPlugIn075_Name));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn097_Description</c>.</summary>
    public static string UpdateCharacterStatsPlugIn097_Description => GetText(nameof(UpdateCharacterStatsPlugIn097_Description));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn097_Name</c>.</summary>
    public static string UpdateCharacterStatsPlugIn097_Name => GetText(nameof(UpdateCharacterStatsPlugIn097_Name));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn_Description</c>.</summary>
    public static string UpdateCharacterStatsPlugIn_Description => GetText(nameof(UpdateCharacterStatsPlugIn_Description));

    /// <summary>Gets the text <c>UpdateCharacterStatsPlugIn_Name</c>.</summary>
    public static string UpdateCharacterStatsPlugIn_Name => GetText(nameof(UpdateCharacterStatsPlugIn_Name));

    /// <summary>Gets the text <c>UpdateInventoryListPlugIn_Description</c>.</summary>
    public static string UpdateInventoryListPlugIn_Description => GetText(nameof(UpdateInventoryListPlugIn_Description));

    /// <summary>Gets the text <c>UpdateInventoryListPlugIn_Name</c>.</summary>
    public static string UpdateInventoryListPlugIn_Name => GetText(nameof(UpdateInventoryListPlugIn_Name));

    /// <summary>Gets the text <c>UpdateLevelExtendedPlugIn_Description</c>.</summary>
    public static string UpdateLevelExtendedPlugIn_Description => GetText(nameof(UpdateLevelExtendedPlugIn_Description));

    /// <summary>Gets the text <c>UpdateLevelExtendedPlugIn_Name</c>.</summary>
    public static string UpdateLevelExtendedPlugIn_Name => GetText(nameof(UpdateLevelExtendedPlugIn_Name));

    /// <summary>Gets the text <c>UpdateLevelPlugIn_Description</c>.</summary>
    public static string UpdateLevelPlugIn_Description => GetText(nameof(UpdateLevelPlugIn_Description));

    /// <summary>Gets the text <c>UpdateLevelPlugIn_Name</c>.</summary>
    public static string UpdateLevelPlugIn_Name => GetText(nameof(UpdateLevelPlugIn_Name));

    /// <summary>Gets the text <c>UpdateMasterSkillsPlugIn_Description</c>.</summary>
    public static string UpdateMasterSkillsPlugIn_Description => GetText(nameof(UpdateMasterSkillsPlugIn_Description));

    /// <summary>Gets the text <c>UpdateMasterSkillsPlugIn_Name</c>.</summary>
    public static string UpdateMasterSkillsPlugIn_Name => GetText(nameof(UpdateMasterSkillsPlugIn_Name));

    /// <summary>Gets the text <c>UpdateMasterStatsExtendedPlugIn_Description</c>.</summary>
    public static string UpdateMasterStatsExtendedPlugIn_Description => GetText(nameof(UpdateMasterStatsExtendedPlugIn_Description));

    /// <summary>Gets the text <c>UpdateMasterStatsExtendedPlugIn_Name</c>.</summary>
    public static string UpdateMasterStatsExtendedPlugIn_Name => GetText(nameof(UpdateMasterStatsExtendedPlugIn_Name));

    /// <summary>Gets the text <c>UpdateMasterStatsPlugIn_Description</c>.</summary>
    public static string UpdateMasterStatsPlugIn_Description => GetText(nameof(UpdateMasterStatsPlugIn_Description));

    /// <summary>Gets the text <c>UpdateMasterStatsPlugIn_Name</c>.</summary>
    public static string UpdateMasterStatsPlugIn_Name => GetText(nameof(UpdateMasterStatsPlugIn_Name));

    /// <summary>Gets the text <c>UpdateMiniGameStateViewViewPlugIn_Description</c>.</summary>
    public static string UpdateMiniGameStateViewViewPlugIn_Description => GetText(nameof(UpdateMiniGameStateViewViewPlugIn_Description));

    /// <summary>Gets the text <c>UpdateMiniGameStateViewViewPlugIn_Name</c>.</summary>
    public static string UpdateMiniGameStateViewViewPlugIn_Name => GetText(nameof(UpdateMiniGameStateViewViewPlugIn_Name));

    /// <summary>Gets the text <c>UpdateMoneyPlugIn_Description</c>.</summary>
    public static string UpdateMoneyPlugIn_Description => GetText(nameof(UpdateMoneyPlugIn_Description));

    /// <summary>Gets the text <c>UpdateMoneyPlugIn_Name</c>.</summary>
    public static string UpdateMoneyPlugIn_Name => GetText(nameof(UpdateMoneyPlugIn_Name));

    /// <summary>Gets the text <c>UpdatePartyListPlugIn075_Description</c>.</summary>
    public static string UpdatePartyListPlugIn075_Description => GetText(nameof(UpdatePartyListPlugIn075_Description));

    /// <summary>Gets the text <c>UpdatePartyListPlugIn075_Name</c>.</summary>
    public static string UpdatePartyListPlugIn075_Name => GetText(nameof(UpdatePartyListPlugIn075_Name));

    /// <summary>Gets the text <c>UpdatePartyListPlugIn_Description</c>.</summary>
    public static string UpdatePartyListPlugIn_Description => GetText(nameof(UpdatePartyListPlugIn_Description));

    /// <summary>Gets the text <c>UpdatePartyListPlugIn_Name</c>.</summary>
    public static string UpdatePartyListPlugIn_Name => GetText(nameof(UpdatePartyListPlugIn_Name));

    /// <summary>Gets the text <c>UpdateRotationPlugIn_Description</c>.</summary>
    public static string UpdateRotationPlugIn_Description => GetText(nameof(UpdateRotationPlugIn_Description));

    /// <summary>Gets the text <c>UpdateRotationPlugIn_Name</c>.</summary>
    public static string UpdateRotationPlugIn_Name => GetText(nameof(UpdateRotationPlugIn_Name));

    /// <summary>Gets the text <c>UpdateStatsExtendedPlugIn_Description</c>.</summary>
    public static string UpdateStatsExtendedPlugIn_Description => GetText(nameof(UpdateStatsExtendedPlugIn_Description));

    /// <summary>Gets the text <c>UpdateStatsExtendedPlugIn_Name</c>.</summary>
    public static string UpdateStatsExtendedPlugIn_Name => GetText(nameof(UpdateStatsExtendedPlugIn_Name));

    /// <summary>Gets the text <c>UpdateStatsPlugIn_Description</c>.</summary>
    public static string UpdateStatsPlugIn_Description => GetText(nameof(UpdateStatsPlugIn_Description));

    /// <summary>Gets the text <c>UpdateStatsPlugIn_Name</c>.</summary>
    public static string UpdateStatsPlugIn_Name => GetText(nameof(UpdateStatsPlugIn_Name));

    /// <summary>Gets the text <c>UpdateVaultMoneyPlugIn_Description</c>.</summary>
    public static string UpdateVaultMoneyPlugIn_Description => GetText(nameof(UpdateVaultMoneyPlugIn_Description));

    /// <summary>Gets the text <c>UpdateVaultMoneyPlugIn_Name</c>.</summary>
    public static string UpdateVaultMoneyPlugIn_Name => GetText(nameof(UpdateVaultMoneyPlugIn_Name));

    /// <summary>Gets the text <c>UpdateVaultStatePlugIn_Description</c>.</summary>
    public static string UpdateVaultStatePlugIn_Description => GetText(nameof(UpdateVaultStatePlugIn_Description));

    /// <summary>Gets the text <c>UpdateVaultStatePlugIn_Name</c>.</summary>
    public static string UpdateVaultStatePlugIn_Name => GetText(nameof(UpdateVaultStatePlugIn_Name));

    /// <summary>Gets the text <c>VaultCloseHandlerPlugIn_Description</c>.</summary>
    public static string VaultCloseHandlerPlugIn_Description => GetText(nameof(VaultCloseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>VaultCloseHandlerPlugIn_Name</c>.</summary>
    public static string VaultCloseHandlerPlugIn_Name => GetText(nameof(VaultCloseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>VaultLockGroupPlugIn_Description</c>.</summary>
    public static string VaultLockGroupPlugIn_Description => GetText(nameof(VaultLockGroupPlugIn_Description));

    /// <summary>Gets the text <c>VaultLockGroupPlugIn_Name</c>.</summary>
    public static string VaultLockGroupPlugIn_Name => GetText(nameof(VaultLockGroupPlugIn_Name));

    /// <summary>Gets the text <c>VaultMoneyHandlerPlugIn_Description</c>.</summary>
    public static string VaultMoneyHandlerPlugIn_Description => GetText(nameof(VaultMoneyHandlerPlugIn_Description));

    /// <summary>Gets the text <c>VaultMoneyHandlerPlugIn_Name</c>.</summary>
    public static string VaultMoneyHandlerPlugIn_Name => GetText(nameof(VaultMoneyHandlerPlugIn_Name));

    /// <summary>Gets the text <c>WarpGateHandler075PlugIn_Description</c>.</summary>
    public static string WarpGateHandler075PlugIn_Description => GetText(nameof(WarpGateHandler075PlugIn_Description));

    /// <summary>Gets the text <c>WarpGateHandler075PlugIn_Name</c>.</summary>
    public static string WarpGateHandler075PlugIn_Name => GetText(nameof(WarpGateHandler075PlugIn_Name));

    /// <summary>Gets the text <c>WarpGateHandlerPlugIn_Description</c>.</summary>
    public static string WarpGateHandlerPlugIn_Description => GetText(nameof(WarpGateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>WarpGateHandlerPlugIn_Name</c>.</summary>
    public static string WarpGateHandlerPlugIn_Name => GetText(nameof(WarpGateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>WarpHandlerPlugIn_Description</c>.</summary>
    public static string WarpHandlerPlugIn_Description => GetText(nameof(WarpHandlerPlugIn_Description));

    /// <summary>Gets the text <c>WarpHandlerPlugIn_Name</c>.</summary>
    public static string WarpHandlerPlugIn_Name => GetText(nameof(WarpHandlerPlugIn_Name));

    /// <summary>Gets the text <c>WeatherStatusUpdatePlugIn_Description</c>.</summary>
    public static string WeatherStatusUpdatePlugIn_Description => GetText(nameof(WeatherStatusUpdatePlugIn_Description));

    /// <summary>Gets the text <c>WeatherStatusUpdatePlugIn_Name</c>.</summary>
    public static string WeatherStatusUpdatePlugIn_Name => GetText(nameof(WeatherStatusUpdatePlugIn_Name));

    /// <summary>Gets the text <c>WhisperedChatMessageHandlerPlugIn_Description</c>.</summary>
    public static string WhisperedChatMessageHandlerPlugIn_Description => GetText(nameof(WhisperedChatMessageHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PeriodItemInfoPlugIn_Description</c>.</summary>
    public static string PeriodItemInfoPlugIn_Description => GetText(nameof(PeriodItemInfoPlugIn_Description));

    /// <summary>Gets the text <c>PeriodItemInfoPlugIn_Name</c>.</summary>
    public static string PeriodItemInfoPlugIn_Name => GetText(nameof(PeriodItemInfoPlugIn_Name));

    /// <summary>Gets the text <c>WhisperedChatMessageHandlerPlugIn_Name</c>.</summary>
    public static string WhisperedChatMessageHandlerPlugIn_Name => GetText(nameof(WhisperedChatMessageHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoAutoErrorReportHandlerPlugIn_Description</c>.</summary>
    public static string HnmoAutoErrorReportHandlerPlugIn_Description => GetText(nameof(HnmoAutoErrorReportHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoAutoErrorReportHandlerPlugIn_Name</c>.</summary>
    public static string HnmoAutoErrorReportHandlerPlugIn_Name => GetText(nameof(HnmoAutoErrorReportHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGremoryCaseClaimHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGremoryCaseClaimHandlerPlugIn_Description => GetText(nameof(HnmoGremoryCaseClaimHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGremoryCaseClaimHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGremoryCaseClaimHandlerPlugIn_Name => GetText(nameof(HnmoGremoryCaseClaimHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoGremoryCaseRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoGremoryCaseRequestHandlerPlugIn_Description => GetText(nameof(HnmoGremoryCaseRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoGremoryCaseRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoGremoryCaseRequestHandlerPlugIn_Name => GetText(nameof(HnmoGremoryCaseRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMatchingCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMatchingCommandHandlerPlugIn_Description => GetText(nameof(HnmoMatchingCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMatchingCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMatchingCommandHandlerPlugIn_Name => GetText(nameof(HnmoMatchingCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMuRummyCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMuRummyCommandHandlerPlugIn_Description => GetText(nameof(HnmoMuRummyCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMuRummyCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMuRummyCommandHandlerPlugIn_Name => GetText(nameof(HnmoMuRummyCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMuunCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoMuunCommandHandlerPlugIn_Description => GetText(nameof(HnmoMuunCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMuunCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoMuunCommandHandlerPlugIn_Name => GetText(nameof(HnmoMuunCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoMuunViewPlugIn_Description</c>.</summary>
    public static string HnmoMuunViewPlugIn_Description => GetText(nameof(HnmoMuunViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoMuunViewPlugIn_Name</c>.</summary>
    public static string HnmoMuunViewPlugIn_Name => GetText(nameof(HnmoMuunViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoNewsViewPlugIn_Description</c>.</summary>
    public static string HnmoNewsViewPlugIn_Description => GetText(nameof(HnmoNewsViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoNewsViewPlugIn_Name</c>.</summary>
    public static string HnmoNewsViewPlugIn_Name => GetText(nameof(HnmoNewsViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoOnboardingActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoOnboardingActionHandlerPlugIn_Description => GetText(nameof(HnmoOnboardingActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoOnboardingActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoOnboardingActionHandlerPlugIn_Name => GetText(nameof(HnmoOnboardingActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoOnboardingRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoOnboardingRequestHandlerPlugIn_Description => GetText(nameof(HnmoOnboardingRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoOnboardingRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoOnboardingRequestHandlerPlugIn_Name => GetText(nameof(HnmoOnboardingRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoOnboardingViewPlugIn_Description</c>.</summary>
    public static string HnmoOnboardingViewPlugIn_Description => GetText(nameof(HnmoOnboardingViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoOnboardingViewPlugIn_Name</c>.</summary>
    public static string HnmoOnboardingViewPlugIn_Name => GetText(nameof(HnmoOnboardingViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoPartyOptionsCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoPartyOptionsCommandHandlerPlugIn_Description => GetText(nameof(HnmoPartyOptionsCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoPartyOptionsCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoPartyOptionsCommandHandlerPlugIn_Name => GetText(nameof(HnmoPartyOptionsCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoPartyOptionsViewPlugIn_Description</c>.</summary>
    public static string HnmoPartyOptionsViewPlugIn_Description => GetText(nameof(HnmoPartyOptionsViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoPartyOptionsViewPlugIn_Name</c>.</summary>
    public static string HnmoPartyOptionsViewPlugIn_Name => GetText(nameof(HnmoPartyOptionsViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoPentagramCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoPentagramCommandHandlerPlugIn_Description => GetText(nameof(HnmoPentagramCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoPentagramCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoPentagramCommandHandlerPlugIn_Name => GetText(nameof(HnmoPentagramCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoPentagramViewPlugIn_Description</c>.</summary>
    public static string HnmoPentagramViewPlugIn_Description => GetText(nameof(HnmoPentagramViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoPentagramViewPlugIn_Name</c>.</summary>
    public static string HnmoPentagramViewPlugIn_Name => GetText(nameof(HnmoPentagramViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoRankingCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoRankingCommandHandlerPlugIn_Description => GetText(nameof(HnmoRankingCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoRankingCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoRankingCommandHandlerPlugIn_Name => GetText(nameof(HnmoRankingCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoRankingViewPlugIn_Description</c>.</summary>
    public static string HnmoRankingViewPlugIn_Description => GetText(nameof(HnmoRankingViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoRankingViewPlugIn_Name</c>.</summary>
    public static string HnmoRankingViewPlugIn_Name => GetText(nameof(HnmoRankingViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoResetsActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoResetsActionHandlerPlugIn_Description => GetText(nameof(HnmoResetsActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoResetsActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoResetsActionHandlerPlugIn_Name => GetText(nameof(HnmoResetsActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoResetsRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoResetsRequestHandlerPlugIn_Description => GetText(nameof(HnmoResetsRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoResetsRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoResetsRequestHandlerPlugIn_Name => GetText(nameof(HnmoResetsRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoResetsViewPlugIn_Description</c>.</summary>
    public static string HnmoResetsViewPlugIn_Description => GetText(nameof(HnmoResetsViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoResetsViewPlugIn_Name</c>.</summary>
    public static string HnmoResetsViewPlugIn_Name => GetText(nameof(HnmoResetsViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoS9ServerFeaturesViewPlugIn_Description</c>.</summary>
    public static string HnmoS9ServerFeaturesViewPlugIn_Description => GetText(nameof(HnmoS9ServerFeaturesViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoS9ServerFeaturesViewPlugIn_Name</c>.</summary>
    public static string HnmoS9ServerFeaturesViewPlugIn_Name => GetText(nameof(HnmoS9ServerFeaturesViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoSeasonNineClientRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoSeasonNineClientRequestHandlerPlugIn_Description => GetText(nameof(HnmoSeasonNineClientRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoSeasonNineClientRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoSeasonNineClientRequestHandlerPlugIn_Name => GetText(nameof(HnmoSeasonNineClientRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoSeasonNineClientViewPlugIn_Description</c>.</summary>
    public static string HnmoSeasonNineClientViewPlugIn_Description => GetText(nameof(HnmoSeasonNineClientViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoSeasonNineClientViewPlugIn_Name</c>.</summary>
    public static string HnmoSeasonNineClientViewPlugIn_Name => GetText(nameof(HnmoSeasonNineClientViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoSeasonPlanRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoSeasonPlanRequestHandlerPlugIn_Description => GetText(nameof(HnmoSeasonPlanRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoSeasonPlanRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoSeasonPlanRequestHandlerPlugIn_Name => GetText(nameof(HnmoSeasonPlanRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoSeasonPlanViewPlugIn_Description</c>.</summary>
    public static string HnmoSeasonPlanViewPlugIn_Description => GetText(nameof(HnmoSeasonPlanViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoSeasonPlanViewPlugIn_Name</c>.</summary>
    public static string HnmoSeasonPlanViewPlugIn_Name => GetText(nameof(HnmoSeasonPlanViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoStoreSearchRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoStoreSearchRequestHandlerPlugIn_Description => GetText(nameof(HnmoStoreSearchRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoStoreSearchRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoStoreSearchRequestHandlerPlugIn_Name => GetText(nameof(HnmoStoreSearchRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTeleportNpcCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTeleportNpcCommandHandlerPlugIn_Description => GetText(nameof(HnmoTeleportNpcCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTeleportNpcCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTeleportNpcCommandHandlerPlugIn_Name => GetText(nameof(HnmoTeleportNpcCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTeleportNpcViewPlugIn_Description</c>.</summary>
    public static string HnmoTeleportNpcViewPlugIn_Description => GetText(nameof(HnmoTeleportNpcViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTeleportNpcViewPlugIn_Name</c>.</summary>
    public static string HnmoTeleportNpcViewPlugIn_Name => GetText(nameof(HnmoTeleportNpcViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTicketLoginHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTicketLoginHandlerPlugIn_Description => GetText(nameof(HnmoTicketLoginHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTicketLoginHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTicketLoginHandlerPlugIn_Name => GetText(nameof(HnmoTicketLoginHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTimetableCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTimetableCommandHandlerPlugIn_Description => GetText(nameof(HnmoTimetableCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTimetableCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTimetableCommandHandlerPlugIn_Name => GetText(nameof(HnmoTimetableCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTimetableViewPlugIn_Description</c>.</summary>
    public static string HnmoTimetableViewPlugIn_Description => GetText(nameof(HnmoTimetableViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTimetableViewPlugIn_Name</c>.</summary>
    public static string HnmoTimetableViewPlugIn_Name => GetText(nameof(HnmoTimetableViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTopRacesActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTopRacesActionHandlerPlugIn_Description => GetText(nameof(HnmoTopRacesActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTopRacesActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTopRacesActionHandlerPlugIn_Name => GetText(nameof(HnmoTopRacesActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTopRacesRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTopRacesRequestHandlerPlugIn_Description => GetText(nameof(HnmoTopRacesRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTopRacesRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTopRacesRequestHandlerPlugIn_Name => GetText(nameof(HnmoTopRacesRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTopRacesViewPlugIn_Description</c>.</summary>
    public static string HnmoTopRacesViewPlugIn_Description => GetText(nameof(HnmoTopRacesViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTopRacesViewPlugIn_Name</c>.</summary>
    public static string HnmoTopRacesViewPlugIn_Name => GetText(nameof(HnmoTopRacesViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTopUpMilestonesCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoTopUpMilestonesCommandHandlerPlugIn_Description => GetText(nameof(HnmoTopUpMilestonesCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTopUpMilestonesCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoTopUpMilestonesCommandHandlerPlugIn_Name => GetText(nameof(HnmoTopUpMilestonesCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoTopUpMilestonesViewPlugIn_Description</c>.</summary>
    public static string HnmoTopUpMilestonesViewPlugIn_Description => GetText(nameof(HnmoTopUpMilestonesViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoTopUpMilestonesViewPlugIn_Name</c>.</summary>
    public static string HnmoTopUpMilestonesViewPlugIn_Name => GetText(nameof(HnmoTopUpMilestonesViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoUltimateAutoPlayRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoUltimateAutoPlayRequestHandlerPlugIn_Description => GetText(nameof(HnmoUltimateAutoPlayRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoUltimateAutoPlayRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoUltimateAutoPlayRequestHandlerPlugIn_Name => GetText(nameof(HnmoUltimateAutoPlayRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoUltimateAutoPlayViewPlugIn_Description</c>.</summary>
    public static string HnmoUltimateAutoPlayViewPlugIn_Description => GetText(nameof(HnmoUltimateAutoPlayViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoUltimateAutoPlayViewPlugIn_Name</c>.</summary>
    public static string HnmoUltimateAutoPlayViewPlugIn_Name => GetText(nameof(HnmoUltimateAutoPlayViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoVaultPageCommandHandlerPlugIn_Description</c>.</summary>
    public static string HnmoVaultPageCommandHandlerPlugIn_Description => GetText(nameof(HnmoVaultPageCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoVaultPageCommandHandlerPlugIn_Name</c>.</summary>
    public static string HnmoVaultPageCommandHandlerPlugIn_Name => GetText(nameof(HnmoVaultPageCommandHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoVaultPageViewPlugIn_Description</c>.</summary>
    public static string HnmoVaultPageViewPlugIn_Description => GetText(nameof(HnmoVaultPageViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoVaultPageViewPlugIn_Name</c>.</summary>
    public static string HnmoVaultPageViewPlugIn_Name => GetText(nameof(HnmoVaultPageViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoVipRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoVipRequestHandlerPlugIn_Description => GetText(nameof(HnmoVipRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoVipRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoVipRequestHandlerPlugIn_Name => GetText(nameof(HnmoVipRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoVipViewPlugIn_Description</c>.</summary>
    public static string HnmoVipViewPlugIn_Description => GetText(nameof(HnmoVipViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoVipViewPlugIn_Name</c>.</summary>
    public static string HnmoVipViewPlugIn_Name => GetText(nameof(HnmoVipViewPlugIn_Name));

    /// <summary>Gets the text <c>HnmoWorldBossesActionHandlerPlugIn_Description</c>.</summary>
    public static string HnmoWorldBossesActionHandlerPlugIn_Description => GetText(nameof(HnmoWorldBossesActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoWorldBossesActionHandlerPlugIn_Name</c>.</summary>
    public static string HnmoWorldBossesActionHandlerPlugIn_Name => GetText(nameof(HnmoWorldBossesActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoWorldBossesRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoWorldBossesRequestHandlerPlugIn_Description => GetText(nameof(HnmoWorldBossesRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoWorldBossesRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoWorldBossesRequestHandlerPlugIn_Name => GetText(nameof(HnmoWorldBossesRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoWorldBossesViewPlugIn_Description</c>.</summary>
    public static string HnmoWorldBossesViewPlugIn_Description => GetText(nameof(HnmoWorldBossesViewPlugIn_Description));

    /// <summary>Gets the text <c>HnmoWorldBossesViewPlugIn_Name</c>.</summary>
    public static string HnmoWorldBossesViewPlugIn_Name => GetText(nameof(HnmoWorldBossesViewPlugIn_Name));

    /// <summary>Gets the text <c>CashShopPricesShownHandlerPlugIn_Description</c>.</summary>
    public static string CashShopPricesShownHandlerPlugIn_Description => GetText(nameof(CashShopPricesShownHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CashShopPricesShownHandlerPlugIn_Name</c>.</summary>
    public static string CashShopPricesShownHandlerPlugIn_Name => GetText(nameof(CashShopPricesShownHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoAccountLanguageHandlerPlugIn_Description</c>.</summary>
    public static string HnmoAccountLanguageHandlerPlugIn_Description => GetText(nameof(HnmoAccountLanguageHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoAccountLanguageHandlerPlugIn_Name</c>.</summary>
    public static string HnmoAccountLanguageHandlerPlugIn_Name => GetText(nameof(HnmoAccountLanguageHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoCharacterValuesRequestHandlerPlugIn_Description</c>.</summary>
    public static string HnmoCharacterValuesRequestHandlerPlugIn_Description => GetText(nameof(HnmoCharacterValuesRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoCharacterValuesRequestHandlerPlugIn_Name</c>.</summary>
    public static string HnmoCharacterValuesRequestHandlerPlugIn_Name => GetText(nameof(HnmoCharacterValuesRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>HnmoClientDeviceHandlerPlugIn_Description</c>.</summary>
    public static string HnmoClientDeviceHandlerPlugIn_Description => GetText(nameof(HnmoClientDeviceHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HnmoClientDeviceHandlerPlugIn_Name</c>.</summary>
    public static string HnmoClientDeviceHandlerPlugIn_Name => GetText(nameof(HnmoClientDeviceHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetCharacterPointHandlerPlugIn_Description</c>.</summary>
    public static string ResetCharacterPointHandlerPlugIn_Description => GetText(nameof(ResetCharacterPointHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetCharacterPointHandlerPlugIn_Name</c>.</summary>
    public static string ResetCharacterPointHandlerPlugIn_Name => GetText(nameof(ResetCharacterPointHandlerPlugIn_Name));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
