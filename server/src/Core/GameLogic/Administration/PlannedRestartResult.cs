// <copyright file="PlannedRestartResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Outcome of executing a planned update or restart notice.</summary>
/// <param name="SentNotice">True when a countdown/immediate notice was broadcast.</param>
/// <param name="Immediate">True when minutes left was 0.</param>
/// <param name="SavedAllPlayers">True when online players were saved prior to disconnect.</param>
/// <param name="NoticeEn">English broadcast message (empty when no notice requested).</param>
/// <param name="NoticeVi">Vietnamese broadcast message (empty when no notice requested).</param>
public sealed record PlannedRestartResult(
    bool SentNotice,
    bool Immediate,
    bool SavedAllPlayers,
    string NoticeEn,
    string NoticeVi);
