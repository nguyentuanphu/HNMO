// <copyright file="BalgassIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Balgass. With little health it sometimes runs away instead of an attack.</summary>
/// <param name="monster">Balgass.</param>
/// <param name="settings">The settings.</param>
/// <param name="getStage">Gets what the army does.</param>
/// <remarks>It walks up to the first field which is blocked or belongs to a safe zone. If it can't go away at all, it attacks. It does nothing else until it has run away, and doesn't try it while it's frozen.</remarks>
public sealed class BalgassIntelligence(Monster monster, CrywolfEventDefinition settings, Func<CrywolfArmyStage> getStage)
    : CrywolfMonsterIntelligence(monster, settings, getStage, x => GetDestination(x, settings))
{
    private Point? _refuge;

    /// <inheritdoc />
    public override async ValueTask<TimeSpan> ActAsync()
    {
        var interval = this.Settings.BalgassActionInterval;
        if (this.Monster.IsWalking && this.Monster.WalkTarget == this._refuge)
        {
            return interval;
        }

        // A slow step has to end first.
        this._refuge = null;
        var next = await base.ActAsync().ConfigureAwait(false);
        return this.Monster.IsWalking && this._refuge is null && next > interval ? next : interval;
    }

    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        if (this.Monster.CurrentHealth >= this.Settings.BalgassEscapeHealth
            || !this.Monster.CanWalk
            || !this.Monster.Random.NextPercent(this.Settings.BalgassEscapeChance)
            || !await this.TryEscapeAsync(target).ConfigureAwait(false))
        {
            await base.AttackAsync(target).ConfigureAwait(false);
        }
    }

    private static Point? GetDestination(Monster balgass, CrywolfEventDefinition settings)
        => new Point(settings.BalgassGoalX, settings.BalgassGoalY) is var goal && goal != balgass.Position ? goal : null;

    private async ValueTask<bool> TryEscapeAsync(IAttackable target)
    {
        var terrain = this.Monster.CurrentMap.Terrain;
        var place = SkillPush.GetPosition(target.Position, this.Monster.Position, this.Settings.BalgassEscapeDistance, terrain, this.Monster.Random, true);
        if (place == this.Monster.Position || PathFinderPool.FindWay(terrain, this.Monster.Position, place, true, false) is not { Count: > 0 } way)
        {
            return false;
        }

        this._refuge = place;
        await this.Monster.WalkToAsync(place, way.ToArray()).ConfigureAwait(false);
        return true;
    }
}
