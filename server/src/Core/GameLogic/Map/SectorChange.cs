// <copyright file="SectorChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The difference between the observed sectors before and after a move.
/// </summary>
/// <param name="Leaving">The sectors which are not observed anymore.</param>
/// <param name="Staying">The sectors which are still observed.</param>
/// <param name="Entering">The sectors which are observed from now on.</param>
public sealed record SectorChange(IReadOnlyList<int> Leaving, IReadOnlyList<int> Staying, IReadOnlyList<int> Entering);
