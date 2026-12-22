// <copyright file="RequirementReduction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An option of an item which lowers a requirement.
/// </summary>
/// <param name="Kind">The requirement.</param>
/// <param name="LevelValue">The reduction for the level of the option, if there is one.</param>
/// <param name="OwnValue">The reduction of the option itself, for levels without their own.</param>
public sealed record RequirementReduction(ItemRequirementKind Kind, float? LevelValue, float? OwnValue = null);
