// <copyright file="CharacterBinarySettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// Reads and writes <see cref="DataModel.Entities.Character.KeyConfiguration"/> (30-byte client keymap blob).
/// </summary>
public sealed class KeyConfigurationData
{
    /// <summary>Standard length of <c>KeyConfiguration</c> in bytes.</summary>
    public const int BlobLength = 30;

    /// <summary>Gets the 10 skill hotkey slots (0..9); <c>0xFFFF</c> means unassigned.</summary>
    public ushort[] SkillHotkeys { get; } = Enumerable.Repeat((ushort)0xFFFF, 10).ToArray();

    /// <summary>Gets or sets the option flags byte (offset 20).</summary>
    public byte OptionsByte { get; set; }

    /// <summary>Gets or sets the Q potion offset in group 14 (<c>0xFF</c> = unassigned).</summary>
    public byte PotionQ { get; set; } = 0xFF;

    /// <summary>Gets or sets the W potion offset in group 14 (<c>0xFF</c> = unassigned).</summary>
    public byte PotionW { get; set; } = 0xFF;

    /// <summary>Gets or sets the E potion offset in group 14 (<c>0xFF</c> = unassigned).</summary>
    public byte PotionE { get; set; } = 0xFF;

    /// <summary>Gets or sets the chat box setting byte (offset 24).</summary>
    public byte ChatBox { get; set; }

    /// <summary>Gets or sets the R potion offset in group 14 (<c>0xFF</c> = unassigned).</summary>
    public byte PotionR { get; set; } = 0xFF;

    /// <summary>Gets or sets the Q item level (offset 26).</summary>
    public byte LevelQ { get; set; }

    /// <summary>Gets or sets the W item level (offset 27).</summary>
    public byte LevelW { get; set; }

    /// <summary>Gets or sets the E item level (offset 28).</summary>
    public byte LevelE { get; set; }

    /// <summary>Gets or sets the R item level (offset 29).</summary>
    public byte LevelR { get; set; }

    /// <summary>Parses a raw <see cref="DataModel.Entities.Character.KeyConfiguration"/> blob.</summary>
    /// <param name="raw">The raw bytes, or <c>null</c>.</param>
    /// <returns>The parsed data.</returns>
    public static KeyConfigurationData Parse(byte[]? raw)
    {
        var data = new KeyConfigurationData();
        if (raw is null || raw.Length == 0)
        {
            return data;
        }

        for (var i = 0; i < 10 && (i * 2) + 1 < raw.Length; i++)
        {
            data.SkillHotkeys[i] = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(i * 2, 2));
        }

        if (raw.Length > 20)
        {
            data.OptionsByte = raw[20];
        }

        if (raw.Length > 21)
        {
            data.PotionQ = raw[21];
        }

        if (raw.Length > 22)
        {
            data.PotionW = raw[22];
        }

        if (raw.Length > 23)
        {
            data.PotionE = raw[23];
        }

        if (raw.Length > 24)
        {
            data.ChatBox = raw[24];
        }

        if (raw.Length > 25)
        {
            data.PotionR = raw[25];
        }

        if (raw.Length > 26)
        {
            data.LevelQ = raw[26];
        }

        if (raw.Length > 27)
        {
            data.LevelW = raw[27];
        }

        if (raw.Length > 28)
        {
            data.LevelE = raw[28];
        }

        if (raw.Length > 29)
        {
            data.LevelR = raw[29];
        }

        return data;
    }

    /// <summary>Serializes back to a 30-byte array, preserving any extra trailing bytes if present.</summary>
    /// <param name="existing">Optional existing array.</param>
    /// <returns>The serialized byte array.</returns>
    public byte[] ToBytes(byte[]? existing = null)
    {
        var raw = new byte[Math.Max(BlobLength, existing?.Length ?? 0)];
        if (existing is not null)
        {
            Array.Copy(existing, raw, existing.Length);
        }

        for (var i = 0; i < 10; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(i * 2, 2), this.SkillHotkeys[i]);
        }

        raw[20] = this.OptionsByte;
        raw[21] = this.PotionQ;
        raw[22] = this.PotionW;
        raw[23] = this.PotionE;
        raw[24] = this.ChatBox;
        raw[25] = this.PotionR;
        raw[26] = this.LevelQ;
        raw[27] = this.LevelW;
        raw[28] = this.LevelE;
        raw[29] = this.LevelR;
        return raw;
    }
}

/// <summary>
/// Reads and writes <see cref="DataModel.Entities.Character.MuHelperConfiguration"/> (257-byte MU Helper / Auto Play blob).
/// </summary>
public sealed class MuHelperBlobData
{
    /// <summary>Fixed blob length matching <c>MuHelperBlobCodec.BlobLength</c>.</summary>
    public const int BlobLength = 257;

    private const int PickupFlagsOffset = 1;
    private const int RangeFlagsOffset = 2;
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
    private const int ExtraItemSlotCount = 12;
    private const int ExtraItemSlotLength = 15;

    /// <summary>Gets or sets the hunting range (1..8).</summary>
    public byte HuntingRange { get; set; } = 6;

    /// <summary>Gets or sets the item pickup range (1..8).</summary>
    public byte ObtainRange { get; set; } = 6;

    /// <summary>Gets or sets the return-to-origin distance minutes/ticks.</summary>
    public ushort DistanceMin { get; set; }

    /// <summary>Gets or sets the basic attack skill ID.</summary>
    public ushort BasicSkillId { get; set; }

    /// <summary>Gets or sets activation skill 1 ID.</summary>
    public ushort ActivationSkill1Id { get; set; }

    /// <summary>Gets or sets activation skill 1 delay (seconds/ticks).</summary>
    public ushort DelayMinSkill1 { get; set; }

    /// <summary>Gets or sets activation skill 2 ID.</summary>
    public ushort ActivationSkill2Id { get; set; }

    /// <summary>Gets or sets activation skill 2 delay.</summary>
    public ushort DelayMinSkill2 { get; set; }

    /// <summary>Gets or sets buff recast interval.</summary>
    public ushort CastingBuffMin { get; set; }

    /// <summary>Gets or sets buff skill slot 0.</summary>
    public ushort BuffSkill0Id { get; set; }

    /// <summary>Gets or sets buff skill slot 1.</summary>
    public ushort BuffSkill1Id { get; set; }

    /// <summary>Gets or sets buff skill slot 2.</summary>
    public ushort BuffSkill2Id { get; set; }

    /// <summary>Gets or sets the auto-potion HP threshold (0..10, in 10% steps).</summary>
    public byte AutoPotionThreshold { get; set; } = 5;

    /// <summary>Gets or sets the auto-heal HP threshold (0..10, in 10% steps).</summary>
    public byte AutoHealThreshold { get; set; } = 5;

    /// <summary>Gets or sets the drain life HP threshold (0..10, in 10% steps).</summary>
    public byte DrainLifeThreshold { get; set; } = 5;

    /// <summary>Gets or sets the party heal HP threshold (0..10, in 10% steps).</summary>
    public byte PartyHealThreshold { get; set; } = 5;

    /// <summary>Gets or sets a value indicating whether auto-potion is enabled.</summary>
    public bool AutoPotion { get; set; }

    /// <summary>Gets or sets a value indicating whether auto-heal is enabled.</summary>
    public bool AutoHeal { get; set; }

    /// <summary>Gets or sets a value indicating whether drain life is enabled.</summary>
    public bool DrainLife { get; set; }

    /// <summary>Gets or sets a value indicating whether long-range counter-attack is enabled.</summary>
    public bool LongRangeCounterAttack { get; set; }

    /// <summary>Gets or sets a value indicating whether returning to original position is enabled.</summary>
    public bool ReturnToOriginalPosition { get; set; }

    /// <summary>Gets or sets a value indicating whether combo skill rotation is enabled.</summary>
    public bool Combo { get; set; }

    /// <summary>Gets or sets a value indicating whether party mode is enabled.</summary>
    public bool Party { get; set; }

    /// <summary>Gets or sets a value indicating whether party heal is preferred.</summary>
    public bool PreferPartyHeal { get; set; }

    /// <summary>Gets or sets a value indicating whether buff duration is enabled.</summary>
    public bool BuffDuration { get; set; }

    /// <summary>Gets or sets a value indicating whether party buff duration is enabled.</summary>
    public bool BuffDurationParty { get; set; }

    /// <summary>Gets or sets a value indicating whether Dark Spirit attack is enabled.</summary>
    public bool UseDarkSpirits { get; set; }

    /// <summary>Gets or sets the Dark Raven behavior mode (0..2).</summary>
    public byte DarkRavenBehavior { get; set; }

    /// <summary>Gets or sets a value indicating whether auto-repair is enabled.</summary>
    public bool RepairItem { get; set; }

    /// <summary>Gets or sets a value indicating whether all items are picked up.</summary>
    public bool PickAllItems { get; set; }

    /// <summary>Gets or sets a value indicating whether selected items are picked up.</summary>
    public bool PickSelectItems { get; set; }

    /// <summary>Gets or sets a value indicating whether jewels are picked up.</summary>
    public bool PickJewel { get; set; }

    /// <summary>Gets or sets a value indicating whether ancient/set items are picked up.</summary>
    public bool PickAncient { get; set; }

    /// <summary>Gets or sets a value indicating whether excellent items are picked up.</summary>
    public bool PickExcellent { get; set; }

    /// <summary>Gets or sets a value indicating whether Zen is picked up.</summary>
    public bool PickZen { get; set; }

    /// <summary>Gets or sets a value indicating whether extra named items are picked up.</summary>
    public bool PickExtraItems { get; set; }

    /// <summary>Gets or sets a value indicating whether self-defense is enabled.</summary>
    public bool UseSelfDefense { get; set; }

    /// <summary>Gets or sets a value indicating whether friend party invites are auto-accepted.</summary>
    public bool AutoAcceptFriend { get; set; }

    /// <summary>Gets or sets a value indicating whether guild party invites are auto-accepted.</summary>
    public bool AutoAcceptGuild { get; set; }

    /// <summary>Gets or sets a value indicating whether basic attack fallback is enabled.</summary>
    public bool FallbackBasicAttack { get; set; }

    /// <summary>Gets the 12 extra item name filter slots.</summary>
    public string[] ExtraItems { get; } = Enumerable.Repeat(string.Empty, ExtraItemSlotCount).ToArray();

    /// <summary>Parses a 257-byte <see cref="DataModel.Entities.Character.MuHelperConfiguration"/> blob.</summary>
    /// <param name="raw">The raw bytes, or <c>null</c>.</param>
    /// <returns>The parsed data.</returns>
    public static MuHelperBlobData Parse(byte[]? raw)
    {
        var d = new MuHelperBlobData();
        if (raw is null || raw.Length < 30)
        {
            return d;
        }

        var pickup = raw[PickupFlagsOffset];
        d.PickJewel = (pickup & (1 << 3)) != 0;
        d.PickAncient = (pickup & (1 << 4)) != 0;
        d.PickExcellent = (pickup & (1 << 5)) != 0;
        d.PickZen = (pickup & (1 << 6)) != 0;
        d.PickExtraItems = (pickup & (1 << 7)) != 0;

        d.HuntingRange = (byte)(raw[RangeFlagsOffset] & 0x0F);
        d.ObtainRange = (byte)((raw[RangeFlagsOffset] >> 4) & 0x0F);
        d.DistanceMin = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(DistanceMinOffset, 2));
        d.BasicSkillId = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(BasicSkillOffset, 2));
        d.ActivationSkill1Id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(ActivationSkill1Offset, 2));
        d.DelayMinSkill1 = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(DelayMinSkill1Offset, 2));
        d.ActivationSkill2Id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(ActivationSkill2Offset, 2));
        d.DelayMinSkill2 = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(DelayMinSkill2Offset, 2));
        d.CastingBuffMin = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(CastingBuffMinOffset, 2));
        d.BuffSkill0Id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(BuffSkill0Offset, 2));
        d.BuffSkill1Id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(BuffSkill1Offset, 2));
        d.BuffSkill2Id = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(BuffSkill2Offset, 2));

        d.AutoPotionThreshold = (byte)(raw[HpThresholdFlagsOffset] & 0x0F);
        d.AutoHealThreshold = (byte)((raw[HpThresholdFlagsOffset] >> 4) & 0x0F);
        d.PartyHealThreshold = (byte)(raw[PartyDrainThresholdOffset] & 0x0F);
        d.DrainLifeThreshold = (byte)((raw[PartyDrainThresholdOffset] >> 4) & 0x0F);

        var behavior = raw[BehaviorFlagsOffset];
        d.AutoPotion = (behavior & (1 << 0)) != 0;
        d.AutoHeal = (behavior & (1 << 1)) != 0;
        d.DrainLife = (behavior & (1 << 2)) != 0;
        d.LongRangeCounterAttack = (behavior & (1 << 3)) != 0;
        d.ReturnToOriginalPosition = (behavior & (1 << 4)) != 0;
        d.Combo = (behavior & (1 << 5)) != 0;
        d.Party = (behavior & (1 << 6)) != 0;
        d.PreferPartyHeal = (behavior & (1 << 7)) != 0;

        var skill1Flags = raw[Skill1FlagsOffset];
        d.BuffDurationParty = (skill1Flags & (1 << 0)) != 0;
        d.UseDarkSpirits = (skill1Flags & (1 << 1)) != 0;
        d.BuffDuration = (skill1Flags & (1 << 2)) != 0;

        var skill2Flags = raw[Skill2FlagsOffset];
        d.RepairItem = (skill2Flags & (1 << 5)) != 0;
        d.PickAllItems = (skill2Flags & (1 << 6)) != 0;
        d.PickSelectItems = (skill2Flags & (1 << 7)) != 0;

        d.DarkRavenBehavior = raw[PetAttackOffset];

        var helper = raw[HelperFlagsOffset];
        d.UseSelfDefense = (helper & (1 << 0)) != 0;
        d.AutoAcceptFriend = (helper & (1 << 1)) != 0;
        d.AutoAcceptGuild = (helper & (1 << 2)) != 0;
        d.FallbackBasicAttack = (helper & (1 << 3)) != 0;

        for (var i = 0; i < ExtraItemSlotCount; i++)
        {
            var start = ExtraItemsOffset + (i * ExtraItemSlotLength);
            if (start + ExtraItemSlotLength > raw.Length)
            {
                break;
            }

            var slice = raw.AsSpan(start, ExtraItemSlotLength);
            var nul = slice.IndexOf((byte)0);
            if (nul >= 0)
            {
                slice = slice[..nul];
            }

            d.ExtraItems[i] = Encoding.UTF8.GetString(slice).TrimEnd();
        }

        return d;
    }

    /// <summary>Serializes back to a 257-byte array, preserving untouched bytes in <paramref name="existing"/>.</summary>
    /// <param name="existing">Optional existing 257-byte array.</param>
    /// <returns>The serialized 257-byte array.</returns>
    public byte[] ToBytes(byte[]? existing = null)
    {
        var raw = new byte[Math.Max(BlobLength, existing?.Length ?? 0)];
        if (existing is not null)
        {
            Array.Copy(existing, raw, existing.Length);
        }

        byte pickup = 0;
        if (this.PickJewel)
        {
            pickup |= 1 << 3;
        }

        if (this.PickAncient)
        {
            pickup |= 1 << 4;
        }

        if (this.PickExcellent)
        {
            pickup |= 1 << 5;
        }

        if (this.PickZen)
        {
            pickup |= 1 << 6;
        }

        if (this.PickExtraItems)
        {
            pickup |= 1 << 7;
        }

        raw[PickupFlagsOffset] = pickup;
        raw[RangeFlagsOffset] = (byte)((Math.Clamp((int)this.ObtainRange, 0, 15) << 4) | Math.Clamp((int)this.HuntingRange, 0, 15));
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(DistanceMinOffset, 2), this.DistanceMin);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(BasicSkillOffset, 2), this.BasicSkillId);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(ActivationSkill1Offset, 2), this.ActivationSkill1Id);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(DelayMinSkill1Offset, 2), this.DelayMinSkill1);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(ActivationSkill2Offset, 2), this.ActivationSkill2Id);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(DelayMinSkill2Offset, 2), this.DelayMinSkill2);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(CastingBuffMinOffset, 2), this.CastingBuffMin);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(BuffSkill0Offset, 2), this.BuffSkill0Id);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(BuffSkill1Offset, 2), this.BuffSkill1Id);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(BuffSkill2Offset, 2), this.BuffSkill2Id);
        raw[HpThresholdFlagsOffset] = (byte)((Math.Clamp((int)this.AutoHealThreshold, 0, 15) << 4) | Math.Clamp((int)this.AutoPotionThreshold, 0, 15));
        raw[PartyDrainThresholdOffset] = (byte)((Math.Clamp((int)this.DrainLifeThreshold, 0, 15) << 4) | Math.Clamp((int)this.PartyHealThreshold, 0, 15));

        byte behavior = 0;
        if (this.AutoPotion)
        {
            behavior |= 1 << 0;
        }

        if (this.AutoHeal)
        {
            behavior |= 1 << 1;
        }

        if (this.DrainLife)
        {
            behavior |= 1 << 2;
        }

        if (this.LongRangeCounterAttack)
        {
            behavior |= 1 << 3;
        }

        if (this.ReturnToOriginalPosition)
        {
            behavior |= 1 << 4;
        }

        if (this.Combo)
        {
            behavior |= 1 << 5;
        }

        if (this.Party)
        {
            behavior |= 1 << 6;
        }

        if (this.PreferPartyHeal)
        {
            behavior |= 1 << 7;
        }

        raw[BehaviorFlagsOffset] = behavior;

        var skill1Flags = (byte)(raw[Skill1FlagsOffset] & ~0x07);
        if (this.BuffDurationParty)
        {
            skill1Flags |= 1 << 0;
        }

        if (this.UseDarkSpirits)
        {
            skill1Flags |= 1 << 1;
        }

        if (this.BuffDuration)
        {
            skill1Flags |= 1 << 2;
        }

        raw[Skill1FlagsOffset] = skill1Flags;

        var skill2Flags = (byte)(raw[Skill2FlagsOffset] & 0x1F);
        if (this.RepairItem)
        {
            skill2Flags |= 1 << 5;
        }

        if (this.PickAllItems)
        {
            skill2Flags |= 1 << 6;
        }

        if (this.PickSelectItems)
        {
            skill2Flags |= 1 << 7;
        }

        raw[Skill2FlagsOffset] = skill2Flags;
        raw[PetAttackOffset] = (byte)Math.Clamp((int)this.DarkRavenBehavior, 0, 2);

        var helper = (byte)(raw[HelperFlagsOffset] & ~0x0F);
        if (this.UseSelfDefense)
        {
            helper |= 1 << 0;
        }

        if (this.AutoAcceptFriend)
        {
            helper |= 1 << 1;
        }

        if (this.AutoAcceptGuild)
        {
            helper |= 1 << 2;
        }

        if (this.FallbackBasicAttack)
        {
            helper |= 1 << 3;
        }

        raw[HelperFlagsOffset] = helper;

        for (var i = 0; i < ExtraItemSlotCount; i++)
        {
            var start = ExtraItemsOffset + (i * ExtraItemSlotLength);
            Array.Clear(raw, start, ExtraItemSlotLength);
            var name = this.ExtraItems[i]?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(name))
            {
                WriteUtf8WholeElements(name, raw.AsSpan(start, ExtraItemSlotLength));
            }
        }

        return raw;
    }

    private static void WriteUtf8WholeElements(string text, Span<byte> destination)
    {
        var written = 0;
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        Span<byte> buf = stackalloc byte[32];
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            var byteCount = Encoding.UTF8.GetByteCount(element);
            if (written + byteCount > destination.Length)
            {
                break;
            }

            if (byteCount <= buf.Length)
            {
                Encoding.UTF8.GetBytes(element, buf);
                buf[..byteCount].CopyTo(destination[written..]);
            }
            else
            {
                Encoding.UTF8.GetBytes(element, destination[written..]);
            }

            written += byteCount;
        }
    }
}

/// <summary>
/// Builds localized potion and skill option lists from <see cref="GameConfiguration"/> and <see cref="Character"/>.
/// </summary>
public static class CharacterBinaryLookup
{
    /// <summary>Returns Group 14 potion items from <paramref name="game"/> ordered by item number.</summary>
    /// <param name="game">The loaded game configuration.</param>
    /// <returns>Pairs of item number and localized name.</returns>
    public static IReadOnlyList<(byte Number, string Name)> GetPotionOptions(GameConfiguration? game)
    {
        if (game is null)
        {
            return [];
        }

        return game.Items
            .Where(i => i.Group == 14 && i.Number is >= 0 and <= 254)
            .OrderBy(i => i.Number)
            .Select(i => ((byte)i.Number, FormatName(i.Name.ToString(), i.Number)))
            .DistinctBy(x => x.Item1)
            .ToList();
    }

    /// <summary>Returns skills from <paramref name="game"/> with <paramref name="character"/>'s learned skills listed first.</summary>
    /// <param name="game">The loaded game configuration.</param>
    /// <param name="character">The character being edited.</param>
    /// <returns>Pairs of skill number and localized name.</returns>
    public static IReadOnlyList<(ushort Number, string Name)> GetSkillOptions(GameConfiguration? game, Character? character)
    {
        var result = new List<(ushort Number, string Name)>();
        var seen = new HashSet<ushort>();

        if (character?.LearnedSkills is { } learned)
        {
            foreach (var entry in learned.OrderBy(s => s.Skill?.Name.ToString(), StringComparer.CurrentCultureIgnoreCase))
            {
                if (entry.Skill is { } skill && skill.Number >= 0)
                {
                    var id = (ushort)skill.Number;
                    if (seen.Add(id))
                    {
                        result.Add((id, FormatName(skill.Name.ToString(), id)));
                    }
                }
            }
        }

        if (game?.Skills is { } skills)
        {
            foreach (var skill in skills.OrderBy(s => s.Name.ToString(), StringComparer.CurrentCultureIgnoreCase))
            {
                if (skill.Number >= 0)
                {
                    var id = (ushort)skill.Number;
                    if (seen.Add(id))
                    {
                        result.Add((id, FormatName(skill.Name.ToString(), id)));
                    }
                }
            }
        }

        return result;
    }

    private static string FormatName(string? name, int id) =>
        string.IsNullOrWhiteSpace(name) ? $"#{id}" : name;
}
