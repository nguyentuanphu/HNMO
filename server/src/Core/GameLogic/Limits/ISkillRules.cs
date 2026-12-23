// <copyright file="ISkillRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Configuration;

/// <summary>Rules for attacks and skills, which come from HNMO itself.</summary>
public interface ISkillRules
{
    /// <summary>Determines whether the rules for fights between players allow an attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <returns><c>true</c>, if the player may attack it.</returns>
    bool IsHostile(Player player, IAttackable target);

    /// <summary>Determines whether the player wears what the skill needs.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if nothing is missing.</returns>
    bool HasEquipment(Player player, Skill skill);

    /// <summary>Starts the time until the skill, or another one of its group, can be used again.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns><c>false</c>, if the last time isn't over yet.</returns>
    bool TryStartDelay(Player player, short skillNumber);

    /// <summary>Determines whether nobody can teleport on a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c>, if it's locked.</returns>
    bool IsTeleportLocked(GameMapDefinition map);
}
