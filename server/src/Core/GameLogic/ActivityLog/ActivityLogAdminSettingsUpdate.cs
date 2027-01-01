// <copyright file="ActivityLogAdminSettingsUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Host-editable activity log settings submitted by an administrator.</summary>
public sealed record ActivityLogAdminSettingsUpdate
{
    /// <summary>Gets a value indicating whether activity logging is enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Gets a value indicating whether floor drops and pickups are filtered to valuable items only.</summary>
    public bool OnlyValuableFloorDropsAndPickups { get; init; } = true;

    /// <summary>Gets the minimum valuable upgrade level (<c>1..15</c>, default <c>7</c>).</summary>
    public int MinValuableUpgradeLevel { get; init; } = ActivityLogSettings.DefaultMinUpgradeLevel;

    /// <summary>Gets the active retention days before archival (<c>1..3,650</c>, default <c>30</c>).</summary>
    public int ActiveRetentionDays { get; init; } = ActivityLogSettings.DefaultRetentionDays;

    /// <summary>Gets the optional host time zone identifier (<c>null</c> defaults to <see cref="TimeZoneInfo.Local"/>).</summary>
    public string? TimeZoneId { get; init; }
}
