// <copyright file="PlannedRestartResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Result of executing a planned update/restart notice.</summary>
/// <param name="SentNotice">True when a bilingual countdown or immediate notice was broadcast.</param>
/// <param name="Immediate">True when minutes was 0.</param>
/// <param name="SavedAllPlayers">True when save-all was requested and every player saved successfully.</param>
/// <param name="NoticeEn">Broadcast English notice text, or empty if omitted.</param>
/// <param name="NoticeVi">Broadcast Vietnamese notice text, or empty if omitted.</param>
/// <param name="AbortedForSaveFailure">True when saving one or more players failed, holding the restart open.</param>
/// <param name="FailedPlayers">Names of players whose save failed (empty on success).</param>
/// <param name="RestartRequested">True when realm restart was triggered after save and disconnect.</param>
/// <param name="BannerCleared">True when the restart notice banner was cleared for the restarted baseline.</param>
/// <param name="Cancelled">True when the planned restart countdown was cancelled by the host before stopping.</param>
public sealed record PlannedRestartResult(
    bool SentNotice,
    bool Immediate,
    bool SavedAllPlayers,
    string NoticeEn,
    string NoticeVi,
    bool AbortedForSaveFailure = false,
    IReadOnlyList<string>? FailedPlayers = null,
    bool RestartRequested = false,
    bool BannerCleared = false,
    bool Cancelled = false);
