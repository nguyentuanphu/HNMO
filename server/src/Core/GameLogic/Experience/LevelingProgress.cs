// <copyright file="LevelingProgress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Views.Character;

/// <summary>
/// The result of gained experience.
/// </summary>
/// <param name="Type">The kind of the experience, or why there was none.</param>
/// <param name="State">The new state of the character.</param>
/// <param name="AddedExperience">The experience which was added.</param>
/// <param name="DiscardedExperience">The experience which was lost.</param>
/// <param name="GainedLevels">The number of gained normal or master levels, depending on the kind of the experience.</param>
/// <param name="GainedPoints">The number of gained normal or master points, depending on the kind of the experience.</param>
public sealed record LevelingProgress(
    ExperienceType Type,
    LevelingState State,
    long AddedExperience,
    long DiscardedExperience,
    int GainedLevels,
    int GainedPoints)
{
    /// <summary>Gets a value indicating whether HP, MP, SD and AG are filled up to their maximum.</summary>
    public bool RefillsVitals => this.GainedLevels > 0;
}
