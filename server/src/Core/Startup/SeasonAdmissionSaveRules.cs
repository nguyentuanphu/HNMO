// <copyright file="SeasonAdmissionSaveRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic;

/// <summary>Pure validation rules for saving season enabled/visibility settings.</summary>
public static class SeasonAdmissionSaveRules
{
    /// <summary>Error code returned when a save attempts to disable the last visible enabled season while hidden enabled seasons remain.</summary>
    public const string LastVisibleSeasonErrorCode = "last_visible_season";

    /// <summary>Evaluates whether disabling/changing enabled seasons would leave only hidden enabled seasons active.</summary>
    /// <param name="currentEnabled">Current enabled state per realm.</param>
    /// <param name="currentVisible">Current visibility state per realm.</param>
    /// <param name="proposedEnabled">Proposed enabled state per realm.</param>
    /// <returns>An allowed decision, or a refusal with <see cref="LastVisibleSeasonErrorCode"/> and EN+VI messages.</returns>
    public static SeasonAdmissionSaveDecision EvaluateSave(
        IReadOnlyDictionary<RealmKind, bool> currentEnabled,
        IReadOnlyDictionary<RealmKind, bool> currentVisible,
        IReadOnlyDictionary<RealmKind, bool> proposedEnabled)
    {
        ArgumentNullException.ThrowIfNull(currentEnabled);
        ArgumentNullException.ThrowIfNull(currentVisible);
        ArgumentNullException.ThrowIfNull(proposedEnabled);

        var disablingVisibleEnabled = false;
        var hasRemainingVisibleEnabled = false;
        var hasRemainingHiddenEnabled = false;

        foreach (var (realm, isCurrentlyEnabled) in currentEnabled)
        {
            var isVisible = currentVisible.GetValueOrDefault(realm);
            var isProposedEnabled = proposedEnabled.GetValueOrDefault(realm);

            if (isCurrentlyEnabled && isVisible)
            {
                if (isProposedEnabled)
                {
                    hasRemainingVisibleEnabled = true;
                }
                else
                {
                    disablingVisibleEnabled = true;
                }
            }
            else if (isCurrentlyEnabled && !isVisible && isProposedEnabled)
            {
                hasRemainingHiddenEnabled = true;
            }
        }

        if (disablingVisibleEnabled && !hasRemainingVisibleEnabled && hasRemainingHiddenEnabled)
        {
            var message = "Cannot turn off the last visible enabled season while other enabled seasons stay hidden."
                + Environment.NewLine
                + "Không thể tắt mùa hiển thị đang bật cuối cùng khi các mùa đang bật khác vẫn đang ẩn.";
            return new SeasonAdmissionSaveDecision(false, LastVisibleSeasonErrorCode, message);
        }

        return SeasonAdmissionSaveDecision.Allowed;
    }
}
