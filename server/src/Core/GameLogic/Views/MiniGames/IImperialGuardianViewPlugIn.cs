// <copyright file="IImperialGuardianViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows a game in the fortress of the Imperial Guardian.</summary>
public interface IImperialGuardianViewPlugIn : IViewPlugIn
{
    /// <summary>Shows whether the player enters a zone.</summary>
    /// <param name="result">The answer.</param>
    /// <param name="day">The day of the week.</param>
    /// <param name="zone">The zone, beginning with 0.</param>
    /// <param name="weather">The weather.</param>
    /// <param name="remainingTime">The time which is left.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEnterResultAsync(ImperialGuardianEnterResult result, byte day, int zone, ImperialGuardianWeather weather, TimeSpan remainingTime);

    /// <summary>Shows the time.</summary>
    /// <param name="type">What the time stands for.</param>
    /// <param name="remainingTime">The time which is left.</param>
    /// <param name="monsterCount">The number of monsters which are left.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTimerAsync(ImperialGuardianTimerType type, TimeSpan remainingTime, int monsterCount);

    /// <summary>Shows how a zone has ended.</summary>
    /// <param name="result">The result.</param>
    /// <param name="experience">The experience as a reward.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(ImperialGuardianResult result, int experience);

    /// <summary>Shows that a monster uses a skill.</summary>
    /// <param name="monster">The monster.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterSkillAsync(IAttacker monster, IAttackable target, short skillNumber);
}
