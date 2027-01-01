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

    /// <summary>Gets the text <c>AddArrowsForFairyElf_Description</c>.</summary>
    public static string AddArrowsForFairyElf_Description => GetText(nameof(AddArrowsForFairyElf_Description));

    /// <summary>Gets the text <c>AddArrowsForFairyElf_Name</c>.</summary>
    public static string AddArrowsForFairyElf_Name => GetText(nameof(AddArrowsForFairyElf_Name));

    /// <summary>Gets the text <c>AddChargeForRageFighter_Description</c>.</summary>
    public static string AddChargeForRageFighter_Description => GetText(nameof(AddChargeForRageFighter_Description));

    /// <summary>Gets the text <c>AddChargeForRageFighter_Name</c>.</summary>
    public static string AddChargeForRageFighter_Name => GetText(nameof(AddChargeForRageFighter_Name));

    /// <summary>Gets the text <c>AddCommandStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddCommandStatChatCommandPlugIn_Description => GetText(nameof(AddCommandStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddCommandStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddCommandStatChatCommandPlugIn_Name => GetText(nameof(AddCommandStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddCrescentMoonSlashForDarkKnight_Description</c>.</summary>
    public static string AddCrescentMoonSlashForDarkKnight_Description => GetText(nameof(AddCrescentMoonSlashForDarkKnight_Description));

    /// <summary>Gets the text <c>AddCrescentMoonSlashForDarkKnight_Name</c>.</summary>
    public static string AddCrescentMoonSlashForDarkKnight_Name => GetText(nameof(AddCrescentMoonSlashForDarkKnight_Name));

    /// <summary>Gets the text <c>AddEnergyBallForDarkWizard_Description</c>.</summary>
    public static string AddEnergyBallForDarkWizard_Description => GetText(nameof(AddEnergyBallForDarkWizard_Description));

    /// <summary>Gets the text <c>AddEnergyBallForDarkWizard_Name</c>.</summary>
    public static string AddEnergyBallForDarkWizard_Name => GetText(nameof(AddEnergyBallForDarkWizard_Name));

    /// <summary>Gets the text <c>AddEnergyStatChatCommandPlugIn_Description</c>.</summary>
    public static string AddEnergyStatChatCommandPlugIn_Description => GetText(nameof(AddEnergyStatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AddEnergyStatChatCommandPlugIn_Name</c>.</summary>
    public static string AddEnergyStatChatCommandPlugIn_Name => GetText(nameof(AddEnergyStatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AddFireBlastForDarkLord_Description</c>.</summary>
    public static string AddFireBlastForDarkLord_Description => GetText(nameof(AddFireBlastForDarkLord_Description));

    /// <summary>Gets the text <c>AddFireBlastForDarkLord_Name</c>.</summary>
    public static string AddFireBlastForDarkLord_Name => GetText(nameof(AddFireBlastForDarkLord_Name));

    /// <summary>Gets the text <c>AddForceForDarkLord_Description</c>.</summary>
    public static string AddForceForDarkLord_Description => GetText(nameof(AddForceForDarkLord_Description));

    /// <summary>Gets the text <c>AddForceForDarkLord_Name</c>.</summary>
    public static string AddForceForDarkLord_Name => GetText(nameof(AddForceForDarkLord_Name));

    /// <summary>Gets the text <c>AddLanceForSummoner_Description</c>.</summary>
    public static string AddLanceForSummoner_Description => GetText(nameof(AddLanceForSummoner_Description));

    /// <summary>Gets the text <c>AddLanceForSummoner_Name</c>.</summary>
    public static string AddLanceForSummoner_Name => GetText(nameof(AddLanceForSummoner_Name));

    /// <summary>Gets the text <c>AddManaRaysForMagicGladiator_Description</c>.</summary>
    public static string AddManaRaysForMagicGladiator_Description => GetText(nameof(AddManaRaysForMagicGladiator_Description));

    /// <summary>Gets the text <c>AddManaRaysForMagicGladiator_Name</c>.</summary>
    public static string AddManaRaysForMagicGladiator_Name => GetText(nameof(AddManaRaysForMagicGladiator_Name));

    /// <summary>Gets the text <c>AddRingOfWarriorLevel40ForNewCharacters_Description</c>.</summary>
    public static string AddRingOfWarriorLevel40ForNewCharacters_Description => GetText(nameof(AddRingOfWarriorLevel40ForNewCharacters_Description));

    /// <summary>Gets the text <c>AddRingOfWarriorLevel40ForNewCharacters_Name</c>.</summary>
    public static string AddRingOfWarriorLevel40ForNewCharacters_Name => GetText(nameof(AddRingOfWarriorLevel40ForNewCharacters_Name));

    /// <summary>Gets the text <c>AddRingOfWarriorLevel80ForNewCharacters_Description</c>.</summary>
    public static string AddRingOfWarriorLevel80ForNewCharacters_Description => GetText(nameof(AddRingOfWarriorLevel80ForNewCharacters_Description));

    /// <summary>Gets the text <c>AddRingOfWarriorLevel80ForNewCharacters_Name</c>.</summary>
    public static string AddRingOfWarriorLevel80ForNewCharacters_Name => GetText(nameof(AddRingOfWarriorLevel80ForNewCharacters_Name));

    /// <summary>Gets the text <c>AddShortBowForFairyElf_Description</c>.</summary>
    public static string AddShortBowForFairyElf_Description => GetText(nameof(AddShortBowForFairyElf_Description));

    /// <summary>Gets the text <c>AddShortBowForFairyElf_Name</c>.</summary>
    public static string AddShortBowForFairyElf_Name => GetText(nameof(AddShortBowForFairyElf_Name));

    /// <summary>Gets the text <c>AddShortSwordForDarkLord_Description</c>.</summary>
    public static string AddShortSwordForDarkLord_Description => GetText(nameof(AddShortSwordForDarkLord_Description));

    /// <summary>Gets the text <c>AddShortSwordForDarkLord_Name</c>.</summary>
    public static string AddShortSwordForDarkLord_Name => GetText(nameof(AddShortSwordForDarkLord_Name));

    /// <summary>Gets the text <c>AddShortSwordForMagicGladiator_Description</c>.</summary>
    public static string AddShortSwordForMagicGladiator_Description => GetText(nameof(AddShortSwordForMagicGladiator_Description));

    /// <summary>Gets the text <c>AddShortSwordForMagicGladiator_Name</c>.</summary>
    public static string AddShortSwordForMagicGladiator_Name => GetText(nameof(AddShortSwordForMagicGladiator_Name));

    /// <summary>Gets the text <c>AddSmallAxeForDarkKnight_Description</c>.</summary>
    public static string AddSmallAxeForDarkKnight_Description => GetText(nameof(AddSmallAxeForDarkKnight_Description));

    /// <summary>Gets the text <c>AddSmallAxeForDarkKnight_Name</c>.</summary>
    public static string AddSmallAxeForDarkKnight_Name => GetText(nameof(AddSmallAxeForDarkKnight_Name));

    /// <summary>Gets the text <c>AddSmallShieldForDarkLord_Description</c>.</summary>
    public static string AddSmallShieldForDarkLord_Description => GetText(nameof(AddSmallShieldForDarkLord_Description));

    /// <summary>Gets the text <c>AddSmallShieldForDarkLord_Name</c>.</summary>
    public static string AddSmallShieldForDarkLord_Name => GetText(nameof(AddSmallShieldForDarkLord_Name));

    /// <summary>Gets the text <c>AddSmallShieldForMagicGladiator_Description</c>.</summary>
    public static string AddSmallShieldForMagicGladiator_Description => GetText(nameof(AddSmallShieldForMagicGladiator_Description));

    /// <summary>Gets the text <c>AddSmallShieldForMagicGladiator_Name</c>.</summary>
    public static string AddSmallShieldForMagicGladiator_Name => GetText(nameof(AddSmallShieldForMagicGladiator_Name));

    /// <summary>Gets the text <c>AddSpiralSlashForMagicGladiator_Description</c>.</summary>
    public static string AddSpiralSlashForMagicGladiator_Description => GetText(nameof(AddSpiralSlashForMagicGladiator_Description));

    /// <summary>Gets the text <c>AddSpiralSlashForMagicGladiator_Name</c>.</summary>
    public static string AddSpiralSlashForMagicGladiator_Name => GetText(nameof(AddSpiralSlashForMagicGladiator_Name));

    /// <summary>Gets the text <c>AddStarfallForFairyElf_Description</c>.</summary>
    public static string AddStarfallForFairyElf_Description => GetText(nameof(AddStarfallForFairyElf_Description));

    /// <summary>Gets the text <c>AddStarfallForFairyElf_Name</c>.</summary>
    public static string AddStarfallForFairyElf_Name => GetText(nameof(AddStarfallForFairyElf_Name));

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

    /// <summary>Gets the text <c>AttackSpeedProfile_BaseDelayMs_Caption</c>.</summary>
    public static string AttackSpeedProfile_BaseDelayMs_Caption => GetText(nameof(AttackSpeedProfile_BaseDelayMs_Caption));

    /// <summary>Gets the text <c>AttackSpeedProfile_MinimumIntervalMs_Caption</c>.</summary>
    public static string AttackSpeedProfile_MinimumIntervalMs_Caption => GetText(nameof(AttackSpeedProfile_MinimumIntervalMs_Caption));

    /// <summary>Gets the text <c>AttackSpeedProfile_ScalingFactor_Caption</c>.</summary>
    public static string AttackSpeedProfile_ScalingFactor_Caption => GetText(nameof(AttackSpeedProfile_ScalingFactor_Caption));

    /// <summary>Gets the text <c>AttackSpeedProfile_SkillId_Caption</c>.</summary>
    public static string AttackSpeedProfile_SkillId_Caption => GetText(nameof(AttackSpeedProfile_SkillId_Caption));

    /// <summary>Gets the text <c>AttackSpeedProfile_SpeedSource_Caption</c>.</summary>
    public static string AttackSpeedProfile_SpeedSource_Caption => GetText(nameof(AttackSpeedProfile_SpeedSource_Caption));

    /// <summary>Gets the text <c>AttackSpeedProfile_SpeedSource_Description</c>.</summary>
    public static string AttackSpeedProfile_SpeedSource_Description => GetText(nameof(AttackSpeedProfile_SpeedSource_Description));

    /// <summary>Gets the text <c>AttackSpeedSource_AttackSpeed</c>.</summary>
    public static string AttackSpeedSource_AttackSpeed => GetText(nameof(AttackSpeedSource_AttackSpeed));

    /// <summary>Gets the text <c>AttackSpeedSource_MagicSpeed</c>.</summary>
    public static string AttackSpeedSource_MagicSpeed => GetText(nameof(AttackSpeedSource_MagicSpeed));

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

    /// <summary>Gets the text <c>BlessJewelConsumeHandlerPlugInConfiguration_RepairTargetItems_Caption</c>.</summary>
    public static string BlessJewelConsumeHandlerPlugInConfiguration_RepairTargetItems_Caption => GetText(nameof(BlessJewelConsumeHandlerPlugInConfiguration_RepairTargetItems_Caption));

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

    /// <summary>Gets the text <c>BotConfiguration_AllowAncientGear_Description</c>.</summary>
    public static string BotConfiguration_AllowAncientGear_Description => GetText(nameof(BotConfiguration_AllowAncientGear_Description));

    /// <summary>Gets the text <c>BotConfiguration_AllowAncientGear_Name</c>.</summary>
    public static string BotConfiguration_AllowAncientGear_Name => GetText(nameof(BotConfiguration_AllowAncientGear_Name));

    /// <summary>Gets the text <c>BotConfiguration_AllowExcellentGear_Description</c>.</summary>
    public static string BotConfiguration_AllowExcellentGear_Description => GetText(nameof(BotConfiguration_AllowExcellentGear_Description));

    /// <summary>Gets the text <c>BotConfiguration_AllowExcellentGear_Name</c>.</summary>
    public static string BotConfiguration_AllowExcellentGear_Name => GetText(nameof(BotConfiguration_AllowExcellentGear_Name));

    /// <summary>Gets the text <c>BotConfiguration_AutoEquipMilestoneWings_Description</c>.</summary>
    public static string BotConfiguration_AutoEquipMilestoneWings_Description => GetText(nameof(BotConfiguration_AutoEquipMilestoneWings_Description));

    /// <summary>Gets the text <c>BotConfiguration_AutoEquipMilestoneWings_Name</c>.</summary>
    public static string BotConfiguration_AutoEquipMilestoneWings_Name => GetText(nameof(BotConfiguration_AutoEquipMilestoneWings_Name));

    /// <summary>Gets the text <c>BotConfiguration_BotCapacityPercent_Description</c>.</summary>
    public static string BotConfiguration_BotCapacityPercent_Description => GetText(nameof(BotConfiguration_BotCapacityPercent_Description));

    /// <summary>Gets the text <c>BotConfiguration_BotCapacityPercent_Name</c>.</summary>
    public static string BotConfiguration_BotCapacityPercent_Name => GetText(nameof(BotConfiguration_BotCapacityPercent_Name));

    /// <summary>Gets the text <c>BotConfiguration_BotsPayResetCosts_Description</c>.</summary>
    public static string BotConfiguration_BotsPayResetCosts_Description => GetText(nameof(BotConfiguration_BotsPayResetCosts_Description));

    /// <summary>Gets the text <c>BotConfiguration_BotsPayResetCosts_Name</c>.</summary>
    public static string BotConfiguration_BotsPayResetCosts_Name => GetText(nameof(BotConfiguration_BotsPayResetCosts_Name));

    /// <summary>Gets the text <c>BotConfiguration_Enabled_Description</c>.</summary>
    public static string BotConfiguration_Enabled_Description => GetText(nameof(BotConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>BotConfiguration_Enabled_Name</c>.</summary>
    public static string BotConfiguration_Enabled_Name => GetText(nameof(BotConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>BotConfiguration_ForbidBossAndGoldenTargets_Description</c>.</summary>
    public static string BotConfiguration_ForbidBossAndGoldenTargets_Description => GetText(nameof(BotConfiguration_ForbidBossAndGoldenTargets_Description));

    /// <summary>Gets the text <c>BotConfiguration_ForbidBossAndGoldenTargets_Name</c>.</summary>
    public static string BotConfiguration_ForbidBossAndGoldenTargets_Name => GetText(nameof(BotConfiguration_ForbidBossAndGoldenTargets_Name));

    /// <summary>Gets the text <c>BotConfiguration_IncludeBotsInLoadIndicators_Description</c>.</summary>
    public static string BotConfiguration_IncludeBotsInLoadIndicators_Description => GetText(nameof(BotConfiguration_IncludeBotsInLoadIndicators_Description));

    /// <summary>Gets the text <c>BotConfiguration_IncludeBotsInLoadIndicators_Name</c>.</summary>
    public static string BotConfiguration_IncludeBotsInLoadIndicators_Name => GetText(nameof(BotConfiguration_IncludeBotsInLoadIndicators_Name));

    /// <summary>Gets the text <c>BotConfiguration_JewelStockPerKind_Description</c>.</summary>
    public static string BotConfiguration_JewelStockPerKind_Description => GetText(nameof(BotConfiguration_JewelStockPerKind_Description));

    /// <summary>Gets the text <c>BotConfiguration_JewelStockPerKind_Name</c>.</summary>
    public static string BotConfiguration_JewelStockPerKind_Name => GetText(nameof(BotConfiguration_JewelStockPerKind_Name));

    /// <summary>Gets the text <c>BotConfiguration_MapsForbiddenForBots_Description</c>.</summary>
    public static string BotConfiguration_MapsForbiddenForBots_Description => GetText(nameof(BotConfiguration_MapsForbiddenForBots_Description));

    /// <summary>Gets the text <c>BotConfiguration_MapsForbiddenForBots_Name</c>.</summary>
    public static string BotConfiguration_MapsForbiddenForBots_Name => GetText(nameof(BotConfiguration_MapsForbiddenForBots_Name));

    /// <summary>Gets the text <c>BotConfiguration_MaxCharactersPerAccount_Description</c>.</summary>
    public static string BotConfiguration_MaxCharactersPerAccount_Description => GetText(nameof(BotConfiguration_MaxCharactersPerAccount_Description));

    /// <summary>Gets the text <c>BotConfiguration_MaxCharactersPerAccount_Name</c>.</summary>
    public static string BotConfiguration_MaxCharactersPerAccount_Name => GetText(nameof(BotConfiguration_MaxCharactersPerAccount_Name));

    /// <summary>Gets the text <c>BotConfiguration_MaxWearItemLevel_Description</c>.</summary>
    public static string BotConfiguration_MaxWearItemLevel_Description => GetText(nameof(BotConfiguration_MaxWearItemLevel_Description));

    /// <summary>Gets the text <c>BotConfiguration_MaxWearItemLevel_Name</c>.</summary>
    public static string BotConfiguration_MaxWearItemLevel_Name => GetText(nameof(BotConfiguration_MaxWearItemLevel_Name));

    /// <summary>Gets the text <c>BotConfiguration_MinOnlineSharePercent_Description</c>.</summary>
    public static string BotConfiguration_MinOnlineSharePercent_Description => GetText(nameof(BotConfiguration_MinOnlineSharePercent_Description));

    /// <summary>Gets the text <c>BotConfiguration_MinOnlineSharePercent_Name</c>.</summary>
    public static string BotConfiguration_MinOnlineSharePercent_Name => GetText(nameof(BotConfiguration_MinOnlineSharePercent_Name));

    /// <summary>Gets the text <c>BotConfiguration_NumberOfAccounts_Description</c>.</summary>
    public static string BotConfiguration_NumberOfAccounts_Description => GetText(nameof(BotConfiguration_NumberOfAccounts_Description));

    /// <summary>Gets the text <c>BotConfiguration_NumberOfAccounts_Name</c>.</summary>
    public static string BotConfiguration_NumberOfAccounts_Name => GetText(nameof(BotConfiguration_NumberOfAccounts_Name));

    /// <summary>Gets the text <c>BotConfiguration_PotionStockCharges_Description</c>.</summary>
    public static string BotConfiguration_PotionStockCharges_Description => GetText(nameof(BotConfiguration_PotionStockCharges_Description));

    /// <summary>Gets the text <c>BotConfiguration_PotionStockCharges_Name</c>.</summary>
    public static string BotConfiguration_PotionStockCharges_Name => GetText(nameof(BotConfiguration_PotionStockCharges_Name));

    /// <summary>Gets the text <c>BotConfiguration_PresenceRotation_Description</c>.</summary>
    public static string BotConfiguration_PresenceRotation_Description => GetText(nameof(BotConfiguration_PresenceRotation_Description));

    /// <summary>Gets the text <c>BotConfiguration_PresenceRotation_Name</c>.</summary>
    public static string BotConfiguration_PresenceRotation_Name => GetText(nameof(BotConfiguration_PresenceRotation_Name));

    /// <summary>Gets the text <c>BotConfiguration_ProofOfConceptAccounts_Description</c>.</summary>
    public static string BotConfiguration_ProofOfConceptAccounts_Description => GetText(nameof(BotConfiguration_ProofOfConceptAccounts_Description));

    /// <summary>Gets the text <c>BotConfiguration_ProofOfConceptAccounts_Name</c>.</summary>
    public static string BotConfiguration_ProofOfConceptAccounts_Name => GetText(nameof(BotConfiguration_ProofOfConceptAccounts_Name));

    /// <summary>Gets the text <c>BotConfiguration_PurgeBots_Description</c>.</summary>
    public static string BotConfiguration_PurgeBots_Description => GetText(nameof(BotConfiguration_PurgeBots_Description));

    /// <summary>Gets the text <c>BotConfiguration_PurgeBots_Name</c>.</summary>
    public static string BotConfiguration_PurgeBots_Name => GetText(nameof(BotConfiguration_PurgeBots_Name));

    /// <summary>Gets the text <c>BotConfiguration_ResetBots_Description</c>.</summary>
    public static string BotConfiguration_ResetBots_Description => GetText(nameof(BotConfiguration_ResetBots_Description));

    /// <summary>Gets the text <c>BotConfiguration_ResetBots_Name</c>.</summary>
    public static string BotConfiguration_ResetBots_Name => GetText(nameof(BotConfiguration_ResetBots_Name));

    /// <summary>Gets the text <c>BotConfiguration_StartAsFreshCharacters_Description</c>.</summary>
    public static string BotConfiguration_StartAsFreshCharacters_Description => GetText(nameof(BotConfiguration_StartAsFreshCharacters_Description));

    /// <summary>Gets the text <c>BotConfiguration_StartAsFreshCharacters_Name</c>.</summary>
    public static string BotConfiguration_StartAsFreshCharacters_Name => GetText(nameof(BotConfiguration_StartAsFreshCharacters_Name));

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

    /// <summary>Gets the text <c>ClearInventoryConfiguration_ConfirmationMessage_Description</c>.</summary>
    public static string ClearInventoryConfiguration_ConfirmationMessage_Description => GetText(nameof(ClearInventoryConfiguration_ConfirmationMessage_Description));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_ConfirmationMessage_Name</c>.</summary>
    public static string ClearInventoryConfiguration_ConfirmationMessage_Name => GetText(nameof(ClearInventoryConfiguration_ConfirmationMessage_Name));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_InventoryClearedMessage_Description</c>.</summary>
    public static string ClearInventoryConfiguration_InventoryClearedMessage_Description => GetText(nameof(ClearInventoryConfiguration_InventoryClearedMessage_Description));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_InventoryClearedMessage_Name</c>.</summary>
    public static string ClearInventoryConfiguration_InventoryClearedMessage_Name => GetText(nameof(ClearInventoryConfiguration_InventoryClearedMessage_Name));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_MoneyCost_Description</c>.</summary>
    public static string ClearInventoryConfiguration_MoneyCost_Description => GetText(nameof(ClearInventoryConfiguration_MoneyCost_Description));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_MoneyCost_Name</c>.</summary>
    public static string ClearInventoryConfiguration_MoneyCost_Name => GetText(nameof(ClearInventoryConfiguration_MoneyCost_Name));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_NotEnoughMoneyMessage_Description</c>.</summary>
    public static string ClearInventoryConfiguration_NotEnoughMoneyMessage_Description => GetText(nameof(ClearInventoryConfiguration_NotEnoughMoneyMessage_Description));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_NotEnoughMoneyMessage_Name</c>.</summary>
    public static string ClearInventoryConfiguration_NotEnoughMoneyMessage_Name => GetText(nameof(ClearInventoryConfiguration_NotEnoughMoneyMessage_Name));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_RequireConfirmation_Description</c>.</summary>
    public static string ClearInventoryConfiguration_RequireConfirmation_Description => GetText(nameof(ClearInventoryConfiguration_RequireConfirmation_Description));

    /// <summary>Gets the text <c>ClearInventoryConfiguration_RequireConfirmation_Name</c>.</summary>
    public static string ClearInventoryConfiguration_RequireConfirmation_Name => GetText(nameof(ClearInventoryConfiguration_RequireConfirmation_Name));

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

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_InviteUrl_Caption</c>.</summary>
    public static string DiscordIntegrationConfiguration_InviteUrl_Caption => GetText(nameof(DiscordIntegrationConfiguration_InviteUrl_Caption));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_InviteUrl_Description</c>.</summary>
    public static string DiscordIntegrationConfiguration_InviteUrl_Description => GetText(nameof(DiscordIntegrationConfiguration_InviteUrl_Description));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceApplicationId_Caption</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceApplicationId_Caption => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceApplicationId_Caption));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceApplicationId_Description</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceApplicationId_Description => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceApplicationId_Description));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Caption</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Caption => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Caption));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Description</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Description => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Description));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Caption</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Caption => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Caption));

    /// <summary>Gets the text <c>DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Description</c>.</summary>
    public static string DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Description => GetText(nameof(DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Description));

    /// <summary>Gets the text <c>DiscordIntegrationFeaturePlugIn_Description</c>.</summary>
    public static string DiscordIntegrationFeaturePlugIn_Description => GetText(nameof(DiscordIntegrationFeaturePlugIn_Description));

    /// <summary>Gets the text <c>DiscordIntegrationFeaturePlugIn_Name</c>.</summary>
    public static string DiscordIntegrationFeaturePlugIn_Name => GetText(nameof(DiscordIntegrationFeaturePlugIn_Name));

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

    /// <summary>Gets the text <c>GatekeeperNpcPlugin_Description</c>.</summary>
    public static string GatekeeperNpcPlugin_Description => GetText(nameof(GatekeeperNpcPlugin_Description));

    /// <summary>Gets the text <c>GatekeeperNpcPlugin_Name</c>.</summary>
    public static string GatekeeperNpcPlugin_Name => GetText(nameof(GatekeeperNpcPlugin_Name));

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

    /// <summary>Gets the text <c>GuildChatBridgeNoticePlugIn_Description</c>.</summary>
    public static string GuildChatBridgeNoticePlugIn_Description => GetText(nameof(GuildChatBridgeNoticePlugIn_Description));

    /// <summary>Gets the text <c>GuildChatBridgeNoticePlugIn_Name</c>.</summary>
    public static string GuildChatBridgeNoticePlugIn_Name => GetText(nameof(GuildChatBridgeNoticePlugIn_Name));

    /// <summary>Gets the text <c>GuildDisconnectChatCommandPlugIn_Description</c>.</summary>
    public static string GuildDisconnectChatCommandPlugIn_Description => GetText(nameof(GuildDisconnectChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GuildDisconnectChatCommandPlugIn_Name</c>.</summary>
    public static string GuildDisconnectChatCommandPlugIn_Name => GetText(nameof(GuildDisconnectChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MaximumMembers_Caption</c>.</summary>
    public static string GuildLimitsConfiguration_MaximumMembers_Caption => GetText(nameof(GuildLimitsConfiguration_MaximumMembers_Caption));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MaximumMembers_Description</c>.</summary>
    public static string GuildLimitsConfiguration_MaximumMembers_Description => GetText(nameof(GuildLimitsConfiguration_MaximumMembers_Description));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MinimumAllianceGuildMembers_Caption</c>.</summary>
    public static string GuildLimitsConfiguration_MinimumAllianceGuildMembers_Caption => GetText(nameof(GuildLimitsConfiguration_MinimumAllianceGuildMembers_Caption));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MinimumAllianceGuildMembers_Description</c>.</summary>
    public static string GuildLimitsConfiguration_MinimumAllianceGuildMembers_Description => GetText(nameof(GuildLimitsConfiguration_MinimumAllianceGuildMembers_Description));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MinimumCreateLevel_Caption</c>.</summary>
    public static string GuildLimitsConfiguration_MinimumCreateLevel_Caption => GetText(nameof(GuildLimitsConfiguration_MinimumCreateLevel_Caption));

    /// <summary>Gets the text <c>GuildLimitsConfiguration_MinimumCreateLevel_Description</c>.</summary>
    public static string GuildLimitsConfiguration_MinimumCreateLevel_Description => GetText(nameof(GuildLimitsConfiguration_MinimumCreateLevel_Description));

    /// <summary>Gets the text <c>GuildLimitsPlugIn_Description</c>.</summary>
    public static string GuildLimitsPlugIn_Description => GetText(nameof(GuildLimitsPlugIn_Description));

    /// <summary>Gets the text <c>GuildLimitsPlugIn_Name</c>.</summary>
    public static string GuildLimitsPlugIn_Name => GetText(nameof(GuildLimitsPlugIn_Name));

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

    /// <summary>Gets the text <c>HappyHourConfiguration_ExcellentDropBonusPerTenThousand_Name</c>.</summary>
    public static string HappyHourConfiguration_ExcellentDropBonusPerTenThousand_Name => GetText(nameof(HappyHourConfiguration_ExcellentDropBonusPerTenThousand_Name));

    /// <summary>Gets the text <c>HappyHourConfiguration_ExperienceMultiplier_Name</c>.</summary>
    public static string HappyHourConfiguration_ExperienceMultiplier_Name => GetText(nameof(HappyHourConfiguration_ExperienceMultiplier_Name));

    /// <summary>Gets the text <c>HappyHourConfiguration_ItemDropBonusPercent_Name</c>.</summary>
    public static string HappyHourConfiguration_ItemDropBonusPercent_Name => GetText(nameof(HappyHourConfiguration_ItemDropBonusPercent_Name));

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

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_AnnounceDeath_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_AnnounceDeath_Caption => GetText(nameof(InvasionSpawnConfiguration_AnnounceDeath_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_Count_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_Count_Caption => GetText(nameof(InvasionSpawnConfiguration_Count_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_IsSpawnOnAllMaps_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_IsSpawnOnAllMaps_Caption => GetText(nameof(InvasionSpawnConfiguration_IsSpawnOnAllMaps_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_MapIds_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_MapIds_Caption => GetText(nameof(InvasionSpawnConfiguration_MapIds_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_MapStrategy_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_MapStrategy_Caption => GetText(nameof(InvasionSpawnConfiguration_MapStrategy_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_MonsterId_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_MonsterId_Caption => GetText(nameof(InvasionSpawnConfiguration_MonsterId_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_X_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_X_Caption => GetText(nameof(InvasionSpawnConfiguration_X_Caption));

    /// <summary>Gets the text <c>InvasionSpawnConfiguration_Y_Caption</c>.</summary>
    public static string InvasionSpawnConfiguration_Y_Caption => GetText(nameof(InvasionSpawnConfiguration_Y_Caption));

    /// <summary>Gets the text <c>InventoryExtensionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string InventoryExtensionConsumeHandlerPlugIn_Description => GetText(nameof(InventoryExtensionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>InventoryExtensionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string InventoryExtensionConsumeHandlerPlugIn_Name => GetText(nameof(InventoryExtensionConsumeHandlerPlugIn_Name));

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

    /// <summary>Gets the text <c>ItemRegistrationConfiguration_Rules_Description</c>.</summary>
    public static string ItemRegistrationConfiguration_Rules_Description => GetText(nameof(ItemRegistrationConfiguration_Rules_Description));

    /// <summary>Gets the text <c>ItemRegistrationConfiguration_Rules_Name</c>.</summary>
    public static string ItemRegistrationConfiguration_Rules_Name => GetText(nameof(ItemRegistrationConfiguration_Rules_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_AddsOption_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_AddsOption_Description => GetText(nameof(ItemUpgradeConfiguration_AddsOption_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_AddsOption_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_AddsOption_Name => GetText(nameof(ItemUpgradeConfiguration_AddsOption_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_BoostOptionType_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_BoostOptionType_Description => GetText(nameof(ItemUpgradeConfiguration_BoostOptionType_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_BoostOptionType_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_BoostOptionType_Name => GetText(nameof(ItemUpgradeConfiguration_BoostOptionType_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_FailResult_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_FailResult_Description => GetText(nameof(ItemUpgradeConfiguration_FailResult_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_FailResult_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_FailResult_Name => GetText(nameof(ItemUpgradeConfiguration_FailResult_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_IncreasesOption_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_IncreasesOption_Description => GetText(nameof(ItemUpgradeConfiguration_IncreasesOption_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_IncreasesOption_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_IncreasesOption_Name => GetText(nameof(ItemUpgradeConfiguration_IncreasesOption_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_OptionType_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_OptionType_Description => GetText(nameof(ItemUpgradeConfiguration_OptionType_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_OptionType_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_OptionType_Name => GetText(nameof(ItemUpgradeConfiguration_OptionType_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_SuccessChanceBoost_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_SuccessChanceBoost_Description => GetText(nameof(ItemUpgradeConfiguration_SuccessChanceBoost_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_SuccessChanceBoost_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_SuccessChanceBoost_Name => GetText(nameof(ItemUpgradeConfiguration_SuccessChanceBoost_Name));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_SuccessChance_Description</c>.</summary>
    public static string ItemUpgradeConfiguration_SuccessChance_Description => GetText(nameof(ItemUpgradeConfiguration_SuccessChance_Description));

    /// <summary>Gets the text <c>ItemUpgradeConfiguration_SuccessChance_Name</c>.</summary>
    public static string ItemUpgradeConfiguration_SuccessChance_Name => GetText(nameof(ItemUpgradeConfiguration_SuccessChance_Name));

    /// <summary>Gets the text <c>KanturuGatewayPlugIn_Description</c>.</summary>
    public static string KanturuGatewayPlugIn_Description => GetText(nameof(KanturuGatewayPlugIn_Description));

    /// <summary>Gets the text <c>KanturuGatewayPlugIn_Name</c>.</summary>
    public static string KanturuGatewayPlugIn_Name => GetText(nameof(KanturuGatewayPlugIn_Name));

    /// <summary>Gets the text <c>KanturuStartConfiguration_EventDefinition_Caption</c>.</summary>
    public static string KanturuStartConfiguration_EventDefinition_Caption => GetText(nameof(KanturuStartConfiguration_EventDefinition_Caption));

    /// <summary>Gets the text <c>KanturuStartConfiguration_TowerOpenDuration_Description</c>.</summary>
    public static string KanturuStartConfiguration_TowerOpenDuration_Description => GetText(nameof(KanturuStartConfiguration_TowerOpenDuration_Description));

    /// <summary>Gets the text <c>KanturuStartConfiguration_TowerOpenDuration_Name</c>.</summary>
    public static string KanturuStartConfiguration_TowerOpenDuration_Name => GetText(nameof(KanturuStartConfiguration_TowerOpenDuration_Name));

    /// <summary>Gets the text <c>KanturuStartConfiguration_TowerOpenUntilUtc_Description</c>.</summary>
    public static string KanturuStartConfiguration_TowerOpenUntilUtc_Description => GetText(nameof(KanturuStartConfiguration_TowerOpenUntilUtc_Description));

    /// <summary>Gets the text <c>KanturuStartConfiguration_TowerOpenUntilUtc_Name</c>.</summary>
    public static string KanturuStartConfiguration_TowerOpenUntilUtc_Name => GetText(nameof(KanturuStartConfiguration_TowerOpenUntilUtc_Name));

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

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_HealthPerInterval_Caption</c>.</summary>
    public static string KundunHealthRefillConfiguration_HealthPerInterval_Caption => GetText(nameof(KundunHealthRefillConfiguration_HealthPerInterval_Caption));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_HealthPerInterval_Description</c>.</summary>
    public static string KundunHealthRefillConfiguration_HealthPerInterval_Description => GetText(nameof(KundunHealthRefillConfiguration_HealthPerInterval_Description));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_HealthPerSecond_Caption</c>.</summary>
    public static string KundunHealthRefillConfiguration_HealthPerSecond_Caption => GetText(nameof(KundunHealthRefillConfiguration_HealthPerSecond_Caption));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_HealthPerSecond_Description</c>.</summary>
    public static string KundunHealthRefillConfiguration_HealthPerSecond_Description => GetText(nameof(KundunHealthRefillConfiguration_HealthPerSecond_Description));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_Interval_Caption</c>.</summary>
    public static string KundunHealthRefillConfiguration_Interval_Caption => GetText(nameof(KundunHealthRefillConfiguration_Interval_Caption));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_Interval_Description</c>.</summary>
    public static string KundunHealthRefillConfiguration_Interval_Description => GetText(nameof(KundunHealthRefillConfiguration_Interval_Description));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_MonsterNumber_Caption</c>.</summary>
    public static string KundunHealthRefillConfiguration_MonsterNumber_Caption => GetText(nameof(KundunHealthRefillConfiguration_MonsterNumber_Caption));

    /// <summary>Gets the text <c>KundunHealthRefillConfiguration_MonsterNumber_Description</c>.</summary>
    public static string KundunHealthRefillConfiguration_MonsterNumber_Description => GetText(nameof(KundunHealthRefillConfiguration_MonsterNumber_Description));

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

    /// <summary>Gets the text <c>LearnSkillsByLevelPlugInConfiguration_MinimumLevel_Name</c>.</summary>
    public static string LearnSkillsByLevelPlugInConfiguration_MinimumLevel_Name => GetText(nameof(LearnSkillsByLevelPlugInConfiguration_MinimumLevel_Name));

    /// <summary>Gets the text <c>LearnSkillsByLevelPlugInConfiguration_SkillNumber_Name</c>.</summary>
    public static string LearnSkillsByLevelPlugInConfiguration_SkillNumber_Name => GetText(nameof(LearnSkillsByLevelPlugInConfiguration_SkillNumber_Name));

    /// <summary>Gets the text <c>LearnSkillsByLevelPlugInConfiguration_Skills_Name</c>.</summary>
    public static string LearnSkillsByLevelPlugInConfiguration_Skills_Name => GetText(nameof(LearnSkillsByLevelPlugInConfiguration_Skills_Name));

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

    /// <summary>Gets the text <c>LoginTimeoutPlugInConfiguration_Timeout_Caption</c>.</summary>
    public static string LoginTimeoutPlugInConfiguration_Timeout_Caption => GetText(nameof(LoginTimeoutPlugInConfiguration_Timeout_Caption));

    /// <summary>Gets the text <c>LoginTimeoutPlugIn_Description</c>.</summary>
    public static string LoginTimeoutPlugIn_Description => GetText(nameof(LoginTimeoutPlugIn_Description));

    /// <summary>Gets the text <c>LoginTimeoutPlugIn_Name</c>.</summary>
    public static string LoginTimeoutPlugIn_Name => GetText(nameof(LoginTimeoutPlugIn_Name));

    /// <summary>Gets the text <c>LostConnectionDetectionConfiguration_Timeout_Description</c>.</summary>
    public static string LostConnectionDetectionConfiguration_Timeout_Description => GetText(nameof(LostConnectionDetectionConfiguration_Timeout_Description));

    /// <summary>Gets the text <c>LostConnectionDetectionConfiguration_Timeout_Name</c>.</summary>
    public static string LostConnectionDetectionConfiguration_Timeout_Name => GetText(nameof(LostConnectionDetectionConfiguration_Timeout_Name));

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

    /// <summary>Gets the text <c>MapRule_ExpBonusPercent_Caption</c>.</summary>
    public static string MapRule_ExpBonusPercent_Caption => GetText(nameof(MapRule_ExpBonusPercent_Caption));

    /// <summary>Gets the text <c>MapRule_ExpBonusPercent_Description</c>.</summary>
    public static string MapRule_ExpBonusPercent_Description => GetText(nameof(MapRule_ExpBonusPercent_Description));

    /// <summary>Gets the text <c>MapRule_ItemDropBonusPercent_Caption</c>.</summary>
    public static string MapRule_ItemDropBonusPercent_Caption => GetText(nameof(MapRule_ItemDropBonusPercent_Caption));

    /// <summary>Gets the text <c>MapRule_ItemDropBonusPercent_Description</c>.</summary>
    public static string MapRule_ItemDropBonusPercent_Description => GetText(nameof(MapRule_ItemDropBonusPercent_Description));

    /// <summary>Gets the text <c>MapRule_MapNumber_Caption</c>.</summary>
    public static string MapRule_MapNumber_Caption => GetText(nameof(MapRule_MapNumber_Caption));

    /// <summary>Gets the text <c>MapRule_MapNumber_Description</c>.</summary>
    public static string MapRule_MapNumber_Description => GetText(nameof(MapRule_MapNumber_Description));

    /// <summary>Gets the text <c>MapRule_PkPenaltyEnabled_Caption</c>.</summary>
    public static string MapRule_PkPenaltyEnabled_Caption => GetText(nameof(MapRule_PkPenaltyEnabled_Caption));

    /// <summary>Gets the text <c>MapRule_PkPenaltyEnabled_Description</c>.</summary>
    public static string MapRule_PkPenaltyEnabled_Description => GetText(nameof(MapRule_PkPenaltyEnabled_Description));

    /// <summary>Gets the text <c>MapRule_PvpEnabled_Caption</c>.</summary>
    public static string MapRule_PvpEnabled_Caption => GetText(nameof(MapRule_PvpEnabled_Caption));

    /// <summary>Gets the text <c>MapRule_PvpEnabled_Description</c>.</summary>
    public static string MapRule_PvpEnabled_Description => GetText(nameof(MapRule_PvpEnabled_Description));

    /// <summary>Gets the text <c>MapRule_ZenDropBonusPercent_Caption</c>.</summary>
    public static string MapRule_ZenDropBonusPercent_Caption => GetText(nameof(MapRule_ZenDropBonusPercent_Caption));

    /// <summary>Gets the text <c>MapRule_ZenDropBonusPercent_Description</c>.</summary>
    public static string MapRule_ZenDropBonusPercent_Description => GetText(nameof(MapRule_ZenDropBonusPercent_Description));

    /// <summary>Gets the text <c>MapRulesConfiguration_Enabled_Caption</c>.</summary>
    public static string MapRulesConfiguration_Enabled_Caption => GetText(nameof(MapRulesConfiguration_Enabled_Caption));

    /// <summary>Gets the text <c>MapRulesConfiguration_Enabled_Description</c>.</summary>
    public static string MapRulesConfiguration_Enabled_Description => GetText(nameof(MapRulesConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>MapRulesConfiguration_Rules_Caption</c>.</summary>
    public static string MapRulesConfiguration_Rules_Caption => GetText(nameof(MapRulesConfiguration_Rules_Caption));

    /// <summary>Gets the text <c>MapRulesConfiguration_Rules_Description</c>.</summary>
    public static string MapRulesConfiguration_Rules_Description => GetText(nameof(MapRulesConfiguration_Rules_Description));

    /// <summary>Gets the text <c>MapRulesPlugIn_Description</c>.</summary>
    public static string MapRulesPlugIn_Description => GetText(nameof(MapRulesPlugIn_Description));

    /// <summary>Gets the text <c>MapRulesPlugIn_Name</c>.</summary>
    public static string MapRulesPlugIn_Name => GetText(nameof(MapRulesPlugIn_Name));

    /// <summary>Gets the text <c>MaximumConnectionsPerIpPlugInConfiguration_MaximumConnectionsPerIp_Caption</c>.</summary>
    public static string MaximumConnectionsPerIpPlugInConfiguration_MaximumConnectionsPerIp_Caption => GetText(nameof(MaximumConnectionsPerIpPlugInConfiguration_MaximumConnectionsPerIp_Caption));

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

    /// <summary>Gets the text <c>MiniGameStartConfiguration_EntranceClosedMessage_Name</c>.</summary>
    public static string MiniGameStartConfiguration_EntranceClosedMessage_Name => GetText(nameof(MiniGameStartConfiguration_EntranceClosedMessage_Name));

    /// <summary>Gets the text <c>MiniGameStartConfiguration_EntranceOpenedMessage_Name</c>.</summary>
    public static string MiniGameStartConfiguration_EntranceOpenedMessage_Name => GetText(nameof(MiniGameStartConfiguration_EntranceOpenedMessage_Name));

    /// <summary>Gets the text <c>MonsterAmountConfiguration_MapNumber_Name</c>.</summary>
    public static string MonsterAmountConfiguration_MapNumber_Name => GetText(nameof(MonsterAmountConfiguration_MapNumber_Name));

    /// <summary>Gets the text <c>MonsterAmountConfiguration_Maps_Name</c>.</summary>
    public static string MonsterAmountConfiguration_Maps_Name => GetText(nameof(MonsterAmountConfiguration_Maps_Name));

    /// <summary>Gets the text <c>MonsterAmountConfiguration_Multiplier_Name</c>.</summary>
    public static string MonsterAmountConfiguration_Multiplier_Name => GetText(nameof(MonsterAmountConfiguration_Multiplier_Name));

    /// <summary>Gets the text <c>MonsterAmountPlugIn_Description</c>.</summary>
    public static string MonsterAmountPlugIn_Description => GetText(nameof(MonsterAmountPlugIn_Description));

    /// <summary>Gets the text <c>MonsterAmountPlugIn_Name</c>.</summary>
    public static string MonsterAmountPlugIn_Name => GetText(nameof(MonsterAmountPlugIn_Name));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_AttackRatePercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_AttackRatePercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_AttackRatePercentage_Caption));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_DamagePercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_DamagePercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_DamagePercentage_Caption));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_DefensePercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_DefensePercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_DefensePercentage_Caption));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_DefenseRatePercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_DefenseRatePercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_DefenseRatePercentage_Caption));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_HealthPercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_HealthPercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_HealthPercentage_Caption));

    /// <summary>Gets the text <c>MonsterAttributeScalerConfiguration_ScaleAllPercentage_Caption</c>.</summary>
    public static string MonsterAttributeScalerConfiguration_ScaleAllPercentage_Caption => GetText(nameof(MonsterAttributeScalerConfiguration_ScaleAllPercentage_Caption));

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

    /// <summary>Gets the text <c>MuHelperConfiguration_CostPerStage_Description</c>.</summary>
    public static string MuHelperConfiguration_CostPerStage_Description => GetText(nameof(MuHelperConfiguration_CostPerStage_Description));

    /// <summary>Gets the text <c>MuHelperConfiguration_CostPerStage_Name</c>.</summary>
    public static string MuHelperConfiguration_CostPerStage_Name => GetText(nameof(MuHelperConfiguration_CostPerStage_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_Enabled_Description</c>.</summary>
    public static string MuHelperConfiguration_Enabled_Description => GetText(nameof(MuHelperConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>MuHelperConfiguration_Enabled_Name</c>.</summary>
    public static string MuHelperConfiguration_Enabled_Name => GetText(nameof(MuHelperConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_MaxLevel_Name</c>.</summary>
    public static string MuHelperConfiguration_MaxLevel_Name => GetText(nameof(MuHelperConfiguration_MaxLevel_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_MinLevel_Name</c>.</summary>
    public static string MuHelperConfiguration_MinLevel_Name => GetText(nameof(MuHelperConfiguration_MinLevel_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_PayInterval_Name</c>.</summary>
    public static string MuHelperConfiguration_PayInterval_Name => GetText(nameof(MuHelperConfiguration_PayInterval_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_StageInterval_Description</c>.</summary>
    public static string MuHelperConfiguration_StageInterval_Description => GetText(nameof(MuHelperConfiguration_StageInterval_Description));

    /// <summary>Gets the text <c>MuHelperConfiguration_StageInterval_Name</c>.</summary>
    public static string MuHelperConfiguration_StageInterval_Name => GetText(nameof(MuHelperConfiguration_StageInterval_Name));

    /// <summary>Gets the text <c>MuHelperConfiguration_VipMinLevel_Name</c>.</summary>
    public static string MuHelperConfiguration_VipMinLevel_Name => GetText(nameof(MuHelperConfiguration_VipMinLevel_Name));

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

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_InsufficientVipLevelMessage_Description</c>.</summary>
    public static string NpcChatCommandConfiguration_InsufficientVipLevelMessage_Description => GetText(nameof(NpcChatCommandConfiguration_InsufficientVipLevelMessage_Description));

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_InsufficientVipLevelMessage_Name</c>.</summary>
    public static string NpcChatCommandConfiguration_InsufficientVipLevelMessage_Name => GetText(nameof(NpcChatCommandConfiguration_InsufficientVipLevelMessage_Name));

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_MinimumVipLevel_Description</c>.</summary>
    public static string NpcChatCommandConfiguration_MinimumVipLevel_Description => GetText(nameof(NpcChatCommandConfiguration_MinimumVipLevel_Description));

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_MinimumVipLevel_Name</c>.</summary>
    public static string NpcChatCommandConfiguration_MinimumVipLevel_Name => GetText(nameof(NpcChatCommandConfiguration_MinimumVipLevel_Name));

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_OpenMerchantNpc_Description</c>.</summary>
    public static string NpcChatCommandConfiguration_OpenMerchantNpc_Description => GetText(nameof(NpcChatCommandConfiguration_OpenMerchantNpc_Description));

    /// <summary>Gets the text <c>NpcChatCommandConfiguration_OpenMerchantNpc_Name</c>.</summary>
    public static string NpcChatCommandConfiguration_OpenMerchantNpc_Name => GetText(nameof(NpcChatCommandConfiguration_OpenMerchantNpc_Name));

    /// <summary>Gets the text <c>NpcChatCommandPlugIn_Description</c>.</summary>
    public static string NpcChatCommandPlugIn_Description => GetText(nameof(NpcChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>NpcChatCommandPlugIn_Name</c>.</summary>
    public static string NpcChatCommandPlugIn_Name => GetText(nameof(NpcChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_AcceptedItemGroup_Description</c>.</summary>
    public static string NpcItemRegistrationRule_AcceptedItemGroup_Description => GetText(nameof(NpcItemRegistrationRule_AcceptedItemGroup_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_AcceptedItemGroup_Name</c>.</summary>
    public static string NpcItemRegistrationRule_AcceptedItemGroup_Name => GetText(nameof(NpcItemRegistrationRule_AcceptedItemGroup_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_AcceptedItemNumber_Description</c>.</summary>
    public static string NpcItemRegistrationRule_AcceptedItemNumber_Description => GetText(nameof(NpcItemRegistrationRule_AcceptedItemNumber_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_AcceptedItemNumber_Name</c>.</summary>
    public static string NpcItemRegistrationRule_AcceptedItemNumber_Name => GetText(nameof(NpcItemRegistrationRule_AcceptedItemNumber_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_NpcNumber_Description</c>.</summary>
    public static string NpcItemRegistrationRule_NpcNumber_Description => GetText(nameof(NpcItemRegistrationRule_NpcNumber_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_NpcNumber_Name</c>.</summary>
    public static string NpcItemRegistrationRule_NpcNumber_Name => GetText(nameof(NpcItemRegistrationRule_NpcNumber_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RequiredItemsCount_Description</c>.</summary>
    public static string NpcItemRegistrationRule_RequiredItemsCount_Description => GetText(nameof(NpcItemRegistrationRule_RequiredItemsCount_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RequiredItemsCount_Name</c>.</summary>
    public static string NpcItemRegistrationRule_RequiredItemsCount_Name => GetText(nameof(NpcItemRegistrationRule_RequiredItemsCount_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RewardDropItemGroup_Description</c>.</summary>
    public static string NpcItemRegistrationRule_RewardDropItemGroup_Description => GetText(nameof(NpcItemRegistrationRule_RewardDropItemGroup_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RewardDropItemGroup_Name</c>.</summary>
    public static string NpcItemRegistrationRule_RewardDropItemGroup_Name => GetText(nameof(NpcItemRegistrationRule_RewardDropItemGroup_Name));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RewardZen_Description</c>.</summary>
    public static string NpcItemRegistrationRule_RewardZen_Description => GetText(nameof(NpcItemRegistrationRule_RewardZen_Description));

    /// <summary>Gets the text <c>NpcItemRegistrationRule_RewardZen_Name</c>.</summary>
    public static string NpcItemRegistrationRule_RewardZen_Name => GetText(nameof(NpcItemRegistrationRule_RewardZen_Name));

    /// <summary>Gets the text <c>NpcTalkPlugInConfiguration_Npc_Description</c>.</summary>
    public static string NpcTalkPlugInConfiguration_Npc_Description => GetText(nameof(NpcTalkPlugInConfiguration_Npc_Description));

    /// <summary>Gets the text <c>NpcTalkPlugInConfiguration_Npc_Name</c>.</summary>
    public static string NpcTalkPlugInConfiguration_Npc_Name => GetText(nameof(NpcTalkPlugInConfiguration_Npc_Name));

    /// <summary>Gets the text <c>OfflineLevelingChatCommandPlugIn_Description</c>.</summary>
    public static string OfflineLevelingChatCommandPlugIn_Description => GetText(nameof(OfflineLevelingChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OfflineLevelingChatCommandPlugIn_Name</c>.</summary>
    public static string OfflineLevelingChatCommandPlugIn_Name => GetText(nameof(OfflineLevelingChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OnlineChatCommandPlugIn_Description</c>.</summary>
    public static string OnlineChatCommandPlugIn_Description => GetText(nameof(OnlineChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OnlineChatCommandPlugIn_Name</c>.</summary>
    public static string OnlineChatCommandPlugIn_Name => GetText(nameof(OnlineChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Description</c>.</summary>
    public static string OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Description => GetText(nameof(OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Description));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Name</c>.</summary>
    public static string OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Name => GetText(nameof(OpenWarehouseChatCommandConfiguration_InsufficientVipLevelMessage_Name));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Description</c>.</summary>
    public static string OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Description => GetText(nameof(OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Description));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Name</c>.</summary>
    public static string OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Name => GetText(nameof(OpenWarehouseChatCommandConfiguration_MinimumVipLevel_Name));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandPlugIn_Description</c>.</summary>
    public static string OpenWarehouseChatCommandPlugIn_Description => GetText(nameof(OpenWarehouseChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OpenWarehouseChatCommandPlugIn_Name</c>.</summary>
    public static string OpenWarehouseChatCommandPlugIn_Name => GetText(nameof(OpenWarehouseChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PKClearConfiguration_AllowRegularPlayers_Description</c>.</summary>
    public static string PKClearConfiguration_AllowRegularPlayers_Description => GetText(nameof(PKClearConfiguration_AllowRegularPlayers_Description));

    /// <summary>Gets the text <c>PKClearConfiguration_AllowRegularPlayers_Name</c>.</summary>
    public static string PKClearConfiguration_AllowRegularPlayers_Name => GetText(nameof(PKClearConfiguration_AllowRegularPlayers_Name));

    /// <summary>Gets the text <c>PKClearConfiguration_ZenCostPerKill_Description</c>.</summary>
    public static string PKClearConfiguration_ZenCostPerKill_Description => GetText(nameof(PKClearConfiguration_ZenCostPerKill_Description));

    /// <summary>Gets the text <c>PKClearConfiguration_ZenCostPerKill_Name</c>.</summary>
    public static string PKClearConfiguration_ZenCostPerKill_Name => GetText(nameof(PKClearConfiguration_ZenCostPerKill_Name));

    /// <summary>Gets the text <c>PartyAutoRejoinPlugIn_Description</c>.</summary>
    public static string PartyAutoRejoinPlugIn_Description => GetText(nameof(PartyAutoRejoinPlugIn_Description));

    /// <summary>Gets the text <c>PartyAutoRejoinPlugIn_Name</c>.</summary>
    public static string PartyAutoRejoinPlugIn_Name => GetText(nameof(PartyAutoRejoinPlugIn_Name));

    /// <summary>Gets the text <c>PeriodicInvasionConfiguration_ForceSingleMap_Name</c>.</summary>
    public static string PeriodicInvasionConfiguration_ForceSingleMap_Name => GetText(nameof(PeriodicInvasionConfiguration_ForceSingleMap_Name));

    /// <summary>Gets the text <c>PeriodicInvasionConfiguration_Mobs_Name</c>.</summary>
    public static string PeriodicInvasionConfiguration_Mobs_Name => GetText(nameof(PeriodicInvasionConfiguration_Mobs_Name));

    /// <summary>Gets the text <c>PeriodicSaveProgressPlugInConfiguration_Interval_Name</c>.</summary>
    public static string PeriodicSaveProgressPlugInConfiguration_Interval_Name => GetText(nameof(PeriodicSaveProgressPlugInConfiguration_Interval_Name));

    /// <summary>Gets the text <c>PeriodicSaveProgressPlugIn_Description</c>.</summary>
    public static string PeriodicSaveProgressPlugIn_Description => GetText(nameof(PeriodicSaveProgressPlugIn_Description));

    /// <summary>Gets the text <c>PeriodicSaveProgressPlugIn_Name</c>.</summary>
    public static string PeriodicSaveProgressPlugIn_Name => GetText(nameof(PeriodicSaveProgressPlugIn_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_AllowedServerIds_Description</c>.</summary>
    public static string PeriodicTaskConfiguration_AllowedServerIds_Description => GetText(nameof(PeriodicTaskConfiguration_AllowedServerIds_Description));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_AllowedServerIds_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_AllowedServerIds_Name => GetText(nameof(PeriodicTaskConfiguration_AllowedServerIds_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_EndMessage_Description</c>.</summary>
    public static string PeriodicTaskConfiguration_EndMessage_Description => GetText(nameof(PeriodicTaskConfiguration_EndMessage_Description));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_EndMessage_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_EndMessage_Name => GetText(nameof(PeriodicTaskConfiguration_EndMessage_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_PreStartMessageDelay_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_PreStartMessageDelay_Name => GetText(nameof(PeriodicTaskConfiguration_PreStartMessageDelay_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_StartMessage_Description</c>.</summary>
    public static string PeriodicTaskConfiguration_StartMessage_Description => GetText(nameof(PeriodicTaskConfiguration_StartMessage_Description));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_StartMessage_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_StartMessage_Name => GetText(nameof(PeriodicTaskConfiguration_StartMessage_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_TaskDuration_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_TaskDuration_Name => GetText(nameof(PeriodicTaskConfiguration_TaskDuration_Name));

    /// <summary>Gets the text <c>PeriodicTaskConfiguration_Timetable_Name</c>.</summary>
    public static string PeriodicTaskConfiguration_Timetable_Name => GetText(nameof(PeriodicTaskConfiguration_Timetable_Name));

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

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_ExperienceLossPercentage_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_ExperienceLossPercentage_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_ExperienceLossPercentage_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_IsMaster_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_IsMaster_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_IsMaster_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_LossesPerLevel_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_LossesPerLevel_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_LossesPerLevel_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_Losses_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_Losses_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_Losses_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_MinimumLevel_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_MinimumLevel_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_MinimumLevel_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugInConfiguration_State_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugInConfiguration_State_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugInConfiguration_State_Name));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugIn_Description</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugIn_Description => GetText(nameof(PlayerLosesExperienceAfterDeathPlugIn_Description));

    /// <summary>Gets the text <c>PlayerLosesExperienceAfterDeathPlugIn_Name</c>.</summary>
    public static string PlayerLosesExperienceAfterDeathPlugIn_Name => GetText(nameof(PlayerLosesExperienceAfterDeathPlugIn_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugInConfiguration_InventoryMoneyLossPercentage_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugInConfiguration_InventoryMoneyLossPercentage_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugInConfiguration_InventoryMoneyLossPercentage_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugInConfiguration_IsMaster_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugInConfiguration_IsMaster_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugInConfiguration_IsMaster_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugInConfiguration_LossesPerLevel_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugInConfiguration_LossesPerLevel_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugInConfiguration_LossesPerLevel_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugInConfiguration_MinimumLevel_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugInConfiguration_MinimumLevel_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugInConfiguration_MinimumLevel_Name));

    /// <summary>Gets the text <c>PlayerLosesMoneyAfterDeathPlugInConfiguration_VaultMoneyLossPercentage_Name</c>.</summary>
    public static string PlayerLosesMoneyAfterDeathPlugInConfiguration_VaultMoneyLossPercentage_Name => GetText(nameof(PlayerLosesMoneyAfterDeathPlugInConfiguration_VaultMoneyLossPercentage_Name));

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

    /// <summary>Gets the text <c>QuestMonsterKillCountPlugInConfiguration_Message_Name</c>.</summary>
    public static string QuestMonsterKillCountPlugInConfiguration_Message_Name => GetText(nameof(QuestMonsterKillCountPlugInConfiguration_Message_Name));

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

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Description</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Description => GetText(nameof(RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Description));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Name));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_CooldownTime_Description</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_CooldownTime_Description => GetText(nameof(RecoverConsumeHandlerConfiguration_CooldownTime_Description));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_CooldownTime_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_CooldownTime_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_CooldownTime_Name));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Description</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Description => GetText(nameof(RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Description));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Name));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_RecoverPercentageIncreaseByPotionLevel_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_RecoverPercentageIncreaseByPotionLevel_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_RecoverPercentageIncreaseByPotionLevel_Name));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_RecoverSteps_Description</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_RecoverSteps_Description => GetText(nameof(RecoverConsumeHandlerConfiguration_RecoverSteps_Description));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_RecoverSteps_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_RecoverSteps_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_RecoverSteps_Name));

    /// <summary>Gets the text <c>RecoverConsumeHandlerConfiguration_TotalRecoverPercentage_Name</c>.</summary>
    public static string RecoverConsumeHandlerConfiguration_TotalRecoverPercentage_Name => GetText(nameof(RecoverConsumeHandlerConfiguration_TotalRecoverPercentage_Name));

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

    /// <summary>Gets the text <c>ResetCharacterNpcPlugin_Description</c>.</summary>
    public static string ResetCharacterNpcPlugin_Description => GetText(nameof(ResetCharacterNpcPlugin_Description));

    /// <summary>Gets the text <c>ResetCharacterNpcPlugin_Name</c>.</summary>
    public static string ResetCharacterNpcPlugin_Name => GetText(nameof(ResetCharacterNpcPlugin_Name));

    /// <summary>Gets the text <c>ResetChatCommandPlugIn_Description</c>.</summary>
    public static string ResetChatCommandPlugIn_Description => GetText(nameof(ResetChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetChatCommandPlugIn_Name</c>.</summary>
    public static string ResetChatCommandPlugIn_Name => GetText(nameof(ResetChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ResetConfiguration_ItemCostTiers_Name</c>.</summary>
    public static string ResetConfiguration_ItemCostTiers_Name => GetText(nameof(ResetConfiguration_ItemCostTiers_Name));

    /// <summary>Gets the text <c>ResetConfiguration_LevelAfterReset_Name</c>.</summary>
    public static string ResetConfiguration_LevelAfterReset_Name => GetText(nameof(ResetConfiguration_LevelAfterReset_Name));

    /// <summary>Gets the text <c>ResetConfiguration_LogOut_Name</c>.</summary>
    public static string ResetConfiguration_LogOut_Name => GetText(nameof(ResetConfiguration_LogOut_Name));

    /// <summary>Gets the text <c>ResetConfiguration_MoveHome_Name</c>.</summary>
    public static string ResetConfiguration_MoveHome_Name => GetText(nameof(ResetConfiguration_MoveHome_Name));

    /// <summary>Gets the text <c>ResetConfiguration_MultiplyPointsByResetCount_Name</c>.</summary>
    public static string ResetConfiguration_MultiplyPointsByResetCount_Name => GetText(nameof(ResetConfiguration_MultiplyPointsByResetCount_Name));

    /// <summary>Gets the text <c>ResetConfiguration_MultiplyRequiredMoneyByResetCount_Name</c>.</summary>
    public static string ResetConfiguration_MultiplyRequiredMoneyByResetCount_Name => GetText(nameof(ResetConfiguration_MultiplyRequiredMoneyByResetCount_Name));

    /// <summary>Gets the text <c>ResetConfiguration_PointsPerReset_Name</c>.</summary>
    public static string ResetConfiguration_PointsPerReset_Name => GetText(nameof(ResetConfiguration_PointsPerReset_Name));

    /// <summary>Gets the text <c>ResetConfiguration_PointsTiers_Name</c>.</summary>
    public static string ResetConfiguration_PointsTiers_Name => GetText(nameof(ResetConfiguration_PointsTiers_Name));

    /// <summary>Gets the text <c>ResetConfiguration_ReplacePointsPerReset_Name</c>.</summary>
    public static string ResetConfiguration_ReplacePointsPerReset_Name => GetText(nameof(ResetConfiguration_ReplacePointsPerReset_Name));

    /// <summary>Gets the text <c>ResetConfiguration_RequiredLevel_Name</c>.</summary>
    public static string ResetConfiguration_RequiredLevel_Name => GetText(nameof(ResetConfiguration_RequiredLevel_Name));

    /// <summary>Gets the text <c>ResetConfiguration_RequiredMoney_Name</c>.</summary>
    public static string ResetConfiguration_RequiredMoney_Name => GetText(nameof(ResetConfiguration_RequiredMoney_Name));

    /// <summary>Gets the text <c>ResetConfiguration_RequiredResetItem_Name</c>.</summary>
    public static string ResetConfiguration_RequiredResetItem_Name => GetText(nameof(ResetConfiguration_RequiredResetItem_Name));

    /// <summary>Gets the text <c>ResetConfiguration_ResetLimit_Name</c>.</summary>
    public static string ResetConfiguration_ResetLimit_Name => GetText(nameof(ResetConfiguration_ResetLimit_Name));

    /// <summary>Gets the text <c>ResetConfiguration_ResetStats_Name</c>.</summary>
    public static string ResetConfiguration_ResetStats_Name => GetText(nameof(ResetConfiguration_ResetStats_Name));

    /// <summary>Gets the text <c>ResetFeaturePlugIn_Description</c>.</summary>
    public static string ResetFeaturePlugIn_Description => GetText(nameof(ResetFeaturePlugIn_Description));

    /// <summary>Gets the text <c>ResetFeaturePlugIn_Name</c>.</summary>
    public static string ResetFeaturePlugIn_Name => GetText(nameof(ResetFeaturePlugIn_Name));

    /// <summary>Gets the text <c>ResetInfoChatCommandPlugIn_Description</c>.</summary>
    public static string ResetInfoChatCommandPlugIn_Description => GetText(nameof(ResetInfoChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetInfoChatCommandPlugIn_Name</c>.</summary>
    public static string ResetInfoChatCommandPlugIn_Name => GetText(nameof(ResetInfoChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ResetItemCostTier_MinimumResetCount_Name</c>.</summary>
    public static string ResetItemCostTier_MinimumResetCount_Name => GetText(nameof(ResetItemCostTier_MinimumResetCount_Name));

    /// <summary>Gets the text <c>ResetItemCostTier_RequiredItemAmount_Name</c>.</summary>
    public static string ResetItemCostTier_RequiredItemAmount_Name => GetText(nameof(ResetItemCostTier_RequiredItemAmount_Name));

    /// <summary>Gets the text <c>ResetPointTier_MinimumResetCount_Name</c>.</summary>
    public static string ResetPointTier_MinimumResetCount_Name => GetText(nameof(ResetPointTier_MinimumResetCount_Name));

    /// <summary>Gets the text <c>ResetPointTier_PointsGranted_Name</c>.</summary>
    public static string ResetPointTier_PointsGranted_Name => GetText(nameof(ResetPointTier_PointsGranted_Name));

    /// <summary>Gets the text <c>ResetStatsChatCommandPlugIn_Description</c>.</summary>
    public static string ResetStatsChatCommandPlugIn_Description => GetText(nameof(ResetStatsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ResetStatsChatCommandPlugIn_Name</c>.</summary>
    public static string ResetStatsChatCommandPlugIn_Name => GetText(nameof(ResetStatsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SelfDefensePlugInConfiguration_SelfDefenseTimeOut_Name</c>.</summary>
    public static string SelfDefensePlugInConfiguration_SelfDefenseTimeOut_Name => GetText(nameof(SelfDefensePlugInConfiguration_SelfDefenseTimeOut_Name));

    /// <summary>Gets the text <c>SelfDefensePlugIn_Description</c>.</summary>
    public static string SelfDefensePlugIn_Description => GetText(nameof(SelfDefensePlugIn_Description));

    /// <summary>Gets the text <c>SelfDefensePlugIn_Name</c>.</summary>
    public static string SelfDefensePlugIn_Name => GetText(nameof(SelfDefensePlugIn_Name));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Interval_Description</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Interval_Description => GetText(nameof(ServerAnnouncementsConfiguration_Interval_Description));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Interval_Name</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Interval_Name => GetText(nameof(ServerAnnouncementsConfiguration_Interval_Name));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Messages_Description</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Messages_Description => GetText(nameof(ServerAnnouncementsConfiguration_Messages_Description));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Messages_Name</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Messages_Name => GetText(nameof(ServerAnnouncementsConfiguration_Messages_Name));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Text_Name</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Text_Name => GetText(nameof(ServerAnnouncementsConfiguration_Text_Name));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Type_Description</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Type_Description => GetText(nameof(ServerAnnouncementsConfiguration_Type_Description));

    /// <summary>Gets the text <c>ServerAnnouncementsConfiguration_Type_Name</c>.</summary>
    public static string ServerAnnouncementsConfiguration_Type_Name => GetText(nameof(ServerAnnouncementsConfiguration_Type_Name));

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

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AlertDebounceSeconds_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AlertDebounceSeconds_Caption => GetText(nameof(SpeedHackDetectConfiguration_AlertDebounceSeconds_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AttackSpeedBaseDelayMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AttackSpeedBaseDelayMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_AttackSpeedBaseDelayMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AttackSpeedMinIntervalMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AttackSpeedMinIntervalMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_AttackSpeedMinIntervalMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AttackSpeedProfiles_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AttackSpeedProfiles_Caption => GetText(nameof(SpeedHackDetectConfiguration_AttackSpeedProfiles_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AttackSpeedProfiles_Description</c>.</summary>
    public static string SpeedHackDetectConfiguration_AttackSpeedProfiles_Description => GetText(nameof(SpeedHackDetectConfiguration_AttackSpeedProfiles_Description));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AttackSpeedScalingFactor_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AttackSpeedScalingFactor_Caption => GetText(nameof(SpeedHackDetectConfiguration_AttackSpeedScalingFactor_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_AutoBan_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_AutoBan_Caption => GetText(nameof(SpeedHackDetectConfiguration_AutoBan_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_DisconnectOnViolation_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_DisconnectOnViolation_Caption => GetText(nameof(SpeedHackDetectConfiguration_DisconnectOnViolation_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_EnforceWalkSpeed_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_EnforceWalkSpeed_Caption => GetText(nameof(SpeedHackDetectConfiguration_EnforceWalkSpeed_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MagicSpeedBaseDelayMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MagicSpeedBaseDelayMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_MagicSpeedBaseDelayMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MagicSpeedMinIntervalMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MagicSpeedMinIntervalMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_MagicSpeedMinIntervalMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MagicSpeedScalingFactor_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MagicSpeedScalingFactor_Caption => GetText(nameof(SpeedHackDetectConfiguration_MagicSpeedScalingFactor_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MaxAllowedWalkStartOffset_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MaxAllowedWalkStartOffset_Caption => GetText(nameof(SpeedHackDetectConfiguration_MaxAllowedWalkStartOffset_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MaxAttackTokens_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MaxAttackTokens_Caption => GetText(nameof(SpeedHackDetectConfiguration_MaxAttackTokens_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_MaxWarnings_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_MaxWarnings_Caption => GetText(nameof(SpeedHackDetectConfiguration_MaxWarnings_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_ObserveOnly_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_ObserveOnly_Caption => GetText(nameof(SpeedHackDetectConfiguration_ObserveOnly_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_PingAttackSpeedTolerance_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_PingAttackSpeedTolerance_Caption => GetText(nameof(SpeedHackDetectConfiguration_PingAttackSpeedTolerance_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_PingClockToleranceMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_PingClockToleranceMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_PingClockToleranceMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_SkillHitAreaRangeSlack_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_SkillHitAreaRangeSlack_Caption => GetText(nameof(SpeedHackDetectConfiguration_SkillHitAreaRangeSlack_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_SkillHitCounterReplayWindowMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_SkillHitCounterReplayWindowMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_SkillHitCounterReplayWindowMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_SkillHitMaxAreaToHitDelaySeconds_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_SkillHitMaxAreaToHitDelaySeconds_Caption => GetText(nameof(SpeedHackDetectConfiguration_SkillHitMaxAreaToHitDelaySeconds_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_ViolationScoreHalfLifeMinutes_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_ViolationScoreHalfLifeMinutes_Caption => GetText(nameof(SpeedHackDetectConfiguration_ViolationScoreHalfLifeMinutes_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_ViolationScoreRejectThreshold_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_ViolationScoreRejectThreshold_Caption => GetText(nameof(SpeedHackDetectConfiguration_ViolationScoreRejectThreshold_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_WalkSpeedToleranceMs_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_WalkSpeedToleranceMs_Caption => GetText(nameof(SpeedHackDetectConfiguration_WalkSpeedToleranceMs_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_WalkSpeedWindowSeconds_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_WalkSpeedWindowSeconds_Caption => GetText(nameof(SpeedHackDetectConfiguration_WalkSpeedWindowSeconds_Caption));

    /// <summary>Gets the text <c>SpeedHackDetectConfiguration_WarningHistoryHours_Caption</c>.</summary>
    public static string SpeedHackDetectConfiguration_WarningHistoryHours_Caption => GetText(nameof(SpeedHackDetectConfiguration_WarningHistoryHours_Caption));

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

    /// <summary>Gets the text <c>StatResetConfiguration_ChatCommandEnabled_Name</c>.</summary>
    public static string StatResetConfiguration_ChatCommandEnabled_Name => GetText(nameof(StatResetConfiguration_ChatCommandEnabled_Name));

    /// <summary>Gets the text <c>StatResetConfiguration_LogOut_Name</c>.</summary>
    public static string StatResetConfiguration_LogOut_Name => GetText(nameof(StatResetConfiguration_LogOut_Name));

    /// <summary>Gets the text <c>StatResetConfiguration_MoveHome_Name</c>.</summary>
    public static string StatResetConfiguration_MoveHome_Name => GetText(nameof(StatResetConfiguration_MoveHome_Name));

    /// <summary>Gets the text <c>StatResetConfiguration_RequiredLevel_Name</c>.</summary>
    public static string StatResetConfiguration_RequiredLevel_Name => GetText(nameof(StatResetConfiguration_RequiredLevel_Name));

    /// <summary>Gets the text <c>StatResetConfiguration_RequiredMoney_Name</c>.</summary>
    public static string StatResetConfiguration_RequiredMoney_Name => GetText(nameof(StatResetConfiguration_RequiredMoney_Name));

    /// <summary>Gets the text <c>StatResetConfiguration_RequiredResetItem_Name</c>.</summary>
    public static string StatResetConfiguration_RequiredResetItem_Name => GetText(nameof(StatResetConfiguration_RequiredResetItem_Name));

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

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_AllowedItems_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_AllowedItems_Description => GetText(nameof(UpgradeItemLevelConfiguration_AllowedItems_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_AllowedItems_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_AllowedItems_Name => GetText(nameof(UpgradeItemLevelConfiguration_AllowedItems_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_DisallowedItems_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_DisallowedItems_Description => GetText(nameof(UpgradeItemLevelConfiguration_DisallowedItems_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_DisallowedItems_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_DisallowedItems_Name => GetText(nameof(UpgradeItemLevelConfiguration_DisallowedItems_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_LevelAmount_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_LevelAmount_Description => GetText(nameof(UpgradeItemLevelConfiguration_LevelAmount_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_LevelAmount_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_LevelAmount_Name => GetText(nameof(UpgradeItemLevelConfiguration_LevelAmount_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_MaximumLevel_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_MaximumLevel_Description => GetText(nameof(UpgradeItemLevelConfiguration_MaximumLevel_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_MaximumLevel_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_MaximumLevel_Name => GetText(nameof(UpgradeItemLevelConfiguration_MaximumLevel_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_MinimumLevel_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_MinimumLevel_Description => GetText(nameof(UpgradeItemLevelConfiguration_MinimumLevel_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_MinimumLevel_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_MinimumLevel_Name => GetText(nameof(UpgradeItemLevelConfiguration_MinimumLevel_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Description => GetText(nameof(UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Name => GetText(nameof(UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Description => GetText(nameof(UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Name => GetText(nameof(UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Name));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_SuccessRatePercentage_Description</c>.</summary>
    public static string UpgradeItemLevelConfiguration_SuccessRatePercentage_Description => GetText(nameof(UpgradeItemLevelConfiguration_SuccessRatePercentage_Description));

    /// <summary>Gets the text <c>UpgradeItemLevelConfiguration_SuccessRatePercentage_Name</c>.</summary>
    public static string UpgradeItemLevelConfiguration_SuccessRatePercentage_Name => GetText(nameof(UpgradeItemLevelConfiguration_SuccessRatePercentage_Name));

    /// <summary>Gets the text <c>VaultExtensionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string VaultExtensionConsumeHandlerPlugIn_Description => GetText(nameof(VaultExtensionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>VaultExtensionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string VaultExtensionConsumeHandlerPlugIn_Name => GetText(nameof(VaultExtensionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>VaultExtensionDeliveryPlugIn_Description</c>.</summary>
    public static string VaultExtensionDeliveryPlugIn_Description => GetText(nameof(VaultExtensionDeliveryPlugIn_Description));

    /// <summary>Gets the text <c>VaultExtensionDeliveryPlugIn_Name</c>.</summary>
    public static string VaultExtensionDeliveryPlugIn_Name => GetText(nameof(VaultExtensionDeliveryPlugIn_Name));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Description</c>.</summary>
    public static string WalkMonsterChatCommand_Description => GetText(nameof(WalkMonsterChatCommand_Description));

    /// <summary>Gets the text <c>WalkMonsterChatCommand_Name</c>.</summary>
    public static string WalkMonsterChatCommand_Name => GetText(nameof(WalkMonsterChatCommand_Name));

    /// <summary>Gets the text <c>WanderingMerchantsConfiguration_MaximumSpawnDuration_Name</c>.</summary>
    public static string WanderingMerchantsConfiguration_MaximumSpawnDuration_Name => GetText(nameof(WanderingMerchantsConfiguration_MaximumSpawnDuration_Name));

    /// <summary>Gets the text <c>WanderingMerchantsConfiguration_MinimumSpawnDuration_Name</c>.</summary>
    public static string WanderingMerchantsConfiguration_MinimumSpawnDuration_Name => GetText(nameof(WanderingMerchantsConfiguration_MinimumSpawnDuration_Name));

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

    /// <summary>Gets the text <c>CatchupLevelCapPlugIn_Description</c>.</summary>
    public static string CatchupLevelCapPlugIn_Description => GetText(nameof(CatchupLevelCapPlugIn_Description));

    /// <summary>Gets the text <c>CatchupLevelCapPlugIn_Name</c>.</summary>
    public static string CatchupLevelCapPlugIn_Name => GetText(nameof(CatchupLevelCapPlugIn_Name));

    /// <summary>Gets the text <c>ChatSpamGuardPlugIn_Description</c>.</summary>
    public static string ChatSpamGuardPlugIn_Description => GetText(nameof(ChatSpamGuardPlugIn_Description));

    /// <summary>Gets the text <c>ChatSpamGuardPlugIn_Name</c>.</summary>
    public static string ChatSpamGuardPlugIn_Name => GetText(nameof(ChatSpamGuardPlugIn_Name));

    /// <summary>Gets the text <c>AcheronChatCommandPlugIn_Description</c>.</summary>
    public static string AcheronChatCommandPlugIn_Description => GetText(nameof(AcheronChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AcheronChatCommandPlugIn_Name</c>.</summary>
    public static string AcheronChatCommandPlugIn_Name => GetText(nameof(AcheronChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>AdnielTalkPlugIn_Description</c>.</summary>
    public static string AdnielTalkPlugIn_Description => GetText(nameof(AdnielTalkPlugIn_Description));

    /// <summary>Gets the text <c>AdnielTalkPlugIn_Name</c>.</summary>
    public static string AdnielTalkPlugIn_Name => GetText(nameof(AdnielTalkPlugIn_Name));

    /// <summary>Gets the text <c>ArcaBattleChatCommandPlugIn_Description</c>.</summary>
    public static string ArcaBattleChatCommandPlugIn_Description => GetText(nameof(ArcaBattleChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ArcaBattleChatCommandPlugIn_Name</c>.</summary>
    public static string ArcaBattleChatCommandPlugIn_Name => GetText(nameof(ArcaBattleChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ArenaHeraldTalkPlugIn_Description</c>.</summary>
    public static string ArenaHeraldTalkPlugIn_Description => GetText(nameof(ArenaHeraldTalkPlugIn_Description));

    /// <summary>Gets the text <c>ArenaHeraldTalkPlugIn_Name</c>.</summary>
    public static string ArenaHeraldTalkPlugIn_Name => GetText(nameof(ArenaHeraldTalkPlugIn_Name));

    /// <summary>Gets the text <c>BufferNpcPlugIn_Description</c>.</summary>
    public static string BufferNpcPlugIn_Description => GetText(nameof(BufferNpcPlugIn_Description));

    /// <summary>Gets the text <c>BufferNpcPlugIn_Name</c>.</summary>
    public static string BufferNpcPlugIn_Name => GetText(nameof(BufferNpcPlugIn_Name));

    /// <summary>Gets the text <c>CaptainSloughTalkPlugIn_Description</c>.</summary>
    public static string CaptainSloughTalkPlugIn_Description => GetText(nameof(CaptainSloughTalkPlugIn_Description));

    /// <summary>Gets the text <c>CaptainSloughTalkPlugIn_Name</c>.</summary>
    public static string CaptainSloughTalkPlugIn_Name => GetText(nameof(CaptainSloughTalkPlugIn_Name));

    /// <summary>Gets the text <c>ChaosCastleSurvivalChatCommandPlugIn_Description</c>.</summary>
    public static string ChaosCastleSurvivalChatCommandPlugIn_Description => GetText(nameof(ChaosCastleSurvivalChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ChaosCastleSurvivalChatCommandPlugIn_Name</c>.</summary>
    public static string ChaosCastleSurvivalChatCommandPlugIn_Name => GetText(nameof(ChaosCastleSurvivalChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ClearMasterChatCommandPlugIn_Description</c>.</summary>
    public static string ClearMasterChatCommandPlugIn_Description => GetText(nameof(ClearMasterChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ClearMasterChatCommandPlugIn_Name</c>.</summary>
    public static string ClearMasterChatCommandPlugIn_Name => GetText(nameof(ClearMasterChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>CombatDamageLimitsPlugIn_Description</c>.</summary>
    public static string CombatDamageLimitsPlugIn_Description => GetText(nameof(CombatDamageLimitsPlugIn_Description));

    /// <summary>Gets the text <c>CombatDamageLimitsPlugIn_Name</c>.</summary>
    public static string CombatDamageLimitsPlugIn_Name => GetText(nameof(CombatDamageLimitsPlugIn_Name));

    /// <summary>Gets the text <c>CustomRankChatCommandPlugIn_Description</c>.</summary>
    public static string CustomRankChatCommandPlugIn_Description => GetText(nameof(CustomRankChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>CustomRankChatCommandPlugIn_Name</c>.</summary>
    public static string CustomRankChatCommandPlugIn_Name => GetText(nameof(CustomRankChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>CustomRanksPlugIn_Description</c>.</summary>
    public static string CustomRanksPlugIn_Description => GetText(nameof(CustomRanksPlugIn_Description));

    /// <summary>Gets the text <c>CustomRanksPlugIn_Name</c>.</summary>
    public static string CustomRanksPlugIn_Name => GetText(nameof(CustomRanksPlugIn_Name));

    /// <summary>Gets the text <c>DelegatedResetChatCommandPlugIn_Description</c>.</summary>
    public static string DelegatedResetChatCommandPlugIn_Description => GetText(nameof(DelegatedResetChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DelegatedResetChatCommandPlugIn_Name</c>.</summary>
    public static string DelegatedResetChatCommandPlugIn_Name => GetText(nameof(DelegatedResetChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>DelegatedResetViChatCommandPlugIn_Description</c>.</summary>
    public static string DelegatedResetViChatCommandPlugIn_Description => GetText(nameof(DelegatedResetViChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>DelegatedResetViChatCommandPlugIn_Name</c>.</summary>
    public static string DelegatedResetViChatCommandPlugIn_Name => GetText(nameof(DelegatedResetViChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>FixedItemOptionsPlugIn_Description</c>.</summary>
    public static string FixedItemOptionsPlugIn_Description => GetText(nameof(FixedItemOptionsPlugIn_Description));

    /// <summary>Gets the text <c>FixedItemOptionsPlugIn_Name</c>.</summary>
    public static string FixedItemOptionsPlugIn_Name => GetText(nameof(FixedItemOptionsPlugIn_Name));

    /// <summary>Gets the text <c>GiftBoxActivityPlugIn_Description</c>.</summary>
    public static string GiftBoxActivityPlugIn_Description => GetText(nameof(GiftBoxActivityPlugIn_Description));

    /// <summary>Gets the text <c>GiftBoxActivityPlugIn_Name</c>.</summary>
    public static string GiftBoxActivityPlugIn_Name => GetText(nameof(GiftBoxActivityPlugIn_Name));

    /// <summary>Gets the text <c>GiftBoxNoticePlugIn_Description</c>.</summary>
    public static string GiftBoxNoticePlugIn_Description => GetText(nameof(GiftBoxNoticePlugIn_Description));

    /// <summary>Gets the text <c>GiftBoxNoticePlugIn_Name</c>.</summary>
    public static string GiftBoxNoticePlugIn_Name => GetText(nameof(GiftBoxNoticePlugIn_Name));

    /// <summary>Gets the text <c>GiftCodeChatCommandPlugIn_Description</c>.</summary>
    public static string GiftCodeChatCommandPlugIn_Description => GetText(nameof(GiftCodeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>GiftCodeChatCommandPlugIn_Name</c>.</summary>
    public static string GiftCodeChatCommandPlugIn_Name => GetText(nameof(GiftCodeChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>GiftCodesPlugIn_Description</c>.</summary>
    public static string GiftCodesPlugIn_Description => GetText(nameof(GiftCodesPlugIn_Description));

    /// <summary>Gets the text <c>GiftCodesPlugIn_Name</c>.</summary>
    public static string GiftCodesPlugIn_Name => GetText(nameof(GiftCodesPlugIn_Name));

    /// <summary>Gets the text <c>GuildsPlugIn_Description</c>.</summary>
    public static string GuildsPlugIn_Description => GetText(nameof(GuildsPlugIn_Description));

    /// <summary>Gets the text <c>GuildsPlugIn_Name</c>.</summary>
    public static string GuildsPlugIn_Name => GetText(nameof(GuildsPlugIn_Name));

    /// <summary>Gets the text <c>HnmoBannedWordsFilterPlugIn_Description</c>.</summary>
    public static string HnmoBannedWordsFilterPlugIn_Description => GetText(nameof(HnmoBannedWordsFilterPlugIn_Description));

    /// <summary>Gets the text <c>HnmoBannedWordsFilterPlugIn_Name</c>.</summary>
    public static string HnmoBannedWordsFilterPlugIn_Name => GetText(nameof(HnmoBannedWordsFilterPlugIn_Name));

    /// <summary>Gets the text <c>HnmoSkillsAdminOperationPlugIn_Description</c>.</summary>
    public static string HnmoSkillsAdminOperationPlugIn_Description => GetText(nameof(HnmoSkillsAdminOperationPlugIn_Description));

    /// <summary>Gets the text <c>HnmoSkillsAdminOperationPlugIn_Name</c>.</summary>
    public static string HnmoSkillsAdminOperationPlugIn_Name => GetText(nameof(HnmoSkillsAdminOperationPlugIn_Name));

    /// <summary>Gets the text <c>ItemStacksPlugIn_Description</c>.</summary>
    public static string ItemStacksPlugIn_Description => GetText(nameof(ItemStacksPlugIn_Description));

    /// <summary>Gets the text <c>ItemStacksPlugIn_Name</c>.</summary>
    public static string ItemStacksPlugIn_Name => GetText(nameof(ItemStacksPlugIn_Name));

    /// <summary>Gets the text <c>MarriageChatCommandPlugIn_Description</c>.</summary>
    public static string MarriageChatCommandPlugIn_Description => GetText(nameof(MarriageChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MarriageChatCommandPlugIn_Name</c>.</summary>
    public static string MarriageChatCommandPlugIn_Name => GetText(nameof(MarriageChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>MarriagePlugIn_Description</c>.</summary>
    public static string MarriagePlugIn_Description => GetText(nameof(MarriagePlugIn_Description));

    /// <summary>Gets the text <c>MarriagePlugIn_Name</c>.</summary>
    public static string MarriagePlugIn_Name => GetText(nameof(MarriagePlugIn_Name));

    /// <summary>Gets the text <c>MineChatCommandPlugIn_Description</c>.</summary>
    public static string MineChatCommandPlugIn_Description => GetText(nameof(MineChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MineChatCommandPlugIn_Name</c>.</summary>
    public static string MineChatCommandPlugIn_Name => GetText(nameof(MineChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>MissionsPlugIn_Description</c>.</summary>
    public static string MissionsPlugIn_Description => GetText(nameof(MissionsPlugIn_Description));

    /// <summary>Gets the text <c>MissionsPlugIn_Name</c>.</summary>
    public static string MissionsPlugIn_Name => GetText(nameof(MissionsPlugIn_Name));

    /// <summary>Gets the text <c>MonicaTalkPlugIn_Description</c>.</summary>
    public static string MonicaTalkPlugIn_Description => GetText(nameof(MonicaTalkPlugIn_Description));

    /// <summary>Gets the text <c>MonicaTalkPlugIn_Name</c>.</summary>
    public static string MonicaTalkPlugIn_Name => GetText(nameof(MonicaTalkPlugIn_Name));

    /// <summary>Gets the text <c>MonsterAiRulesPlugIn_Description</c>.</summary>
    public static string MonsterAiRulesPlugIn_Description => GetText(nameof(MonsterAiRulesPlugIn_Description));

    /// <summary>Gets the text <c>MonsterAiRulesPlugIn_Name</c>.</summary>
    public static string MonsterAiRulesPlugIn_Name => GetText(nameof(MonsterAiRulesPlugIn_Name));

    /// <summary>Gets the text <c>MuunChatCommandPlugIn_Description</c>.</summary>
    public static string MuunChatCommandPlugIn_Description => GetText(nameof(MuunChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>MuunChatCommandPlugIn_Name</c>.</summary>
    public static string MuunChatCommandPlugIn_Name => GetText(nameof(MuunChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OfflineWhispersPlugIn_Description</c>.</summary>
    public static string OfflineWhispersPlugIn_Description => GetText(nameof(OfflineWhispersPlugIn_Description));

    /// <summary>Gets the text <c>OfflineWhispersPlugIn_Name</c>.</summary>
    public static string OfflineWhispersPlugIn_Name => GetText(nameof(OfflineWhispersPlugIn_Name));

    /// <summary>Gets the text <c>OnboardingPlugIn_Description</c>.</summary>
    public static string OnboardingPlugIn_Description => GetText(nameof(OnboardingPlugIn_Description));

    /// <summary>Gets the text <c>OnboardingPlugIn_Name</c>.</summary>
    public static string OnboardingPlugIn_Name => GetText(nameof(OnboardingPlugIn_Name));

    /// <summary>Gets the text <c>PartyOptionsPlugIn_Description</c>.</summary>
    public static string PartyOptionsPlugIn_Description => GetText(nameof(PartyOptionsPlugIn_Description));

    /// <summary>Gets the text <c>PartyOptionsPlugIn_Name</c>.</summary>
    public static string PartyOptionsPlugIn_Name => GetText(nameof(PartyOptionsPlugIn_Name));

    /// <summary>Gets the text <c>PartyPassChatCommandPlugIn_Description</c>.</summary>
    public static string PartyPassChatCommandPlugIn_Description => GetText(nameof(PartyPassChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PartyPassChatCommandPlugIn_Name</c>.</summary>
    public static string PartyPassChatCommandPlugIn_Name => GetText(nameof(PartyPassChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PentagramChatCommandPlugIn_Description</c>.</summary>
    public static string PentagramChatCommandPlugIn_Description => GetText(nameof(PentagramChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>PentagramChatCommandPlugIn_Name</c>.</summary>
    public static string PentagramChatCommandPlugIn_Name => GetText(nameof(PentagramChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>PlayerRankingPlugIn_Description</c>.</summary>
    public static string PlayerRankingPlugIn_Description => GetText(nameof(PlayerRankingPlugIn_Description));

    /// <summary>Gets the text <c>PlayerRankingPlugIn_Name</c>.</summary>
    public static string PlayerRankingPlugIn_Name => GetText(nameof(PlayerRankingPlugIn_Name));

    /// <summary>Gets the text <c>QolMineChatCommandPlugIn_Description</c>.</summary>
    public static string QolMineChatCommandPlugIn_Description => GetText(nameof(QolMineChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>QolMineChatCommandPlugIn_Name</c>.</summary>
    public static string QolMineChatCommandPlugIn_Name => GetText(nameof(QolMineChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>QolPlugIn_Description</c>.</summary>
    public static string QolPlugIn_Description => GetText(nameof(QolPlugIn_Description));

    /// <summary>Gets the text <c>QolPlugIn_Name</c>.</summary>
    public static string QolPlugIn_Name => GetText(nameof(QolPlugIn_Name));

    /// <summary>Gets the text <c>RankingChatCommandPlugIn_Description</c>.</summary>
    public static string RankingChatCommandPlugIn_Description => GetText(nameof(RankingChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>RankingChatCommandPlugIn_Name</c>.</summary>
    public static string RankingChatCommandPlugIn_Name => GetText(nameof(RankingChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>RateBalanceTuningPlugIn_Description</c>.</summary>
    public static string RateBalanceTuningPlugIn_Description => GetText(nameof(RateBalanceTuningPlugIn_Description));

    /// <summary>Gets the text <c>RateBalanceTuningPlugIn_Name</c>.</summary>
    public static string RateBalanceTuningPlugIn_Name => GetText(nameof(RateBalanceTuningPlugIn_Name));

    /// <summary>Gets the text <c>RelifeChatCommandPlugIn_Description</c>.</summary>
    public static string RelifeChatCommandPlugIn_Description => GetText(nameof(RelifeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>RelifeChatCommandPlugIn_Name</c>.</summary>
    public static string RelifeChatCommandPlugIn_Name => GetText(nameof(RelifeChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>RequestsChatCommandPlugIn_Description</c>.</summary>
    public static string RequestsChatCommandPlugIn_Description => GetText(nameof(RequestsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>RequestsChatCommandPlugIn_Name</c>.</summary>
    public static string RequestsChatCommandPlugIn_Name => GetText(nameof(RequestsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ResetOptionsPlugIn_Description</c>.</summary>
    public static string ResetOptionsPlugIn_Description => GetText(nameof(ResetOptionsPlugIn_Description));

    /// <summary>Gets the text <c>ResetOptionsPlugIn_Name</c>.</summary>
    public static string ResetOptionsPlugIn_Name => GetText(nameof(ResetOptionsPlugIn_Name));

    /// <summary>Gets the text <c>SeasonNineSystemsPlugIn_Description</c>.</summary>
    public static string SeasonNineSystemsPlugIn_Description => GetText(nameof(SeasonNineSystemsPlugIn_Description));

    /// <summary>Gets the text <c>SeasonNineSystemsPlugIn_Name</c>.</summary>
    public static string SeasonNineSystemsPlugIn_Name => GetText(nameof(SeasonNineSystemsPlugIn_Name));

    /// <summary>Gets the text <c>ServerInfoChatCommandPlugIn_Description</c>.</summary>
    public static string ServerInfoChatCommandPlugIn_Description => GetText(nameof(ServerInfoChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ServerInfoChatCommandPlugIn_Name</c>.</summary>
    public static string ServerInfoChatCommandPlugIn_Name => GetText(nameof(ServerInfoChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>SirLesnarTalkPlugIn_Description</c>.</summary>
    public static string SirLesnarTalkPlugIn_Description => GetText(nameof(SirLesnarTalkPlugIn_Description));

    /// <summary>Gets the text <c>SirLesnarTalkPlugIn_Name</c>.</summary>
    public static string SirLesnarTalkPlugIn_Name => GetText(nameof(SirLesnarTalkPlugIn_Name));

    /// <summary>Gets the text <c>StartGuildWarChatCommandPlugIn_Description</c>.</summary>
    public static string StartGuildWarChatCommandPlugIn_Description => GetText(nameof(StartGuildWarChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>StartGuildWarChatCommandPlugIn_Name</c>.</summary>
    public static string StartGuildWarChatCommandPlugIn_Name => GetText(nameof(StartGuildWarChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>StartRoyaleChatCommandPlugIn_Description</c>.</summary>
    public static string StartRoyaleChatCommandPlugIn_Description => GetText(nameof(StartRoyaleChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>FindTheGmConfiguration_FileName_Name</c>.</summary>
    public static string FindTheGmConfiguration_FileName_Name => GetText(nameof(FindTheGmConfiguration_FileName_Name));

    /// <summary>Gets the text <c>FindTheGmConfiguration_MaxWinners_Name</c>.</summary>
    public static string FindTheGmConfiguration_MaxWinners_Name => GetText(nameof(FindTheGmConfiguration_MaxWinners_Name));

    /// <summary>Gets the text <c>FindTheGmConfiguration_RewardCoins_Name</c>.</summary>
    public static string FindTheGmConfiguration_RewardCoins_Name => GetText(nameof(FindTheGmConfiguration_RewardCoins_Name));

    /// <summary>Gets the text <c>FindTheGmConfiguration_RewardCoinType_Name</c>.</summary>
    public static string FindTheGmConfiguration_RewardCoinType_Name => GetText(nameof(FindTheGmConfiguration_RewardCoinType_Name));

    /// <summary>Gets the text <c>FindTheGmConfiguration_RewardZen_Name</c>.</summary>
    public static string FindTheGmConfiguration_RewardZen_Name => GetText(nameof(FindTheGmConfiguration_RewardZen_Name));

    /// <summary>Gets the text <c>FindTheGmInvasionPlugIn_Description</c>.</summary>
    public static string FindTheGmInvasionPlugIn_Description => GetText(nameof(FindTheGmInvasionPlugIn_Description));

    /// <summary>Gets the text <c>FindTheGmInvasionPlugIn_Name</c>.</summary>
    public static string FindTheGmInvasionPlugIn_Name => GetText(nameof(FindTheGmInvasionPlugIn_Name));

    /// <summary>Gets the text <c>RabbitInvasionPlugIn_Description</c>.</summary>
    public static string RabbitInvasionPlugIn_Description => GetText(nameof(RabbitInvasionPlugIn_Description));

    /// <summary>Gets the text <c>RabbitInvasionPlugIn_Name</c>.</summary>
    public static string RabbitInvasionPlugIn_Name => GetText(nameof(RabbitInvasionPlugIn_Name));

    /// <summary>Gets the text <c>SnowmanInvasionPlugIn_Description</c>.</summary>
    public static string SnowmanInvasionPlugIn_Description => GetText(nameof(SnowmanInvasionPlugIn_Description));

    /// <summary>Gets the text <c>SnowmanInvasionPlugIn_Name</c>.</summary>
    public static string SnowmanInvasionPlugIn_Name => GetText(nameof(SnowmanInvasionPlugIn_Name));

    /// <summary>Gets the text <c>StartRoyaleChatCommandPlugIn_Name</c>.</summary>
    public static string StartRoyaleChatCommandPlugIn_Name => GetText(nameof(StartRoyaleChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>TalismansAndStatConsumablesPlugIn_Description</c>.</summary>
    public static string TalismansAndStatConsumablesPlugIn_Description => GetText(nameof(TalismansAndStatConsumablesPlugIn_Description));

    /// <summary>Gets the text <c>TalismansAndStatConsumablesPlugIn_Name</c>.</summary>
    public static string TalismansAndStatConsumablesPlugIn_Name => GetText(nameof(TalismansAndStatConsumablesPlugIn_Name));

    /// <summary>Gets the text <c>TeleportNpcPlugIn_Description</c>.</summary>
    public static string TeleportNpcPlugIn_Description => GetText(nameof(TeleportNpcPlugIn_Description));

    /// <summary>Gets the text <c>TeleportNpcPlugIn_Name</c>.</summary>
    public static string TeleportNpcPlugIn_Name => GetText(nameof(TeleportNpcPlugIn_Name));

    /// <summary>Gets the text <c>TormentedSquareChatCommandPlugIn_Description</c>.</summary>
    public static string TormentedSquareChatCommandPlugIn_Description => GetText(nameof(TormentedSquareChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>TormentedSquareChatCommandPlugIn_Name</c>.</summary>
    public static string TormentedSquareChatCommandPlugIn_Name => GetText(nameof(TormentedSquareChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ArenaScheduleNoticesPlugIn_Description</c>.</summary>
    public static string ArenaScheduleNoticesPlugIn_Description => GetText(nameof(ArenaScheduleNoticesPlugIn_Description));

    /// <summary>Gets the text <c>ArenaScheduleNoticesPlugIn_Name</c>.</summary>
    public static string ArenaScheduleNoticesPlugIn_Name => GetText(nameof(ArenaScheduleNoticesPlugIn_Name));

    /// <summary>Gets the text <c>ArenaTeamRulesPlugIn_Description</c>.</summary>
    public static string ArenaTeamRulesPlugIn_Description => GetText(nameof(ArenaTeamRulesPlugIn_Description));

    /// <summary>Gets the text <c>ArenaTeamRulesPlugIn_Name</c>.</summary>
    public static string ArenaTeamRulesPlugIn_Name => GetText(nameof(ArenaTeamRulesPlugIn_Name));

    /// <summary>Gets the text <c>BlossomChatCommandPlugIn_Description</c>.</summary>
    public static string BlossomChatCommandPlugIn_Description => GetText(nameof(BlossomChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>BlossomChatCommandPlugIn_Name</c>.</summary>
    public static string BlossomChatCommandPlugIn_Name => GetText(nameof(BlossomChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>BonusEventEntry_DaysOfWeek_Description</c>.</summary>
    public static string BonusEventEntry_DaysOfWeek_Description => GetText(nameof(BonusEventEntry_DaysOfWeek_Description));

    /// <summary>Gets the text <c>BonusEventEntry_DaysOfWeek_Name</c>.</summary>
    public static string BonusEventEntry_DaysOfWeek_Name => GetText(nameof(BonusEventEntry_DaysOfWeek_Name));

    /// <summary>Gets the text <c>BonusEventEntry_DurationMinutes_Description</c>.</summary>
    public static string BonusEventEntry_DurationMinutes_Description => GetText(nameof(BonusEventEntry_DurationMinutes_Description));

    /// <summary>Gets the text <c>BonusEventEntry_DurationMinutes_Name</c>.</summary>
    public static string BonusEventEntry_DurationMinutes_Name => GetText(nameof(BonusEventEntry_DurationMinutes_Name));

    /// <summary>Gets the text <c>BonusEventEntry_Enabled_Description</c>.</summary>
    public static string BonusEventEntry_Enabled_Description => GetText(nameof(BonusEventEntry_Enabled_Description));

    /// <summary>Gets the text <c>BonusEventEntry_Enabled_Name</c>.</summary>
    public static string BonusEventEntry_Enabled_Name => GetText(nameof(BonusEventEntry_Enabled_Name));

    /// <summary>Gets the text <c>BonusEventEntry_ExpBonusPercent_Description</c>.</summary>
    public static string BonusEventEntry_ExpBonusPercent_Description => GetText(nameof(BonusEventEntry_ExpBonusPercent_Description));

    /// <summary>Gets the text <c>BonusEventEntry_ExpBonusPercent_Name</c>.</summary>
    public static string BonusEventEntry_ExpBonusPercent_Name => GetText(nameof(BonusEventEntry_ExpBonusPercent_Name));

    /// <summary>Gets the text <c>BonusEventEntry_Id_Description</c>.</summary>
    public static string BonusEventEntry_Id_Description => GetText(nameof(BonusEventEntry_Id_Description));

    /// <summary>Gets the text <c>BonusEventEntry_Id_Name</c>.</summary>
    public static string BonusEventEntry_Id_Name => GetText(nameof(BonusEventEntry_Id_Name));

    /// <summary>Gets the text <c>BonusEventEntry_ItemDropBonusPercent_Description</c>.</summary>
    public static string BonusEventEntry_ItemDropBonusPercent_Description => GetText(nameof(BonusEventEntry_ItemDropBonusPercent_Description));

    /// <summary>Gets the text <c>BonusEventEntry_ItemDropBonusPercent_Name</c>.</summary>
    public static string BonusEventEntry_ItemDropBonusPercent_Name => GetText(nameof(BonusEventEntry_ItemDropBonusPercent_Name));

    /// <summary>Gets the text <c>BonusEventEntry_MapNumber_Description</c>.</summary>
    public static string BonusEventEntry_MapNumber_Description => GetText(nameof(BonusEventEntry_MapNumber_Description));

    /// <summary>Gets the text <c>BonusEventEntry_MapNumber_Name</c>.</summary>
    public static string BonusEventEntry_MapNumber_Name => GetText(nameof(BonusEventEntry_MapNumber_Name));

    /// <summary>Gets the text <c>BonusEventEntry_NameEn_Description</c>.</summary>
    public static string BonusEventEntry_NameEn_Description => GetText(nameof(BonusEventEntry_NameEn_Description));

    /// <summary>Gets the text <c>BonusEventEntry_NameEn_Name</c>.</summary>
    public static string BonusEventEntry_NameEn_Name => GetText(nameof(BonusEventEntry_NameEn_Name));

    /// <summary>Gets the text <c>BonusEventEntry_NameVi_Description</c>.</summary>
    public static string BonusEventEntry_NameVi_Description => GetText(nameof(BonusEventEntry_NameVi_Description));

    /// <summary>Gets the text <c>BonusEventEntry_NameVi_Name</c>.</summary>
    public static string BonusEventEntry_NameVi_Name => GetText(nameof(BonusEventEntry_NameVi_Name));

    /// <summary>Gets the text <c>BonusEventEntry_StartTimeSydney_Description</c>.</summary>
    public static string BonusEventEntry_StartTimeSydney_Description => GetText(nameof(BonusEventEntry_StartTimeSydney_Description));

    /// <summary>Gets the text <c>BonusEventEntry_StartTimeSydney_Name</c>.</summary>
    public static string BonusEventEntry_StartTimeSydney_Name => GetText(nameof(BonusEventEntry_StartTimeSydney_Name));

    /// <summary>Gets the text <c>BonusEventEntry_ZenDropBonusPercent_Description</c>.</summary>
    public static string BonusEventEntry_ZenDropBonusPercent_Description => GetText(nameof(BonusEventEntry_ZenDropBonusPercent_Description));

    /// <summary>Gets the text <c>BonusEventEntry_ZenDropBonusPercent_Name</c>.</summary>
    public static string BonusEventEntry_ZenDropBonusPercent_Name => GetText(nameof(BonusEventEntry_ZenDropBonusPercent_Name));

    /// <summary>Gets the text <c>BonusEventsConfiguration_AnnounceInChat_Description</c>.</summary>
    public static string BonusEventsConfiguration_AnnounceInChat_Description => GetText(nameof(BonusEventsConfiguration_AnnounceInChat_Description));

    /// <summary>Gets the text <c>BonusEventsConfiguration_AnnounceInChat_Name</c>.</summary>
    public static string BonusEventsConfiguration_AnnounceInChat_Name => GetText(nameof(BonusEventsConfiguration_AnnounceInChat_Name));

    /// <summary>Gets the text <c>BonusEventsConfiguration_Enabled_Description</c>.</summary>
    public static string BonusEventsConfiguration_Enabled_Description => GetText(nameof(BonusEventsConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>BonusEventsConfiguration_Enabled_Name</c>.</summary>
    public static string BonusEventsConfiguration_Enabled_Name => GetText(nameof(BonusEventsConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>BonusEventsConfiguration_Events_Description</c>.</summary>
    public static string BonusEventsConfiguration_Events_Description => GetText(nameof(BonusEventsConfiguration_Events_Description));

    /// <summary>Gets the text <c>BonusEventsConfiguration_Events_Name</c>.</summary>
    public static string BonusEventsConfiguration_Events_Name => GetText(nameof(BonusEventsConfiguration_Events_Name));

    /// <summary>Gets the text <c>BonusEventsConfiguration_TimeZone_Description</c>.</summary>
    public static string BonusEventsConfiguration_TimeZone_Description => GetText(nameof(BonusEventsConfiguration_TimeZone_Description));

    /// <summary>Gets the text <c>BonusEventsConfiguration_TimeZone_Name</c>.</summary>
    public static string BonusEventsConfiguration_TimeZone_Name => GetText(nameof(BonusEventsConfiguration_TimeZone_Name));

    /// <summary>Gets the text <c>BonusEventsPlugIn_Description</c>.</summary>
    public static string BonusEventsPlugIn_Description => GetText(nameof(BonusEventsPlugIn_Description));

    /// <summary>Gets the text <c>BonusEventsPlugIn_Name</c>.</summary>
    public static string BonusEventsPlugIn_Name => GetText(nameof(BonusEventsPlugIn_Name));

    /// <summary>Gets the text <c>LmsChatCommandPlugIn_Description</c>.</summary>
    public static string LmsChatCommandPlugIn_Description => GetText(nameof(LmsChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>LmsChatCommandPlugIn_Name</c>.</summary>
    public static string LmsChatCommandPlugIn_Name => GetText(nameof(LmsChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>LorenChatCommandPlugIn_Description</c>.</summary>
    public static string LorenChatCommandPlugIn_Description => GetText(nameof(LorenChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>LorenChatCommandPlugIn_Name</c>.</summary>
    public static string LorenChatCommandPlugIn_Name => GetText(nameof(LorenChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>LuckyCoinChatCommandPlugIn_Description</c>.</summary>
    public static string LuckyCoinChatCommandPlugIn_Description => GetText(nameof(LuckyCoinChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>LuckyCoinChatCommandPlugIn_Name</c>.</summary>
    public static string LuckyCoinChatCommandPlugIn_Name => GetText(nameof(LuckyCoinChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_AllowWebsite_Description</c>.</summary>
    public static string LuckyNumberConfiguration_AllowWebsite_Description => GetText(nameof(LuckyNumberConfiguration_AllowWebsite_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_AllowWebsite_Name</c>.</summary>
    public static string LuckyNumberConfiguration_AllowWebsite_Name => GetText(nameof(LuckyNumberConfiguration_AllowWebsite_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_DrawTime_Description</c>.</summary>
    public static string LuckyNumberConfiguration_DrawTime_Description => GetText(nameof(LuckyNumberConfiguration_DrawTime_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_DrawTime_Name</c>.</summary>
    public static string LuckyNumberConfiguration_DrawTime_Name => GetText(nameof(LuckyNumberConfiguration_DrawTime_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_EnableLastDigitPrize_Description</c>.</summary>
    public static string LuckyNumberConfiguration_EnableLastDigitPrize_Description => GetText(nameof(LuckyNumberConfiguration_EnableLastDigitPrize_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_EnableLastDigitPrize_Name</c>.</summary>
    public static string LuckyNumberConfiguration_EnableLastDigitPrize_Name => GetText(nameof(LuckyNumberConfiguration_EnableLastDigitPrize_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_EntryCostZen_Description</c>.</summary>
    public static string LuckyNumberConfiguration_EntryCostZen_Description => GetText(nameof(LuckyNumberConfiguration_EntryCostZen_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_EntryCostZen_Name</c>.</summary>
    public static string LuckyNumberConfiguration_EntryCostZen_Name => GetText(nameof(LuckyNumberConfiguration_EntryCostZen_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchCoins_Description</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchCoins_Description => GetText(nameof(LuckyNumberConfiguration_ExactMatchCoins_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchCoins_Name</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchCoins_Name => GetText(nameof(LuckyNumberConfiguration_ExactMatchCoins_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchCoinType_Description</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchCoinType_Description => GetText(nameof(LuckyNumberConfiguration_ExactMatchCoinType_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchCoinType_Name</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchCoinType_Name => GetText(nameof(LuckyNumberConfiguration_ExactMatchCoinType_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelCount_Description</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelCount_Description => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelCount_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelCount_Name</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelCount_Name => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelCount_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelGroup_Description</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelGroup_Description => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelGroup_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelGroup_Name</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelGroup_Name => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelGroup_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelNumber_Description</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelNumber_Description => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelNumber_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_ExactMatchJewelNumber_Name</c>.</summary>
    public static string LuckyNumberConfiguration_ExactMatchJewelNumber_Name => GetText(nameof(LuckyNumberConfiguration_ExactMatchJewelNumber_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_FileName_Description</c>.</summary>
    public static string LuckyNumberConfiguration_FileName_Description => GetText(nameof(LuckyNumberConfiguration_FileName_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_FileName_Name</c>.</summary>
    public static string LuckyNumberConfiguration_FileName_Name => GetText(nameof(LuckyNumberConfiguration_FileName_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitCoins_Description</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitCoins_Description => GetText(nameof(LuckyNumberConfiguration_LastDigitCoins_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitCoins_Name</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitCoins_Name => GetText(nameof(LuckyNumberConfiguration_LastDigitCoins_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitCoinType_Description</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitCoinType_Description => GetText(nameof(LuckyNumberConfiguration_LastDigitCoinType_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitCoinType_Name</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitCoinType_Name => GetText(nameof(LuckyNumberConfiguration_LastDigitCoinType_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelCount_Description</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelCount_Description => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelCount_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelCount_Name</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelCount_Name => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelCount_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelGroup_Description</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelGroup_Description => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelGroup_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelGroup_Name</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelGroup_Name => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelGroup_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelNumber_Description</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelNumber_Description => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelNumber_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_LastDigitJewelNumber_Name</c>.</summary>
    public static string LuckyNumberConfiguration_LastDigitJewelNumber_Name => GetText(nameof(LuckyNumberConfiguration_LastDigitJewelNumber_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MaxNumber_Description</c>.</summary>
    public static string LuckyNumberConfiguration_MaxNumber_Description => GetText(nameof(LuckyNumberConfiguration_MaxNumber_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MaxNumber_Name</c>.</summary>
    public static string LuckyNumberConfiguration_MaxNumber_Name => GetText(nameof(LuckyNumberConfiguration_MaxNumber_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Description</c>.</summary>
    public static string LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Description => GetText(nameof(LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Name</c>.</summary>
    public static string LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Name => GetText(nameof(LuckyNumberConfiguration_MaxPicksPerAccountPerDay_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MinNumber_Description</c>.</summary>
    public static string LuckyNumberConfiguration_MinNumber_Description => GetText(nameof(LuckyNumberConfiguration_MinNumber_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_MinNumber_Name</c>.</summary>
    public static string LuckyNumberConfiguration_MinNumber_Name => GetText(nameof(LuckyNumberConfiguration_MinNumber_Name));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_TimeZoneId_Description</c>.</summary>
    public static string LuckyNumberConfiguration_TimeZoneId_Description => GetText(nameof(LuckyNumberConfiguration_TimeZoneId_Description));

    /// <summary>Gets the text <c>LuckyNumberConfiguration_TimeZoneId_Name</c>.</summary>
    public static string LuckyNumberConfiguration_TimeZoneId_Name => GetText(nameof(LuckyNumberConfiguration_TimeZoneId_Name));

    /// <summary>Gets the text <c>LuckyNumberPlugIn_Description</c>.</summary>
    public static string LuckyNumberPlugIn_Description => GetText(nameof(LuckyNumberPlugIn_Description));

    /// <summary>Gets the text <c>LuckyNumberPlugIn_Name</c>.</summary>
    public static string LuckyNumberPlugIn_Name => GetText(nameof(LuckyNumberPlugIn_Name));

    /// <summary>Gets the text <c>RummyChatCommandPlugIn_Description</c>.</summary>
    public static string RummyChatCommandPlugIn_Description => GetText(nameof(RummyChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>RummyChatCommandPlugIn_Name</c>.</summary>
    public static string RummyChatCommandPlugIn_Name => GetText(nameof(RummyChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>S6EventsConfiguration_Enabled_Description</c>.</summary>
    public static string S6EventsConfiguration_Enabled_Description => GetText(nameof(S6EventsConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>S6EventsConfiguration_Enabled_Name</c>.</summary>
    public static string S6EventsConfiguration_Enabled_Name => GetText(nameof(S6EventsConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>S6EventsConfiguration_FileName_Description</c>.</summary>
    public static string S6EventsConfiguration_FileName_Description => GetText(nameof(S6EventsConfiguration_FileName_Description));

    /// <summary>Gets the text <c>S6EventsConfiguration_FileName_Name</c>.</summary>
    public static string S6EventsConfiguration_FileName_Name => GetText(nameof(S6EventsConfiguration_FileName_Name));

    /// <summary>Gets the text <c>S6EventsConfiguration_TimeZone_Description</c>.</summary>
    public static string S6EventsConfiguration_TimeZone_Description => GetText(nameof(S6EventsConfiguration_TimeZone_Description));

    /// <summary>Gets the text <c>S6EventsConfiguration_TimeZone_Name</c>.</summary>
    public static string S6EventsConfiguration_TimeZone_Name => GetText(nameof(S6EventsConfiguration_TimeZone_Name));

    /// <summary>Gets the text <c>S6EventsPlugIn_Description</c>.</summary>
    public static string S6EventsPlugIn_Description => GetText(nameof(S6EventsPlugIn_Description));

    /// <summary>Gets the text <c>S6EventsPlugIn_Name</c>.</summary>
    public static string S6EventsPlugIn_Name => GetText(nameof(S6EventsPlugIn_Name));

    /// <summary>Gets the text <c>S9MatchingSessionPlugIn_Description</c>.</summary>
    public static string S9MatchingSessionPlugIn_Description => GetText(nameof(S9MatchingSessionPlugIn_Description));

    /// <summary>Gets the text <c>S9MatchingSessionPlugIn_Name</c>.</summary>
    public static string S9MatchingSessionPlugIn_Name => GetText(nameof(S9MatchingSessionPlugIn_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_CustomEntries_Description</c>.</summary>
    public static string TimetableConfiguration_CustomEntries_Description => GetText(nameof(TimetableConfiguration_CustomEntries_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_CustomEntries_Name</c>.</summary>
    public static string TimetableConfiguration_CustomEntries_Name => GetText(nameof(TimetableConfiguration_CustomEntries_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_FileName_Description</c>.</summary>
    public static string TimetableConfiguration_FileName_Description => GetText(nameof(TimetableConfiguration_FileName_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_FileName_Name</c>.</summary>
    public static string TimetableConfiguration_FileName_Name => GetText(nameof(TimetableConfiguration_FileName_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowInvasions_Description</c>.</summary>
    public static string TimetableConfiguration_ShowInvasions_Description => GetText(nameof(TimetableConfiguration_ShowInvasions_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowInvasions_Name</c>.</summary>
    public static string TimetableConfiguration_ShowInvasions_Name => GetText(nameof(TimetableConfiguration_ShowInvasions_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowMiniGames_Description</c>.</summary>
    public static string TimetableConfiguration_ShowMiniGames_Description => GetText(nameof(TimetableConfiguration_ShowMiniGames_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowMiniGames_Name</c>.</summary>
    public static string TimetableConfiguration_ShowMiniGames_Name => GetText(nameof(TimetableConfiguration_ShowMiniGames_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowWorldBosses_Description</c>.</summary>
    public static string TimetableConfiguration_ShowWorldBosses_Description => GetText(nameof(TimetableConfiguration_ShowWorldBosses_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_ShowWorldBosses_Name</c>.</summary>
    public static string TimetableConfiguration_ShowWorldBosses_Name => GetText(nameof(TimetableConfiguration_ShowWorldBosses_Name));

    /// <summary>Gets the text <c>TimetableConfiguration_TimeZoneId_Description</c>.</summary>
    public static string TimetableConfiguration_TimeZoneId_Description => GetText(nameof(TimetableConfiguration_TimeZoneId_Description));

    /// <summary>Gets the text <c>TimetableConfiguration_TimeZoneId_Name</c>.</summary>
    public static string TimetableConfiguration_TimeZoneId_Name => GetText(nameof(TimetableConfiguration_TimeZoneId_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_Category_Description</c>.</summary>
    public static string TimetableCustomEntry_Category_Description => GetText(nameof(TimetableCustomEntry_Category_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_Category_Name</c>.</summary>
    public static string TimetableCustomEntry_Category_Name => GetText(nameof(TimetableCustomEntry_Category_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_DropsEn_Description</c>.</summary>
    public static string TimetableCustomEntry_DropsEn_Description => GetText(nameof(TimetableCustomEntry_DropsEn_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_DropsEn_Name</c>.</summary>
    public static string TimetableCustomEntry_DropsEn_Name => GetText(nameof(TimetableCustomEntry_DropsEn_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_DropsVi_Description</c>.</summary>
    public static string TimetableCustomEntry_DropsVi_Description => GetText(nameof(TimetableCustomEntry_DropsVi_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_DropsVi_Name</c>.</summary>
    public static string TimetableCustomEntry_DropsVi_Name => GetText(nameof(TimetableCustomEntry_DropsVi_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_DurationMinutes_Description</c>.</summary>
    public static string TimetableCustomEntry_DurationMinutes_Description => GetText(nameof(TimetableCustomEntry_DurationMinutes_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_DurationMinutes_Name</c>.</summary>
    public static string TimetableCustomEntry_DurationMinutes_Name => GetText(nameof(TimetableCustomEntry_DurationMinutes_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_Enabled_Description</c>.</summary>
    public static string TimetableCustomEntry_Enabled_Description => GetText(nameof(TimetableCustomEntry_Enabled_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_Enabled_Name</c>.</summary>
    public static string TimetableCustomEntry_Enabled_Name => GetText(nameof(TimetableCustomEntry_Enabled_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_Id_Description</c>.</summary>
    public static string TimetableCustomEntry_Id_Description => GetText(nameof(TimetableCustomEntry_Id_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_Id_Name</c>.</summary>
    public static string TimetableCustomEntry_Id_Name => GetText(nameof(TimetableCustomEntry_Id_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_MapsEn_Description</c>.</summary>
    public static string TimetableCustomEntry_MapsEn_Description => GetText(nameof(TimetableCustomEntry_MapsEn_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_MapsEn_Name</c>.</summary>
    public static string TimetableCustomEntry_MapsEn_Name => GetText(nameof(TimetableCustomEntry_MapsEn_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_MapsVi_Description</c>.</summary>
    public static string TimetableCustomEntry_MapsVi_Description => GetText(nameof(TimetableCustomEntry_MapsVi_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_MapsVi_Name</c>.</summary>
    public static string TimetableCustomEntry_MapsVi_Name => GetText(nameof(TimetableCustomEntry_MapsVi_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_NameEn_Description</c>.</summary>
    public static string TimetableCustomEntry_NameEn_Description => GetText(nameof(TimetableCustomEntry_NameEn_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_NameEn_Name</c>.</summary>
    public static string TimetableCustomEntry_NameEn_Name => GetText(nameof(TimetableCustomEntry_NameEn_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_NameVi_Description</c>.</summary>
    public static string TimetableCustomEntry_NameVi_Description => GetText(nameof(TimetableCustomEntry_NameVi_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_NameVi_Name</c>.</summary>
    public static string TimetableCustomEntry_NameVi_Name => GetText(nameof(TimetableCustomEntry_NameVi_Name));

    /// <summary>Gets the text <c>TimetableCustomEntry_ScheduleTimes_Description</c>.</summary>
    public static string TimetableCustomEntry_ScheduleTimes_Description => GetText(nameof(TimetableCustomEntry_ScheduleTimes_Description));

    /// <summary>Gets the text <c>TimetableCustomEntry_ScheduleTimes_Name</c>.</summary>
    public static string TimetableCustomEntry_ScheduleTimes_Name => GetText(nameof(TimetableCustomEntry_ScheduleTimes_Name));

    /// <summary>Gets the text <c>TimetablePlugIn_Description</c>.</summary>
    public static string TimetablePlugIn_Description => GetText(nameof(TimetablePlugIn_Description));

    /// <summary>Gets the text <c>TimetablePlugIn_Name</c>.</summary>
    public static string TimetablePlugIn_Name => GetText(nameof(TimetablePlugIn_Name));

    /// <summary>Gets the text <c>TopRacesConfiguration_AnnounceInGame_Description</c>.</summary>
    public static string TopRacesConfiguration_AnnounceInGame_Description => GetText(nameof(TopRacesConfiguration_AnnounceInGame_Description));

    /// <summary>Gets the text <c>TopRacesConfiguration_AnnounceInGame_Name</c>.</summary>
    public static string TopRacesConfiguration_AnnounceInGame_Name => GetText(nameof(TopRacesConfiguration_AnnounceInGame_Name));

    /// <summary>Gets the text <c>TopRacesConfiguration_AnnounceOnCommunity_Description</c>.</summary>
    public static string TopRacesConfiguration_AnnounceOnCommunity_Description => GetText(nameof(TopRacesConfiguration_AnnounceOnCommunity_Description));

    /// <summary>Gets the text <c>TopRacesConfiguration_AnnounceOnCommunity_Name</c>.</summary>
    public static string TopRacesConfiguration_AnnounceOnCommunity_Name => GetText(nameof(TopRacesConfiguration_AnnounceOnCommunity_Name));

    /// <summary>Gets the text <c>TopRacesConfiguration_FileName_Description</c>.</summary>
    public static string TopRacesConfiguration_FileName_Description => GetText(nameof(TopRacesConfiguration_FileName_Description));

    /// <summary>Gets the text <c>TopRacesConfiguration_FileName_Name</c>.</summary>
    public static string TopRacesConfiguration_FileName_Name => GetText(nameof(TopRacesConfiguration_FileName_Name));

    /// <summary>Gets the text <c>TopRacesConfiguration_HistoryKept_Description</c>.</summary>
    public static string TopRacesConfiguration_HistoryKept_Description => GetText(nameof(TopRacesConfiguration_HistoryKept_Description));

    /// <summary>Gets the text <c>TopRacesConfiguration_HistoryKept_Name</c>.</summary>
    public static string TopRacesConfiguration_HistoryKept_Name => GetText(nameof(TopRacesConfiguration_HistoryKept_Name));

    /// <summary>Gets the text <c>TopRacesConfiguration_TimeZone_Description</c>.</summary>
    public static string TopRacesConfiguration_TimeZone_Description => GetText(nameof(TopRacesConfiguration_TimeZone_Description));

    /// <summary>Gets the text <c>TopRacesConfiguration_TimeZone_Name</c>.</summary>
    public static string TopRacesConfiguration_TimeZone_Name => GetText(nameof(TopRacesConfiguration_TimeZone_Name));

    /// <summary>Gets the text <c>TopRacesPlugIn_Description</c>.</summary>
    public static string TopRacesPlugIn_Description => GetText(nameof(TopRacesPlugIn_Description));

    /// <summary>Gets the text <c>TopRacesPlugIn_Name</c>.</summary>
    public static string TopRacesPlugIn_Name => GetText(nameof(TopRacesPlugIn_Name));

    /// <summary>Gets the text <c>WorldBossesConfiguration_AnnounceInGame_Description</c>.</summary>
    public static string WorldBossesConfiguration_AnnounceInGame_Description => GetText(nameof(WorldBossesConfiguration_AnnounceInGame_Description));

    /// <summary>Gets the text <c>WorldBossesConfiguration_AnnounceInGame_Name</c>.</summary>
    public static string WorldBossesConfiguration_AnnounceInGame_Name => GetText(nameof(WorldBossesConfiguration_AnnounceInGame_Name));

    /// <summary>Gets the text <c>WorldBossesConfiguration_AnnounceOnDiscord_Description</c>.</summary>
    public static string WorldBossesConfiguration_AnnounceOnDiscord_Description => GetText(nameof(WorldBossesConfiguration_AnnounceOnDiscord_Description));

    /// <summary>Gets the text <c>WorldBossesConfiguration_AnnounceOnDiscord_Name</c>.</summary>
    public static string WorldBossesConfiguration_AnnounceOnDiscord_Name => GetText(nameof(WorldBossesConfiguration_AnnounceOnDiscord_Name));

    /// <summary>Gets the text <c>WorldBossesConfiguration_FileName_Description</c>.</summary>
    public static string WorldBossesConfiguration_FileName_Description => GetText(nameof(WorldBossesConfiguration_FileName_Description));

    /// <summary>Gets the text <c>WorldBossesConfiguration_FileName_Name</c>.</summary>
    public static string WorldBossesConfiguration_FileName_Name => GetText(nameof(WorldBossesConfiguration_FileName_Name));

    /// <summary>Gets the text <c>WorldBossesConfiguration_TimeZone_Description</c>.</summary>
    public static string WorldBossesConfiguration_TimeZone_Description => GetText(nameof(WorldBossesConfiguration_TimeZone_Description));

    /// <summary>Gets the text <c>WorldBossesConfiguration_TimeZone_Name</c>.</summary>
    public static string WorldBossesConfiguration_TimeZone_Name => GetText(nameof(WorldBossesConfiguration_TimeZone_Name));

    /// <summary>Gets the text <c>WorldBossesPlugIn_Description</c>.</summary>
    public static string WorldBossesPlugIn_Description => GetText(nameof(WorldBossesPlugIn_Description));

    /// <summary>Gets the text <c>WorldBossesPlugIn_Name</c>.</summary>
    public static string WorldBossesPlugIn_Name => GetText(nameof(WorldBossesPlugIn_Name));

    /// <summary>Gets the text <c>BankTopUpAccount_Active_Caption</c>.</summary>
    public static string BankTopUpAccount_Active_Caption => GetText(nameof(BankTopUpAccount_Active_Caption));

    /// <summary>Gets the text <c>ArenaShopConfiguration_Items_Description</c>.</summary>
    public static string ArenaShopConfiguration_Items_Description => GetText(nameof(ArenaShopConfiguration_Items_Description));

    /// <summary>Gets the text <c>ArenaShopConfiguration_Items_Name</c>.</summary>
    public static string ArenaShopConfiguration_Items_Name => GetText(nameof(ArenaShopConfiguration_Items_Name));

    /// <summary>Gets the text <c>ArenaShopPlugIn_Description</c>.</summary>
    public static string ArenaShopPlugIn_Description => GetText(nameof(ArenaShopPlugIn_Description));

    /// <summary>Gets the text <c>ArenaShopPlugIn_Name</c>.</summary>
    public static string ArenaShopPlugIn_Name => GetText(nameof(ArenaShopPlugIn_Name));

    /// <summary>Gets the text <c>BankTopUpAccount_Active_Description</c>.</summary>
    public static string BankTopUpAccount_Active_Description => GetText(nameof(BankTopUpAccount_Active_Description));

    /// <summary>Gets the text <c>BankTopUpAccount_Bin_Caption</c>.</summary>
    public static string BankTopUpAccount_Bin_Caption => GetText(nameof(BankTopUpAccount_Bin_Caption));

    /// <summary>Gets the text <c>BankTopUpAccount_Bin_Description</c>.</summary>
    public static string BankTopUpAccount_Bin_Description => GetText(nameof(BankTopUpAccount_Bin_Description));

    /// <summary>Gets the text <c>BankTopUpAccount_Holder_Caption</c>.</summary>
    public static string BankTopUpAccount_Holder_Caption => GetText(nameof(BankTopUpAccount_Holder_Caption));

    /// <summary>Gets the text <c>BankTopUpAccount_Holder_Description</c>.</summary>
    public static string BankTopUpAccount_Holder_Description => GetText(nameof(BankTopUpAccount_Holder_Description));

    /// <summary>Gets the text <c>BankTopUpAccount_Number_Caption</c>.</summary>
    public static string BankTopUpAccount_Number_Caption => GetText(nameof(BankTopUpAccount_Number_Caption));

    /// <summary>Gets the text <c>BankTopUpAccount_Number_Description</c>.</summary>
    public static string BankTopUpAccount_Number_Description => GetText(nameof(BankTopUpAccount_Number_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_AccountName_Caption</c>.</summary>
    public static string BankTopUpConfiguration_AccountName_Caption => GetText(nameof(BankTopUpConfiguration_AccountName_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_AccountName_Description</c>.</summary>
    public static string BankTopUpConfiguration_AccountName_Description => GetText(nameof(BankTopUpConfiguration_AccountName_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_Accounts_Caption</c>.</summary>
    public static string BankTopUpConfiguration_Accounts_Caption => GetText(nameof(BankTopUpConfiguration_Accounts_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_Accounts_Description</c>.</summary>
    public static string BankTopUpConfiguration_Accounts_Description => GetText(nameof(BankTopUpConfiguration_Accounts_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_CassoSecureToken_Caption</c>.</summary>
    public static string BankTopUpConfiguration_CassoSecureToken_Caption => GetText(nameof(BankTopUpConfiguration_CassoSecureToken_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_CassoSecureToken_Description</c>.</summary>
    public static string BankTopUpConfiguration_CassoSecureToken_Description => GetText(nameof(BankTopUpConfiguration_CassoSecureToken_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_CoinType_Caption</c>.</summary>
    public static string BankTopUpConfiguration_CoinType_Caption => GetText(nameof(BankTopUpConfiguration_CoinType_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_CoinType_Description</c>.</summary>
    public static string BankTopUpConfiguration_CoinType_Description => GetText(nameof(BankTopUpConfiguration_CoinType_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_MinimumVnd_Caption</c>.</summary>
    public static string BankTopUpConfiguration_MinimumVnd_Caption => GetText(nameof(BankTopUpConfiguration_MinimumVnd_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_MinimumVnd_Description</c>.</summary>
    public static string BankTopUpConfiguration_MinimumVnd_Description => GetText(nameof(BankTopUpConfiguration_MinimumVnd_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_SepayApiKey_Caption</c>.</summary>
    public static string BankTopUpConfiguration_SepayApiKey_Caption => GetText(nameof(BankTopUpConfiguration_SepayApiKey_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_SepayApiKey_Description</c>.</summary>
    public static string BankTopUpConfiguration_SepayApiKey_Description => GetText(nameof(BankTopUpConfiguration_SepayApiKey_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_TechcombankAccount_Caption</c>.</summary>
    public static string BankTopUpConfiguration_TechcombankAccount_Caption => GetText(nameof(BankTopUpConfiguration_TechcombankAccount_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_TechcombankAccount_Description</c>.</summary>
    public static string BankTopUpConfiguration_TechcombankAccount_Description => GetText(nameof(BankTopUpConfiguration_TechcombankAccount_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_TransferPrefix_Caption</c>.</summary>
    public static string BankTopUpConfiguration_TransferPrefix_Caption => GetText(nameof(BankTopUpConfiguration_TransferPrefix_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_TransferPrefix_Description</c>.</summary>
    public static string BankTopUpConfiguration_TransferPrefix_Description => GetText(nameof(BankTopUpConfiguration_TransferPrefix_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_VietcombankAccount_Caption</c>.</summary>
    public static string BankTopUpConfiguration_VietcombankAccount_Caption => GetText(nameof(BankTopUpConfiguration_VietcombankAccount_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_VietcombankAccount_Description</c>.</summary>
    public static string BankTopUpConfiguration_VietcombankAccount_Description => GetText(nameof(BankTopUpConfiguration_VietcombankAccount_Description));

    /// <summary>Gets the text <c>BankTopUpConfiguration_VndPerCoin_Caption</c>.</summary>
    public static string BankTopUpConfiguration_VndPerCoin_Caption => GetText(nameof(BankTopUpConfiguration_VndPerCoin_Caption));

    /// <summary>Gets the text <c>BankTopUpConfiguration_VndPerCoin_Description</c>.</summary>
    public static string BankTopUpConfiguration_VndPerCoin_Description => GetText(nameof(BankTopUpConfiguration_VndPerCoin_Description));

    /// <summary>Gets the text <c>BankTopUpPlugIn_Description</c>.</summary>
    public static string BankTopUpPlugIn_Description => GetText(nameof(BankTopUpPlugIn_Description));

    /// <summary>Gets the text <c>BankTopUpPlugIn_Name</c>.</summary>
    public static string BankTopUpPlugIn_Name => GetText(nameof(BankTopUpPlugIn_Name));

    /// <summary>Gets the text <c>CashShopCoinGrantsAdminOperationPlugIn_Description</c>.</summary>
    public static string CashShopCoinGrantsAdminOperationPlugIn_Description => GetText(nameof(CashShopCoinGrantsAdminOperationPlugIn_Description));

    /// <summary>Gets the text <c>CashShopCoinGrantsAdminOperationPlugIn_Name</c>.</summary>
    public static string CashShopCoinGrantsAdminOperationPlugIn_Name => GetText(nameof(CashShopCoinGrantsAdminOperationPlugIn_Name));

    /// <summary>Gets the text <c>GameNameConfiguration_DiscordLink_Caption</c>.</summary>
    public static string GameNameConfiguration_DiscordLink_Caption => GetText(nameof(GameNameConfiguration_DiscordLink_Caption));

    /// <summary>Gets the text <c>GameNameConfiguration_DiscordLink_Description</c>.</summary>
    public static string GameNameConfiguration_DiscordLink_Description => GetText(nameof(GameNameConfiguration_DiscordLink_Description));

    /// <summary>Gets the text <c>GameNameConfiguration_FacebookLink_Caption</c>.</summary>
    public static string GameNameConfiguration_FacebookLink_Caption => GetText(nameof(GameNameConfiguration_FacebookLink_Caption));

    /// <summary>Gets the text <c>GameNameConfiguration_FacebookLink_Description</c>.</summary>
    public static string GameNameConfiguration_FacebookLink_Description => GetText(nameof(GameNameConfiguration_FacebookLink_Description));

    /// <summary>Gets the text <c>GameNameConfiguration_Name_Caption</c>.</summary>
    public static string GameNameConfiguration_Name_Caption => GetText(nameof(GameNameConfiguration_Name_Caption));

    /// <summary>Gets the text <c>GameNameConfiguration_Name_Description</c>.</summary>
    public static string GameNameConfiguration_Name_Description => GetText(nameof(GameNameConfiguration_Name_Description));

    /// <summary>Gets the text <c>GameNameConfiguration_ZaloLink_Caption</c>.</summary>
    public static string GameNameConfiguration_ZaloLink_Caption => GetText(nameof(GameNameConfiguration_ZaloLink_Caption));

    /// <summary>Gets the text <c>GameNameConfiguration_ZaloLink_Description</c>.</summary>
    public static string GameNameConfiguration_ZaloLink_Description => GetText(nameof(GameNameConfiguration_ZaloLink_Description));

    /// <summary>Gets the text <c>GameNamePlugIn_Description</c>.</summary>
    public static string GameNamePlugIn_Description => GetText(nameof(GameNamePlugIn_Description));

    /// <summary>Gets the text <c>GameNamePlugIn_Name</c>.</summary>
    public static string GameNamePlugIn_Name => GetText(nameof(GameNamePlugIn_Name));

    /// <summary>Gets the text <c>HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Caption</c>.</summary>
    public static string HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Caption => GetText(nameof(HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Caption));

    /// <summary>Gets the text <c>HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Description</c>.</summary>
    public static string HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Description => GetText(nameof(HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Description));

    /// <summary>Gets the text <c>HnmoStateRetentionConfiguration_FileName_Caption</c>.</summary>
    public static string HnmoStateRetentionConfiguration_FileName_Caption => GetText(nameof(HnmoStateRetentionConfiguration_FileName_Caption));

    /// <summary>Gets the text <c>HnmoStateRetentionConfiguration_FileName_Description</c>.</summary>
    public static string HnmoStateRetentionConfiguration_FileName_Description => GetText(nameof(HnmoStateRetentionConfiguration_FileName_Description));

    /// <summary>Gets the text <c>HnmoStateRetentionPlugIn_Description</c>.</summary>
    public static string HnmoStateRetentionPlugIn_Description => GetText(nameof(HnmoStateRetentionPlugIn_Description));

    /// <summary>Gets the text <c>HnmoStateRetentionPlugIn_Name</c>.</summary>
    public static string HnmoStateRetentionPlugIn_Name => GetText(nameof(HnmoStateRetentionPlugIn_Name));

    /// <summary>Gets the text <c>OfflineTradeChatCommandPlugIn_Description</c>.</summary>
    public static string OfflineTradeChatCommandPlugIn_Description => GetText(nameof(OfflineTradeChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>OfflineTradeChatCommandPlugIn_Name</c>.</summary>
    public static string OfflineTradeChatCommandPlugIn_Name => GetText(nameof(OfflineTradeChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_AllowCoinCurrencies_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_AllowCoinCurrencies_Caption => GetText(nameof(OfflineTradeConfiguration_AllowCoinCurrencies_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_AllowCoinCurrencies_Description</c>.</summary>
    public static string OfflineTradeConfiguration_AllowCoinCurrencies_Description => GetText(nameof(OfflineTradeConfiguration_AllowCoinCurrencies_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_AllowedMapNumbers_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_AllowedMapNumbers_Caption => GetText(nameof(OfflineTradeConfiguration_AllowedMapNumbers_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_AllowedMapNumbers_Description</c>.</summary>
    public static string OfflineTradeConfiguration_AllowedMapNumbers_Description => GetText(nameof(OfflineTradeConfiguration_AllowedMapNumbers_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_MaxDurationHours_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_MaxDurationHours_Caption => GetText(nameof(OfflineTradeConfiguration_MaxDurationHours_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_MaxDurationHours_Description</c>.</summary>
    public static string OfflineTradeConfiguration_MaxDurationHours_Description => GetText(nameof(OfflineTradeConfiguration_MaxDurationHours_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_MinimumLevel_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_MinimumLevel_Caption => GetText(nameof(OfflineTradeConfiguration_MinimumLevel_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_MinimumLevel_Description</c>.</summary>
    public static string OfflineTradeConfiguration_MinimumLevel_Description => GetText(nameof(OfflineTradeConfiguration_MinimumLevel_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_OpenFeeZen_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_OpenFeeZen_Caption => GetText(nameof(OfflineTradeConfiguration_OpenFeeZen_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_OpenFeeZen_Description</c>.</summary>
    public static string OfflineTradeConfiguration_OpenFeeZen_Description => GetText(nameof(OfflineTradeConfiguration_OpenFeeZen_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_SafeZoneOnly_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_SafeZoneOnly_Caption => GetText(nameof(OfflineTradeConfiguration_SafeZoneOnly_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_SafeZoneOnly_Description</c>.</summary>
    public static string OfflineTradeConfiguration_SafeZoneOnly_Description => GetText(nameof(OfflineTradeConfiguration_SafeZoneOnly_Description));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_StopWhenSoldOut_Caption</c>.</summary>
    public static string OfflineTradeConfiguration_StopWhenSoldOut_Caption => GetText(nameof(OfflineTradeConfiguration_StopWhenSoldOut_Caption));

    /// <summary>Gets the text <c>OfflineTradeConfiguration_StopWhenSoldOut_Description</c>.</summary>
    public static string OfflineTradeConfiguration_StopWhenSoldOut_Description => GetText(nameof(OfflineTradeConfiguration_StopWhenSoldOut_Description));

    /// <summary>Gets the text <c>OfflineTradePlugIn_Description</c>.</summary>
    public static string OfflineTradePlugIn_Description => GetText(nameof(OfflineTradePlugIn_Description));

    /// <summary>Gets the text <c>OfflineTradePlugIn_Name</c>.</summary>
    public static string OfflineTradePlugIn_Name => GetText(nameof(OfflineTradePlugIn_Name));

    /// <summary>Gets the text <c>WebsiteConfiguration_AdminPath_Caption</c>.</summary>
    public static string WebsiteConfiguration_AdminPath_Caption => GetText(nameof(WebsiteConfiguration_AdminPath_Caption));

    /// <summary>Gets the text <c>WebsiteConfiguration_AdminPath_Description</c>.</summary>
    public static string WebsiteConfiguration_AdminPath_Description => GetText(nameof(WebsiteConfiguration_AdminPath_Description));

    /// <summary>Gets the text <c>WebsiteConfiguration_GoogleClientId_Caption</c>.</summary>
    public static string WebsiteConfiguration_GoogleClientId_Caption => GetText(nameof(WebsiteConfiguration_GoogleClientId_Caption));

    /// <summary>Gets the text <c>WebsiteConfiguration_GoogleClientId_Description</c>.</summary>
    public static string WebsiteConfiguration_GoogleClientId_Description => GetText(nameof(WebsiteConfiguration_GoogleClientId_Description));

    /// <summary>Gets the text <c>WebsiteConfiguration_RequireWebsiteLogin_Caption</c>.</summary>
    public static string WebsiteConfiguration_RequireWebsiteLogin_Caption => GetText(nameof(WebsiteConfiguration_RequireWebsiteLogin_Caption));

    /// <summary>Gets the text <c>WebsiteConfiguration_RequireWebsiteLogin_Description</c>.</summary>
    public static string WebsiteConfiguration_RequireWebsiteLogin_Description => GetText(nameof(WebsiteConfiguration_RequireWebsiteLogin_Description));

    /// <summary>Gets the text <c>WebsitePlugIn_Description</c>.</summary>
    public static string WebsitePlugIn_Description => GetText(nameof(WebsitePlugIn_Description));

    /// <summary>Gets the text <c>WebsitePlugIn_Name</c>.</summary>
    public static string WebsitePlugIn_Name => GetText(nameof(WebsitePlugIn_Name));

    /// <summary>Gets the text <c>AccountSafetyConfiguration_FileName_Description</c>.</summary>
    public static string AccountSafetyConfiguration_FileName_Description => GetText(nameof(AccountSafetyConfiguration_FileName_Description));

    /// <summary>Gets the text <c>AccountSafetyConfiguration_FileName_Name</c>.</summary>
    public static string AccountSafetyConfiguration_FileName_Name => GetText(nameof(AccountSafetyConfiguration_FileName_Name));

    /// <summary>Gets the text <c>AccountSafetyPlugIn_Description</c>.</summary>
    public static string AccountSafetyPlugIn_Description => GetText(nameof(AccountSafetyPlugIn_Description));

    /// <summary>Gets the text <c>AccountSafetyPlugIn_Name</c>.</summary>
    public static string AccountSafetyPlugIn_Name => GetText(nameof(AccountSafetyPlugIn_Name));

    /// <summary>Gets the text <c>AntiCheatConfiguration_Enabled_Description</c>.</summary>
    public static string AntiCheatConfiguration_Enabled_Description => GetText(nameof(AntiCheatConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>AntiCheatConfiguration_Enabled_Name</c>.</summary>
    public static string AntiCheatConfiguration_Enabled_Name => GetText(nameof(AntiCheatConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>AntiCheatConfiguration_FileName_Description</c>.</summary>
    public static string AntiCheatConfiguration_FileName_Description => GetText(nameof(AntiCheatConfiguration_FileName_Description));

    /// <summary>Gets the text <c>AntiCheatConfiguration_FileName_Name</c>.</summary>
    public static string AntiCheatConfiguration_FileName_Name => GetText(nameof(AntiCheatConfiguration_FileName_Name));

    /// <summary>Gets the text <c>AntiCheatPlugIn_Description</c>.</summary>
    public static string AntiCheatPlugIn_Description => GetText(nameof(AntiCheatPlugIn_Description));

    /// <summary>Gets the text <c>AntiCheatPlugIn_Name</c>.</summary>
    public static string AntiCheatPlugIn_Name => GetText(nameof(AntiCheatPlugIn_Name));

    /// <summary>Gets the text <c>ChaosRatesConfiguration_Enabled_Description</c>.</summary>
    public static string ChaosRatesConfiguration_Enabled_Description => GetText(nameof(ChaosRatesConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>ChaosRatesConfiguration_Enabled_Name</c>.</summary>
    public static string ChaosRatesConfiguration_Enabled_Name => GetText(nameof(ChaosRatesConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>ChaosRatesConfiguration_ServerWideMultiplier_Description</c>.</summary>
    public static string ChaosRatesConfiguration_ServerWideMultiplier_Description => GetText(nameof(ChaosRatesConfiguration_ServerWideMultiplier_Description));

    /// <summary>Gets the text <c>ChaosRatesConfiguration_ServerWideMultiplier_Name</c>.</summary>
    public static string ChaosRatesConfiguration_ServerWideMultiplier_Name => GetText(nameof(ChaosRatesConfiguration_ServerWideMultiplier_Name));

    /// <summary>Gets the text <c>ChaosRatesPlugIn_Description</c>.</summary>
    public static string ChaosRatesPlugIn_Description => GetText(nameof(ChaosRatesPlugIn_Description));

    /// <summary>Gets the text <c>ChaosRatesPlugIn_Name</c>.</summary>
    public static string ChaosRatesPlugIn_Name => GetText(nameof(ChaosRatesPlugIn_Name));

    /// <summary>Gets the text <c>ContractChatCommandPlugIn_Description</c>.</summary>
    public static string ContractChatCommandPlugIn_Description => GetText(nameof(ContractChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>ContractChatCommandPlugIn_Name</c>.</summary>
    public static string ContractChatCommandPlugIn_Name => GetText(nameof(ContractChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>EscrowConfiguration_Enabled_Description</c>.</summary>
    public static string EscrowConfiguration_Enabled_Description => GetText(nameof(EscrowConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>EscrowConfiguration_Enabled_Name</c>.</summary>
    public static string EscrowConfiguration_Enabled_Name => GetText(nameof(EscrowConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>BugReportsPlugIn_Description</c>.</summary>
    public static string BugReportsPlugIn_Description => GetText(nameof(BugReportsPlugIn_Description));

    /// <summary>Gets the text <c>BugReportsPlugIn_Name</c>.</summary>
    public static string BugReportsPlugIn_Name => GetText(nameof(BugReportsPlugIn_Name));

    /// <summary>Gets the text <c>EscrowConfiguration_FileName_Description</c>.</summary>
    public static string EscrowConfiguration_FileName_Description => GetText(nameof(EscrowConfiguration_FileName_Description));

    /// <summary>Gets the text <c>EscrowConfiguration_FileName_Name</c>.</summary>
    public static string EscrowConfiguration_FileName_Name => GetText(nameof(EscrowConfiguration_FileName_Name));

    /// <summary>Gets the text <c>EscrowContractsPlugIn_Description</c>.</summary>
    public static string EscrowContractsPlugIn_Description => GetText(nameof(EscrowContractsPlugIn_Description));

    /// <summary>Gets the text <c>EscrowContractsPlugIn_Name</c>.</summary>
    public static string EscrowContractsPlugIn_Name => GetText(nameof(EscrowContractsPlugIn_Name));

    /// <summary>Gets the text <c>GremoryCaseSessionPlugIn_Description</c>.</summary>
    public static string GremoryCaseSessionPlugIn_Description => GetText(nameof(GremoryCaseSessionPlugIn_Description));

    /// <summary>Gets the text <c>GremoryCaseSessionPlugIn_Name</c>.</summary>
    public static string GremoryCaseSessionPlugIn_Name => GetText(nameof(GremoryCaseSessionPlugIn_Name));

    /// <summary>Gets the text <c>JewelBankConfiguration_FileName_Description</c>.</summary>
    public static string JewelBankConfiguration_FileName_Description => GetText(nameof(JewelBankConfiguration_FileName_Description));

    /// <summary>Gets the text <c>JewelBankConfiguration_FileName_Name</c>.</summary>
    public static string JewelBankConfiguration_FileName_Name => GetText(nameof(JewelBankConfiguration_FileName_Name));

    /// <summary>Gets the text <c>JewelBankPlugIn_Description</c>.</summary>
    public static string JewelBankPlugIn_Description => GetText(nameof(JewelBankPlugIn_Description));

    /// <summary>Gets the text <c>JewelBankPlugIn_Name</c>.</summary>
    public static string JewelBankPlugIn_Name => GetText(nameof(JewelBankPlugIn_Name));

    /// <summary>Gets the text <c>MarketConfiguration_FileName_Description</c>.</summary>
    public static string MarketConfiguration_FileName_Description => GetText(nameof(MarketConfiguration_FileName_Description));

    /// <summary>Gets the text <c>MarketConfiguration_FileName_Name</c>.</summary>
    public static string MarketConfiguration_FileName_Name => GetText(nameof(MarketConfiguration_FileName_Name));

    /// <summary>Gets the text <c>MarketPlugIn_Description</c>.</summary>
    public static string MarketPlugIn_Description => GetText(nameof(MarketPlugIn_Description));

    /// <summary>Gets the text <c>MarketPlugIn_Name</c>.</summary>
    public static string MarketPlugIn_Name => GetText(nameof(MarketPlugIn_Name));

    /// <summary>Gets the text <c>MossGambleConfiguration_Enabled_Description</c>.</summary>
    public static string MossGambleConfiguration_Enabled_Description => GetText(nameof(MossGambleConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>MossGambleConfiguration_Enabled_Name</c>.</summary>
    public static string MossGambleConfiguration_Enabled_Name => GetText(nameof(MossGambleConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>MossGambleConfiguration_PriceZen_Description</c>.</summary>
    public static string MossGambleConfiguration_PriceZen_Description => GetText(nameof(MossGambleConfiguration_PriceZen_Description));

    /// <summary>Gets the text <c>MossGambleConfiguration_PriceZen_Name</c>.</summary>
    public static string MossGambleConfiguration_PriceZen_Name => GetText(nameof(MossGambleConfiguration_PriceZen_Name));

    /// <summary>Gets the text <c>MossGambleConfiguration_UseWeightedExcellentSelection_Description</c>.</summary>
    public static string MossGambleConfiguration_UseWeightedExcellentSelection_Description => GetText(nameof(MossGambleConfiguration_UseWeightedExcellentSelection_Description));

    /// <summary>Gets the text <c>MossGambleConfiguration_UseWeightedExcellentSelection_Name</c>.</summary>
    public static string MossGambleConfiguration_UseWeightedExcellentSelection_Name => GetText(nameof(MossGambleConfiguration_UseWeightedExcellentSelection_Name));

    /// <summary>Gets the text <c>MossGamblePlugIn_Description</c>.</summary>
    public static string MossGamblePlugIn_Description => GetText(nameof(MossGamblePlugIn_Description));

    /// <summary>Gets the text <c>MossGamblePlugIn_Name</c>.</summary>
    public static string MossGamblePlugIn_Name => GetText(nameof(MossGamblePlugIn_Name));

    /// <summary>Gets the text <c>MultiVaultConfiguration_Enabled_Description</c>.</summary>
    public static string MultiVaultConfiguration_Enabled_Description => GetText(nameof(MultiVaultConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>MultiVaultConfiguration_Enabled_Name</c>.</summary>
    public static string MultiVaultConfiguration_Enabled_Name => GetText(nameof(MultiVaultConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>MultiVaultPlugIn_Description</c>.</summary>
    public static string MultiVaultPlugIn_Description => GetText(nameof(MultiVaultPlugIn_Description));

    /// <summary>Gets the text <c>MultiVaultPlugIn_Name</c>.</summary>
    public static string MultiVaultPlugIn_Name => GetText(nameof(MultiVaultPlugIn_Name));

    /// <summary>Gets the text <c>TopUpMilestonesConfiguration_AllowWebsite_Description</c>.</summary>
    public static string TopUpMilestonesConfiguration_AllowWebsite_Description => GetText(nameof(TopUpMilestonesConfiguration_AllowWebsite_Description));

    /// <summary>Gets the text <c>TopUpMilestonesConfiguration_AllowWebsite_Name</c>.</summary>
    public static string TopUpMilestonesConfiguration_AllowWebsite_Name => GetText(nameof(TopUpMilestonesConfiguration_AllowWebsite_Name));

    /// <summary>Gets the text <c>TopUpMilestonesPlugIn_Description</c>.</summary>
    public static string TopUpMilestonesPlugIn_Description => GetText(nameof(TopUpMilestonesPlugIn_Description));

    /// <summary>Gets the text <c>TopUpMilestonesPlugIn_Name</c>.</summary>
    public static string TopUpMilestonesPlugIn_Name => GetText(nameof(TopUpMilestonesPlugIn_Name));

    /// <summary>Gets the text <c>VaultChatCommandPlugIn_Description</c>.</summary>
    public static string VaultChatCommandPlugIn_Description => GetText(nameof(VaultChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>VaultChatCommandPlugIn_Name</c>.</summary>
    public static string VaultChatCommandPlugIn_Name => GetText(nameof(VaultChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>VipConfiguration_Enabled_Description</c>.</summary>
    public static string VipConfiguration_Enabled_Description => GetText(nameof(VipConfiguration_Enabled_Description));

    /// <summary>Gets the text <c>VipConfiguration_Enabled_Name</c>.</summary>
    public static string VipConfiguration_Enabled_Name => GetText(nameof(VipConfiguration_Enabled_Name));

    /// <summary>Gets the text <c>VipPlugIn_Description</c>.</summary>
    public static string VipPlugIn_Description => GetText(nameof(VipPlugIn_Description));

    /// <summary>Gets the text <c>VipPlugIn_Name</c>.</summary>
    public static string VipPlugIn_Name => GetText(nameof(VipPlugIn_Name));

    /// <summary>Gets the text <c>WorldChatChatCommandPlugIn_Description</c>.</summary>
    public static string WorldChatChatCommandPlugIn_Description => GetText(nameof(WorldChatChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>WorldChatChatCommandPlugIn_Name</c>.</summary>
    public static string WorldChatChatCommandPlugIn_Name => GetText(nameof(WorldChatChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>XMasChatCommandPlugIn_Description</c>.</summary>
    public static string XMasChatCommandPlugIn_Description => GetText(nameof(XMasChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>XMasChatCommandPlugIn_Name</c>.</summary>
    public static string XMasChatCommandPlugIn_Name => GetText(nameof(XMasChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>LockChatCommandPlugIn_Description</c>.</summary>
    public static string LockChatCommandPlugIn_Description => GetText(nameof(LockChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>LockChatCommandPlugIn_Name</c>.</summary>
    public static string LockChatCommandPlugIn_Name => GetText(nameof(LockChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>LockItemChatCommandPlugIn_Description</c>.</summary>
    public static string LockItemChatCommandPlugIn_Description => GetText(nameof(LockItemChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>LockItemChatCommandPlugIn_Name</c>.</summary>
    public static string LockItemChatCommandPlugIn_Name => GetText(nameof(LockItemChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>ItemExpiryPeriodicTaskPlugIn_Description</c>.</summary>
    public static string ItemExpiryPeriodicTaskPlugIn_Description => GetText(nameof(ItemExpiryPeriodicTaskPlugIn_Description));

    /// <summary>Gets the text <c>ItemExpiryPeriodicTaskPlugIn_Name</c>.</summary>
    public static string ItemExpiryPeriodicTaskPlugIn_Name => GetText(nameof(ItemExpiryPeriodicTaskPlugIn_Name));

    /// <summary>Gets the text <c>UnlockChatCommandPlugIn_Description</c>.</summary>
    public static string UnlockChatCommandPlugIn_Description => GetText(nameof(UnlockChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>UnlockChatCommandPlugIn_Name</c>.</summary>
    public static string UnlockChatCommandPlugIn_Name => GetText(nameof(UnlockChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>JewelOfElevationConsumeHandlerPlugIn_Description</c>.</summary>
    public static string JewelOfElevationConsumeHandlerPlugIn_Description => GetText(nameof(JewelOfElevationConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>JewelOfElevationConsumeHandlerPlugIn_Name</c>.</summary>
    public static string JewelOfElevationConsumeHandlerPlugIn_Name => GetText(nameof(JewelOfElevationConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>JewelOfExtensionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string JewelOfExtensionConsumeHandlerPlugIn_Description => GetText(nameof(JewelOfExtensionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>JewelOfExtensionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string JewelOfExtensionConsumeHandlerPlugIn_Name => GetText(nameof(JewelOfExtensionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>KalimaTicketConsumeHandlerPlugIn_Description</c>.</summary>
    public static string KalimaTicketConsumeHandlerPlugIn_Description => GetText(nameof(KalimaTicketConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>KalimaTicketConsumeHandlerPlugIn_Name</c>.</summary>
    public static string KalimaTicketConsumeHandlerPlugIn_Name => GetText(nameof(KalimaTicketConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetAgilityFruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string ResetAgilityFruitConsumeHandlerPlugIn_Description => GetText(nameof(ResetAgilityFruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetAgilityFruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string ResetAgilityFruitConsumeHandlerPlugIn_Name => GetText(nameof(ResetAgilityFruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetCommandFruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string ResetCommandFruitConsumeHandlerPlugIn_Description => GetText(nameof(ResetCommandFruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetCommandFruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string ResetCommandFruitConsumeHandlerPlugIn_Name => GetText(nameof(ResetCommandFruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetEnergyFruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string ResetEnergyFruitConsumeHandlerPlugIn_Description => GetText(nameof(ResetEnergyFruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetEnergyFruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string ResetEnergyFruitConsumeHandlerPlugIn_Name => GetText(nameof(ResetEnergyFruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetStrengthFruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string ResetStrengthFruitConsumeHandlerPlugIn_Description => GetText(nameof(ResetStrengthFruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetStrengthFruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string ResetStrengthFruitConsumeHandlerPlugIn_Name => GetText(nameof(ResetStrengthFruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>ResetVitalityFruitConsumeHandlerPlugIn_Description</c>.</summary>
    public static string ResetVitalityFruitConsumeHandlerPlugIn_Description => GetText(nameof(ResetVitalityFruitConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>ResetVitalityFruitConsumeHandlerPlugIn_Name</c>.</summary>
    public static string ResetVitalityFruitConsumeHandlerPlugIn_Name => GetText(nameof(ResetVitalityFruitConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SantaInvitationConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SantaInvitationConsumeHandlerPlugIn_Description => GetText(nameof(SantaInvitationConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SantaInvitationConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SantaInvitationConsumeHandlerPlugIn_Name => GetText(nameof(SantaInvitationConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>SiegePotionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string SiegePotionConsumeHandlerPlugIn_Description => GetText(nameof(SiegePotionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>SiegePotionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string SiegePotionConsumeHandlerPlugIn_Name => GetText(nameof(SiegePotionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TalismanOfMobilityConsumeHandlerPlugIn_Description</c>.</summary>
    public static string TalismanOfMobilityConsumeHandlerPlugIn_Description => GetText(nameof(TalismanOfMobilityConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TalismanOfMobilityConsumeHandlerPlugIn_Name</c>.</summary>
    public static string TalismanOfMobilityConsumeHandlerPlugIn_Name => GetText(nameof(TalismanOfMobilityConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>TalismanOfResurrectionConsumeHandlerPlugIn_Description</c>.</summary>
    public static string TalismanOfResurrectionConsumeHandlerPlugIn_Description => GetText(nameof(TalismanOfResurrectionConsumeHandlerPlugIn_Description));

    /// <summary>Gets the text <c>TalismanOfResurrectionConsumeHandlerPlugIn_Name</c>.</summary>
    public static string TalismanOfResurrectionConsumeHandlerPlugIn_Name => GetText(nameof(TalismanOfResurrectionConsumeHandlerPlugIn_Name));

    /// <summary>Gets the text <c>UnlockItemChatCommandPlugIn_Description</c>.</summary>
    public static string UnlockItemChatCommandPlugIn_Description => GetText(nameof(UnlockItemChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>UnlockItemChatCommandPlugIn_Name</c>.</summary>
    public static string UnlockItemChatCommandPlugIn_Name => GetText(nameof(UnlockItemChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>WerewolfQuarrelNpcPlugIn_Description</c>.</summary>
    public static string WerewolfQuarrelNpcPlugIn_Description => GetText(nameof(WerewolfQuarrelNpcPlugIn_Description));

    /// <summary>Gets the text <c>EngagementPlugIn_Description</c>.</summary>
    public static string EngagementPlugIn_Description => GetText(nameof(EngagementPlugIn_Description));

    /// <summary>Gets the text <c>EngagementPlugIn_Name</c>.</summary>
    public static string EngagementPlugIn_Name => GetText(nameof(EngagementPlugIn_Name));

    /// <summary>Gets the text <c>ExtraEventPrizesPlugIn_Description</c>.</summary>
    public static string ExtraEventPrizesPlugIn_Description => GetText(nameof(ExtraEventPrizesPlugIn_Description));

    /// <summary>Gets the text <c>ExtraEventPrizesPlugIn_Name</c>.</summary>
    public static string ExtraEventPrizesPlugIn_Name => GetText(nameof(ExtraEventPrizesPlugIn_Name));

    /// <summary>Gets the text <c>HolidayGiftsPlugIn_Description</c>.</summary>
    public static string HolidayGiftsPlugIn_Description => GetText(nameof(HolidayGiftsPlugIn_Description));

    /// <summary>Gets the text <c>HolidayGiftsPlugIn_Name</c>.</summary>
    public static string HolidayGiftsPlugIn_Name => GetText(nameof(HolidayGiftsPlugIn_Name));

    /// <summary>Gets the text <c>SeasonNineEventsPlugIn_Description</c>.</summary>
    public static string SeasonNineEventsPlugIn_Description => GetText(nameof(SeasonNineEventsPlugIn_Description));

    /// <summary>Gets the text <c>SeasonNineEventsPlugIn_Name</c>.</summary>
    public static string SeasonNineEventsPlugIn_Name => GetText(nameof(SeasonNineEventsPlugIn_Name));

    /// <summary>Gets the text <c>AuctionChatCommandPlugIn_Description</c>.</summary>
    public static string AuctionChatCommandPlugIn_Description => GetText(nameof(AuctionChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>AuctionChatCommandPlugIn_Name</c>.</summary>
    public static string AuctionChatCommandPlugIn_Name => GetText(nameof(AuctionChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>EscrowChatCommandPlugIn_Description</c>.</summary>
    public static string EscrowChatCommandPlugIn_Description => GetText(nameof(EscrowChatCommandPlugIn_Description));

    /// <summary>Gets the text <c>EscrowChatCommandPlugIn_Name</c>.</summary>
    public static string EscrowChatCommandPlugIn_Name => GetText(nameof(EscrowChatCommandPlugIn_Name));

    /// <summary>Gets the text <c>WerewolfQuarrelNpcPlugIn_Name</c>.</summary>
    public static string WerewolfQuarrelNpcPlugIn_Name => GetText(nameof(WerewolfQuarrelNpcPlugIn_Name));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}
