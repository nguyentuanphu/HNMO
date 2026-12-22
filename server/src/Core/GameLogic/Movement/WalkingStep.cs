// <copyright file="WalkingStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>
/// One step of a walk.
/// </summary>
/// <param name="From">The tile where the step starts.</param>
/// <param name="To">The tile where the step ends.</param>
/// <param name="Direction">The direction.</param>
public readonly record struct WalkingStep(Point From, Point To, Direction Direction);
