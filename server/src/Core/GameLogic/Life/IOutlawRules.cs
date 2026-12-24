// <copyright file="IOutlawRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>The rules for the points of an outlaw.</summary>
public interface IOutlawRules
{
    /// <summary>Applies an unprovoked kill of a player.</summary>
    /// <param name="status">The status of the killer.</param>
    /// <returns>The new status.</returns>
    HeroStatus AddUnprovokedKill(HeroStatus status);

    /// <summary>Removes the points of an outlaw who killed a monster.</summary>
    /// <param name="status">The status of the killer.</param>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="isSummoned">Whether a player summoned the monster, which then counts nothing.</param>
    /// <returns>The new status.</returns>
    HeroStatus AddMonsterKill(HeroStatus status, int monsterLevel, bool isSummoned = false);

    /// <summary>Lets time pass for an outlaw who is online. Everyone else stays as they are.</summary>
    /// <param name="status">The status.</param>
    /// <param name="seconds">The whole seconds, see <see cref="WholeSecondCounter"/>.</param>
    /// <returns>The new status.</returns>
    HeroStatus Elapse(HeroStatus status, int seconds);

    /// <summary>Gets the points which somebody gets when a game master makes it an outlaw.</summary>
    /// <param name="state">The new state.</param>
    /// <returns>The points.</returns>
    int GetPointsOfCommand(HeroState state);
}
