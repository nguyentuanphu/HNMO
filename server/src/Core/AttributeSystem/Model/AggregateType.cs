// <copyright file="AggregateType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Defines how an element contributes to a composable attribute.
/// </summary>
/// <remarks>
/// Numeric ordinals are persisted in database columns and must never be renumbered.
/// </remarks>
public enum AggregateType
{
    /// <summary>
    /// Adds to the raw base sum before multiplication.
    /// </summary>
    AddRaw = 0,

    /// <summary>
    /// Multiplies the combined raw value sequentially.
    /// </summary>
    Multiplicate = 1,

    /// <summary>
    /// Adds to the final total after multiplication.
    /// </summary>
    AddFinal = 2,

    /// <summary>
    /// Contributes the highest value among all maximum-typed elements to the raw total.
    /// </summary>
    Maximum = 3,
}
