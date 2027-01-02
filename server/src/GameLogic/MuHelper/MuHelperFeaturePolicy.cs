// <copyright file="MuHelperFeaturePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;

/// <summary>
/// Resolves and enforces host-configured MU Helper function permissions (Off / Free / VIP tiers)
/// and new-character defaults on the server and in client policy packets.
/// </summary>
public static class MuHelperFeaturePolicy
{
    /// <summary>Evaluates whether a player with <paramref name="vipLevel"/> can use a feature configured with <paramref name="mode"/>.</summary>
    /// <param name="mode">Configured tier.</param>
    /// <param name="featureEnabled">Whether the parent MU Helper plug-in &amp; config are active.</param>
    /// <param name="vipLevel">Player's effective VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsModeAllowed(UltimateFeatureMode mode, bool featureEnabled, int vipLevel, IHubFeatureGate? featureGate = null)
    {
        var gate = featureGate ?? HubFeatureGate.Default;
        var vipAllowed = gate.IsFeatureAllowed("payments-vip:vip");
        return IsModeAllowed(mode, featureEnabled, vipLevel, vipAllowed);
    }

    /// <summary>Evaluates whether a player with <paramref name="vipLevel"/> can use a feature configured with <paramref name="mode"/>.</summary>
    /// <param name="mode">Configured tier.</param>
    /// <param name="featureEnabled">Whether the parent MU Helper plug-in &amp; config are active.</param>
    /// <param name="vipLevel">Player's effective VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</param>
    /// <param name="vipFeatureAllowed">Whether Hub <c>payments-vip:vip</c> is allowed.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool IsModeAllowed(UltimateFeatureMode mode, bool featureEnabled, int vipLevel, bool vipFeatureAllowed)
    {
        if (!featureEnabled)
        {
            return false;
        }

        var effectiveVip = vipFeatureAllowed ? Math.Max(0, vipLevel) : 0;
        return mode switch
        {
            UltimateFeatureMode.Free => true,
            UltimateFeatureMode.VipOnly => effectiveVip >= 1,
            UltimateFeatureMode.HigherVip => effectiveVip >= 2,
            _ => false,
        };
    }

    /// <summary>Builds the sanitized 257-byte new-character default blob for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <returns>The sanitized 257-byte blob.</returns>
    public static byte[] BuildNewCharacterBlob(Player player, IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var plugIn = player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>();
        var config = plugIn?.Configuration ?? new MuHelperConfiguration { Enabled = plugIn is not null };
        var effectiveConfig = plugIn is null ? new MuHelperConfiguration { Enabled = false } : config;
        var gate = featureGate ?? HubFeatureGate.Default;
        var vipLevel = UltimateAutoPlayPlugIn.GetVipLevel(player);
        var vipAllowed = gate.IsFeatureAllowed("payments-vip:vip");
        return MuHelperBlobCodec.BuildDefaultBlob(effectiveConfig, vipLevel, vipAllowed);
    }

    /// <summary>Sanitizes an incoming 257-byte MU Helper blob against host rules and <paramref name="player"/>'s VIP tier.</summary>
    /// <param name="player">The player saving settings.</param>
    /// <param name="rawBlob">Raw blob sent by client.</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <returns>Sanitized 257-byte blob.</returns>
    public static byte[] SanitizeForPlayer(Player player, ReadOnlySpan<byte> rawBlob, IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var plugIn = player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>();
        if (plugIn is null)
        {
            var copy = new byte[MuHelperBlobCodec.BlobLength];
            rawBlob[..Math.Min(rawBlob.Length, MuHelperBlobCodec.BlobLength)].CopyTo(copy);
            return copy;
        }

        var config = plugIn.Configuration ?? new MuHelperConfiguration();
        var gate = featureGate ?? HubFeatureGate.Default;
        var vipLevel = UltimateAutoPlayPlugIn.GetVipLevel(player);
        var vipAllowed = gate.IsFeatureAllowed("payments-vip:vip");
        return MuHelperBlobCodec.SanitizeBlob(rawBlob, config, vipLevel, vipAllowed, preserveDisallowedHuntingRange: true);
    }

    /// <summary>Wraps <paramref name="raw"/> with live host/VIP enforcement for human players (bots pass through unchanged).</summary>
    /// <param name="raw">Deserialized MU Helper settings.</param>
    /// <param name="player">The player.</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <returns>Effective settings, or <c>null</c> when <paramref name="raw"/> is <c>null</c>.</returns>
    public static IMuHelperSettings? WrapForPlayer(IMuHelperSettings? raw, Player player, IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (raw is null || player.Account?.IsBot == true)
        {
            return raw;
        }

        if (raw is EffectiveMuHelperSettings existing && ReferenceEquals(existing.Player, player) && featureGate is null)
        {
            return existing;
        }

        return new EffectiveMuHelperSettings(raw, player, featureGate);
    }

    /// <summary>Builds the JSON-serializable classic MU Helper policy payload for client packets (<c>F5 59</c>).</summary>
    /// <param name="config">MU Helper configuration.</param>
    /// <param name="plugInActive">Whether <see cref="MuHelperFeaturePlugIn"/> is active.</param>
    /// <param name="vipLevel">Player's effective VIP level.</param>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <returns>Policy object for serialization.</returns>
    public static object BuildClientPolicyPayload(MuHelperConfiguration config, bool plugInActive, int vipLevel, IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        var gate = featureGate ?? HubFeatureGate.Default;
        var vipAllowed = gate.IsFeatureAllowed("payments-vip:vip");
        var effectiveVip = vipAllowed ? Math.Max(0, vipLevel) : 0;
        var enabled = plugInActive && config.Enabled;

        object Feature(UltimateFeatureMode mode)
        {
            var requiredVipLevel = mode switch
            {
                UltimateFeatureMode.VipOnly => 1,
                UltimateFeatureMode.HigherVip => 2,
                _ => 0,
            };
            var allowed = IsModeAllowed(mode, enabled, effectiveVip, vipAllowed);
            return new
            {
                mode = (int)mode,
                allowed,
                vipRequired = enabled && requiredVipLevel > 0 && effectiveVip < requiredVipLevel,
                requiredVipLevel,
            };
        }

        return new
        {
            v = 1,
            enabled,
            vipLevel = effectiveVip,
            features = new Dictionary<string, object>(27)
            {
                ["huntingRange"] = Feature(config.HuntingRangeMode),
                ["longRangeCounterAttack"] = Feature(config.LongRangeCounterAttackMode),
                ["returnToOriginalPosition"] = Feature(config.ReturnToOriginalPositionMode),
                ["fallbackBasicAttack"] = Feature(config.FallbackBasicAttackMode),
                ["selfDefense"] = Feature(config.SelfDefenseMode),
                ["basicSkill"] = Feature(config.BasicSkillMode),
                ["activationSkill1"] = Feature(config.ActivationSkill1Mode),
                ["activationSkill2"] = Feature(config.ActivationSkill2Mode),
                ["combo"] = Feature(config.ComboMode),
                ["buffs"] = Feature(config.BuffsMode),
                ["partySupport"] = Feature(config.PartySupportMode),
                ["partyHeal"] = Feature(config.PartyHealMode),
                ["autoHealPotion"] = Feature(config.AutoHealPotionMode),
                ["autoHealSkill"] = Feature(config.AutoHealSkillMode),
                ["drainLife"] = Feature(config.DrainLifeMode),
                ["darkRaven"] = Feature(config.DarkRavenMode),
                ["autoRepair"] = Feature(config.AutoRepairMode),
                ["obtainRange"] = Feature(config.ObtainRangeMode),
                ["pickAllItems"] = Feature(config.PickAllItemsMode),
                ["pickSelectItems"] = Feature(config.PickSelectItemsMode),
                ["pickJewel"] = Feature(config.PickJewelMode),
                ["pickZen"] = Feature(config.PickZenMode),
                ["pickAncient"] = Feature(config.PickAncientMode),
                ["pickExcellent"] = Feature(config.PickExcellentMode),
                ["pickExtraItems"] = Feature(config.PickExtraItemsMode),
                ["autoAcceptFriend"] = Feature(config.AutoAcceptFriendMode),
                ["autoAcceptGuild"] = Feature(config.AutoAcceptGuildMode),
            },
            defaults = new
            {
                huntingRange = Math.Clamp(config.DefaultHuntingRange, 0, 6),
                longRangeCounterAttack = config.DefaultLongRangeCounterAttack,
                returnToOriginalPosition = config.DefaultReturnToOriginalPosition,
                maxSecondsAway = Math.Clamp(config.DefaultMaxSecondsAway, 0, 999),
                skill1IntervalSeconds = Math.Clamp(config.DefaultSkill1IntervalSeconds, 0, 999),
                skill2IntervalSeconds = Math.Clamp(config.DefaultSkill2IntervalSeconds, 0, 999),
                useCombo = config.DefaultUseCombo,
                fallbackBasicAttack = config.DefaultFallbackBasicAttack,
                useSelfDefense = config.DefaultUseSelfDefense,
                buffOnDuration = config.DefaultBuffOnDuration,
                buffDurationForParty = config.DefaultBuffDurationForParty,
                buffCastIntervalSeconds = Math.Clamp(config.DefaultBuffCastIntervalSeconds, 0, 999),
                supportParty = config.DefaultSupportParty,
                autoHealParty = config.DefaultAutoHealParty,
                healPartyThresholdPercent = Math.Clamp(config.DefaultHealPartyThresholdPercent, 0, 100),
                useHealPotion = config.DefaultUseHealPotion,
                potionThresholdPercent = Math.Clamp(config.DefaultPotionThresholdPercent, 0, 100),
                autoHeal = config.DefaultAutoHeal,
                healThresholdPercent = Math.Clamp(config.DefaultHealThresholdPercent, 0, 100),
                useDrainLife = config.DefaultUseDrainLife,
                useDarkRaven = config.DefaultUseDarkRaven,
                darkRavenMode = Math.Clamp(config.DefaultDarkRavenBehavior, 0, 2),
                repairItem = config.DefaultRepairItem,
                obtainRange = Math.Clamp(config.DefaultObtainRange, 0, 8),
                pickAllItems = config.DefaultPickAllItems,
                pickSelectItems = !config.DefaultPickAllItems && config.DefaultPickSelectItems,
                pickJewel = config.DefaultPickJewel,
                pickZen = config.DefaultPickZen,
                pickAncient = config.DefaultPickAncient,
                pickExcellent = config.DefaultPickExcellent,
                pickExtraItems = config.DefaultPickExtraItems,
                extraItemNames = config.DefaultExtraItemNames ?? [],
                autoAcceptFriend = config.DefaultAutoAcceptFriend,
                autoAcceptGuild = config.DefaultAutoAcceptGuild,
            },
        };
    }

    private sealed class EffectiveMuHelperSettings : IMuHelperSettings
    {
        private readonly IMuHelperSettings _raw;
        private readonly IHubFeatureGate? _featureGate;

        public EffectiveMuHelperSettings(IMuHelperSettings raw, Player player, IHubFeatureGate? featureGate)
        {
            this._raw = raw;
            this.Player = player;
            this._featureGate = featureGate;
        }

        public Player Player { get; }

        public int BasicSkillId => this.IsAllowed(c => c.BasicSkillMode) ? this._raw.BasicSkillId : 0;

        public int ActivationSkill1Id => this.IsAllowed(c => c.ActivationSkill1Mode) ? this._raw.ActivationSkill1Id : 0;

        public int ActivationSkill2Id => this.IsAllowed(c => c.ActivationSkill2Mode) ? this._raw.ActivationSkill2Id : 0;

        public int DelayMinSkill1 => this.IsAllowed(c => c.ActivationSkill1Mode) ? this._raw.DelayMinSkill1 : 0;

        public int DelayMinSkill2 => this.IsAllowed(c => c.ActivationSkill2Mode) ? this._raw.DelayMinSkill2 : 0;

        public bool Skill1UseTimer => this.IsAllowed(c => c.ActivationSkill1Mode) && this._raw.Skill1UseTimer;

        public bool Skill1UseCondition => this.IsAllowed(c => c.ActivationSkill1Mode) && this._raw.Skill1UseCondition;

        public bool Skill1ConditionAttacking => this.IsAllowed(c => c.ActivationSkill1Mode) && this._raw.Skill1ConditionAttacking;

        public int Skill1SubCondition => this.IsAllowed(c => c.ActivationSkill1Mode) ? this._raw.Skill1SubCondition : 0;

        public bool Skill2UseTimer => this.IsAllowed(c => c.ActivationSkill2Mode) && this._raw.Skill2UseTimer;

        public bool Skill2UseCondition => this.IsAllowed(c => c.ActivationSkill2Mode) && this._raw.Skill2UseCondition;

        public bool Skill2ConditionAttacking => this.IsAllowed(c => c.ActivationSkill2Mode) && this._raw.Skill2ConditionAttacking;

        public int Skill2SubCondition => this.IsAllowed(c => c.ActivationSkill2Mode) ? this._raw.Skill2SubCondition : 0;

        public bool UseCombo => this.IsAllowed(c => c.ComboMode) && this._raw.UseCombo;

        public int HuntingRange => this.IsAllowed(c => c.HuntingRangeMode) ? this._raw.HuntingRange : 0;

        public int MaxSecondsAway => this.IsAllowed(c => c.ReturnToOriginalPositionMode) ? this._raw.MaxSecondsAway : 0;

        public bool LongRangeCounterAttack => this.IsAllowed(c => c.LongRangeCounterAttackMode) && this._raw.LongRangeCounterAttack;

        public bool ReturnToOriginalPosition => this.IsAllowed(c => c.ReturnToOriginalPositionMode) && this._raw.ReturnToOriginalPosition;

        public int BuffSkill0Id => this.IsAllowed(c => c.BuffsMode) ? this._raw.BuffSkill0Id : 0;

        public int BuffSkill1Id => this.IsAllowed(c => c.BuffsMode) ? this._raw.BuffSkill1Id : 0;

        public int BuffSkill2Id => this.IsAllowed(c => c.BuffsMode) ? this._raw.BuffSkill2Id : 0;

        public bool BuffOnDuration => this.IsAllowed(c => c.BuffsMode) && this._raw.BuffOnDuration;

        public bool BuffDurationForParty => this.IsAllowed(c => c.PartySupportMode) && this._raw.BuffDurationForParty;

        public int BuffCastIntervalSeconds => this.IsAllowed(c => c.BuffsMode) ? this._raw.BuffCastIntervalSeconds : 0;

        public bool AutoHeal => this.IsAllowed(c => c.AutoHealSkillMode) && this._raw.AutoHeal;

        public int HealThresholdPercent => this.IsAllowed(c => c.AutoHealSkillMode) || this.IsAllowed(c => c.DrainLifeMode) ? this._raw.HealThresholdPercent : 0;

        public bool UseDrainLife => this.IsAllowed(c => c.DrainLifeMode) && this._raw.UseDrainLife;

        public bool UseHealPotion => this.IsAllowed(c => c.AutoHealPotionMode) && this._raw.UseHealPotion;

        public int PotionThresholdPercent => this.IsAllowed(c => c.AutoHealPotionMode) ? this._raw.PotionThresholdPercent : 0;

        public bool SupportParty => this.IsAllowed(c => c.PartySupportMode) && this._raw.SupportParty;

        public bool AutoHealParty => this.IsAllowed(c => c.PartyHealMode) && this._raw.AutoHealParty;

        public int HealPartyThresholdPercent => this.IsAllowed(c => c.PartyHealMode) ? this._raw.HealPartyThresholdPercent : 0;

        public bool UseDarkRaven => this.IsAllowed(c => c.DarkRavenMode) && this._raw.UseDarkRaven;

        public int DarkRavenMode => this.IsAllowed(c => c.DarkRavenMode) ? this._raw.DarkRavenMode : 0;

        public int ObtainRange => this.IsAllowed(c => c.ObtainRangeMode) ? this._raw.ObtainRange : 0;

        public bool PickAllItems => this.IsAllowed(c => c.PickAllItemsMode) && this._raw.PickAllItems;

        public bool PickSelectItems => this.IsAllowed(c => c.PickSelectItemsMode) && this._raw.PickSelectItems;

        public bool PickJewel => this.IsAllowed(c => c.PickJewelMode) && this._raw.PickJewel;

        public bool PickZen => this.IsAllowed(c => c.PickZenMode) && this._raw.PickZen;

        public bool PickAncient => this.IsAllowed(c => c.PickAncientMode) && this._raw.PickAncient;

        public bool PickExcellent => this.IsAllowed(c => c.PickExcellentMode) && this._raw.PickExcellent;

        public bool PickExtraItems => this.IsAllowed(c => c.PickExtraItemsMode) && this._raw.PickExtraItems;

        public IReadOnlyList<string> ExtraItemNames => this.IsAllowed(c => c.PickExtraItemsMode) ? this._raw.ExtraItemNames : [];

        public bool RepairItem => this.IsAllowed(c => c.AutoRepairMode) && this._raw.RepairItem;

        public bool UseSelfDefense => this.IsAllowed(c => c.SelfDefenseMode) && this._raw.UseSelfDefense;

        public bool AutoAcceptFriend => this.IsAllowed(c => c.AutoAcceptFriendMode) && this._raw.AutoAcceptFriend;

        public bool AutoAcceptGuild => this.IsAllowed(c => c.AutoAcceptGuildMode) && this._raw.AutoAcceptGuild;

        public bool AutoAcceptAnyone => this._raw.AutoAcceptAnyone;

        public bool FallbackBasicAttack => this.IsAllowed(c => c.FallbackBasicAttackMode) && this._raw.FallbackBasicAttack;

        public bool AutoSelectBestSkill => this._raw.AutoSelectBestSkill;

        public bool AutoSelectBuffs => this._raw.AutoSelectBuffs;

        public bool UseManaPotion => this._raw.UseManaPotion;

        public bool OnlyHuntSafeMonsters => this._raw.OnlyHuntSafeMonsters;

        public bool PickUpgradeItems => this._raw.PickUpgradeItems;

        private bool IsAllowed(Func<MuHelperConfiguration, UltimateFeatureMode> selector)
        {
            var plugIn = this.Player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>();
            if (plugIn is null)
            {
                // When MuHelperFeaturePlugIn is absent (e.g. isolated unit test contexts), allow the caller's test settings.
                return true;
            }

            var config = plugIn.Configuration ?? new MuHelperConfiguration();
            var vipLevel = UltimateAutoPlayPlugIn.GetVipLevel(this.Player);
            return IsModeAllowed(selector(config), config.Enabled, vipLevel, this._featureGate);
        }
    }
}
