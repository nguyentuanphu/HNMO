// <copyright file="ItemRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A stored requirement of a kind of item, from which the requirement of a single item is calculated.
/// </summary>
/// <param name="Kind">What is required.</param>
/// <param name="Value">The stored value.</param>
/// <param name="MinimumItemLevel">The item level below which the value counts as 0.</param>
public sealed record ItemRequirement(ItemRequirementKind Kind, int Value, int MinimumItemLevel = 0);
