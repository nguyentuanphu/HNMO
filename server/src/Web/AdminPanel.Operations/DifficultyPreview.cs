// <copyright file="DifficultyPreview.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using HNMO.GameLogic.PlugIns.Difficulty;

/// <summary>What another difficulty would change. Nothing is written yet.</summary>
/// <param name="Before">The difficulty now.</param>
/// <param name="IsActiveBefore">Whether the difficulty is switched on now.</param>
/// <param name="After">The difficulty afterwards.</param>
/// <param name="IsActiveAfter">Whether the difficulty is switched on afterwards.</param>
/// <param name="Changes">What <see cref="PluginWriteOperations.ApplyPanelChangesAsync"/> writes; empty, when all is like this already.</param>
/// <param name="ResetTiers">What changes in the reset tiers.</param>
/// <param name="AreResetsOff">Whether the reset tiers are switched off, so that they have no effect.</param>
/// <param name="KeptTiers">How many tiers stay, although the difficulty would change them back: they were edited since.</param>
/// <param name="KeptRateKeys">Names/keys of rates edited since the preset that stay as they are on Go Back.</param>
public sealed record DifficultyPreview(
    DifficultyConfiguration Before,
    bool IsActiveBefore,
    DifficultyConfiguration After,
    bool IsActiveAfter,
    IReadOnlyList<PanelPlugInChange> Changes,
    IReadOnlyList<ResetTierChange> ResetTiers,
    bool AreResetsOff,
    int KeptTiers,
    IReadOnlyList<string>? KeptRateKeys = null);
