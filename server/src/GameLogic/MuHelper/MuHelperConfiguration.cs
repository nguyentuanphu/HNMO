// <copyright file="MuHelperConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>
/// Configuration for the <see cref="MuHelper"/>.
/// </summary>
public class MuHelperConfiguration
{
    /// <summary>
    /// Gets or sets the cost of the helper per stage. This value is applied per
    /// <see cref="PayInterval"/>, and multiplied with the total character level.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_CostPerStage_Name), Description = nameof(PlugInResources.MuHelperConfiguration_CostPerStage_Description))]
    public IList<int> CostPerStage { get; set; } = new List<int>
    {
        20, 50, 80, 100, 120,
    };

    /// <summary>
    /// Gets or sets the pay interval.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PayInterval_Name))]
    public TimeSpan PayInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets the stage interval.
    /// After each interval, the stage gets increased to the next level with
    /// usually increasing costs.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_StageInterval_Name), Description = nameof(PlugInResources.MuHelperConfiguration_StageInterval_Description))]
    public TimeSpan StageInterval { get; set; } = TimeSpan.FromMinutes(200);

    /// <summary>
    /// Gets or sets a value indicating whether MU Helper may be started by players.
    /// Enabled by default in every season. Classic servers set up before 1.1.0 keep their stored choice (off by default then).
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_Enabled_Name), Description = nameof(PlugInResources.MuHelperConfiguration_Enabled_Description))]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the minimum character level (80 like the Season 6/9 server suites).
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_MinLevel_Name))]
    public int MinLevel { get; set; } = 80;

    /// <summary>
    /// Gets or sets the minimum character level of VIP accounts (HNMO: from level 1).
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_VipMinLevel_Name))]
    public int VipMinLevel { get; set; } = 1;

    /// <summary>
    /// Gets the minimum character level for an account with or without VIP.
    /// </summary>
    /// <param name="isVip">Whether the account is a VIP.</param>
    /// <returns>The minimum level.</returns>
    public int GetMinimumLevel(bool isVip) => isVip ? Math.Min(this.VipMinLevel, this.MinLevel) : this.MinLevel;

    /// <summary>
    /// Gets or sets the maximum character level.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_MaxLevel_Name))]
    public int MaxLevel { get; set; } = 400;

    /// <summary>Gets or sets who may use Hunting Range settings.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_HuntingRangeMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode HuntingRangeMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Long-Distance Counterattack.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_LongRangeCounterAttackMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode LongRangeCounterAttackMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Return to Original Spot.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ReturnToOriginalPositionMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode ReturnToOriginalPositionMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Basic Attack Fallback.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_FallbackBasicAttackMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode FallbackBasicAttackMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use PVP Counterattack (Self-Defense).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_SelfDefenseMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode SelfDefenseMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may assign Basic Attack Skill.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_BasicSkillMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode BasicSkillMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Activation Skill 1 (and delay/condition).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ActivationSkill1Mode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode ActivationSkill1Mode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Activation Skill 2 (and delay/condition).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ActivationSkill2Mode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode ActivationSkill2Mode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Combo Skill.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ComboMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode ComboMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Buff slots, Buff Duration, and Buff Cast Interval.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_BuffsMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode BuffsMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Party Support &amp; Buff All Party Members.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PartySupportMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PartySupportMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Preference of Party Heal.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PartyHealMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PartyHealMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Auto Heal Potion.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AutoHealPotionMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode AutoHealPotionMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Auto Heal Skill.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AutoHealSkillMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode AutoHealSkillMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Drain Life Skill.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DrainLifeMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode DrainLifeMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Dark Spirit / Dark Raven helper control.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DarkRavenMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode DarkRavenMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Auto Repair Item.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AutoRepairMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode AutoRepairMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Pickup Obtaining Range.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ObtainRangeMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode ObtainRangeMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Pick All Nearby Items.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickAllItemsMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickAllItemsMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Pick Selected Items.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickSelectItemsMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickSelectItemsMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may filter Jewels / Gems.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickJewelMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickJewelMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may filter Zen.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickZenMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickZenMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may filter Ancient / Set items.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickAncientMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickAncientMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may filter Excellent items.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickExcellentMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickExcellentMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may filter Extra items by name.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_PickExtraItemsMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode PickExtraItemsMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Auto Accept Friend party requests.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AutoAcceptFriendMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode AutoAcceptFriendMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets who may use Auto Accept Guild party requests.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AutoAcceptGuildMode_Name))]
    public PlugIns.UltimateAutoPlay.UltimateFeatureMode AutoAcceptGuildMode { get; set; } = PlugIns.UltimateAutoPlay.UltimateFeatureMode.Free;

    /// <summary>Gets or sets default hunting range (0-6) for new characters (agreed default: 6).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultHuntingRange_Name))]
    public int DefaultHuntingRange { get; set; } = 6;

    /// <summary>Gets or sets default Long-Distance Counterattack for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultLongRangeCounterAttack_Name))]
    public bool DefaultLongRangeCounterAttack { get; set; }

    /// <summary>Gets or sets default Return to Original Spot for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultReturnToOriginalPosition_Name))]
    public bool DefaultReturnToOriginalPosition { get; set; }

    /// <summary>Gets or sets default max seconds away (0-999) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultMaxSecondsAway_Name))]
    public int DefaultMaxSecondsAway { get; set; }

    /// <summary>Gets or sets default Activation Skill 1 timer interval in seconds (0-999) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultSkill1IntervalSeconds_Name))]
    public int DefaultSkill1IntervalSeconds { get; set; }

    /// <summary>Gets or sets default Activation Skill 2 timer interval in seconds (0-999) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultSkill2IntervalSeconds_Name))]
    public int DefaultSkill2IntervalSeconds { get; set; }

    /// <summary>Gets or sets default Combo toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultUseCombo_Name))]
    public bool DefaultUseCombo { get; set; }

    /// <summary>Gets or sets default Basic Attack Fallback for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultFallbackBasicAttack_Name))]
    public bool DefaultFallbackBasicAttack { get; set; }

    /// <summary>Gets or sets default PVP Counterattack (Self-Defense) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultUseSelfDefense_Name))]
    public bool DefaultUseSelfDefense { get; set; }

    /// <summary>Gets or sets default Buff Duration toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultBuffOnDuration_Name))]
    public bool DefaultBuffOnDuration { get; set; }

    /// <summary>Gets or sets default Buff All Party Members toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultBuffDurationForParty_Name))]
    public bool DefaultBuffDurationForParty { get; set; }

    /// <summary>Gets or sets default Buff Cast Interval in seconds (0-999) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultBuffCastIntervalSeconds_Name))]
    public int DefaultBuffCastIntervalSeconds { get; set; }

    /// <summary>Gets or sets default Party Support toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultSupportParty_Name))]
    public bool DefaultSupportParty { get; set; }

    /// <summary>Gets or sets default Party Heal toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultAutoHealParty_Name))]
    public bool DefaultAutoHealParty { get; set; }

    /// <summary>Gets or sets default Party Heal HP % (0-100 step 10) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultHealPartyThresholdPercent_Name))]
    public int DefaultHealPartyThresholdPercent { get; set; }

    /// <summary>Gets or sets default Auto Heal Potion toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultUseHealPotion_Name))]
    public bool DefaultUseHealPotion { get; set; }

    /// <summary>Gets or sets default Heal Potion HP % (0-100 step 10) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPotionThresholdPercent_Name))]
    public int DefaultPotionThresholdPercent { get; set; }

    /// <summary>Gets or sets default Auto Heal Skill toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultAutoHeal_Name))]
    public bool DefaultAutoHeal { get; set; }

    /// <summary>Gets or sets default Heal Skill HP % (0-100 step 10) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultHealThresholdPercent_Name))]
    public int DefaultHealThresholdPercent { get; set; }

    /// <summary>Gets or sets default Drain Life toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultUseDrainLife_Name))]
    public bool DefaultUseDrainLife { get; set; }

    /// <summary>Gets or sets default Use Dark Spirits / Dark Raven toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultUseDarkRaven_Name))]
    public bool DefaultUseDarkRaven { get; set; }

    /// <summary>Gets or sets default Dark Raven mode (0=Cease, 1=Auto, 2=Together) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultDarkRavenBehavior_Name))]
    public int DefaultDarkRavenBehavior { get; set; }

    /// <summary>Gets or sets default Auto Repair toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultRepairItem_Name))]
    public bool DefaultRepairItem { get; set; }

    /// <summary>Gets or sets default pickup obtaining range (0-8) for new characters (agreed default: 8).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultObtainRange_Name))]
    public int DefaultObtainRange { get; set; } = 8;

    /// <summary>Gets or sets default Pick All Nearby Items toggle for new characters (agreed default: true).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickAllItems_Name))]
    public bool DefaultPickAllItems { get; set; } = true;

    /// <summary>Gets or sets default Pick Selected Items toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickSelectItems_Name))]
    public bool DefaultPickSelectItems { get; set; }

    /// <summary>Gets or sets default Pick Jewels / Gems toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickJewel_Name))]
    public bool DefaultPickJewel { get; set; }

    /// <summary>Gets or sets default Pick Zen toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickZen_Name))]
    public bool DefaultPickZen { get; set; }

    /// <summary>Gets or sets default Pick Ancient / Set toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickAncient_Name))]
    public bool DefaultPickAncient { get; set; }

    /// <summary>Gets or sets default Pick Excellent toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickExcellent_Name))]
    public bool DefaultPickExcellent { get; set; }

    /// <summary>Gets or sets default Pick Extra Items toggle for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultPickExtraItems_Name))]
    public bool DefaultPickExtraItems { get; set; }

    /// <summary>Gets or sets default extra item name filters (up to 12) for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultExtraItemNames_Name))]
    public List<string> DefaultExtraItemNames { get; set; } = [];

    /// <summary>Gets or sets default Auto Accept Friend party requests for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultAutoAcceptFriend_Name))]
    public bool DefaultAutoAcceptFriend { get; set; }

    /// <summary>Gets or sets default Auto Accept Guild party requests for new characters.</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DefaultAutoAcceptGuild_Name))]
    public bool DefaultAutoAcceptGuild { get; set; }

    /// <summary>Gets or sets extra Zen charged per minute while MU Helper is active (0 = none).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_ZenPerMinute_Name))]
    public int ZenPerMinute { get; set; }

    /// <summary>Gets or sets the daily Auto Play time limit in hours per character (0 = unlimited).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_DailyHoursLimit_Name))]
    public double DailyHoursLimit { get; set; }

    /// <summary>Gets or sets the map numbers where Auto Play may run (empty = all maps allowed).</summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MuHelperConfiguration_AllowedMapNumbers_Name))]
    public List<short> AllowedMapNumbers { get; set; } = [];

    /// <summary>Returns whether Auto Play may run on <paramref name="mapNumber"/>.</summary>
    /// <param name="mapNumber">The map number.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    internal bool IsMapAllowed(short mapNumber) =>
        this.AllowedMapNumbers is not { Count: > 0 } list || list.Contains(mapNumber);
}