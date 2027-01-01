// <copyright file="DismantleResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

/// <summary>Outcome of a dismantle preview or confirm request.</summary>
/// <param name="Success">True when the item was dismantled and saved.</param>
/// <param name="NeedsConfirmation">True on the first call when a 15-second confirmation preview is returned.</param>
/// <param name="ErrorCode">Machine-readable refusal code, or empty on success/preview.</param>
/// <param name="MessageEn">English user-facing status message.</param>
/// <param name="MessageVi">Vietnamese user-facing status message.</param>
/// <param name="Preview">Reward preview on preview or success.</param>
public sealed record DismantleResult(
    bool Success,
    bool NeedsConfirmation,
    string ErrorCode,
    string MessageEn,
    string MessageVi,
    DismantleRewardPreview? Preview);
