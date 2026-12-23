// <copyright file="ICrywolfEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;

/// <summary>Shows the event in Crywolf.</summary>
public interface ICrywolfEventViewPlugIn : IViewPlugIn
{
    /// <summary>Shows how far the event is.</summary>
    /// <param name="occupation">Who has the fortress.</param>
    /// <param name="state">How far the event is.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateAsync(CrywolfOccupationState occupation, CrywolfState state);

    /// <summary>Shows the statue and the altars.</summary>
    /// <param name="statueShieldPercentage">The shield of the statue in percent.</param>
    /// <param name="altarStates">The state of each altar, as the client knows it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStatueAndAltarsAsync(int statueShieldPercentage, IReadOnlyList<byte> altarStates);

    /// <summary>Shows whether the player has contracted an altar.</summary>
    /// <param name="success">Whether it was possible.</param>
    /// <param name="altarIndex">The altar, beginning with 0.</param>
    /// <param name="altarState">The state of the altar, as the client knows it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowContractResultAsync(bool success, int altarIndex, byte altarState);

    /// <summary>Shows the time.</summary>
    /// <param name="remainingTime">The time which is left.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRemainingTimeAsync(TimeSpan remainingTime);

    /// <summary>Shows the leaders of the army.</summary>
    /// <param name="balgassHealthPercentage">The health of Balgass in percent.</param>
    /// <param name="darkElfCount">The number of Dark Elves.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBossMonsterInfoAsync(int balgassHealthPercentage, int darkElfCount);

    /// <summary>Shows the rank of the player.</summary>
    /// <param name="rank">The rank from 0 (D) to 4 (S).</param>
    /// <param name="experience">The experience as a reward.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPersonalRankAsync(int rank, int experience);

    /// <summary>Shows the best players.</summary>
    /// <param name="heroes">The players, the best one first.</param>
    /// <returns>The task.</returns>
    ValueTask ShowHeroListAsync(IReadOnlyList<CrywolfHero> heroes);

    /// <summary>Shows how much better the Chaos Machine works.</summary>
    /// <param name="rate">The additional rate in percent.</param>
    /// <returns>The task.</returns>
    ValueTask ShowChaosRateBenefitAsync(byte rate);

    /// <summary>Shows the shot of a ballista.</summary>
    /// <param name="ballista">The ballista.</param>
    /// <param name="target">Where it shoots.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBallistaAttackAsync(NonPlayerCharacter ballista, Point target);

    /// <summary>Shows that a monster uses a skill.</summary>
    /// <param name="monster">The monster.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterSkillAsync(IAttacker monster, IIdentifiable target, short skillNumber);

    /// <summary>Shows or hides an effect on the statue or an altar.</summary>
    /// <param name="npc">The statue or altar.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="isActive">Whether it is shown.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEffectAsync(NonPlayerCharacter npc, CrywolfEffect effect, bool isActive);
}
