// <copyright file="SkillAttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;

/// <summary>The attributes which only count for one skill of a character, such as the factor for its damage.</summary>
/// <remarks>
/// They are calculated once for each attack. Unconfirmed: the value of a master skill which isn't passive goes to its target attribute
/// here, and <see cref="Stats.MasterSkillValue"/> is the value of the skill itself.
/// </remarks>
public sealed class SkillAttributeSystem : ICombatAttributes
{
    private readonly Dictionary<Guid, float> _values;

    private SkillAttributeSystem(Dictionary<Guid, float> values) => this._values = values;

    /// <inheritdoc />
    public float this[CombatAttribute attribute] => this[CombatAttributes.GetDefinition(attribute)];

    /// <summary>Gets the value of an attribute.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <returns>The value; 0 if the skill doesn't have it.</returns>
    public float this[AttributeDefinition attribute] => this._values.GetValueOrDefault(attribute.Id);

    /// <summary>Calculates the attributes of a skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="known">The learned skill, and those which it replaces.</param>
    /// <param name="character">The attributes of the character.</param>
    /// <returns>The attributes; <c>null</c> if the skill has none.</returns>
    internal static SkillAttributeSystem? Create(Skill skill, IReadOnlyList<SkillEntry> known, IAttributeSystem character)
    {
        var values = known.Where(x => x.Skill is { SkillType: not SkillType.PassiveBoost, MasterDefinition.TargetAttribute: not null })
            .Select(x => (Definition: x.Skill!.MasterDefinition!, Value: x.FindValue())).Where(x => x.Value is not null).ToList();
        var relationships = known.Select(x => x.Skill!).Prepend(skill).Distinct().SelectMany(x => x.AttributeRelationships).ToList();
        if (values.Count == 0 && relationships.Count == 0)
        {
            return null;
        }

        using var system = new AttributeSystem([], [], []);
        system.AddElement(new ConstantElement(known.Count > 0 ? known[0].CalculateValue() : 0), Stats.MasterSkillValue);
        foreach (var (definition, value) in values)
        {
            system.AddElement(new ConstantElement(value!.Value, definition.Aggregation), definition.TargetAttribute!);
        }

        foreach (var relationship in relationships)
        {
            var source = relationship.InputAttribute == Stats.MasterSkillValue ? system : character;
            system.AddAttributeRelationship(relationship, source, relationship.AggregateType);
        }

        return new(values.Select(x => x.Definition.TargetAttribute!).Concat(relationships.Select(x => x.TargetAttribute!)).Append(Stats.MasterSkillValue)
            .DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => system[x]));
    }
}
