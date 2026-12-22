// <copyright file="HeroFading.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The way of the hero states back to <see cref="HeroState.Normal"/>. It is the same in all realms.
/// It relies on the order of the states.
/// </summary>
public static class HeroFading
{
    /// <summary>The time in seconds which a hero stays in each state.</summary>
    public const int StateSeconds = 3600;

    /// <summary>Lets time pass for a hero who is online. Everyone else stays as they are.</summary>
    /// <param name="status">The status.</param>
    /// <param name="seconds">The whole seconds, see <see cref="WholeSecondCounter"/>.</param>
    /// <returns>The new status. A hero loses at most one state per call.</returns>
    public static HeroStatus Elapse(HeroStatus status, int seconds)
    {
        if (status.State is not (HeroState.Hero or HeroState.LightHero))
        {
            return status;
        }

        var remaining = status.RemainingSeconds - seconds;
        if (remaining > 0)
        {
            return status with { RemainingSeconds = remaining };
        }

        var next = status.State + 1;
        return status with { State = next, RemainingSeconds = next == HeroState.Normal ? 0 : StateSeconds + remaining };
    }
}
