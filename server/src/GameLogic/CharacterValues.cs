// <copyright file="CharacterValues.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The values of the character window, as the server fights with them. The games calculated them on their own before,
/// and missed set options, sockets, effects and master skills in different ways.
/// </summary>
/// <param name="MinimumPhysicalDamage">The lowest physical damage before the enemy's defense.</param>
/// <param name="MaximumPhysicalDamage">The highest physical damage before the enemy's defense.</param>
/// <param name="MinimumWizardryDamage">The lowest wizardry damage without a skill and without the rise of the staff.</param>
/// <param name="MaximumWizardryDamage">The highest wizardry damage without a skill and without the rise of the staff.</param>
/// <param name="MinimumCurseDamage">The lowest curse damage without a skill and without the rise of the book.</param>
/// <param name="MaximumCurseDamage">The highest curse damage without a skill and without the rise of the book.</param>
/// <param name="AttackRate">The attack rate against monsters.</param>
/// <param name="AttackRatePvp">The attack rate against players.</param>
/// <param name="Defense">The defense on the scale of the character window, which is twice the defense which counts in a hit.</param>
/// <param name="DefenseRate">The defense rate against monsters.</param>
/// <param name="DefenseRatePvp">The defense rate against players.</param>
/// <param name="MonsterKills">Total monsters killed by the character in this season, or -1 when disabled.</param>
public readonly record struct CharacterValues(
    int MinimumPhysicalDamage,
    int MaximumPhysicalDamage,
    int MinimumWizardryDamage,
    int MaximumWizardryDamage,
    int MinimumCurseDamage,
    int MaximumCurseDamage,
    int AttackRate,
    int AttackRatePvp,
    int Defense,
    int DefenseRate,
    int DefenseRatePvp,
    long MonsterKills = -1)
{
    /// <summary>
    /// Reads the values of a character.
    /// </summary>
    /// <param name="attributes">The attributes of the character.</param>
    /// <returns>The values.</returns>
    /// <remarks>
    /// Without what the window shows at another place or not at all: the skill, the rise of the staff and the book, and
    /// <see cref="Stats.AttackDamageIncrease"/> (wings, Imp).
    /// </remarks>
    public static CharacterValues Of(IAttributeSystem attributes)
    {
        // Two weapons hit with half of their damage each, and the hit is doubled.
        var hits = attributes[Stats.HasDoubleWield] > 0 ? 2 : 1;
        var greaterDamage = attributes[Stats.GreaterDamageBonus];
        var summoner = attributes[Stats.MinimumCurseBaseDmg] > 0;
        var bothMinimum = greaterDamage + (summoner ? attributes[Stats.WizardryAndCurseBaseDmgBonus] + attributes[Stats.MinWizardryAndCurseDmgBonus] : 0);
        var bothMaximum = greaterDamage + (summoner ? attributes[Stats.WizardryAndCurseBaseDmgBonus] + attributes[Stats.MaxWizardryAndCurseDmgBonus] : 0);

        // Half of the defense of the window counts in a hit (see the relationship of DefenseFinal and DefenseBase).
        var defense = (attributes[Stats.DefenseFinal] + attributes[Stats.GreaterDefenseBonus]) * attributes[Stats.DefenseDecrement] * 2;
        return new CharacterValues(
            Whole(((attributes[Stats.MinimumPhysBaseDmg] + attributes[Stats.BerserkerMinPhysDmgBonus]) * hits) + greaterDamage),
            Whole(((attributes[Stats.MaximumPhysBaseDmg] + attributes[Stats.BerserkerMaxPhysDmgBonus]) * hits) + greaterDamage),
            Whole(attributes[Stats.MinimumWizBaseDmg] + (summoner ? attributes[Stats.BerserkerMinWizDmgBonus] : 0) + bothMinimum),
            Whole(attributes[Stats.MaximumWizBaseDmg] + (summoner ? attributes[Stats.BerserkerMaxWizDmgBonus] : 0) + bothMaximum),
            summoner ? Whole(attributes[Stats.MinimumCurseBaseDmg] + attributes[Stats.BerserkerMinCurseDmgBonus] + bothMinimum) : 0,
            summoner ? Whole(attributes[Stats.MaximumCurseBaseDmg] + attributes[Stats.BerserkerMaxCurseDmgBonus] + bothMaximum) : 0,
            Whole(attributes[Stats.AttackRatePvm]),
            Whole(attributes[Stats.AttackRatePvp]),
            Whole(defense),
            Whole(attributes[Stats.DefenseRatePvm]),
            Whole(attributes[Stats.DefenseRatePvp]));
    }

    private static int Whole(float value) => float.IsFinite(value) ? (int)Math.Clamp(value, 0f, 2_000_000_000f) : 0;
}
