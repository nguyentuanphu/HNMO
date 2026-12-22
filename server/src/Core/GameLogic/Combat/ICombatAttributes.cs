// <copyright file="ICombatAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Looks up the current values of attributes.
/// </summary>
public interface ICombatAttributes
{
    /// <summary>Gets the current value of an attribute; 0 if there is none.</summary>
    /// <param name="attribute">The attribute.</param>
    float this[CombatAttribute attribute] { get; }
}
