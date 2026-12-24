// <copyright file="BalgassIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Balgass. With little health it tries to escape.</summary>
/// <param name="monster">Balgass.</param>
/// <param name="settings">The settings.</param>
/// <param name="getStage">Gets what the army does.</param>
/// <param name="goal">The place of the statue; <c>null</c> without one.</param>
/// <remarks>Unconfirmed: it escapes from its target, at each action, and does nothing else then.</remarks>
public sealed class BalgassIntelligence(Monster monster, CrywolfEventDefinition settings, Func<CrywolfArmyStage> getStage, Point? goal)
    : CrywolfMonsterIntelligence(monster, settings, getStage, goal), INpcIntelligence
{
    /// <inheritdoc />
    async ValueTask<TimeSpan> INpcIntelligence.ActAsync()
    {
        var interval = this.Settings.BalgassActionInterval;
        if (await this.TryEscapeAsync().ConfigureAwait(false))
        {
            return interval;
        }

        // A slow step has to end first.
        var next = await this.ActAsync().ConfigureAwait(false);
        return this.Monster.IsWalking && next > interval ? next : interval;
    }

    private async ValueTask<bool> TryEscapeAsync()
    {
        if (this.Target is not { IsAlive: true } target
            || target.CurrentMap != this.Monster.CurrentMap
            || !this.Monster.CanWalk
            || this.Monster.CurrentHealth >= this.Settings.BalgassEscapeHealth
            || !this.Monster.Random.NextRandomBool(this.Settings.BalgassEscapeChance))
        {
            return false;
        }

        var place = SkillPush.GetPosition(target.Position, this.Monster.Position, this.Settings.BalgassEscapeDistance, this.Monster.CurrentMap.Terrain, this.Monster.Random);
        if (place == this.Monster.Position)
        {
            return false;
        }

        await this.Monster.MoveAsync(place).ConfigureAwait(false);
        return true;
    }
}
