// <copyright file="HolidayGiftsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

/// <summary>Configuration for <see cref="HolidayGiftsPlugIn"/>.</summary>
public sealed class HolidayGiftsConfiguration
{
    /// <summary>Gets or sets a value indicating whether holiday gift drops are enabled (OFF by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the IANA or Windows time zone ID used to evaluate inclusive date windows (uses <see cref="TimeZoneInfo.Local"/> when empty).</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary>Gets or sets the ordered list of holiday gift drop rules (all disabled by default).</summary>
    public List<HolidayGiftDropRule> Rules { get; set; } = [];

    /// <summary>Gets a value indicating whether any configured rule has an unparseable or inverted date window.</summary>
    public bool HasInvalidRules => this.Rules.Any(r => !r.Validate(out _, out _));

    /// <summary>Gets the English validation summary describing any rules disabled due to invalid dates.</summary>
    public string ValidationSummaryEn => string.Join(" ", this.Rules.Select(r => r.ValidationReasonEn).Where(s => s.Length > 0));

    /// <summary>Gets the Vietnamese validation summary describing any rules disabled due to invalid dates.</summary>
    public string ValidationSummaryVi => string.Join(" ", this.Rules.Select(r => r.ValidationReasonVi).Where(s => s.Length > 0));

    /// <summary>Evaluates every configured rule's effective status and validation messages for settings pages.</summary>
    /// <returns>Per-rule status snapshot.</returns>
    public IReadOnlyList<HolidayGiftRuleStatus> GetRuleStatuses()
        => this.Rules.Select(r => r.GetStatus()).ToArray();
}
