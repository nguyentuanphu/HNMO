// <copyright file="PartyExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Shares the experience of a kill between the members of a party.
/// </summary>
public static class PartyExperience
{
    /// <summary>Determines whether a party member takes part in the experience of a kill.</summary>
    /// <param name="isPlayer">Whether the member is a player in the game, and not a placeholder for one who left.</param>
    /// <param name="hasAttributes">Whether the attributes of the member are available.</param>
    /// <param name="isKiller">Whether the member killed the monster.</param>
    /// <param name="observesKiller">Whether the member is one of the observers of the killer.</param>
    /// <returns><c>true</c> if the member takes part.</returns>
    public static bool IsRecipient(bool isPlayer, bool hasAttributes, bool isKiller, bool observesKiller)
    {
        return isPlayer && hasAttributes && (isKiller || observesKiller);
    }

    /// <summary>Gets the base class line of a class.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <returns>The number of the line, or the given number when it belongs to no line.</returns>
    public static int GetClassLine(int classNumber) => classNumber switch
    {
        >= 0 and <= 2 => 0,
        >= 4 and <= 6 => 4,
        >= 8 and <= 10 => 8,
        12 or 13 => 12,
        16 or 17 => 16,
        20 or 22 or 23 => 20,
        24 or 25 => 24,
        _ => classNumber,
    };

    /// <summary>Determines whether at least 3 members take part and all of them are of different class lines.</summary>
    /// <param name="classNumbers">The class number of each member.</param>
    /// <returns><c>true</c> for such a party.</returns>
    public static bool IsSetParty(IReadOnlyCollection<int> classNumbers)
    {
        return classNumbers.Count >= 3 && classNumbers.Select(GetClassLine).Distinct().Count() == classNumbers.Count;
    }

    /// <summary>Gets the default multiplier for the experience of a party.</summary>
    /// <param name="memberCount">The number of members who take part.</param>
    /// <param name="isSetParty">The result of <see cref="IsSetParty"/>.</param>
    /// <returns>The multiplier.</returns>
    public static double DefaultBonus(int memberCount, bool isSetParty) => memberCount switch
    {
        <= 1 => 1.0,
        2 => 1.6,
        3 => isSetParty ? 2.3 : 1.8,
        4 => isSetParty ? 2.7 : 2.0,
        _ => isSetParty ? 3.0 : 2.2,
    };

    /// <summary>Calculates the experience of each member, with at most one draw for the whole party.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="members">The members who take part, in the order of the party. The first one decides about the random range.</param>
    /// <param name="damageShare">The part of the damage the party dealt; 1 when experience isn't shared by damage.</param>
    /// <param name="randomizer">The random source.</param>
    /// <param name="bonus">Replaces <see cref="DefaultBonus"/>.</param>
    /// <returns>
    /// The share of each member. It also counts for the money when the member can't gain the experience.
    /// </returns>
    public static int[] Split(
        KilledMonster monster,
        IReadOnlyList<PartyExperienceMember> members,
        double damageShare,
        IRandomizer randomizer,
        Func<int, bool, double>? bonus = null)
    {
        if (members.Count == 0)
        {
            return [];
        }

        var perLevel = GetPerLevel(monster, members, damageShare, randomizer, bonus);
        return members.Select(member => RandomExperienceRange.ToInteger(member.Adjust?.Invoke(member.GetShare(perLevel)) ?? member.GetShare(perLevel))).ToArray();
    }

    /// <summary>Calculates the experience for each level of the members, with at most one draw for the whole party.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="members">The members who take part, in the order of the party. There has to be one at least.</param>
    /// <param name="damageShare">The part of the damage the party dealt; 1 when experience isn't shared by damage.</param>
    /// <param name="randomizer">The random source.</param>
    /// <param name="bonus">Replaces <see cref="DefaultBonus"/>.</param>
    /// <returns>The experience in single precision, before the rates of the members.</returns>
    internal static float GetPerLevel(
        KilledMonster monster,
        IReadOnlyList<PartyExperienceMember> members,
        double damageShare,
        IRandomizer randomizer,
        Func<int, bool, double>? bonus)
    {
        var levelSum = members.Sum(member => (int)member.TotalLevel);
        var isSetParty = IsSetParty(members.Select(member => member.ClassNumber).ToArray());
        var pool = BaseExperience.Of(monster.Level, levelSum / members.Count, monster.IsSummoned)
            * (bonus ?? DefaultBonus)(members.Count, isSetParty)
            * monster.MapMultiplier;
        var total = members[0].Range.Roll(pool, randomizer);

        return (float)total / levelSum * (float)Math.Clamp(damageShare, 0, 1);
    }
}
