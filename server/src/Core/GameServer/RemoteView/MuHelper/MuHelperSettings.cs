// <copyright file="MuHelperSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using HNMO.GameLogic.MuHelper;

/// <summary>The settings which a client has made for its helper.</summary>
public sealed class MuHelperSettings : IMuHelperSettings
{
    /// <inheritdoc />
    public int BasicSkillId { get; init; }

    /// <inheritdoc />
    public int ActivationSkill1Id { get; init; }

    /// <inheritdoc />
    public int ActivationSkill2Id { get; init; }

    /// <inheritdoc />
    public int DelayMinSkill1 { get; init; }

    /// <inheritdoc />
    public int DelayMinSkill2 { get; init; }

    /// <inheritdoc />
    public bool Skill1UseTimer { get; init; }

    /// <inheritdoc />
    public bool Skill1UseCondition { get; init; }

    /// <inheritdoc />
    public bool Skill1ConditionAttacking { get; init; }

    /// <inheritdoc />
    public int Skill1SubCondition { get; init; }

    /// <inheritdoc />
    public bool Skill2UseTimer { get; init; }

    /// <inheritdoc />
    public bool Skill2UseCondition { get; init; }

    /// <inheritdoc />
    public bool Skill2ConditionAttacking { get; init; }

    /// <inheritdoc />
    public int Skill2SubCondition { get; init; }

    /// <inheritdoc />
    public bool UseCombo { get; init; }

    /// <inheritdoc />
    public int HuntingRange { get; init; }

    /// <inheritdoc />
    public int MaxSecondsAway { get; init; }

    /// <inheritdoc />
    public bool LongRangeCounterAttack { get; init; }

    /// <inheritdoc />
    public bool ReturnToOriginalPosition { get; init; }

    /// <inheritdoc />
    public int BuffSkill0Id { get; init; }

    /// <inheritdoc />
    public int BuffSkill1Id { get; init; }

    /// <inheritdoc />
    public int BuffSkill2Id { get; init; }

    /// <inheritdoc />
    public bool BuffOnDuration { get; init; }

    /// <inheritdoc />
    public bool BuffDurationForParty { get; init; }

    /// <inheritdoc />
    public int BuffCastIntervalSeconds { get; init; }

    /// <inheritdoc />
    public bool AutoHeal { get; init; }

    /// <inheritdoc />
    public int HealThresholdPercent { get; init; }

    /// <inheritdoc />
    public bool UseDrainLife { get; init; }

    /// <inheritdoc />
    public bool UseHealPotion { get; init; }

    /// <inheritdoc />
    public int PotionThresholdPercent { get; init; }

    /// <inheritdoc />
    public bool SupportParty { get; init; }

    /// <inheritdoc />
    public bool AutoHealParty { get; init; }

    /// <inheritdoc />
    public int HealPartyThresholdPercent { get; init; }

    /// <inheritdoc />
    public bool UseDarkRaven { get; init; }

    /// <inheritdoc />
    public int DarkRavenMode { get; init; }

    /// <inheritdoc />
    public int ObtainRange { get; init; }

    /// <inheritdoc />
    public bool PickAllItems { get; init; }

    /// <inheritdoc />
    public bool PickSelectItems { get; init; }

    /// <inheritdoc />
    public bool PickJewel { get; init; }

    /// <inheritdoc />
    public bool PickZen { get; init; }

    /// <inheritdoc />
    public bool PickAncient { get; init; }

    /// <inheritdoc />
    public bool PickExcellent { get; init; }

    /// <inheritdoc />
    public bool PickExtraItems { get; init; }

    /// <inheritdoc />
    public IReadOnlyList<string> ExtraItemNames { get; init; } = [];

    /// <inheritdoc />
    public bool RepairItem { get; init; }

    /// <inheritdoc />
    public bool UseSelfDefense { get; init; }

    /// <inheritdoc />
    public bool AutoAcceptFriend { get; init; }

    /// <inheritdoc />
    public bool AutoAcceptGuild { get; init; }

    /// <inheritdoc />
    public bool FallbackBasicAttack { get; init; }

    /// <inheritdoc />
    public bool AutoSelectBestSkill => false;

    /// <inheritdoc />
    public bool AutoSelectBuffs => false;

    /// <inheritdoc />
    public bool UseManaPotion => false;

    /// <inheritdoc />
    public bool OnlyHuntSafeMonsters => false;

    /// <inheritdoc />
    public bool PickUpgradeItems => false;
}
