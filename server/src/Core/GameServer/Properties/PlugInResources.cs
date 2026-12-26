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

    /// <summary>Gets the text <c>AddFriendHandlerPlugIn_Description</c>.</summary>
    public static string AddFriendHandlerPlugIn_Description => GetText(nameof(AddFriendHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AddFriendHandlerPlugIn_Name</c>.</summary>
    public static string AddFriendHandlerPlugIn_Name => GetText(nameof(AddFriendHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>AvailableQuestsRequestHandlerPlugIn_Description</c>.</summary>
    public static string AvailableQuestsRequestHandlerPlugIn_Description => GetText(nameof(AvailableQuestsRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>AvailableQuestsRequestHandlerPlugIn_Name</c>.</summary>
    public static string AvailableQuestsRequestHandlerPlugIn_Name => GetText(nameof(AvailableQuestsRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BloodCastleEnterHandlerPlugIn_Description</c>.</summary>
    public static string BloodCastleEnterHandlerPlugIn_Description => GetText(nameof(BloodCastleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BloodCastleEnterHandlerPlugIn_Name</c>.</summary>
    public static string BloodCastleEnterHandlerPlugIn_Name => GetText(nameof(BloodCastleEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>BuffRequestHandlerPlugIn_Description</c>.</summary>
    public static string BuffRequestHandlerPlugIn_Description => GetText(nameof(BuffRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>BuffRequestHandlerPlugIn_Name</c>.</summary>
    public static string BuffRequestHandlerPlugIn_Name => GetText(nameof(BuffRequestHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>CastleSiegeCommandHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeCommandHandlerPlugIn_Description => GetText(nameof(CastleSiegeCommandHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeCommandHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeCommandHandlerPlugIn_Name => GetText(nameof(CastleSiegeCommandHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>CastleSiegeHuntZoneEnterHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneEnterHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneEnterHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneEnterHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneToggleHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeHuntZoneToggleHandlerPlugIn_Description => GetText(nameof(CastleSiegeHuntZoneToggleHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeHuntZoneToggleHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeHuntZoneToggleHandlerPlugIn_Name => GetText(nameof(CastleSiegeHuntZoneToggleHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeMachineGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeMachineGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMachineUseHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMachineUseHandlerPlugIn_Description => GetText(nameof(CastleSiegeMachineUseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMachineUseHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMachineUseHandlerPlugIn_Name => GetText(nameof(CastleSiegeMachineUseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeMarkRegistrationHandlerPlugIn_Description => GetText(nameof(CastleSiegeMarkRegistrationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeMarkRegistrationHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeMarkRegistrationHandlerPlugIn_Name => GetText(nameof(CastleSiegeMarkRegistrationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeNpcGroupHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeNpcGroupHandlerPlugIn_Description => GetText(nameof(CastleSiegeNpcGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeNpcGroupHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeNpcGroupHandlerPlugIn_Name => GetText(nameof(CastleSiegeNpcGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeOwnerLogoHandlerPlugIn_Description => GetText(nameof(CastleSiegeOwnerLogoHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeOwnerLogoHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeOwnerLogoHandlerPlugIn_Name => GetText(nameof(CastleSiegeOwnerLogoHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegisteredGuildListHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegisteredGuildListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegisteredGuildListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegisteredGuildListHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegisteredGuildListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegistrationHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegistrationHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStateHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeRegistrationStateHandlerPlugIn_Description => GetText(nameof(CastleSiegeRegistrationStateHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeRegistrationStateHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeRegistrationStateHandlerPlugIn_Name => GetText(nameof(CastleSiegeRegistrationStateHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeStatueListHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeStatueListHandlerPlugIn_Description => GetText(nameof(CastleSiegeStatueListHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeStatueListHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeStatueListHandlerPlugIn_Name => GetText(nameof(CastleSiegeStatueListHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeStatusHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeStatusHandlerPlugIn_Description => GetText(nameof(CastleSiegeStatusHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeStatusHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeStatusHandlerPlugIn_Name => GetText(nameof(CastleSiegeStatusHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxChangeHandlerPlugIn_Description => GetText(nameof(CastleSiegeTaxChangeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxChangeHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxChangeHandlerPlugIn_Name => GetText(nameof(CastleSiegeTaxChangeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTaxInfoHandlerPlugIn_Description => GetText(nameof(CastleSiegeTaxInfoHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTaxInfoHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTaxInfoHandlerPlugIn_Name => GetText(nameof(CastleSiegeTaxInfoHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawHandlerPlugIn_Description</c>.</summary>
    public static string CastleSiegeTributeWithdrawHandlerPlugIn_Description => GetText(nameof(CastleSiegeTributeWithdrawHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CastleSiegeTributeWithdrawHandlerPlugIn_Name</c>.</summary>
    public static string CastleSiegeTributeWithdrawHandlerPlugIn_Name => GetText(nameof(CastleSiegeTributeWithdrawHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>ChaosCastleEnterHandlerPlugIn_Description</c>.</summary>
    public static string ChaosCastleEnterHandlerPlugIn_Description => GetText(nameof(ChaosCastleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChaosCastleEnterHandlerPlugIn_Name</c>.</summary>
    public static string ChaosCastleEnterHandlerPlugIn_Name => GetText(nameof(ChaosCastleEnterHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>ChatMessageHandlerPlugIn_Description</c>.</summary>
    public static string ChatMessageHandlerPlugIn_Description => GetText(nameof(ChatMessageHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatMessageHandlerPlugIn_Name</c>.</summary>
    public static string ChatMessageHandlerPlugIn_Name => GetText(nameof(ChatMessageHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatRequestHandlerPlugIn_Description</c>.</summary>
    public static string ChatRequestHandlerPlugIn_Description => GetText(nameof(ChatRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ChatRequestHandlerPlugIn_Name</c>.</summary>
    public static string ChatRequestHandlerPlugIn_Name => GetText(nameof(ChatRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ChatRoomInvitationRequestPlugIn_Description</c>.</summary>
    public static string ChatRoomInvitationRequestPlugIn_Description => GetText(nameof(ChatRoomInvitationRequestPlugIn_Description));

    /// <summary>Gets the text <c>ChatRoomInvitationRequestPlugIn_Name</c>.</summary>
    public static string ChatRoomInvitationRequestPlugIn_Name => GetText(nameof(ChatRoomInvitationRequestPlugIn_Name));

    /// <summary>Gets the text <c>CloseNpcDialogHandlerPlugIn_Description</c>.</summary>
    public static string CloseNpcDialogHandlerPlugIn_Description => GetText(nameof(CloseNpcDialogHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CloseNpcDialogHandlerPlugIn_Name</c>.</summary>
    public static string CloseNpcDialogHandlerPlugIn_Name => GetText(nameof(CloseNpcDialogHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn075_Description</c>.</summary>
    public static string ConsumeItemHandlerPlugIn075_Description => GetText(nameof(ConsumeItemHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn075_Name</c>.</summary>
    public static string ConsumeItemHandlerPlugIn075_Name => GetText(nameof(ConsumeItemHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn_Description</c>.</summary>
    public static string ConsumeItemHandlerPlugIn_Description => GetText(nameof(ConsumeItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ConsumeItemHandlerPlugIn_Name</c>.</summary>
    public static string ConsumeItemHandlerPlugIn_Name => GetText(nameof(ConsumeItemHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>CrywolfGroupHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfGroupHandlerPlugIn_Description => GetText(nameof(CrywolfGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfGroupHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfGroupHandlerPlugIn_Name => GetText(nameof(CrywolfGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>CrywolfInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string CrywolfInfoRequestHandlerPlugIn_Description => GetText(nameof(CrywolfInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>CrywolfInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string CrywolfInfoRequestHandlerPlugIn_Name => GetText(nameof(CrywolfInfoRequestHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>DropItemHandlerPlugIn_Description</c>.</summary>
    public static string DropItemHandlerPlugIn_Description => GetText(nameof(DropItemHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DropItemHandlerPlugIn_Name</c>.</summary>
    public static string DropItemHandlerPlugIn_Name => GetText(nameof(DropItemHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelChannelJoinRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelChannelJoinRequestHandlerPlugIn_Description => GetText(nameof(DuelChannelJoinRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelChannelJoinRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelChannelJoinRequestHandlerPlugIn_Name => GetText(nameof(DuelChannelJoinRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelChannelQuitRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelChannelQuitRequestHandlerPlugIn_Description => GetText(nameof(DuelChannelQuitRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelChannelQuitRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelChannelQuitRequestHandlerPlugIn_Name => GetText(nameof(DuelChannelQuitRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelGroupHandlerPlugIn_Description</c>.</summary>
    public static string DuelGroupHandlerPlugIn_Description => GetText(nameof(DuelGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelGroupHandlerPlugIn_Name</c>.</summary>
    public static string DuelGroupHandlerPlugIn_Name => GetText(nameof(DuelGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelStartRequestHandlerPlugIn_Description</c>.</summary>
    public static string DuelStartRequestHandlerPlugIn_Description => GetText(nameof(DuelStartRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelStartRequestHandlerPlugIn_Name</c>.</summary>
    public static string DuelStartRequestHandlerPlugIn_Name => GetText(nameof(DuelStartRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>DuelStartResponseHandlerPlugIn_Description</c>.</summary>
    public static string DuelStartResponseHandlerPlugIn_Description => GetText(nameof(DuelStartResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>DuelStartResponseHandlerPlugIn_Name</c>.</summary>
    public static string DuelStartResponseHandlerPlugIn_Name => GetText(nameof(DuelStartResponseHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>GuildKickPlayerHandlerPlugIn_Description</c>.</summary>
    public static string GuildKickPlayerHandlerPlugIn_Description => GetText(nameof(GuildKickPlayerHandlerPlugIn_Description));

    /// <summary>Gets the text <c>GuildKickPlayerHandlerPlugIn_Name</c>.</summary>
    public static string GuildKickPlayerHandlerPlugIn_Name => GetText(nameof(GuildKickPlayerHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>HitHandlerPlugIn075_Description</c>.</summary>
    public static string HitHandlerPlugIn075_Description => GetText(nameof(HitHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>HitHandlerPlugIn075_Name</c>.</summary>
    public static string HitHandlerPlugIn075_Name => GetText(nameof(HitHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>HitHandlerPlugIn_Description</c>.</summary>
    public static string HitHandlerPlugIn_Description => GetText(nameof(HitHandlerPlugIn_Description));

    /// <summary>Gets the text <c>HitHandlerPlugIn_Name</c>.</summary>
    public static string HitHandlerPlugIn_Name => GetText(nameof(HitHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleEnterHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleEnterHandlerPlugIn_Description => GetText(nameof(IllusionTempleEnterHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleEnterHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleEnterHandlerPlugIn_Name => GetText(nameof(IllusionTempleEnterHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleRewardRequestHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleRewardRequestHandlerPlugIn_Description => GetText(nameof(IllusionTempleRewardRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleRewardRequestHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleRewardRequestHandlerPlugIn_Name => GetText(nameof(IllusionTempleRewardRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>IllusionTempleSkillRequestHandlerPlugIn_Description</c>.</summary>
    public static string IllusionTempleSkillRequestHandlerPlugIn_Description => GetText(nameof(IllusionTempleSkillRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>IllusionTempleSkillRequestHandlerPlugIn_Name</c>.</summary>
    public static string IllusionTempleSkillRequestHandlerPlugIn_Name => GetText(nameof(IllusionTempleSkillRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianEnterRequestHandlerPlugIn_Description</c>.</summary>
    public static string ImperialGuardianEnterRequestHandlerPlugIn_Description => GetText(nameof(ImperialGuardianEnterRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianEnterRequestHandlerPlugIn_Name</c>.</summary>
    public static string ImperialGuardianEnterRequestHandlerPlugIn_Name => GetText(nameof(ImperialGuardianEnterRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ImperialGuardianGroupHandlerPlugIn_Description</c>.</summary>
    public static string ImperialGuardianGroupHandlerPlugIn_Description => GetText(nameof(ImperialGuardianGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ImperialGuardianGroupHandlerPlugIn_Name</c>.</summary>
    public static string ImperialGuardianGroupHandlerPlugIn_Name => GetText(nameof(ImperialGuardianGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemMoveExtendedHandlerPlugIn_Description</c>.</summary>
    public static string ItemMoveExtendedHandlerPlugIn_Description => GetText(nameof(ItemMoveExtendedHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemMoveExtendedHandlerPlugIn_Name</c>.</summary>
    public static string ItemMoveExtendedHandlerPlugIn_Name => GetText(nameof(ItemMoveExtendedHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemMoveHandlerPlugIn_Description</c>.</summary>
    public static string ItemMoveHandlerPlugIn_Description => GetText(nameof(ItemMoveHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemMoveHandlerPlugIn_Name</c>.</summary>
    public static string ItemMoveHandlerPlugIn_Name => GetText(nameof(ItemMoveHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn075_Description</c>.</summary>
    public static string ItemRepairHandlerPlugIn075_Description => GetText(nameof(ItemRepairHandlerPlugIn075_Description));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn075_Name</c>.</summary>
    public static string ItemRepairHandlerPlugIn075_Name => GetText(nameof(ItemRepairHandlerPlugIn075_Name));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn_Description</c>.</summary>
    public static string ItemRepairHandlerPlugIn_Description => GetText(nameof(ItemRepairHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ItemRepairHandlerPlugIn_Name</c>.</summary>
    public static string ItemRepairHandlerPlugIn_Name => GetText(nameof(ItemRepairHandlerPlugIn_Name));

    /// <summary>Gets the text <c>JewelMixHandlerPlugIn_Description</c>.</summary>
    public static string JewelMixHandlerPlugIn_Description => GetText(nameof(JewelMixHandlerPlugIn_Description));

    /// <summary>Gets the text <c>JewelMixHandlerPlugIn_Name</c>.</summary>
    public static string JewelMixHandlerPlugIn_Name => GetText(nameof(JewelMixHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuEnterRequestHandlerPlugIn_Description</c>.</summary>
    public static string KanturuEnterRequestHandlerPlugIn_Description => GetText(nameof(KanturuEnterRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuEnterRequestHandlerPlugIn_Name</c>.</summary>
    public static string KanturuEnterRequestHandlerPlugIn_Name => GetText(nameof(KanturuEnterRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuGroupHandlerPlugIn_Description</c>.</summary>
    public static string KanturuGroupHandlerPlugIn_Description => GetText(nameof(KanturuGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuGroupHandlerPlugIn_Name</c>.</summary>
    public static string KanturuGroupHandlerPlugIn_Name => GetText(nameof(KanturuGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KanturuInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string KanturuInfoRequestHandlerPlugIn_Description => GetText(nameof(KanturuInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KanturuInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string KanturuInfoRequestHandlerPlugIn_Name => GetText(nameof(KanturuInfoRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterDeleteHandlerPlugIn_Description</c>.</summary>
    public static string LetterDeleteHandlerPlugIn_Description => GetText(nameof(LetterDeleteHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterDeleteHandlerPlugIn_Name</c>.</summary>
    public static string LetterDeleteHandlerPlugIn_Name => GetText(nameof(LetterDeleteHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterReadRequestHandlerPlugIn_Description</c>.</summary>
    public static string LetterReadRequestHandlerPlugIn_Description => GetText(nameof(LetterReadRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterReadRequestHandlerPlugIn_Name</c>.</summary>
    public static string LetterReadRequestHandlerPlugIn_Name => GetText(nameof(LetterReadRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>LetterSendHandlerPlugIn_Description</c>.</summary>
    public static string LetterSendHandlerPlugIn_Description => GetText(nameof(LetterSendHandlerPlugIn_Description));

    /// <summary>Gets the text <c>LetterSendHandlerPlugIn_Name</c>.</summary>
    public static string LetterSendHandlerPlugIn_Name => GetText(nameof(LetterSendHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>MagicEffectCancelHandlerPlugIn_Description</c>.</summary>
    public static string MagicEffectCancelHandlerPlugIn_Description => GetText(nameof(MagicEffectCancelHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MagicEffectCancelHandlerPlugIn_Name</c>.</summary>
    public static string MagicEffectCancelHandlerPlugIn_Name => GetText(nameof(MagicEffectCancelHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MiniGameOpeningStateRequestHandlerPlugIn_Description</c>.</summary>
    public static string MiniGameOpeningStateRequestHandlerPlugIn_Description => GetText(nameof(MiniGameOpeningStateRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MiniGameOpeningStateRequestHandlerPlugIn_Name</c>.</summary>
    public static string MiniGameOpeningStateRequestHandlerPlugIn_Name => GetText(nameof(MiniGameOpeningStateRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>MuHelperGroupHandler_Description</c>.</summary>
    public static string MuHelperGroupHandler_Description => GetText(nameof(MuHelperGroupHandler_Description));

    /// <summary>Gets the text <c>MuHelperGroupHandler_Name</c>.</summary>
    public static string MuHelperGroupHandler_Name => GetText(nameof(MuHelperGroupHandler_Name));

    /// <summary>Gets the text <c>MuHelperSaveDataRequestHandlerPlugin_Description</c>.</summary>
    public static string MuHelperSaveDataRequestHandlerPlugin_Description => GetText(nameof(MuHelperSaveDataRequestHandlerPlugin_Description));

    /// <summary>Gets the text <c>MuHelperSaveDataRequestHandlerPlugin_Name</c>.</summary>
    public static string MuHelperSaveDataRequestHandlerPlugin_Name => GetText(nameof(MuHelperSaveDataRequestHandlerPlugin_Name));

    /// <summary>Gets the text <c>MuHelperStatusChangeRequestHandlerPlugIn_Description</c>.</summary>
    public static string MuHelperStatusChangeRequestHandlerPlugIn_Description => GetText(nameof(MuHelperStatusChangeRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>MuHelperStatusChangeRequestHandlerPlugIn_Name</c>.</summary>
    public static string MuHelperStatusChangeRequestHandlerPlugIn_Name => GetText(nameof(MuHelperStatusChangeRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>NpcActionGroupHandlerPlugIn_Description</c>.</summary>
    public static string NpcActionGroupHandlerPlugIn_Description => GetText(nameof(NpcActionGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>NpcActionGroupHandlerPlugIn_Name</c>.</summary>
    public static string NpcActionGroupHandlerPlugIn_Name => GetText(nameof(NpcActionGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyKickHandlerPlugIn_Description</c>.</summary>
    public static string PartyKickHandlerPlugIn_Description => GetText(nameof(PartyKickHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyKickHandlerPlugIn_Name</c>.</summary>
    public static string PartyKickHandlerPlugIn_Name => GetText(nameof(PartyKickHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyListRequestHandlerPlugIn_Description</c>.</summary>
    public static string PartyListRequestHandlerPlugIn_Description => GetText(nameof(PartyListRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyListRequestHandlerPlugIn_Name</c>.</summary>
    public static string PartyListRequestHandlerPlugIn_Name => GetText(nameof(PartyListRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyRequestHandlerPlugIn_Description</c>.</summary>
    public static string PartyRequestHandlerPlugIn_Description => GetText(nameof(PartyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyRequestHandlerPlugIn_Name</c>.</summary>
    public static string PartyRequestHandlerPlugIn_Name => GetText(nameof(PartyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PartyResponseHandlerPlugIn_Description</c>.</summary>
    public static string PartyResponseHandlerPlugIn_Description => GetText(nameof(PartyResponseHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PartyResponseHandlerPlugIn_Name</c>.</summary>
    public static string PartyResponseHandlerPlugIn_Name => GetText(nameof(PartyResponseHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PetCommandRequestHandlerPlugIn_Description</c>.</summary>
    public static string PetCommandRequestHandlerPlugIn_Description => GetText(nameof(PetCommandRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PetCommandRequestHandlerPlugIn_Name</c>.</summary>
    public static string PetCommandRequestHandlerPlugIn_Name => GetText(nameof(PetCommandRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PetInfoRequestHandlerPlugIn_Description</c>.</summary>
    public static string PetInfoRequestHandlerPlugIn_Description => GetText(nameof(PetInfoRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PetInfoRequestHandlerPlugIn_Name</c>.</summary>
    public static string PetInfoRequestHandlerPlugIn_Name => GetText(nameof(PetInfoRequestHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>PlayerShopBuyRequestPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopBuyRequestPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopBuyRequestPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopBuyRequestPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopBuyRequestPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopBuyRequestPacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopClosePacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopClosePacketHandlerPlugIn_Description => GetText(nameof(PlayerShopClosePacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopClosePacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopClosePacketHandlerPlugIn_Name => GetText(nameof(PlayerShopClosePacketHandlerPlugIn_Name));

    /// <summary>Gets the text <c>PlayerShopOpenPacketHandlerPlugIn_Description</c>.</summary>
    public static string PlayerShopOpenPacketHandlerPlugIn_Description => GetText(nameof(PlayerShopOpenPacketHandlerPlugIn_Description));

    /// <summary>Gets the text <c>PlayerShopOpenPacketHandlerPlugIn_Name</c>.</summary>
    public static string PlayerShopOpenPacketHandlerPlugIn_Name => GetText(nameof(PlayerShopOpenPacketHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>QuestClientActionHandlerPlugIn_Description</c>.</summary>
    public static string QuestClientActionHandlerPlugIn_Description => GetText(nameof(QuestClientActionHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestClientActionHandlerPlugIn_Name</c>.</summary>
    public static string QuestClientActionHandlerPlugIn_Name => GetText(nameof(QuestClientActionHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestCompletionRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestCompletionRequestHandlerPlugIn_Description => GetText(nameof(QuestCompletionRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestCompletionRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestCompletionRequestHandlerPlugIn_Name => GetText(nameof(QuestCompletionRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestGroupHandlerPlugIn_Description</c>.</summary>
    public static string QuestGroupHandlerPlugIn_Description => GetText(nameof(QuestGroupHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestGroupHandlerPlugIn_Name</c>.</summary>
    public static string QuestGroupHandlerPlugIn_Name => GetText(nameof(QuestGroupHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestProceedRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestProceedRequestHandlerPlugIn_Description => GetText(nameof(QuestProceedRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestProceedRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestProceedRequestHandlerPlugIn_Name => GetText(nameof(QuestProceedRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestSelectRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestSelectRequestHandlerPlugIn_Description => GetText(nameof(QuestSelectRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestSelectRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestSelectRequestHandlerPlugIn_Name => GetText(nameof(QuestSelectRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateListLegacyRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateListLegacyRequestHandlerPlugIn_Description => GetText(nameof(QuestStateListLegacyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateListLegacyRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateListLegacyRequestHandlerPlugIn_Name => GetText(nameof(QuestStateListLegacyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateRequestHandlerPlugIn_Description => GetText(nameof(QuestStateRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateRequestHandlerPlugIn_Name => GetText(nameof(QuestStateRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>QuestStateSetLegacyRequestHandlerPlugIn_Description</c>.</summary>
    public static string QuestStateSetLegacyRequestHandlerPlugIn_Description => GetText(nameof(QuestStateSetLegacyRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>QuestStateSetLegacyRequestHandlerPlugIn_Name</c>.</summary>
    public static string QuestStateSetLegacyRequestHandlerPlugIn_Name => GetText(nameof(QuestStateSetLegacyRequestHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RageSkillAttackHandlerPlugIn_Description</c>.</summary>
    public static string RageSkillAttackHandlerPlugIn_Description => GetText(nameof(RageSkillAttackHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RageSkillAttackHandlerPlugIn_Name</c>.</summary>
    public static string RageSkillAttackHandlerPlugIn_Name => GetText(nameof(RageSkillAttackHandlerPlugIn_Name));

    /// <summary>Gets the text <c>RageSkillAttackRequestHandlerPlugIn_Description</c>.</summary>
    public static string RageSkillAttackRequestHandlerPlugIn_Description => GetText(nameof(RageSkillAttackRequestHandlerPlugIn_Description));

    /// <summary>Gets the text <c>RageSkillAttackRequestHandlerPlugIn_Name</c>.</summary>
    public static string RageSkillAttackRequestHandlerPlugIn_Name => GetText(nameof(RageSkillAttackRequestHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>SellItemToNpcHandlerPlugIn_Description</c>.</summary>
    public static string SellItemToNpcHandlerPlugIn_Description => GetText(nameof(SellItemToNpcHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SellItemToNpcHandlerPlugIn_Name</c>.</summary>
    public static string SellItemToNpcHandlerPlugIn_Name => GetText(nameof(SellItemToNpcHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SetVaultPinPlugIn_Description</c>.</summary>
    public static string SetVaultPinPlugIn_Description => GetText(nameof(SetVaultPinPlugIn_Description));

    /// <summary>Gets the text <c>SetVaultPinPlugIn_Name</c>.</summary>
    public static string SetVaultPinPlugIn_Name => GetText(nameof(SetVaultPinPlugIn_Name));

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

    /// <summary>Gets the text <c>WhisperedChatMessageHandlerPlugIn_Description</c>.</summary>
    public static string WhisperedChatMessageHandlerPlugIn_Description => GetText(nameof(WhisperedChatMessageHandlerPlugIn_Description));

    /// <summary>Gets the text <c>WhisperedChatMessageHandlerPlugIn_Name</c>.</summary>
    public static string WhisperedChatMessageHandlerPlugIn_Name => GetText(nameof(WhisperedChatMessageHandlerPlugIn_Name));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
