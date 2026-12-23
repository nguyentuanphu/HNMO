// <copyright file="AreaSkillTargetSelector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Stands in for the selection of HNMO, which finds the targets of a skill on an area.</summary>
/// <remarks>Unconfirmed: a skill without a filter reaches as far as its range around its place, or around the player if it has none.</remarks>
public static class AreaSkillTargetSelector
{
    /// <summary>Gets the targets: first the named one, then the others in the order of the map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetAreaCenter">The place at which the skill is aimed.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="rotation">The rotation of the player.</param>
    /// <param name="extraTargetId">The number of the named target.</param>
    /// <returns>The targets which the player can attack.</returns>
    public static IEnumerable<IAttackable> GetTargets(Player player, Point targetAreaCenter, Skill skill, byte rotation, ushort extraTargetId)
    {
        var extra = GetExtraTarget(player, skill, extraTargetId);
        if (extra is not null)
        {
            yield return extra;
        }

        foreach (var target in GetTargetsInRange(player, targetAreaCenter, skill, rotation).Where(x => x != extra))
        {
            yield return target;
        }
    }

    /// <summary>Turns a cone to the target which the client has locked.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="extraTargetId">The number of the target.</param>
    /// <param name="rotation">The rotation which the client sent.</param>
    /// <returns>The rotation.</returns>
    public static byte CorrectRotationForLockedTarget(Player player, Skill skill, ushort extraTargetId, byte rotation)
        => skill.AreaSkillSettings is { UseFrustumFilter: true } && GetExtraTarget(player, skill, extraTargetId) is { } target && target.Position != player.Position
            ? FrustumBasedTargetFilter.GetRotation(player.Position, target.Position)
            : rotation;

    private static IAttackable? GetExtraTarget(Player player, Skill skill, ushort id)
        => id != 0 && player.CurrentMap?.GetObject(id) is IAttackable target && SkillUse.CanAttack(player, target, skill.Range) ? target : null;

    private static IEnumerable<IAttackable> GetTargetsInRange(Player player, Point center, Skill skill, byte rotation)
    {
        var position = player.Position;
        if (skill.AreaSkillSettings is { UseFrustumFilter: true } cone)
        {
            var filter = new FrustumBasedTargetFilter(cone.FrustumStartWidth, cone.FrustumEndWidth, cone.FrustumDistance);
            var reach = (int)Math.Ceiling(Math.Max(cone.FrustumDistance, Math.Max(cone.FrustumStartWidth, cone.FrustumEndWidth)) * Math.Sqrt(2));
            return SkillUse.GetEnemies(player, position, reach).Where(x => filter.IsTargetWithinBounds(position, x.Position, rotation));
        }

        if (skill.AreaSkillSettings is { UseTargetAreaFilter: true } area)
        {
            var radius = area.TargetAreaDiameter * 0.5f;
            return SkillUse.GetEnemies(player, center, (int)Math.Ceiling(radius)).Where(x => center.EuclideanDistanceTo(x.Position) <= radius);
        }

        return SkillUse.GetEnemies(player, center, skill.ImplicitTargetRange > 0 ? skill.ImplicitTargetRange : skill.Range);
    }
}
