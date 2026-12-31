// <copyright file="AttributeSystemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Attributes;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.Persistence;

/// <summary>
/// Extensions for <see cref="IAttributeSystem"/>s.
/// </summary>
public static class AttributeSystemExtensions
{
    /// <summary>
    /// Gets the attribute for a dummy attribute to be used internally for durations.
    /// </summary>
    private static AttributeDefinition DurationDummy { get; } = new(new Guid("23D069C3-24D8-4277-8FDC-D82F0AF64037"), "Duration Dummy", "A dummy attribute to be used internally for durations.");

    /// <summary>
    /// Gets the attribute for a dummy attribute to be used internally for chances.
    /// </summary>
    private static AttributeDefinition ChanceDummy { get; } = new(new Guid("E6B9E6A5-5800-40EA-80B7-14C2C06392A6"), "Chance Dummy", "A dummy attribute to be used internally for chances.");

    /// <summary>
    /// Changes a value (e.g. the current health) depending on its current one. Hits, potions, skills and the
    /// recovery over time run on different threads; for a player none of their changes gets lost.
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="attribute">The attribute to change.</param>
    /// <param name="update">Calculates the new value of the current one. It may be called more than once.</param>
    /// <returns>The value before and after this change.</returns>
    public static (float Previous, float Current) Update(this IAttributeSystem attributeSystem, AttributeDefinition attribute, Func<float, float> update)
    {
        if (attributeSystem is AttributeSystem playerAttributes)
        {
            return playerAttributes.UpdateStatAttribute(attribute, update);
        }

        var previous = attributeSystem[attribute];
        attributeSystem[attribute] = update(previous);
        return (previous, attributeSystem[attribute]);
    }

    /// <summary>
    /// Adds an amount to a current value (e.g. the current health), up to its maximum (see <see cref="Update"/>).
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="currentAttribute">The attribute of the current value.</param>
    /// <param name="maximumAttribute">The attribute of the maximum value.</param>
    /// <param name="amount">The amount to add.</param>
    public static void Restore(this IAttributeSystem attributeSystem, AttributeDefinition currentAttribute, AttributeDefinition maximumAttribute, float amount)
    {
        attributeSystem.Update(currentAttribute, value => Math.Min(value + amount, attributeSystem[maximumAttribute]));
    }

    /// <summary>
    /// Determines whether a character with this health lives. Less than one point is the death, and also a value which
    /// isn't a number (NaN): it compares as neither less nor greater, so the character would be immortal.
    /// </summary>
    /// <param name="health">The current health.</param>
    /// <returns><c>true</c>, if at least one point is left.</returns>
    public static bool IsHealthLeft(this float health) => health >= 1;

    /// <summary>
    /// Converts the current health to the number which the player sees. Like the maximum, it's shown without its fraction,
    /// but a last fraction of a point is shown as 1. So 0 is only shown when nothing is left.
    /// </summary>
    /// <param name="health">The current health.</param>
    /// <returns>The health to show; 0 for a negative or invalid value.</returns>
    public static uint ToShownHealth(this float health) => health > 0 ? (uint)Math.Max(health, 1) : 0;

    /// <summary>
    /// Creates a new element on this attribute system with the specified power up value.
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="powerUpDefinition">The power up definition.</param>
    /// <returns>The added element.</returns>
    public static IElement CreateDurationElement(this IAttributeSystem attributeSystem, PowerUpDefinitionValue powerUpDefinition)
    {
        return attributeSystem.CreateElement(powerUpDefinition, DurationDummy);
    }

    /// <summary>
    /// Creates a new element on this attribute system with the specified power up value.
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="powerUpDefinition">The power up definition.</param>
    /// <returns>The added element.</returns>
    public static IElement CreateChanceElement(this IAttributeSystem attributeSystem, PowerUpDefinitionValue powerUpDefinition)
    {
        return attributeSystem.CreateElement(powerUpDefinition, ChanceDummy);
    }

    /// <summary>
    /// Creates a new element on this attribute system with the specified power up value.
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="powerUpDefinition">The power up definition.</param>
    /// <returns>The added element.</returns>
    public static IElement CreateElement(this IAttributeSystem attributeSystem, PowerUpDefinition powerUpDefinition)
    {
        var value = powerUpDefinition.Boost ?? throw Error.NotInitializedProperty(powerUpDefinition, nameof(powerUpDefinition.Boost));
        var targetDefinition = powerUpDefinition.TargetAttribute ?? throw Error.NotInitializedProperty(powerUpDefinition, nameof(powerUpDefinition.TargetAttribute));
        return attributeSystem.CreateElement(value, targetDefinition);
    }

    /// <summary>
    /// Creates a new element on this attribute system with the specified power up value.
    /// </summary>
    /// <param name="attributeSystem">The attribute system.</param>
    /// <param name="value">The value.</param>
    /// <param name="targetDefinition">The attribute.</param>
    /// <returns>The added element.</returns>
    public static IElement CreateElement(this IAttributeSystem attributeSystem, PowerUpDefinitionValue value, AttributeDefinition targetDefinition)
    {
        var relations = value.RelatedValues;
        var result = value.ConstantValue;
        if (relations?.Any() ?? false)
        {
            // It must not listen to the attributes before the effect is active, and has to let go of them afterwards:
            // most of these elements are made for a single cast.
            return new ComposedElement(
                targetDefinition,
                result?.AggregateType ?? AggregateType.AddRaw,
                value.MaximumValue,
                result,
                relations.Select(r => (
                    (IElement)attributeSystem.GetOrCreateAttribute(r.InputAttribute ?? throw new InvalidOperationException($"InputAttribute value not set for AttributeRelationship {r.GetId()}.")),
                    r.GetOperandElement(attributeSystem),
                    r.InputOperator)));
        }

        if (result is null)
        {
            throw new ArgumentException($"The passed {nameof(PowerUpDefinitionValue)} doesn't have a constant value or related values.", nameof(value));
        }

        return result;
    }
}