// <copyright file="MuHelperBlobCodec.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Text;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;

/// <summary>
/// Builds and server-enforces the 257-byte <c>PRECEIVE_MUHELPER_DATA</c> blob stored in
/// <see cref="DataModel.Entities.Character.MuHelperConfiguration"/>, matching Desktop (<c>MuHelperData.h</c>)
/// and Web (<c>autoPlayConfig.ts</c>).
/// </summary>
public static class MuHelperBlobCodec
{
    /// <summary>Fixed byte length of the <c>MuHelperConfigurationData.HelperData</c> payload.</summary>
    public const int BlobLength = 257;

    /// <summary>Byte offset of the packed range byte (low nibble = hunting range, high nibble = obtain/pickup range).</summary>
    public const int RangeFlagsOffset = 2;

    /// <summary>Default hunting range applied once in 1.1.0 for saved blobs whose hunting range is strictly 0.</summary>
    public const int UpgradedDefaultHuntingRange = 6;

    private const int PickupFlagsOffset = 1;
    private const int DistanceMinOffset = 3;
    private const int BasicSkillOffset = 5;
    private const int ActivationSkill1Offset = 7;
    private const int DelayMinSkill1Offset = 9;
    private const int ActivationSkill2Offset = 11;
    private const int DelayMinSkill2Offset = 13;
    private const int CastingBuffMinOffset = 15;
    private const int BuffSkill0Offset = 17;
    private const int BuffSkill1Offset = 19;
    private const int BuffSkill2Offset = 21;
    private const int HpThresholdFlagsOffset = 23;
    private const int PartyDrainThresholdOffset = 24;
    private const int BehaviorFlagsOffset = 25;
    private const int Skill1FlagsOffset = 26;
    private const int Skill2FlagsOffset = 27;
    private const int PetAttackOffset = 28;
    private const int HelperFlagsOffset = 29;
    private const int ExtraItemsOffset = 65;
    private const int ExtraItemsEndOffset = 245;
    private const int ExtraItemSlotCount = 12;
    private const int ExtraItemSlotLength = 15;

    private const int PickJewelFlag = 1 << 3;
    private const int PickSetItemFlag = 1 << 4;
    private const int PickExcellentFlag = 1 << 5;
    private const int PickZenFlag = 1 << 6;
    private const int PickExtraItemFlag = 1 << 7;

    private const int AutoPotionFlag = 1 << 0;
    private const int AutoHealFlag = 1 << 1;
    private const int DrainLifeFlag = 1 << 2;
    private const int LongRangeCounterAttackFlag = 1 << 3;
    private const int ReturnToOriginalFlag = 1 << 4;
    private const int ComboFlag = 1 << 5;
    private const int PartyFlag = 1 << 6;
    private const int PreferPartyHealFlag = 1 << 7;

    private const int BuffDurationPartyFlag = 1 << 0;
    private const int UseDarkSpiritsFlag = 1 << 1;
    private const int BuffDurationFlag = 1 << 2;
    private const int Skill1Mask = 0xF8; // bits 3..7

    private const int Skill2Mask = 0x1F; // bits 0..4
    private const int RepairItemFlag = 1 << 5;
    private const int PickAllItemsFlag = 1 << 6;
    private const int PickSelectItemsFlag = 1 << 7;

    private const int UseSelfDefenseFlag = 1 << 0;
    private const int AutoAcceptFriendFlag = 1 << 1;
    private const int AutoAcceptGuildFlag = 1 << 2;
    private const int FallbackBasicAttackFlag = 1 << 3;

    /// <summary>Builds the 257-byte new-character default blob from <paramref name="config"/> and clamps against <paramref name="vipLevel"/>.</summary>
    /// <param name="config">The MU Helper host configuration.</param>
    /// <param name="vipLevel">Player's effective VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</param>
    /// <param name="vipFeatureAllowed">Whether Hub <c>payments-vip:vip</c> is allowed.</param>
    /// <returns>The sanitized 257-byte blob.</returns>
    public static byte[] BuildDefaultBlob(MuHelperConfiguration config, int vipLevel = 0, bool vipFeatureAllowed = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        var raw = new byte[BlobLength];

        var huntingRange = Math.Clamp(config.DefaultHuntingRange, 0, 6);
        var obtainRange = Math.Clamp(config.DefaultObtainRange, 0, 8);
        raw[RangeFlagsOffset] = (byte)((huntingRange & 0x0F) | ((obtainRange & 0x0F) << 4));

        WriteWord(raw, DistanceMinOffset, Math.Clamp(config.DefaultMaxSecondsAway, 0, 999));
        WriteWord(raw, DelayMinSkill1Offset, Math.Clamp(config.DefaultSkill1IntervalSeconds, 0, 999));
        WriteWord(raw, DelayMinSkill2Offset, Math.Clamp(config.DefaultSkill2IntervalSeconds, 0, 999));
        WriteWord(raw, CastingBuffMinOffset, Math.Clamp(config.DefaultBuffCastIntervalSeconds, 0, 999));

        var potionTenths = PercentToTenths(config.DefaultPotionThresholdPercent);
        var healTenths = PercentToTenths(config.DefaultHealThresholdPercent);
        raw[HpThresholdFlagsOffset] = (byte)(potionTenths | (healTenths << 4));

        var partyHealTenths = PercentToTenths(config.DefaultHealPartyThresholdPercent);
        raw[PartyDrainThresholdOffset] = (byte)partyHealTenths;

        byte behavior = 0;
        if (config.DefaultUseHealPotion)
        {
            behavior |= AutoPotionFlag;
        }

        if (config.DefaultAutoHeal)
        {
            behavior |= AutoHealFlag;
        }

        if (config.DefaultUseDrainLife)
        {
            behavior |= DrainLifeFlag;
        }

        if (config.DefaultLongRangeCounterAttack)
        {
            behavior |= LongRangeCounterAttackFlag;
        }

        if (config.DefaultReturnToOriginalPosition)
        {
            behavior |= ReturnToOriginalFlag;
        }

        if (config.DefaultUseCombo)
        {
            behavior |= ComboFlag;
        }

        if (config.DefaultSupportParty)
        {
            behavior |= PartyFlag;
        }

        if (config.DefaultAutoHealParty)
        {
            behavior |= PreferPartyHealFlag;
        }

        raw[BehaviorFlagsOffset] = behavior;

        byte skill1Flags = 0;
        if (config.DefaultBuffDurationForParty)
        {
            skill1Flags |= BuffDurationPartyFlag;
        }

        if (config.DefaultUseDarkRaven)
        {
            skill1Flags |= UseDarkSpiritsFlag;
        }

        if (config.DefaultBuffOnDuration)
        {
            skill1Flags |= BuffDurationFlag;
        }

        if (config.DefaultSkill1IntervalSeconds > 0)
        {
            skill1Flags |= 1 << 3; // ON_TIMER
        }

        raw[Skill1FlagsOffset] = skill1Flags;

        byte skill2Flags = 0;
        if (config.DefaultSkill2IntervalSeconds > 0)
        {
            skill2Flags |= 1 << 0; // ON_TIMER
        }

        if (config.DefaultRepairItem)
        {
            skill2Flags |= RepairItemFlag;
        }

        if (config.DefaultPickAllItems)
        {
            skill2Flags |= PickAllItemsFlag;
        }
        else if (config.DefaultPickSelectItems)
        {
            skill2Flags |= PickSelectItemsFlag;
        }

        raw[Skill2FlagsOffset] = skill2Flags;
        raw[PetAttackOffset] = (byte)Math.Clamp(config.DefaultDarkRavenBehavior, 0, 2);

        byte pickupFlags = 0;
        if (config.DefaultPickJewel)
        {
            pickupFlags |= PickJewelFlag;
        }

        if (config.DefaultPickAncient)
        {
            pickupFlags |= PickSetItemFlag;
        }

        if (config.DefaultPickExcellent)
        {
            pickupFlags |= PickExcellentFlag;
        }

        if (config.DefaultPickZen)
        {
            pickupFlags |= PickZenFlag;
        }

        if (config.DefaultPickExtraItems)
        {
            pickupFlags |= PickExtraItemFlag;
        }

        raw[PickupFlagsOffset] = pickupFlags;

        byte helperFlags = 0;
        if (config.DefaultUseSelfDefense)
        {
            helperFlags |= UseSelfDefenseFlag;
        }

        if (config.DefaultAutoAcceptFriend)
        {
            helperFlags |= AutoAcceptFriendFlag;
        }

        if (config.DefaultAutoAcceptGuild)
        {
            helperFlags |= AutoAcceptGuildFlag;
        }

        if (config.DefaultFallbackBasicAttack)
        {
            helperFlags |= FallbackBasicAttackFlag;
        }

        raw[HelperFlagsOffset] = helperFlags;

        var slot = 0;
        foreach (var itemName in config.DefaultExtraItemNames ?? [])
        {
            if (slot >= ExtraItemSlotCount)
            {
                break;
            }

            var trimmed = itemName?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            WriteExtraItemSlot(raw, slot, trimmed);
            slot++;
        }

        return SanitizeBlob(raw, config, vipLevel, vipFeatureAllowed);
    }

    /// <summary>
    /// Upgrades a saved MU Helper blob once for 1.1.0: if the hunting range (low nibble of
    /// <see cref="RangeFlagsOffset"/>) is strictly <c>0</c>, sets it to <see cref="UpgradedDefaultHuntingRange"/> (<c>6</c>).
    /// Leaves <c>1..6</c>, the pickup range (high nibble), and every other byte untouched.
    /// </summary>
    /// <param name="blob">The saved blob to upgrade in place.</param>
    /// <returns><c>true</c> if the byte was changed from <c>0</c> to <c>6</c>; otherwise <c>false</c>.</returns>
    public static bool TryUpgradeHuntingRangeZeroToSix(byte[]? blob)
    {
        if (blob is null || blob.Length < BlobLength)
        {
            return false;
        }

        if ((blob[RangeFlagsOffset] & 0x0F) != 0)
        {
            return false;
        }

        blob[RangeFlagsOffset] = (byte)((blob[RangeFlagsOffset] & 0xF0) | UpgradedDefaultHuntingRange);
        return true;
    }

    /// <summary>
    /// Enforces host function permissions (<paramref name="config"/>) and player VIP tier on a raw 257-byte
    /// <c>PRECEIVE_MUHELPER_DATA</c> payload by stripping any disallowed options before storage or activation.
    /// </summary>
    /// <param name="rawBlob">Incoming raw blob.</param>
    /// <param name="config">The host's MU Helper configuration.</param>
    /// <param name="vipLevel">Player's effective VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</param>
    /// <param name="vipFeatureAllowed">Whether Hub <c>payments-vip:vip</c> is allowed.</param>
    /// <param name="preserveDisallowedHuntingRange">When <c>true</c>, keeps the player's saved hunting range nibble even if currently disallowed (runtime enforcement still clamps it).</param>
    /// <returns>The sanitized 257-byte blob.</returns>
    public static byte[] SanitizeBlob(ReadOnlySpan<byte> rawBlob, MuHelperConfiguration config, int vipLevel, bool vipFeatureAllowed, bool preserveDisallowedHuntingRange = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        var b = new byte[BlobLength];
        rawBlob[..Math.Min(rawBlob.Length, BlobLength)].CopyTo(b);

        bool Allowed(UltimateFeatureMode mode) => MuHelperFeaturePolicy.IsModeAllowed(mode, config.Enabled, vipLevel, vipFeatureAllowed);

        var huntingRange = Allowed(config.HuntingRangeMode) || preserveDisallowedHuntingRange
            ? Math.Clamp(b[RangeFlagsOffset] & 0x0F, 0, 6)
            : 0;
        var obtainRange = Allowed(config.ObtainRangeMode) ? Math.Clamp((b[RangeFlagsOffset] >> 4) & 0x0F, 0, 8) : 0;
        b[RangeFlagsOffset] = (byte)((huntingRange & 0x0F) | ((obtainRange & 0x0F) << 4));

        if (!Allowed(config.ReturnToOriginalPositionMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~ReturnToOriginalFlag);
            WriteWord(b, DistanceMinOffset, 0);
        }
        else
        {
            WriteWord(b, DistanceMinOffset, Math.Clamp(ReadWord(b, DistanceMinOffset), 0, 999));
        }

        if (!Allowed(config.LongRangeCounterAttackMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~LongRangeCounterAttackFlag);
        }

        if (!Allowed(config.BasicSkillMode))
        {
            WriteWord(b, BasicSkillOffset, 0);
        }

        if (!Allowed(config.ActivationSkill1Mode))
        {
            WriteWord(b, ActivationSkill1Offset, 0);
            WriteWord(b, DelayMinSkill1Offset, 0);
            b[Skill1FlagsOffset] = (byte)(b[Skill1FlagsOffset] & ~Skill1Mask);
        }
        else
        {
            WriteWord(b, DelayMinSkill1Offset, Math.Clamp(ReadWord(b, DelayMinSkill1Offset), 0, 999));
        }

        if (!Allowed(config.ActivationSkill2Mode))
        {
            WriteWord(b, ActivationSkill2Offset, 0);
            WriteWord(b, DelayMinSkill2Offset, 0);
            b[Skill2FlagsOffset] = (byte)(b[Skill2FlagsOffset] & ~Skill2Mask);
        }
        else
        {
            WriteWord(b, DelayMinSkill2Offset, Math.Clamp(ReadWord(b, DelayMinSkill2Offset), 0, 999));
        }

        if (!Allowed(config.ComboMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~ComboFlag);
        }

        // Keep BuffSkill0..2, CastingBuffMin, and BuffDurationFlag in the saved blob even when BuffsMode is
        // currently locked/VIP-only; EffectiveMuHelperSettings gates them at runtime without losing player choices.
        WriteWord(b, CastingBuffMinOffset, Math.Clamp(ReadWord(b, CastingBuffMinOffset), 0, 999));

        if (!Allowed(config.PartySupportMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~PartyFlag);
            b[Skill1FlagsOffset] = (byte)(b[Skill1FlagsOffset] & ~BuffDurationPartyFlag);
        }

        if (!Allowed(config.PartyHealMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~PreferPartyHealFlag);
            b[PartyDrainThresholdOffset] = (byte)(b[PartyDrainThresholdOffset] & 0xF0);
        }

        if (!Allowed(config.AutoHealPotionMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~AutoPotionFlag);
            b[HpThresholdFlagsOffset] = (byte)(b[HpThresholdFlagsOffset] & 0xF0);
        }

        if (!Allowed(config.AutoHealSkillMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~AutoHealFlag);
            if (!Allowed(config.DrainLifeMode))
            {
                b[HpThresholdFlagsOffset] = (byte)(b[HpThresholdFlagsOffset] & 0x0F);
            }
        }

        if (!Allowed(config.DrainLifeMode))
        {
            b[BehaviorFlagsOffset] = (byte)(b[BehaviorFlagsOffset] & ~DrainLifeFlag);
        }

        if (!Allowed(config.DarkRavenMode))
        {
            b[Skill1FlagsOffset] = (byte)(b[Skill1FlagsOffset] & ~UseDarkSpiritsFlag);
            b[PetAttackOffset] = 0;
        }
        else if (b[PetAttackOffset] > 2)
        {
            b[PetAttackOffset] = 0;
        }

        if (!Allowed(config.AutoRepairMode))
        {
            b[Skill2FlagsOffset] = (byte)(b[Skill2FlagsOffset] & ~RepairItemFlag);
        }

        if (!Allowed(config.PickAllItemsMode))
        {
            b[Skill2FlagsOffset] = (byte)(b[Skill2FlagsOffset] & ~PickAllItemsFlag);
        }

        if (!Allowed(config.PickSelectItemsMode))
        {
            b[Skill2FlagsOffset] = (byte)(b[Skill2FlagsOffset] & ~PickSelectItemsFlag);
        }

        if ((b[Skill2FlagsOffset] & PickAllItemsFlag) != 0 && (b[Skill2FlagsOffset] & PickSelectItemsFlag) != 0)
        {
            b[Skill2FlagsOffset] = (byte)(b[Skill2FlagsOffset] & ~PickSelectItemsFlag);
        }

        if (!Allowed(config.PickJewelMode))
        {
            b[PickupFlagsOffset] = (byte)(b[PickupFlagsOffset] & ~PickJewelFlag);
        }

        if (!Allowed(config.PickZenMode))
        {
            b[PickupFlagsOffset] = (byte)(b[PickupFlagsOffset] & ~PickZenFlag);
        }

        if (!Allowed(config.PickAncientMode))
        {
            b[PickupFlagsOffset] = (byte)(b[PickupFlagsOffset] & ~PickSetItemFlag);
        }

        if (!Allowed(config.PickExcellentMode))
        {
            b[PickupFlagsOffset] = (byte)(b[PickupFlagsOffset] & ~PickExcellentFlag);
        }

        if (!Allowed(config.PickExtraItemsMode))
        {
            b[PickupFlagsOffset] = (byte)(b[PickupFlagsOffset] & ~PickExtraItemFlag);
            Array.Clear(b, ExtraItemsOffset, ExtraItemsEndOffset - ExtraItemsOffset);
        }

        if (!Allowed(config.SelfDefenseMode))
        {
            b[HelperFlagsOffset] = (byte)(b[HelperFlagsOffset] & ~UseSelfDefenseFlag);
        }

        if (!Allowed(config.AutoAcceptFriendMode))
        {
            b[HelperFlagsOffset] = (byte)(b[HelperFlagsOffset] & ~AutoAcceptFriendFlag);
        }

        if (!Allowed(config.AutoAcceptGuildMode))
        {
            b[HelperFlagsOffset] = (byte)(b[HelperFlagsOffset] & ~AutoAcceptGuildFlag);
        }

        if (!Allowed(config.FallbackBasicAttackMode))
        {
            b[HelperFlagsOffset] = (byte)(b[HelperFlagsOffset] & ~FallbackBasicAttackFlag);
        }

        return b;
    }

    /// <summary>Reads only the loot portion from a 257-byte <c>PRECEIVE_MUHELPER_DATA</c> blob.</summary>
    public static SavedLootFilterFields ReadLootFields(ReadOnlySpan<byte> rawBlob)
    {
        var b = new byte[BlobLength];
        if (!rawBlob.IsEmpty)
        {
            rawBlob[..Math.Min(rawBlob.Length, BlobLength)].CopyTo(b);
        }

        var obtainRange = Math.Clamp((b[RangeFlagsOffset] >> 4) & 0x0F, 0, 8);
        var pickupFlags = b[PickupFlagsOffset];
        var skill2Flags = b[Skill2FlagsOffset];
        var extraItems = new List<string>(ExtraItemSlotCount);
        for (var i = 0; i < ExtraItemSlotCount; i++)
        {
            var slot = b.AsSpan(ExtraItemsOffset + (i * ExtraItemSlotLength), ExtraItemSlotLength);
            var end = slot.IndexOf((byte)0);
            var slice = end >= 0 ? slot[..end] : slot;
            if (!slice.IsEmpty)
            {
                var text = Encoding.UTF8.GetString(slice).Trim();
                if (text.Length > 0)
                {
                    extraItems.Add(text);
                }
            }
        }

        return new SavedLootFilterFields(
            obtainRange,
            PickAllItems: (skill2Flags & PickAllItemsFlag) != 0,
            PickSelectItems: (skill2Flags & PickSelectItemsFlag) != 0 && (skill2Flags & PickAllItemsFlag) == 0,
            PickJewel: (pickupFlags & PickJewelFlag) != 0,
            PickAncient: (pickupFlags & PickSetItemFlag) != 0,
            PickExcellent: (pickupFlags & PickExcellentFlag) != 0,
            PickZen: (pickupFlags & PickZenFlag) != 0,
            PickExtraItems: (pickupFlags & PickExtraItemFlag) != 0,
            extraItems);
    }

    /// <summary>
    /// Applies ONLY the loot fields of <paramref name="loot"/> onto a copy of <paramref name="rawBlob"/>.
    /// Hunting range, skills, buffs, potions, party, pet, repair, and helper flags remain untouched.
    /// </summary>
    public static byte[] ApplyLootFields(ReadOnlySpan<byte> rawBlob, SavedLootFilterFields loot)
    {
        ArgumentNullException.ThrowIfNull(loot);
        var normalized = loot.Normalize();
        var b = new byte[BlobLength];
        if (!rawBlob.IsEmpty)
        {
            rawBlob[..Math.Min(rawBlob.Length, BlobLength)].CopyTo(b);
        }

        // Only replace upper nibble (obtainRange); preserve lower nibble (huntingRange).
        b[RangeFlagsOffset] = (byte)((b[RangeFlagsOffset] & 0x0F) | ((normalized.ObtainRange & 0x0F) << 4));

        // Only replace pickup bits 3..7.
        byte pickupFlags = 0;
        if (normalized.PickJewel)
        {
            pickupFlags |= PickJewelFlag;
        }

        if (normalized.PickAncient)
        {
            pickupFlags |= PickSetItemFlag;
        }

        if (normalized.PickExcellent)
        {
            pickupFlags |= PickExcellentFlag;
        }

        if (normalized.PickZen)
        {
            pickupFlags |= PickZenFlag;
        }

        if (normalized.PickExtraItems)
        {
            pickupFlags |= PickExtraItemFlag;
        }

        b[PickupFlagsOffset] = (byte)((b[PickupFlagsOffset] & 0x07) | pickupFlags);

        // Only replace PickAllItems (bit 6) and PickSelectItems (bit 7); preserve Skill2 (bits 0..4) and RepairItem (bit 5).
        byte pickModeFlags = 0;
        if (normalized.PickAllItems)
        {
            pickModeFlags |= PickAllItemsFlag;
        }
        else if (normalized.PickSelectItems)
        {
            pickModeFlags |= PickSelectItemsFlag;
        }

        b[Skill2FlagsOffset] = (byte)((b[Skill2FlagsOffset] & 0x3F) | pickModeFlags);

        // Replace extra item slots (12 x 15 bytes).
        Array.Clear(b, ExtraItemsOffset, ExtraItemsEndOffset - ExtraItemsOffset);
        for (var i = 0; i < normalized.ExtraItemNames.Count && i < ExtraItemSlotCount; i++)
        {
            WriteExtraItemSlot(b, i, normalized.ExtraItemNames[i]);
        }

        return b;
    }

    private static int PercentToTenths(int percent) => Math.Clamp(percent, 0, 100) / 10 & 0x0F;

    private static int ReadWord(ReadOnlySpan<byte> blob, int offset) => blob[offset] | (blob[offset + 1] << 8);

    private static void WriteWord(byte[] blob, int offset, int value)
    {
        var clamped = (ushort)Math.Clamp(value, 0, ushort.MaxValue);
        blob[offset] = (byte)(clamped & 0xFF);
        blob[offset + 1] = (byte)(clamped >> 8);
    }

    private static void WriteExtraItemSlot(byte[] blob, int slotIndex, string name)
    {
        var offset = ExtraItemsOffset + (slotIndex * ExtraItemSlotLength);
        var maxBytes = ExtraItemSlotLength - 1;
        var len = 0;
        var runeEnumerator = name.EnumerateRunes();
        Span<byte> utf8 = stackalloc byte[4];
        foreach (var rune in runeEnumerator)
        {
            var written = rune.EncodeToUtf8(utf8);
            if (len + written > maxBytes)
            {
                break;
            }

            utf8[..written].CopyTo(blob.AsSpan(offset + len));
            len += written;
        }
    }
}
