// <copyright file="MuHelperSettingsSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using System.Buffers.Binary;
using System.Text;
using HNMO.GameLogic.MuHelper;

/// <summary>Reads the settings which the client has made for its helper.</summary>
public static class MuHelperSettingsSerializer
{
    private const int MinimumLength = 69;
    private const int NamesStart = 65;
    private const int NameLength = 15;
    private const int NameCount = 12;
    private const int PercentPerStep = 10;

    /// <summary>Reads settings.</summary>
    /// <param name="blob">The settings, as the client has sent them.</param>
    /// <returns>The settings; <c>null</c> if there are none, or too few bytes.</returns>
    public static IMuHelperSettings? TryDeserialize(byte[]? blob) => blob is { Length: >= MinimumLength } ? Read(blob) : null;

    private static MuHelperSettings Read(ReadOnlySpan<byte> data)
    {
        return new()
        {
            PickJewel = Has(data[1], 3),
            PickAncient = Has(data[1], 4),
            PickExcellent = Has(data[1], 5),
            PickZen = Has(data[1], 6),
            PickExtraItems = Has(data[1], 7),
            HuntingRange = Low(data[2]),
            ObtainRange = High(data[2]),
            MaxSecondsAway = Word(data, 3),
            BasicSkillId = Word(data, 5),
            ActivationSkill1Id = Word(data, 7),
            DelayMinSkill1 = Word(data, 9),
            ActivationSkill2Id = Word(data, 11),
            DelayMinSkill2 = Word(data, 13),
            BuffCastIntervalSeconds = Word(data, 15),
            BuffSkill0Id = Word(data, 17),
            BuffSkill1Id = Word(data, 19),
            BuffSkill2Id = Word(data, 21),
            PotionThresholdPercent = Low(data[23]) * PercentPerStep,
            HealThresholdPercent = High(data[23]) * PercentPerStep,
            HealPartyThresholdPercent = Low(data[24]) * PercentPerStep,
            UseHealPotion = Has(data[25], 0),
            AutoHeal = Has(data[25], 1),
            UseDrainLife = Has(data[25], 2),
            LongRangeCounterAttack = Has(data[25], 3),
            ReturnToOriginalPosition = Has(data[25], 4),
            UseCombo = Has(data[25], 5),
            SupportParty = Has(data[25], 6),
            AutoHealParty = Has(data[25], 7),
            BuffDurationForParty = Has(data[26], 0),
            UseDarkRaven = Has(data[26], 1),
            BuffOnDuration = Has(data[26], 2),
            Skill1UseTimer = Has(data[26], 3),
            Skill1UseCondition = Has(data[26], 4),
            Skill1ConditionAttacking = Has(data[26], 5),
            Skill1SubCondition = data[26] >> 6,
            Skill2UseTimer = Has(data[27], 0),
            Skill2UseCondition = Has(data[27], 1),
            Skill2ConditionAttacking = Has(data[27], 2),
            RepairItem = Has(data[27], 5),
            PickAllItems = Has(data[27], 6),
            PickSelectItems = Has(data[27], 7),
            Skill2SubCondition = (data[27] >> 3) & 3,
            DarkRavenMode = data[28],
            UseSelfDefense = Has(data[29], 0),
            AutoAcceptFriend = Has(data[29], 1),
            AutoAcceptGuild = Has(data[29], 2),
            FallbackBasicAttack = Has(data[29], 3),
            ExtraItemNames = ReadNames(data),
        };
    }

    private static List<string> ReadNames(ReadOnlySpan<byte> data)
    {
        List<string> names = [];
        if (data.Length < NamesStart + (NameCount * NameLength))
        {
            return names;
        }

        for (var i = 0; i < NameCount; i++)
        {
            var name = data.Slice(NamesStart + (i * NameLength), NameLength);
            if (name.IndexOf((byte)0) is var end and >= 0)
            {
                name = name[..end];
            }

            if (!name.IsEmpty)
            {
                names.Add(Encoding.ASCII.GetString(name));
            }
        }

        return names;
    }

    private static bool Has(byte value, int bit) => (value & (1 << bit)) != 0;

    private static int Low(byte value) => value & 0xF;

    private static int High(byte value) => value >> 4;

    private static int Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
