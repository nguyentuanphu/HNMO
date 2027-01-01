// <copyright file="SetupDifficultyPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Difficulty preset dropdown choices in the setup wizard.</summary>
public enum SetupDifficultyPreset
{
    /// <summary>Keep existing rates unchanged.</summary>
    KeepAsIs = 0,

    /// <summary>Easy difficulty preset.</summary>
    Easy = 1,

    /// <summary>Medium difficulty preset.</summary>
    Medium = 2,

    /// <summary>Hard difficulty preset.</summary>
    Hard = 3,
}
