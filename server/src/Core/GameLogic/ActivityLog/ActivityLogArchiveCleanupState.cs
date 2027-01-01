// <copyright file="ActivityLogArchiveCleanupState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>
/// Tracks admin archived-row cleanup preview state and confirmation gating.
/// Changing the threshold day count immediately clears any previous preview and confirmation text.
/// </summary>
public sealed class ActivityLogArchiveCleanupState
{
    /// <summary>Default archive cleanup threshold in days.</summary>
    public const int DefaultThresholdDays = 90;

    /// <summary>Explicit English confirmation word required to execute archived cleanup.</summary>
    public const string ConfirmWordEn = "DELETE";

    /// <summary>Explicit Vietnamese confirmation word (ASCII) required to execute archived cleanup.</summary>
    public const string ConfirmWordVi = "XOA";

    /// <summary>Explicit Vietnamese confirmation word (with diacritic) accepted for archived cleanup.</summary>
    public const string ConfirmWordViAccented = "XÓA";

    /// <summary>Gets the currently selected archive cleanup threshold in days (<c>1..3,650</c>, default <c>90</c>).</summary>
    public int ThresholdDays { get; private set; } = DefaultThresholdDays;

    /// <summary>Gets the previewed count of archived rows older than <see cref="ThresholdDays"/>, or <c>null</c> if not previewed.</summary>
    public int? PreviewedCount { get; private set; }

    /// <summary>Gets the UTC cutoff computed during preview, if any.</summary>
    public DateTime? PreviewCutoffUtc { get; private set; }

    /// <summary>Gets or sets the admin-typed confirmation text.</summary>
    public string? ConfirmationText { get; set; }

    /// <summary>Gets a value indicating whether an active preview is ready.</summary>
    public bool HasPreview => this.PreviewedCount.HasValue && this.PreviewCutoffUtc.HasValue;

    /// <summary>Checks whether <paramref name="text"/> matches the explicit English or Vietnamese confirmation word.</summary>
    /// <param name="text">The typed confirmation text.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsConfirmationWordMatch(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        return string.Equals(trimmed, ConfirmWordEn, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, ConfirmWordVi, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, ConfirmWordViAccented, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Updates the day threshold, clamping to <c>1..3,650</c>. Clears any previous preview and confirmation when the effective threshold changes.</summary>
    /// <param name="days">The requested threshold in days.</param>
    /// <returns><c>true</c> if the effective threshold changed and cleared previous state; otherwise <c>false</c>.</returns>
    public bool SetThresholdDays(int days)
    {
        var clamped = Math.Clamp(days, ActivityLogSettings.MinAllowedRetentionDays, ActivityLogSettings.MaxAllowedRetentionDays);
        if (clamped == this.ThresholdDays)
        {
            return false;
        }

        this.ThresholdDays = clamped;
        this.ResetPreviewAndConfirmation();
        return true;
    }

    /// <summary>Records a new preview for the current threshold.</summary>
    /// <param name="count">The count of archived rows older than the cutoff.</param>
    /// <param name="cutoffUtc">The UTC cutoff timestamp.</param>
    public void RecordPreview(int count, DateTime cutoffUtc)
    {
        this.PreviewedCount = Math.Max(0, count);
        this.PreviewCutoffUtc = cutoffUtc;
    }

    /// <summary>Returns whether cleanup execution is currently unlocked by both an active preview and the explicit confirmation word.</summary>
    /// <param name="confirmationText">Optional confirmation text override; defaults to <see cref="ConfirmationText"/>.</param>
    /// <returns><c>true</c> if cleanup may proceed; otherwise <c>false</c>.</returns>
    public bool CanExecute(string? confirmationText = null)
        => this.HasPreview && IsConfirmationWordMatch(confirmationText ?? this.ConfirmationText);

    /// <summary>Clears any cached preview and confirmation text.</summary>
    public void ResetPreviewAndConfirmation()
    {
        this.PreviewedCount = null;
        this.PreviewCutoffUtc = null;
        this.ConfirmationText = null;
    }
}
