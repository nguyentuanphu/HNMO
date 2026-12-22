// <copyright file="ElementalGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// Decides whether the effects of an elemental skill get past the resistance of the target.
/// </summary>
public static class ElementalGate
{
    private const float FullResistance = 255;

    /// <summary>Rolls against the resistance. Full resistance costs no draw.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="target">The attributes of the target.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The result.</returns>
    public static ElementalGateResult Roll(AttackSkill skill, ICombatAttributes target, IRandomizer random)
    {
        if (skill.ElementalModifier is not { } modifier || skill.SkipElementalModifier)
        {
            return ElementalGateResult.NotApplicable;
        }

        var resistance = target[modifier];
        return resistance < FullResistance && random.NextRandomBool(1.0 / (resistance + 1.0))
            ? ElementalGateResult.Passed
            : ElementalGateResult.Resisted;
    }

    /// <summary>Determines whether a skill moves the target when its effects work.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c> for lightning.</returns>
    public static bool MovesTarget(AttackSkill skill) => skill.ElementalModifier == CombatAttribute.LightningResistance;

    /// <summary>Selects a random tile next to the target, always with two draws: first for X, then for Y.</summary>
    /// <param name="position">The position of the target.</param>
    /// <param name="terrain">The terrain.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The new position, or <c>null</c> if the target can't move there and stays.</returns>
    public static Point? GetRandomMove(Point position, GameMapTerrain terrain, IRandomizer random)
    {
        var x = position.X + random.NextInt(-1, 2);
        var y = position.Y + random.NextInt(-1, 2);
        var isOnMap = x is >= byte.MinValue and <= byte.MaxValue && y is >= byte.MinValue and <= byte.MaxValue;
        return isOnMap && terrain.AIgrid[x, y] == 1 ? new Point((byte)x, (byte)y) : null;
    }
}
