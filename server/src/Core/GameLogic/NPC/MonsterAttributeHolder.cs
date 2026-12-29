// <copyright file="MonsterAttributeHolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The attributes of a monster. Effects can change all of them while it lives.
/// </summary>
/// <remarks>
/// Unconfirmed: the formulas read the defense against monsters, while a definition has the base defense, so the first one
/// follows the second one.
/// </remarks>
/// <param name="definition">The kind of monster.</param>
/// <param name="maximumHealth">The maximum of health, if it differs from the definition.</param>
public class MonsterAttributeHolder(MonsterDefinition definition, int? maximumHealth = null)
    : AttributeSystem(
        [],
        GetValues(definition, maximumHealth),
        [
            new AttributeRelationship(Stats.DefensePvm, 1, Stats.DefenseBase),
            new AttributeRelationship(Stats.DefenseDecrement, -1, Stats.InnovationDefDecrement),
        ])
{
    private static readonly AttributeDefinition[] FixedFactors =
        [Stats.DamageReceiveDecrement, Stats.DefenseDecrement, Stats.AttackDamageIncrease, Stats.ShieldBypassChance];

    private static IEnumerable<IAttribute> GetValues(MonsterDefinition definition, int? maximumHealth)
    {
        foreach (var attribute in definition.Attributes)
        {
            if (attribute.AttributeDefinition is { } key && !FixedFactors.Contains(key) && !(maximumHealth is not null && key == Stats.MaximumHealth))
            {
                yield return new ConstValueAttribute(attribute.Value, key);
            }
        }

        foreach (var factor in FixedFactors)
        {
            yield return new ConstValueAttribute(1, factor);
        }

        if (maximumHealth is { } health)
        {
            yield return new ConstValueAttribute(health, Stats.MaximumHealth);
        }
    }
}
