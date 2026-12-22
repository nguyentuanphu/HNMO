// <copyright file="CombatAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The values of an attribute system, as the formulas of a fight read them.
/// </summary>
/// <param name="attributes">The attribute system.</param>
public sealed class CombatAttributes(IAttributeSystem attributes) : ICombatAttributes
{
    private static readonly AttributeDefinition[] Definitions = Enum.GetValues<CombatAttribute>()
        .Select(x => (AttributeDefinition)typeof(Stats).GetProperty(x.ToString())!.GetValue(null)!)
        .ToArray();

    /// <inheritdoc />
    public float this[CombatAttribute attribute] => attributes.GetValueOfAttribute(GetDefinition(attribute));

    /// <summary>Gets the attribute which belongs to a value of the formulas. Both have the same name.</summary>
    /// <param name="attribute">The value.</param>
    /// <returns>The attribute.</returns>
    public static AttributeDefinition GetDefinition(CombatAttribute attribute) => Definitions[(int)attribute];
}
