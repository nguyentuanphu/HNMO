// <copyright file="BotMuHelperSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.MuHelper;

/// <summary>How every bot plays, whatever is stored for its character.</summary>
public sealed class BotMuHelperSettings : IMuHelperSettings
{
    /// <summary>Gets the only instance.</summary>
    public static BotMuHelperSettings Instance { get; } = new();

    /// <inheritdoc />
    public int BasicSkillId => 0;

    /// <inheritdoc />
    public int ActivationSkill1Id => 0;

    /// <inheritdoc />
    public int ActivationSkill2Id => 0;

    /// <inheritdoc />
    public int DelayMinSkill1 => 0;

    /// <inheritdoc />
    public int DelayMinSkill2 => 0;

    /// <inheritdoc />
    public bool Skill1UseTimer => false;

    /// <inheritdoc />
    public bool Skill1UseCondition => false;

    /// <inheritdoc />
    public bool Skill1ConditionAttacking => false;

    /// <inheritdoc />
    public int Skill1SubCondition => 0;

    /// <inheritdoc />
    public bool Skill2UseTimer => false;

    /// <inheritdoc />
    public bool Skill2UseCondition => false;

    /// <inheritdoc />
    public bool Skill2ConditionAttacking => false;

    /// <inheritdoc />
    public int Skill2SubCondition => 0;

    /// <inheritdoc />
    public bool UseCombo => false;

    /// <inheritdoc />
    public int HuntingRange => 8;

    /// <inheritdoc />
    public int MaxSecondsAway => 30;

    /// <inheritdoc />
    public bool LongRangeCounterAttack => false;

    /// <inheritdoc />
    public bool ReturnToOriginalPosition => false;

    /// <inheritdoc />
    public int BuffSkill0Id => 0;

    /// <inheritdoc />
    public int BuffSkill1Id => 0;

    /// <inheritdoc />
    public int BuffSkill2Id => 0;

    /// <inheritdoc />
    public bool BuffOnDuration => false;

    /// <inheritdoc />
    public bool BuffDurationForParty => false;

    /// <inheritdoc />
    public int BuffCastIntervalSeconds => 0;

    /// <inheritdoc />
    public bool AutoHeal => true;

    /// <inheritdoc />
    public int HealThresholdPercent => 60;

    /// <inheritdoc />
    public bool UseDrainLife => false;

    /// <inheritdoc />
    public bool UseHealPotion => true;

    /// <inheritdoc />
    public int PotionThresholdPercent => 60;

    /// <inheritdoc />
    public bool SupportParty => true;

    /// <inheritdoc />
    public bool AutoHealParty => true;

    /// <inheritdoc />
    public int HealPartyThresholdPercent => 60;

    /// <inheritdoc />
    public bool UseDarkRaven => false;

    /// <inheritdoc />
    public int DarkRavenMode => 0;

    /// <inheritdoc />
    public int ObtainRange => 6;

    /// <inheritdoc />
    public bool PickAllItems => false;

    /// <inheritdoc />
    public bool PickSelectItems => true;

    /// <inheritdoc />
    public bool PickJewel => true;

    /// <inheritdoc />
    public bool PickZen => true;

    /// <inheritdoc />
    public bool PickAncient => true;

    /// <inheritdoc />
    public bool PickExcellent => true;

    /// <inheritdoc />
    public bool PickExtraItems => false;

    /// <inheritdoc />
    public IReadOnlyList<string> ExtraItemNames => [];

    /// <inheritdoc />
    /// <remarks>Bots go to a merchant.</remarks>
    public bool RepairItem => false;

    /// <inheritdoc />
    public bool UseSelfDefense => true;

    /// <inheritdoc />
    public bool AutoAcceptFriend => false;

    /// <inheritdoc />
    public bool AutoAcceptGuild => false;

    /// <inheritdoc />
    public bool FallbackBasicAttack => true;

    /// <inheritdoc />
    public bool AutoAcceptAnyone => true;

    /// <inheritdoc />
    public bool AutoSelectBestSkill => true;

    /// <inheritdoc />
    public bool AutoSelectBuffs => true;

    /// <inheritdoc />
    public bool UseManaPotion => true;

    /// <inheritdoc />
    public bool OnlyHuntSafeMonsters => true;

    /// <inheritdoc />
    public bool PickUpgradeItems => true;
}
