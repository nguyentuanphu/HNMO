// <copyright file="PowerUpEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;

/// <summary>
/// The effect of an option: a constant and values which depend on other attributes, for one attribute.
/// </summary>
/// <param name="Target">The attribute.</param>
/// <param name="Constant">The constant.</param>
/// <param name="AggregateType">How the constant and the related values are added.</param>
public sealed record PowerUpEffect(AttributeDefinition Target, float Constant, AggregateType AggregateType = AggregateType.AddRaw)
{
    /// <summary>Gets the values which depend on other attributes.</summary>
    public IReadOnlyList<AttributeRelationship> RelatedValues { get; init; } = [];
}
