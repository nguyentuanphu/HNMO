// <copyright file="AutoPlayFeatureModes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Vip;

/// <summary>The 27 host-configurable per-feature access mode settings for Auto-Play (MU Helper).</summary>
public sealed class AutoPlayFeatureModes
{
    private const int MinimumBlobLength = 69;

    /// <summary>Gets or sets the mode for hunting range selection (1).</summary>
    public AutoPlayFeatureMode HuntingRange { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for basic attack skill selection (2).</summary>
    public AutoPlayFeatureMode BasicSkill { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for activation skill 1 (3).</summary>
    public AutoPlayFeatureMode ActivationSkill1 { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for activation skill 1 delay/timer/conditions (4).</summary>
    public AutoPlayFeatureMode ActivationSkill1Delay { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for activation skill 2 (5).</summary>
    public AutoPlayFeatureMode ActivationSkill2 { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for activation skill 2 delay/timer/conditions (6).</summary>
    public AutoPlayFeatureMode ActivationSkill2Delay { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for combo attacks (7).</summary>
    public AutoPlayFeatureMode UseCombo { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for self-buff skills and buff-on-duration (8).</summary>
    public AutoPlayFeatureMode BuffSkills { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for periodic buff cast interval (9).</summary>
    public AutoPlayFeatureMode BuffCastInterval { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for casting duration buffs on party members (10).</summary>
    public AutoPlayFeatureMode BuffDurationForParty { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for automatic health potion drinking (11).</summary>
    public AutoPlayFeatureMode UseHealPotion { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for automatic self-healing skills (12).</summary>
    public AutoPlayFeatureMode AutoHeal { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for Drain Life recovery (13).</summary>
    public AutoPlayFeatureMode UseDrainLife { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for long-range counter-attack (14).</summary>
    public AutoPlayFeatureMode LongRangeCounterAttack { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for returning to the starting position after chasing (15).</summary>
    public AutoPlayFeatureMode ReturnToOriginalPosition { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for party support (16).</summary>
    public AutoPlayFeatureMode SupportParty { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for automatic party healing (17).</summary>
    public AutoPlayFeatureMode AutoHealParty { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for Dark Raven control (18).</summary>
    public AutoPlayFeatureMode UseDarkRaven { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for item pickup range selection (19).</summary>
    public AutoPlayFeatureMode ObtainRange { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up all nearby items (20).</summary>
    public AutoPlayFeatureMode PickAllItems { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for selective item pickup (21).</summary>
    public AutoPlayFeatureMode PickSelectItems { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up jewels (22).</summary>
    public AutoPlayFeatureMode PickJewel { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up Zen (23).</summary>
    public AutoPlayFeatureMode PickZen { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up ancient set items (24).</summary>
    public AutoPlayFeatureMode PickAncient { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up excellent items (25).</summary>
    public AutoPlayFeatureMode PickExcellent { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for picking up extra named items (26).</summary>
    public AutoPlayFeatureMode PickExtraItems { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets the mode for automatic item repair (27).</summary>
    public AutoPlayFeatureMode RepairItem { get; set; } = AutoPlayFeatureMode.Free;

    /// <summary>Gets or sets unknown or future JSON fields preserved across round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Returns whether a feature with <paramref name="mode"/> is accessible to a player with <paramref name="vipTier"/>.</summary>
    /// <param name="mode">The configured feature access mode.</param>
    /// <param name="vipTier">The player's active VIP tier (<c>0</c> = non-VIP).</param>
    /// <param name="higherVipMinTier">Minimum tier required for <see cref="AutoPlayFeatureMode.HigherVip"/>.</param>
    /// <returns><c>true</c> if allowed; otherwise, <c>false</c>.</returns>
    public static bool IsAllowed(AutoPlayFeatureMode mode, int vipTier, int higherVipMinTier = 2)
        => mode switch
        {
            AutoPlayFeatureMode.Free => true,
            AutoPlayFeatureMode.Vip => vipTier >= 1,
            AutoPlayFeatureMode.HigherVip => vipTier >= Math.Max(2, higherVipMinTier),
            AutoPlayFeatureMode.Disabled => false,
            _ => false,
        };

    /// <summary>Resolves the effective VIP tier for <paramref name="player"/> (<c>0</c> = non-VIP).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The active VIP tier level ID, or <c>1</c> if <see cref="Stats.IsVip"/> is positive, or <c>0</c>.</returns>
    public static int GetVipTier(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var vipPlugIn = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<VipPlugIn>();
        if (vipPlugIn?.Configuration is { Enabled: true } && player.Account is { LoginName.Length: > 0 } account)
        {
            if (vipPlugIn.GetActiveLevel(account.LoginName, player.GameContext.Clock.UtcNow) is { LevelId: > 0 } activeLevel)
            {
                return activeLevel.LevelId;
            }
        }

        return (player.Attributes?[Stats.IsVip] ?? 0) > 0 ? 1 : 0;
    }

    /// <summary>Returns all 27 feature mode entries keyed by canonical camelCase name.</summary>
    /// <returns>A dictionary containing all 27 feature modes.</returns>
    public IReadOnlyDictionary<string, AutoPlayFeatureMode> ToDictionary() => new Dictionary<string, AutoPlayFeatureMode>(StringComparer.Ordinal)
    {
        ["huntingRange"] = this.HuntingRange,
        ["basicSkill"] = this.BasicSkill,
        ["activationSkill1"] = this.ActivationSkill1,
        ["activationSkill1Delay"] = this.ActivationSkill1Delay,
        ["activationSkill2"] = this.ActivationSkill2,
        ["activationSkill2Delay"] = this.ActivationSkill2Delay,
        ["useCombo"] = this.UseCombo,
        ["buffSkills"] = this.BuffSkills,
        ["buffCastInterval"] = this.BuffCastInterval,
        ["buffDurationForParty"] = this.BuffDurationForParty,
        ["useHealPotion"] = this.UseHealPotion,
        ["autoHeal"] = this.AutoHeal,
        ["useDrainLife"] = this.UseDrainLife,
        ["longRangeCounterAttack"] = this.LongRangeCounterAttack,
        ["returnToOriginalPosition"] = this.ReturnToOriginalPosition,
        ["supportParty"] = this.SupportParty,
        ["autoHealParty"] = this.AutoHealParty,
        ["useDarkRaven"] = this.UseDarkRaven,
        ["obtainRange"] = this.ObtainRange,
        ["pickAllItems"] = this.PickAllItems,
        ["pickSelectItems"] = this.PickSelectItems,
        ["pickJewel"] = this.PickJewel,
        ["pickZen"] = this.PickZen,
        ["pickAncient"] = this.PickAncient,
        ["pickExcellent"] = this.PickExcellent,
        ["pickExtraItems"] = this.PickExtraItems,
        ["repairItem"] = this.RepairItem,
    };

    /// <summary>Returns effective boolean access flags for all 27 features for the specified VIP tier.</summary>
    /// <param name="vipTier">The player's active VIP tier.</param>
    /// <param name="higherVipMinTier">Minimum tier required for <see cref="AutoPlayFeatureMode.HigherVip"/>.</param>
    /// <returns>A dictionary mapping each canonical feature name to whether it is allowed.</returns>
    public IReadOnlyDictionary<string, bool> GetEffectiveAccess(int vipTier, int higherVipMinTier = 2)
        => this.ToDictionary().ToDictionary(kv => kv.Key, kv => IsAllowed(kv.Value, vipTier, higherVipMinTier), StringComparer.Ordinal);

    /// <summary>Clears any bits, words, or nibbles inside a serialized MU Helper configuration blob that the player is not permitted to use.</summary>
    /// <param name="blob">The raw serialized configuration bytes.</param>
    /// <param name="vipTier">The player's active VIP tier (<c>0</c> = non-VIP).</param>
    /// <param name="higherVipMinTier">Minimum tier required for <see cref="AutoPlayFeatureMode.HigherVip"/>.</param>
    /// <param name="strippedFeatures">Names of features that were enabled in <paramref name="blob"/> and cleared.</param>
    /// <returns>A sanitized copy of <paramref name="blob"/> (or the original copy when shorter than the minimum layout).</returns>
    public byte[] SanitizeConfigurationBlob(byte[] blob, int vipTier, int higherVipMinTier, out IReadOnlyList<string> strippedFeatures)
    {
        ArgumentNullException.ThrowIfNull(blob);
        var copy = (byte[])blob.Clone();
        var stripped = new List<string>();
        strippedFeatures = stripped;
        if (copy.Length < MinimumBlobLength)
        {
            return copy;
        }

        var span = copy.AsSpan();

        if (!IsAllowed(this.HuntingRange, vipTier, higherVipMinTier) && (span[2] & 0x0F) != 0)
        {
            span[2] &= 0xF0;
            stripped.Add("huntingRange");
        }

        if (!IsAllowed(this.ObtainRange, vipTier, higherVipMinTier) && (span[2] & 0xF0) != 0)
        {
            span[2] &= 0x0F;
            stripped.Add("obtainRange");
        }

        ClearWordIfDisallowed(span, 5, this.BasicSkill, "basicSkill");
        ClearWordIfDisallowed(span, 7, this.ActivationSkill1, "activationSkill1");
        if (!IsAllowed(this.ActivationSkill1Delay, vipTier, higherVipMinTier))
        {
            var touched = BinaryPrimitives.ReadUInt16LittleEndian(span[9..]) != 0 || (span[26] & 0b1111_1000) != 0;
            if (touched)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span[9..], 0);
                span[26] &= 0b0000_0111;
                stripped.Add("activationSkill1Delay");
            }
        }

        ClearWordIfDisallowed(span, 11, this.ActivationSkill2, "activationSkill2");
        if (!IsAllowed(this.ActivationSkill2Delay, vipTier, higherVipMinTier))
        {
            var touched = BinaryPrimitives.ReadUInt16LittleEndian(span[13..]) != 0 || (span[27] & 0b0001_1111) != 0;
            if (touched)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span[13..], 0);
                span[27] &= 0b1110_0000;
                stripped.Add("activationSkill2Delay");
            }
        }

        ClearBitIfDisallowed(span, 25, 5, this.UseCombo, "useCombo");
        if (!IsAllowed(this.BuffSkills, vipTier, higherVipMinTier))
        {
            var touched = BinaryPrimitives.ReadUInt16LittleEndian(span[17..]) != 0
                || BinaryPrimitives.ReadUInt16LittleEndian(span[19..]) != 0
                || BinaryPrimitives.ReadUInt16LittleEndian(span[21..]) != 0
                || (span[26] & (1 << 2)) != 0;
            if (touched)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(span[17..], 0);
                BinaryPrimitives.WriteUInt16LittleEndian(span[19..], 0);
                BinaryPrimitives.WriteUInt16LittleEndian(span[21..], 0);
                span[26] &= unchecked((byte)~(1 << 2));
                stripped.Add("buffSkills");
            }
        }

        ClearWordIfDisallowed(span, 15, this.BuffCastInterval, "buffCastInterval");
        ClearBitIfDisallowed(span, 26, 0, this.BuffDurationForParty, "buffDurationForParty");
        ClearBitIfDisallowed(span, 25, 0, this.UseHealPotion, "useHealPotion");
        ClearBitIfDisallowed(span, 25, 1, this.AutoHeal, "autoHeal");
        ClearBitIfDisallowed(span, 25, 2, this.UseDrainLife, "useDrainLife");
        ClearBitIfDisallowed(span, 25, 3, this.LongRangeCounterAttack, "longRangeCounterAttack");

        if (!IsAllowed(this.ReturnToOriginalPosition, vipTier, higherVipMinTier))
        {
            var touched = (span[25] & (1 << 4)) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(span[3..]) != 0;
            if (touched)
            {
                span[25] &= unchecked((byte)~(1 << 4));
                BinaryPrimitives.WriteUInt16LittleEndian(span[3..], 0);
                stripped.Add("returnToOriginalPosition");
            }
        }

        ClearBitIfDisallowed(span, 25, 6, this.SupportParty, "supportParty");
        ClearBitIfDisallowed(span, 25, 7, this.AutoHealParty, "autoHealParty");

        if (!IsAllowed(this.UseDarkRaven, vipTier, higherVipMinTier))
        {
            var touched = (span[26] & (1 << 1)) != 0 || span[28] != 0;
            if (touched)
            {
                span[26] &= unchecked((byte)~(1 << 1));
                span[28] = 0;
                stripped.Add("useDarkRaven");
            }
        }

        ClearBitIfDisallowed(span, 27, 6, this.PickAllItems, "pickAllItems");
        ClearBitIfDisallowed(span, 27, 7, this.PickSelectItems, "pickSelectItems");
        ClearBitIfDisallowed(span, 1, 3, this.PickJewel, "pickJewel");
        ClearBitIfDisallowed(span, 1, 6, this.PickZen, "pickZen");
        ClearBitIfDisallowed(span, 1, 4, this.PickAncient, "pickAncient");
        ClearBitIfDisallowed(span, 1, 5, this.PickExcellent, "pickExcellent");
        ClearBitIfDisallowed(span, 1, 7, this.PickExtraItems, "pickExtraItems");
        ClearBitIfDisallowed(span, 27, 5, this.RepairItem, "repairItem");

        return copy;

        void ClearBitIfDisallowed(Span<byte> target, int offset, int bit, AutoPlayFeatureMode mode, string key)
        {
            if (IsAllowed(mode, vipTier, higherVipMinTier))
            {
                return;
            }

            var mask = (byte)(1 << bit);
            if ((target[offset] & mask) != 0)
            {
                target[offset] &= unchecked((byte)~mask);
                stripped.Add(key);
            }
        }

        void ClearWordIfDisallowed(Span<byte> target, int offset, AutoPlayFeatureMode mode, string key)
        {
            if (IsAllowed(mode, vipTier, higherVipMinTier))
            {
                return;
            }

            if (BinaryPrimitives.ReadUInt16LittleEndian(target[offset..]) != 0)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(target[offset..], 0);
                stripped.Add(key);
            }
        }
    }
}
