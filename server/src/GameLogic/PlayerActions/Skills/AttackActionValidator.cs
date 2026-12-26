// <copyright file="AttackActionValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>
/// Validates whether a player may execute an attack skill.
/// </summary>
internal static class AttackActionValidator
{
    private const short SummonerWeaknessEffectNumber = -4;

    /// <summary>
    /// Determines whether the player is currently unable to act due to a status effect.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if the player is stunned or asleep; otherwise, <c>false</c>.</returns>
    internal static bool IsIncapacitated(Player player)
    {
        if (player.Attributes is not { } attributes)
        {
            return true;
        }

        if (attributes[Stats.IsStunned] > 0)
        {
            player.Logger.LogWarning("Probably Hacker - player {player} is attacking in stunned state", player);
            return true;
        }

        if (attributes[Stats.IsAsleep] > 0)
        {
            player.Logger.LogWarning("Probably Hacker - player {player} is attacking in sleep state", player);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the skill is an attack skill instead of a supportive skill.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c> if the skill attacks a target; otherwise, <c>false</c>.</returns>
    internal static bool IsAttackSkill(Skill skill) =>
        skill.SkillType is not (SkillType.Buff or SkillType.Regeneration or SkillType.SummonMonster);

    /// <summary>
    /// Determines whether the skill harms its target. Next to the attacks, these are the skills which are defined as a
    /// buff, but weaken the target or put it to sleep.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c> if the skill harms its target; otherwise, <c>false</c>.</returns>
    internal static bool IsHarmfulSkill(Skill skill) =>
        IsAttackSkill(skill)
        || (skill.MagicEffectDef is { } effect && (effect.Number == SummonerWeaknessEffectNumber || CureSkillPlugIn.Debuffs.Contains(effect.Number)));

    /// <summary>
    /// Determines whether the skill would harm another player although PvP is turned off on this server.
    /// </summary>
    /// <param name="player">The player who uses the skill.</param>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c> if the target must be left out; otherwise, <c>false</c>.</returns>
    internal static bool IsRefusedByPvpSwitch(Player player, IAttackable target, Skill skill) =>
        target is Player other && IsHarmfulSkill(skill) && !other.MayBeFoughtBy(player);

    /// <summary>
    /// Determines whether the player may attack with the specified skill.
    /// </summary>
    /// <param name="player">The attacking player.</param>
    /// <param name="skill">The skill which is used for the attack, or <c>null</c> for a regular hit.</param>
    /// <returns><c>true</c> if the attack is allowed; otherwise, <c>false</c>.</returns>
    internal static async ValueTask<bool> CanAttackAsync(Player player, Skill? skill)
    {
        if (player.Attributes is not { } attributes)
        {
            return false;
        }

        if (IsIncapacitated(player))
        {
            return false;
        }

        if (player.IsAtSafezone())
        {
            player.Logger.LogWarning("Probably Hacker - player {player} is attacking from safezone", player);
            AntiCheatPlugIn.RecordSafeZoneAttempt(player, skill);
            return false;
        }

        if (skill is null)
        {
            return await player.IsAttackAllowedAsync(null).ConfigureAwait(false);
        }

        // Skills that move attacker to target (e.g., Twisting Slash, Death Stab) require a weapon
        if (skill.MovesToTarget && attributes[Stats.EquippedWeaponCount] == 0)
        {
            return false;
        }

        if (attributes[Stats.AmmunitionConsumptionRate] > attributes[Stats.AmmunitionAmount])
        {
            return false;
        }

        if (!SkillEquipmentValidator.HasRequiredEquipment(player, skill))
        {
            return false;
        }

        return !IsAttackSkill(skill) || await player.IsAttackAllowedAsync(skill).ConfigureAwait(false);
    }
}
