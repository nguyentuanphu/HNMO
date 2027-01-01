// <copyright file="ActivityLogSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

using HNMO.GameLogic.PlugIns;

/// <summary>Host settings controlling <see cref="ActivityLogService"/> and the optional public item trail.</summary>
public sealed class ActivityLogSettings
{
    /// <summary>Signed policy switch key checked on <see cref="Limits.IHubFeatureGate"/> before enabling the public item trail.</summary>
    public const string PublicItemTrailPolicyFeatureKey = "public_item_trail";

    /// <summary>Minimum allowed valuable upgrade level.</summary>
    public const int MinAllowedUpgradeLevel = 1;

    /// <summary>Maximum allowed valuable upgrade level.</summary>
    public const int MaxAllowedUpgradeLevel = 15;

    /// <summary>Default minimum valuable upgrade level.</summary>
    public const int DefaultMinUpgradeLevel = 7;

    /// <summary>Minimum allowed active retention window in days.</summary>
    public const int MinAllowedRetentionDays = 1;

    /// <summary>Maximum allowed active retention window in days.</summary>
    public const int MaxAllowedRetentionDays = 3_650;

    /// <summary>Default active retention window in days.</summary>
    public const int DefaultRetentionDays = 30;

    /// <summary>Minimum allowed public item trail retention window in days.</summary>
    public const int MinPublicItemTrailRetentionDays = 1;

    /// <summary>Maximum allowed public item trail retention window in days.</summary>
    public const int MaxPublicItemTrailRetentionDays = 30;

    /// <summary>Default public item trail retention window in days.</summary>
    public const int DefaultPublicItemTrailRetentionDays = 7;

    /// <summary>Default active storage key.</summary>
    public const string DefaultStorageKey = "activityLog";

    /// <summary>Gets or sets a value indicating whether activity logging is enabled. Defaults to <c>true</c>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether floor drops and pickups are filtered to valuable items only. Defaults to <c>true</c>.</summary>
    public bool OnlyValuableFloorDropsAndPickups { get; set; } = true;

    /// <summary>Gets or sets the minimum upgrade level treated as valuable (<c>1..15</c>, default <c>7</c>).</summary>
    public int MinValuableUpgradeLevel { get; set; } = DefaultMinUpgradeLevel;

    /// <summary>Gets or sets the active retention window in days (<c>1..3,650</c>, default <c>30</c>).</summary>
    public int ActiveRetentionDays { get; set; } = DefaultRetentionDays;

    /// <summary>Gets or sets the shared storage key for active activity log rows.</summary>
    public string StorageKey { get; set; } = DefaultStorageKey;

    /// <summary>Gets or sets the state file name used by <see cref="HnmoStateStoreActivityLogPersistence"/>.</summary>
    public string StateFileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets or sets a value indicating whether the host enables the public item trail for this season. Defaults to <c>false</c>.</summary>
    public bool IsPublicItemTrailEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the public item trail masks character names and ignores character filters.</summary>
    public bool PublicItemTrailMaskCharacters { get; set; }

    /// <summary>Gets or sets the public item trail retention window in days (<c>1..30</c>, default <c>7</c>).</summary>
    public int PublicItemTrailRetentionDays { get; set; } = DefaultPublicItemTrailRetentionDays;

    /// <summary>Gets or sets the optional time zone ID for interpreting public item trail calendar dates. Empty uses host <see cref="TimeZoneInfo.Local"/>.</summary>
    public string? PublicItemTrailTimeZoneId { get; set; }

    /// <summary>Gets or sets the optional host time zone identifier used for admin display and date filtering. Defaults to <see cref="TimeZoneInfo.Local"/>.</summary>
    public string? TimeZoneId { get; set; }

    /// <summary>Gets the clamped minimum valuable upgrade level (<c>1..15</c>).</summary>
    public int EffectiveMinValuableUpgradeLevel => Math.Clamp(this.MinValuableUpgradeLevel, MinAllowedUpgradeLevel, MaxAllowedUpgradeLevel);

    /// <summary>Gets the clamped active retention window in days (<c>1..3,650</c>).</summary>
    public int EffectiveActiveRetentionDays => Math.Clamp(this.ActiveRetentionDays, MinAllowedRetentionDays, MaxAllowedRetentionDays);

    /// <summary>Gets the clamped public item trail retention window in days (<c>1..30</c>).</summary>
    public int EffectivePublicItemTrailRetentionDays => Math.Clamp(this.PublicItemTrailRetentionDays, MinPublicItemTrailRetentionDays, MaxPublicItemTrailRetentionDays);

    /// <summary>Resolves the configured time zone, falling back to the host's <see cref="TimeZoneInfo.Local"/>.</summary>
    /// <param name="timeZoneId">The optional IANA or system time zone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Local;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
        }
#pragma warning disable CA1031 // Unknown configured timezone safely falls back to host local time.
        catch (Exception)
#pragma warning restore CA1031
        {
            return TimeZoneInfo.Local;
        }
    }

    /// <summary>Gets the archive storage key derived from a given active storage key.</summary>
    /// <param name="storageKey">The active storage key.</param>
    /// <returns>The archive storage key.</returns>
    public static string GetArchiveStorageKey(string storageKey)
        => string.IsNullOrWhiteSpace(storageKey) ? DefaultStorageKey + ":archive" : storageKey.Trim() + ":archive";

    /// <summary>Resolves the configured host time zone, defaulting to <see cref="TimeZoneInfo.Local"/>.</summary>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public TimeZoneInfo ResolveHostTimeZone()
    {
        if (string.IsNullOrWhiteSpace(this.TimeZoneId))
        {
            return TimeZoneInfo.Local;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(this.TimeZoneId.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Local;
        }
    }
}
