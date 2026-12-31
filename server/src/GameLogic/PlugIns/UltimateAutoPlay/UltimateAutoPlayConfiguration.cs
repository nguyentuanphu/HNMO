// <copyright file="UltimateAutoPlayConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UltimateAutoPlay;

/// <summary>
/// Access level for an Ultimate Autoplay feature in the Admin Panel.
/// </summary>
public enum UltimateFeatureMode
{
    /// <summary>Feature is switched off for all players.</summary>
    Off = 0,

    /// <summary>Feature is available to all players (standard functions, free and VIP).</summary>
    Free = 1,

    /// <summary>Feature requires standard VIP (<c>Stats.IsVip</c> &gt;= 1, Bronze+).</summary>
    VipOnly = 2,

    /// <summary>Feature requires Higher VIP (<c>Stats.IsVip</c> &gt;= 2, Silver / Gold).</summary>
    HigherVip = 3,
}

/// <summary>
/// Admin-configurable switches and Free vs VIP vs Higher VIP gating for HNMO Ultimate Autoplay.
/// </summary>
public class UltimateAutoPlayConfiguration
{
    /// <summary>Gets or sets a value indicating whether Ultimate Autoplay is enabled server-wide.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets access for 3D ground sparkle trail and hunting-range ring.</summary>
    public UltimateFeatureMode SparkleGuide { get; set; } = UltimateFeatureMode.Free;

    /// <summary>Gets or sets access for Extras town automation (bag full / out of potions / sell junk / trip to town).</summary>
    public UltimateFeatureMode ExtrasTown { get; set; } = UltimateFeatureMode.VipOnly;

    /// <summary>Gets or sets access for auto-drinking Mana/SD potions and town Mana restock.</summary>
    public UltimateFeatureMode ManaSdPotions { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for automatic Jewel Bank deposit when bag is full.</summary>
    public UltimateFeatureMode JewelDeposit { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for target priority (Aggro/Lowest HP) and rare-drop priority.</summary>
    public UltimateFeatureMode TargetPriority { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for multi-spot patrol when a spawn is empty.</summary>
    public UltimateFeatureMode Patrol { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for emergency low-HP retreat and auto-return after death.</summary>
    public UltimateFeatureMode Survival { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for World Boss &amp; Quest focus and boss spawn alerts.</summary>
    public UltimateFeatureMode BossFocus { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets access for 1-click Ultimate presets.</summary>
    public UltimateFeatureMode PresetsAndStats { get; set; } = UltimateFeatureMode.HigherVip;

    /// <summary>Gets or sets who gets the Auto-Stop Timer (stop after N minutes).</summary>
    public UltimateFeatureMode StopTimer { get; set; } = UltimateFeatureMode.Free;

    /// <summary>Gets or sets who gets Death and Bag-Full Alerts.</summary>
    public UltimateFeatureMode Alerts { get; set; } = UltimateFeatureMode.Free;

    /// <summary>Gets or sets who gets the Floating Ultimate HUD Bar.</summary>
    public UltimateFeatureMode HudBar { get; set; } = UltimateFeatureMode.Free;

    /// <summary>Gets or sets who gets the Auto-Pick Best Skills button.</summary>
    public UltimateFeatureMode AutoPickSkills { get; set; } = UltimateFeatureMode.Free;

    /// <summary>Gets or sets access for automatic stat point allocation (default OFF).</summary>
    public UltimateFeatureMode AutoStat { get; set; } = UltimateFeatureMode.Off;

    /// <summary>Gets or sets access for automatic level-bracket map progression (default OFF).</summary>
    [System.ComponentModel.Browsable(false)]
    public UltimateFeatureMode AutoMapProgression { get; set; } = UltimateFeatureMode.Off;

    /// <summary>Gets or sets access for automatic Blood Castle / Devil Square / Chaos Castle entry (default OFF).</summary>
    [System.ComponentModel.Browsable(false)]
    public UltimateFeatureMode AutoJoinEvents { get; set; } = UltimateFeatureMode.Off;

    /// <summary>Gets or sets access for Anti-PK retreat when attacked by another player (default OFF).</summary>
    public UltimateFeatureMode AntiPkRetreat { get; set; } = UltimateFeatureMode.Off;

    /// <summary>Gets or sets access for offline AFK summary tracking (default OFF).</summary>
    [System.ComponentModel.Browsable(false)]
    public UltimateFeatureMode OfflineSummary { get; set; } = UltimateFeatureMode.Off;

    /// <summary>Gets or sets default Ultimate preset (<c>custom</c>, <c>balanced</c>, <c>afkFarm</c>, <c>bossHunt</c>) for new characters.</summary>
    public string DefaultPreset { get; set; } = "custom";

    /// <summary>Gets or sets default Return When Bag Full toggle for new characters.</summary>
    public bool DefaultReturnWhenBagFull { get; set; }

    /// <summary>Gets or sets default Return When Out of Potions toggle for new characters.</summary>
    public bool DefaultReturnWhenOutOfPotions { get; set; }

    /// <summary>Gets or sets default HP potions to buy (0-255) for new characters.</summary>
    public int DefaultPotionsToBuy { get; set; }

    /// <summary>Gets or sets default Sell Junk in town toggle for new characters.</summary>
    public bool DefaultSellJunk { get; set; }

    /// <summary>Gets or sets default Auto-Stop minutes (0-1440, 0 = never) for new characters.</summary>
    public int DefaultStopAfterMinutes { get; set; }

    /// <summary>Gets or sets default Alert On Death toggle for new characters.</summary>
    public bool DefaultAlertOnDeath { get; set; }

    /// <summary>Gets or sets default Alert On Bag Full toggle for new characters.</summary>
    public bool DefaultAlertOnBagFull { get; set; }

    /// <summary>Gets or sets default Auto-drink Mana Potion toggle for new characters.</summary>
    public bool DefaultUseManaPotion { get; set; }

    /// <summary>Gets or sets default Mana threshold % (0-99) for new characters.</summary>
    public int DefaultManaThreshold { get; set; }

    /// <summary>Gets or sets default Mana potions to buy (0-255) for new characters.</summary>
    public int DefaultManaPotionsToBuy { get; set; }

    /// <summary>Gets or sets default Auto-drink SD Potion toggle for new characters.</summary>
    public bool DefaultUseSdPotion { get; set; }

    /// <summary>Gets or sets default SD threshold % (0-99) for new characters.</summary>
    public int DefaultSdThreshold { get; set; }

    /// <summary>Gets or sets default Auto-deposit Jewels toggle for new characters.</summary>
    public bool DefaultAutoDepositJewels { get; set; }

    /// <summary>Gets or sets default Target Priority (<c>nearest</c>, <c>aggroFirst</c>, <c>lowestHp</c>) for new characters.</summary>
    public string DefaultTargetPriority { get; set; } = "nearest";

    /// <summary>Gets or sets default Prioritize Rare Drops toggle for new characters.</summary>
    public bool DefaultPrioritizeRareDrops { get; set; }

    /// <summary>Gets or sets default Multi-Spot Patrol toggle for new characters.</summary>
    public bool DefaultPatrolEnabled { get; set; }

    /// <summary>Gets or sets default Patrol Idle Seconds (0-120) for new characters.</summary>
    public int DefaultPatrolIdleSeconds { get; set; }

    /// <summary>Gets or sets default Emergency Retreat HP % (0-90) for new characters.</summary>
    public int DefaultRetreatHpPercent { get; set; }

    /// <summary>Gets or sets default Auto-Return After Death toggle for new characters.</summary>
    public bool DefaultAutoReturnAfterDeath { get; set; }

    /// <summary>Gets or sets default Show Floating Ultimate HUD Bar toggle for new characters.</summary>
    public bool DefaultShowUltimateHud { get; set; }

    /// <summary>Gets or sets default 3D Sparkle Trail &amp; Ring toggle for new characters.</summary>
    public bool DefaultSparkleGuide { get; set; }

    /// <summary>Gets or sets default World Boss Sparkle Guide toggle for new characters.</summary>
    public bool DefaultBossFocus { get; set; }
}
