// <copyright file="SetupPresetDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Decision produced when saving a difficulty preset choice in Step 2.</summary>
/// <param name="AppliedOrQueued">True when the preset was applied or queued as a pending choice.</param>
/// <param name="RequiresConfirmation">True in full 5-step mode when real characters exist and confirmation was not given.</param>
/// <param name="SkipReason">Recorded skip reason when skipped automatically in 3-step mode.</param>
/// <param name="NextDropdownValue">Always <see cref="SetupDifficultyPreset.KeepAsIs"/> after saving so later saves never re-apply.</param>
public sealed record SetupPresetDecision(
    bool AppliedOrQueued,
    bool RequiresConfirmation,
    string? SkipReason,
    SetupDifficultyPreset NextDropdownValue);
