// <copyright file="BestSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Skills;

/// <summary>Chooses the skill with which a character without a client does the most damage.</summary>
internal static class BestSkill
{
    private const double EquivalentScoreShare = 0.9;
    private const int MaximumCountedTargets = 5;
    private const int MaximumReplacedSkills = 10;
    private const byte PetGroup = 13;
    private const short FenrirNumber = 37;

    /// <summary>These only work in a castle siege.</summary>
    private static readonly short[] SiegeSkills = [30, 31, 32, 33, 34, 35, 36, 37, 44, 58, 74];

    /// <summary>These need a mount. Bots don't use them.</summary>
    private static readonly short[] MountSkills = [53, 62, 512, 516];

    /// <summary>Determines whether a skill attacks others.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool IsAttack(Skill skill) => skill.SkillType is SkillType.DirectHit or SkillType.CastleSiegeSkill or SkillType.CastleSiegeSpecial || IsArea(skill);

    /// <summary>Determines whether a skill works on an area.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool IsArea(Skill skill) => skill.SkillType is SkillType.AreaSkillAutomaticHits or SkillType.AreaSkillExplicitHits or SkillType.AreaSkillExplicitTarget;

    /// <summary>Selects the best skill which the player can use now. Of those which are almost as good, it's the one which reaches farthest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targets">How many monsters are near the target.</param>
    /// <param name="onlySingleTarget">Whether skills which hit an area are left out.</param>
    /// <returns>The learned skill, if there is one.</returns>
    public static SkillEntry? Select(Player player, int targets, bool onlySingleTarget = false)
    {
        var candidates = player.SkillList?.Skills.Where(x => IsCandidate(player, x.Skill!) && !(onlySingleTarget && IsArea(x.Skill!))).Select(x => (Entry: x, Score: GetScore(player, x.Skill!, targets))).ToList() ?? [];
        var limit = candidates.Select(x => x.Score).DefaultIfEmpty().Max() * EquivalentScoreShare;
        return candidates.Where(x => x.Score >= limit)
            .OrderByDescending(x => x.Entry.Skill!.Range)
            .ThenByDescending(x => x.Entry.Skill!.MasterDefinition is not null)
            .ThenByDescending(x => x.Score)
            .FirstOrDefault().Entry;
    }

    /// <summary>Finds a learned skill, or rather the master skill which takes its place.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the skill.</param>
    /// <returns>The learned skill, if there is one.</returns>
    public static SkillEntry? Find(Player player, short number)
        => player.SkillList?.Skills.Where(x => IsOrReplaces(x.Skill, number)).MaxBy(x => x.Skill!.MasterDefinition is not null);

    private static bool IsOrReplaces(Skill? skill, short number)
    {
        for (var i = 0; i <= MaximumReplacedSkills && skill is not null; i++)
        {
            if (skill.Number == number)
            {
                return true;
            }

            skill = skill.MasterDefinition?.ReplacedSkill;
        }

        return false;
    }

    private static bool IsCandidate(Player player, Skill skill)
        => IsAttack(skill)
            && skill.Range > 0
            && !SiegeSkills.Contains(skill.Number)
            && (skill.DamageType != DamageType.Fenrir || player.Inventory?.GetItem(EquipmentSlots.PetSlot) is { Definition: { Group: PetGroup, Number: FenrirNumber }, Durability: > 0 })
            && !(player.Account?.IsBot is true && MountSkills.Contains(skill.Number))
            && SkillUse.CanUse(player, skill);

    private static double GetScore(Player player, Skill skill, int targets)
    {
        var damage = player.Attributes![skill.DamageType switch
        {
            DamageType.Wizardry => Stats.MaximumWizBaseDmg,
            DamageType.Curse => Stats.MaximumCurseBaseDmg,
            DamageType.Fenrir => Stats.FenrirBaseDmg,
            _ => Stats.MaximumPhysBaseDmg,
        }];
        return ((double)damage + skill.AttackDamage) * Math.Max(1, (int)skill.NumberOfHitsPerAttack) * (IsArea(skill) ? Math.Clamp(targets, 1, MaximumCountedTargets) : 1);
    }
}
