// <copyright file="HolidayGiftDropRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

using System.Globalization;

/// <summary>Configures one holiday gift drop rule evaluated in order on regular monster kills.</summary>
public sealed class HolidayGiftDropRule
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Gets or sets the gift key from <see cref="HolidayGiftCatalog"/>.</summary>
    public string GiftKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this rule is enabled (OFF by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the drop chance percentage (default 1%, clamped to 0..100 at evaluation time).</summary>
    public double DropChancePercent { get; set; } = 1.0;

    /// <summary>Gets or sets the optional allowed map numbers (empty = all maps).</summary>
    public List<short> AllowedMapNumbers { get; set; } = [];

    /// <summary>Gets or sets the optional inclusive start calendar date (<c>yyyy-MM-dd</c>) in the host time zone.</summary>
    public string? StartDate { get; set; }

    /// <summary>Gets or sets the optional inclusive end calendar date (<c>yyyy-MM-dd</c>) in the host time zone.</summary>
    public string? EndDate { get; set; }

    /// <summary>Gets the English validation message explaining why this rule is disabled, or empty when valid.</summary>
    public string ValidationReasonEn => this.Validate(out var en, out _) ? string.Empty : en;

    /// <summary>Gets the Vietnamese validation message explaining why this rule is disabled, or empty when valid.</summary>
    public string ValidationReasonVi => this.Validate(out _, out var vi) ? string.Empty : vi;

    /// <summary>Gets the drop chance clamped into <c>0..100</c>.</summary>
    /// <returns>The clamped drop percentage.</returns>
    public double GetClampedDropChancePercent()
        => double.IsNaN(this.DropChancePercent) ? 0.0 : Math.Clamp(this.DropChancePercent, 0.0, 100.0);

    /// <summary>Validates the gift key and optional date window, returning EN/VI reasons when the rule must stay disabled.</summary>
    /// <param name="reasonEn">The English validation error when invalid; empty otherwise.</param>
    /// <param name="reasonVi">The Vietnamese validation error when invalid; empty otherwise.</param>
    /// <returns><c>true</c> if valid; <c>false</c> if the rule must be disabled.</returns>
    public bool Validate(out string reasonEn, out string reasonVi)
        => this.TryParseDateWindow(out _, out _, out reasonEn, out reasonVi);

    /// <summary>Evaluates whether this rule is active on <paramref name="localDate"/> in the host time zone.</summary>
    /// <param name="localDate">The current calendar date in the host time zone.</param>
    /// <returns><c>true</c> if enabled, valid, and within the inclusive date window.</returns>
    public bool IsActiveOn(DateOnly localDate)
    {
        if (!this.Enabled)
        {
            return false;
        }

        if (!this.TryParseDateWindow(out var start, out var end, out _, out _))
        {
            return false;
        }

        if (start.HasValue && localDate < start.Value)
        {
            return false;
        }

        if (end.HasValue && localDate > end.Value)
        {
            return false;
        }

        return true;
    }

    /// <summary>Builds the displayable status record for settings pages and diagnostics.</summary>
    /// <returns>The evaluated status record.</returns>
    public HolidayGiftRuleStatus GetStatus()
    {
        var isValid = this.Validate(out var reasonEn, out var reasonVi);
        var clamped = this.GetClampedDropChancePercent();
        if (!isValid)
        {
            return new(this.GiftKey, this.Enabled, false, clamped, reasonEn, reasonVi);
        }

        return new(this.GiftKey, this.Enabled, this.Enabled, clamped, string.Empty, string.Empty);
    }

    private bool TryParseDateWindow(out DateOnly? start, out DateOnly? end, out string reasonEn, out string reasonVi)
    {
        start = null;
        end = null;

        if (!string.IsNullOrWhiteSpace(this.StartDate))
        {
            var rawStart = this.StartDate.Trim();
            if (!DateOnly.TryParseExact(rawStart, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedStart))
            {
                reasonEn = $"Rule disabled: invalid StartDate '{rawStart}' (expected yyyy-MM-dd).";
                reasonVi = $"Quy tắc đang tắt: StartDate '{rawStart}' không hợp lệ (cần yyyy-MM-dd).";
                return false;
            }

            start = parsedStart;
        }

        if (!string.IsNullOrWhiteSpace(this.EndDate))
        {
            var rawEnd = this.EndDate.Trim();
            if (!DateOnly.TryParseExact(rawEnd, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedEnd))
            {
                reasonEn = $"Rule disabled: invalid EndDate '{rawEnd}' (expected yyyy-MM-dd).";
                reasonVi = $"Quy tắc đang tắt: EndDate '{rawEnd}' không hợp lệ (cần yyyy-MM-dd).";
                return false;
            }

            end = parsedEnd;
        }

        if (start.HasValue && end.HasValue && start.Value > end.Value)
        {
            reasonEn = $"Rule disabled: StartDate '{start.Value:yyyy-MM-dd}' is after EndDate '{end.Value:yyyy-MM-dd}'.";
            reasonVi = $"Quy tắc đang tắt: StartDate '{start.Value:yyyy-MM-dd}' lớn hơn EndDate '{end.Value:yyyy-MM-dd}'.";
            return false;
        }

        reasonEn = string.Empty;
        reasonVi = string.Empty;
        return true;
    }
}
