// <copyright file="CrywolfMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>A monster of the army. It fights against players whom it sees, and otherwise does what the army does.</summary>
/// <param name="monster">The monster.</param>
/// <param name="settings">The settings.</param>
/// <param name="getStage">Gets what the army does.</param>
/// <param name="goal">The place of the statue; <c>null</c> without one.</param>
/// <remarks>Unconfirmed: all of it, except that it waits, advances and attacks the statue at the times of the specification.</remarks>
public class CrywolfMonsterIntelligence(Monster monster, CrywolfEventDefinition settings, Func<CrywolfArmyStage> getStage, Point? goal) : BasicMonsterIntelligence(monster)
{
    private const int LongestWay = 24;

    /// <summary>Gets the settings.</summary>
    protected CrywolfEventDefinition Settings => settings;

    /// <inheritdoc />
    protected override bool WalksInSafezone => true;

    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        var skill = settings.MonsterSkills.FirstOrDefault(x => x.MonsterNumber == this.Monster.Definition.Number && this.Monster.Random.NextRandomBool(x.Chance));
        if (skill is null)
        {
            await base.AttackAsync(target).ConfigureAwait(false);
            return;
        }

        this.Monster.TurnTo(target);
        await this.Monster.CurrentMap.NotifyAsync(
            this.Monster,
            x => x.ShowAsync<ICrywolfEventViewPlugIn>(view => view.ShowMonsterSkillAsync(this.Monster, target, skill.SkillNumber))).ConfigureAwait(false);
        await this.Monster.HitAsync(target).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ValueTask<TimeSpan> ActWithoutTargetAsync()
    {
        var stage = getStage();
        var distance = stage == CrywolfArmyStage.AttackGoal ? this.Monster.Definition.AttackRange : settings.AdvanceDistance;
        return stage != CrywolfArmyStage.Wait && goal is { } place && !NpcAttack.IsInRange(this.Monster.Position, place, distance)
            ? this.StepTowardsAsync(this.GetNextPlace(place), true)
            : new(this.Monster.Definition.MoveDelay);
    }

    /// <summary>Gets the place to which it walks next. Nobody finds a way through the whole fortress at once.</summary>
    /// <remarks>Unconfirmed: it goes along the straight line to the statue, around whatever is in the way.</remarks>
    private Point GetNextPlace(Point target)
    {
        var from = this.Monster.Position;
        var distance = from.EuclideanDistanceTo(target);
        for (var length = LongestWay; length > 0 && length < distance; length--)
        {
            var part = length / distance;
            var place = new Point((byte)Math.Round(from.X + ((target.X - from.X) * part)), (byte)Math.Round(from.Y + ((target.Y - from.Y) * part)));
            if (this.Monster.CurrentMap.Terrain.WalkMap[place.X, place.Y])
            {
                return place;
            }
        }

        return target;
    }
}
