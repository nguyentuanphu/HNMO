// <copyright file="LevelingState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of a character which gained experience changes or depends on.
/// </summary>
/// <param name="Level">The normal level.</param>
/// <param name="Experience">The normal experience.</param>
/// <param name="MasterLevel">The master level.</param>
/// <param name="MasterExperience">The master experience.</param>
/// <param name="IsMasterClass">Whether the class of the character is a master class.</param>
/// <param name="PointsPerLevelUp">The points for each normal level. Only whole points are given.</param>
/// <param name="MasterPointsPerLevelUp">The points for each master level. Only whole points are given.</param>
public sealed record LevelingState(
    int Level,
    long Experience,
    int MasterLevel,
    long MasterExperience,
    bool IsMasterClass,
    float PointsPerLevelUp,
    float MasterPointsPerLevelUp);
