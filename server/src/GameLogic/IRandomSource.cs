// <copyright file="IRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// HNMO-owned abstraction for deterministic or non-deterministic gameplay random number generation.
/// Matches the complete surface exposed by <see cref="Rand"/> and extends <see cref="IRandomizer"/>
/// so implementations can be passed directly to existing consumers.
/// </summary>
public interface IRandomSource : IRandomizer
{
}
