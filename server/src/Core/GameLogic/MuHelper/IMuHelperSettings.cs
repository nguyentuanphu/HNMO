// <copyright file="IMuHelperSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>How the helper plays for a character.</summary>
public interface IMuHelperSettings
{
    /// <summary>Gets the skill with which it attacks; 0 for none.</summary>
    int BasicSkillId { get; }

    /// <summary>Gets the second skill; 0 for none.</summary>
    int ActivationSkill1Id { get; }

    /// <summary>Gets the third skill; 0 for none.</summary>
    int ActivationSkill2Id { get; }

    /// <summary>Gets the seconds between two uses of the second skill.</summary>
    int DelayMinSkill1 { get; }

    /// <summary>Gets the seconds between two uses of the third skill.</summary>
    int DelayMinSkill2 { get; }

    /// <summary>Gets a value indicating whether the second skill is used after its time.</summary>
    bool Skill1UseTimer { get; }

    /// <summary>Gets a value indicating whether the second skill is used if enough monsters are there.</summary>
    bool Skill1UseCondition { get; }

    /// <summary>Gets a value indicating whether only monsters which attack count for the second skill, not all near ones.</summary>
    bool Skill1ConditionAttacking { get; }

    /// <summary>Gets how many monsters the second skill needs, less two.</summary>
    int Skill1SubCondition { get; }

    /// <summary>Gets a value indicating whether the third skill is used after its time.</summary>
    bool Skill2UseTimer { get; }

    /// <summary>Gets a value indicating whether the third skill is used if enough monsters are there.</summary>
    bool Skill2UseCondition { get; }

    /// <summary>Gets a value indicating whether only monsters which attack count for the third skill, not all near ones.</summary>
    bool Skill2ConditionAttacking { get; }

    /// <summary>Gets how many monsters the third skill needs, less two.</summary>
    int Skill2SubCondition { get; }

    /// <summary>Gets a value indicating whether the skills are used as a combo.</summary>
    bool UseCombo { get; }

    /// <summary>Gets how many tiles away it hunts.</summary>
    int HuntingRange { get; }

    /// <summary>Gets the seconds after which it goes back.</summary>
    int MaxSecondsAway { get; }

    /// <summary>Gets a value indicating whether it strikes back at monsters which attack from far away.</summary>
    bool LongRangeCounterAttack { get; }

    /// <summary>Gets a value indicating whether it goes back to where it was started.</summary>
    bool ReturnToOriginalPosition { get; }

    /// <summary>Gets the first helping skill; 0 for none.</summary>
    int BuffSkill0Id { get; }

    /// <summary>Gets the second helping skill; 0 for none.</summary>
    int BuffSkill1Id { get; }

    /// <summary>Gets the third helping skill; 0 for none.</summary>
    int BuffSkill2Id { get; }

    /// <summary>Gets a value indicating whether helping skills are used again when they end.</summary>
    bool BuffOnDuration { get; }

    /// <summary>Gets a value indicating whether this holds for the party too.</summary>
    bool BuffDurationForParty { get; }

    /// <summary>Gets the seconds between two uses of helping skills; 0 for never.</summary>
    int BuffCastIntervalSeconds { get; }

    /// <summary>Gets a value indicating whether it heals the player.</summary>
    bool AutoHeal { get; }

    /// <summary>Gets the health in percent below which it heals the player.</summary>
    int HealThresholdPercent { get; }

    /// <summary>Gets a value indicating whether it takes life from monsters.</summary>
    bool UseDrainLife { get; }

    /// <summary>Gets a value indicating whether it drinks potions.</summary>
    bool UseHealPotion { get; }

    /// <summary>Gets the health in percent below which it drinks a potion.</summary>
    int PotionThresholdPercent { get; }

    /// <summary>Gets a value indicating whether it helps the party.</summary>
    bool SupportParty { get; }

    /// <summary>Gets a value indicating whether it heals the party.</summary>
    bool AutoHealParty { get; }

    /// <summary>Gets the health in percent below which it heals a party member.</summary>
    int HealPartyThresholdPercent { get; }

    /// <summary>Gets a value indicating whether it uses the raven.</summary>
    bool UseDarkRaven { get; }

    /// <summary>Gets what the raven does: 0 nothing, 1 attack any monster, 2 attack with its owner.</summary>
    int DarkRavenMode { get; }

    /// <summary>Gets how many tiles away it picks up items.</summary>
    int ObtainRange { get; }

    /// <summary>Gets a value indicating whether it picks up everything.</summary>
    bool PickAllItems { get; }

    /// <summary>Gets a value indicating whether it picks up only what is chosen.</summary>
    bool PickSelectItems { get; }

    /// <summary>Gets a value indicating whether it picks up jewels.</summary>
    bool PickJewel { get; }

    /// <summary>Gets a value indicating whether it picks up money.</summary>
    bool PickZen { get; }

    /// <summary>Gets a value indicating whether it picks up ancient items.</summary>
    bool PickAncient { get; }

    /// <summary>Gets a value indicating whether it picks up excellent items.</summary>
    bool PickExcellent { get; }

    /// <summary>Gets a value indicating whether it picks up items by their name.</summary>
    bool PickExtraItems { get; }

    /// <summary>Gets the names, or parts of them, of these items.</summary>
    IReadOnlyList<string> ExtraItemNames { get; }

    /// <summary>Gets a value indicating whether it repairs items.</summary>
    bool RepairItem { get; }

    /// <summary>Gets a value indicating whether it strikes back at players.</summary>
    bool UseSelfDefense { get; }

    /// <summary>Gets a value indicating whether it accepts the requests of friends for a party.</summary>
    bool AutoAcceptFriend { get; }

    /// <summary>Gets a value indicating whether it accepts the requests of guild members for a party.</summary>
    bool AutoAcceptGuild { get; }

    /// <summary>Gets a value indicating whether it attacks without a skill if it can't use one.</summary>
    bool FallbackBasicAttack { get; }

    /// <summary>Gets a value indicating whether it accepts the requests of anybody for a party.</summary>
    bool AutoAcceptAnyone => false;

    /// <summary>Gets a value indicating whether it chooses the best skill by itself. No client can choose it.</summary>
    bool AutoSelectBestSkill { get; }

    /// <summary>Gets a value indicating whether it chooses the helping skills by itself. No client can choose it.</summary>
    bool AutoSelectBuffs { get; }

    /// <summary>Gets a value indicating whether it drinks potions for mana. No client can choose it.</summary>
    bool UseManaPotion { get; }

    /// <summary>Gets a value indicating whether it leaves out monsters which are too strong. No client can choose it.</summary>
    bool OnlyHuntSafeMonsters { get; }

    /// <summary>Gets a value indicating whether it picks up items which are better than the worn ones. No client can choose it.</summary>
    bool PickUpgradeItems { get; }
}
