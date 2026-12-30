// <copyright file="EngagementAdminSettingsService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Canonical Hub feature identifiers for the <c>1.1.1</c> Engagement Suite.
/// </summary>
public static class EngagementFeatureIds
{
    /// <summary>Parent kill-switch prefix disabling all engagement features atomically.</summary>
    public const string ParentPrefix = "engagement";

    /// <summary>Daily Quests and Free Battle Pass feature ID.</summary>
    public const string DailyQuestsPass = "engagement:daily-quests-pass";

    /// <summary>Offline Personal Store (Off-Store) feature ID.</summary>
    public const string OffStore = "engagement:off-store";

    /// <summary>Automated Weekly Rankings and Gift Box payout feature ID.</summary>
    public const string WeeklyRankings = "engagement:weekly-rankings";
}

/// <summary>
/// Manages per-host Admin Panel configuration for Daily Quests &amp; Free Battle Pass, Off-Store, and Weekly Rankings,
/// strictly gated fail-closed on a valid, unexpired, Ed25519-verified Hub <c>B1</c> policy.
/// </summary>
public sealed class EngagementAdminSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    private static readonly HashSet<string> AllowedTaxCurrencies = new(StringComparer.Ordinal)
    {
        "zen",
        "wcoin_c",
        "wcoin_p",
        "goblin_points",
    };

    private static readonly HashSet<string> AllowedOptOutModes = new(StringComparer.Ordinal)
    {
        "hide_public_name_keep_eligibility",
        "exclude_from_public_and_ranking",
    };

    private static readonly HashSet<string> AllowedGuildPolicies = new(StringComparer.Ordinal)
    {
        "guild_master_gift_box",
        "split_active_members_gift_box",
    };

    private readonly string _settingsFilePath;
    private readonly Func<EffectiveFeaturePolicyState> _policyProvider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="EngagementAdminSettingsService"/> class.
    /// </summary>
    /// <param name="settingsFilePath">Optional local settings JSON path; defaults to <c>save/engagement-admin-settings.json</c>.</param>
    /// <param name="policyProvider">Optional policy provider; defaults to <see cref="HubFeatureGate.Default"/>.</param>
    /// <param name="utcNow">Optional UTC clock override for tests.</param>
    public EngagementAdminSettingsService(
        string? settingsFilePath = null,
        Func<EffectiveFeaturePolicyState>? policyProvider = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsPath()
            : settingsFilePath;
        this._policyProvider = policyProvider ?? (() => HubFeatureGate.Default.CurrentPolicy);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Creates the default singleton instance.
    /// </summary>
    /// <returns>A configured <see cref="EngagementAdminSettingsService"/>.</returns>
    public static EngagementAdminSettingsService CreateDefault() => new();

    /// <summary>
    /// Evaluates whether <paramref name="featureId"/> is explicitly enabled by a valid, unexpired,
    /// Ed25519-verified Hub <c>B1</c> policy with zero matching kill-switch (fail-closed opt-in).
    /// </summary>
    /// <param name="policy">The evaluated Hub policy state.</param>
    /// <param name="featureId">The <c>engagement:*</c> feature identifier.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><c>true</c> only when verified, valid, unexpired, not killed, and explicitly listed in <c>EnabledFeatures</c>.</returns>
    public static bool IsHubFeatureEnabled(
        EffectiveFeaturePolicyState? policy,
        string featureId,
        DateTimeOffset? nowUtc = null)
    {
        if (policy is null
            || policy.Status != FeaturePolicyStatus.Valid
            || !policy.IsVerified
            || string.IsNullOrWhiteSpace(featureId))
        {
            return false;
        }

        var utc = nowUtc ?? DateTimeOffset.UtcNow;
        if (policy.ExpiresAt is { } expiresAt && utc > expiresAt)
        {
            return false;
        }

        if (MatchesKillSwitch(policy.GlobalDisable, featureId)
            || MatchesKillSwitch(policy.DisabledFeatures, featureId))
        {
            return false;
        }

        return policy.EnabledFeatures.Any(
            f => string.Equals(f?.Trim(), featureId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Loads the Admin Panel engagement viewmodel with Hub fail-closed gates applied.
    /// </summary>
    /// <param name="isClassicRealm">Whether the active realm is Classic <c>0.97d</c>.</param>
    /// <param name="legacyBossRankingEnabled">Whether legacy World Boss Ranking is currently enabled.</param>
    /// <returns>The normalized viewmodel.</returns>
    public EngagementAdminViewModel LoadViewModel(bool isClassicRealm = false, bool legacyBossRankingEnabled = false)
    {
        var policy = this._policyProvider();
        var now = this._utcNow();
        var settings = this.LoadSettings();

        return new EngagementAdminViewModel
        {
            DailyQuestsHubEnabled = IsHubFeatureEnabled(policy, EngagementFeatureIds.DailyQuestsPass, now),
            OffStoreHubEnabled = IsHubFeatureEnabled(policy, EngagementFeatureIds.OffStore, now),
            WeeklyRankingsHubEnabled = IsHubFeatureEnabled(policy, EngagementFeatureIds.WeeklyRankings, now),
            IsClassicRealm = isClassicRealm,
            LegacyBossRankingEnabled = legacyBossRankingEnabled,
            Settings = settings,
        };
    }

    /// <summary>
    /// Validates, normalizes, and persists host engagement settings (enforcing free-only pass and tax/range bounds).
    /// </summary>
    /// <param name="settings">The candidate settings.</param>
    /// <returns>The sanitized persisted settings.</returns>
    public EngagementHostSettings SaveSettings(EngagementHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sanitized = Sanitize(settings);

        lock (this._sync)
        {
            var directory = Path.GetDirectoryName(this._settingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(sanitized, JsonOptions);
            File.WriteAllText(this._settingsFilePath, json, Encoding.UTF8);
        }

        return sanitized;
    }

    /// <summary>
    /// Loads persisted host settings or returns safe defaults.
    /// </summary>
    /// <returns>Sanitized <see cref="EngagementHostSettings"/>.</returns>
    public EngagementHostSettings LoadSettings()
    {
        lock (this._sync)
        {
            if (!File.Exists(this._settingsFilePath))
            {
                return Sanitize(new EngagementHostSettings());
            }

            try
            {
                var json = File.ReadAllText(this._settingsFilePath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<EngagementHostSettings>(json, JsonOptions);
                return Sanitize(loaded ?? new EngagementHostSettings());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return Sanitize(new EngagementHostSettings());
            }
        }
    }

    private static bool MatchesKillSwitch(IReadOnlyList<string>? list, string featureId)
    {
        if (list is null || list.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i]?.Trim();
            if (string.IsNullOrEmpty(item))
            {
                continue;
            }

            if (string.Equals(item, EngagementFeatureIds.ParentPrefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item, featureId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static EngagementHostSettings Sanitize(EngagementHostSettings source)
    {
        var dq = source.DailyQuests ?? new DailyQuestsPassSettings();
        var os = source.OffStore ?? new OffStoreSettings();
        var wr = source.WeeklyRankings ?? new WeeklyRankingsSettings();

        return new EngagementHostSettings
        {
            DailyQuests = new DailyQuestsPassSettings
            {
                HostEnabled = dq.HostEnabled,
                PaidTrackEnabled = false,
                ResetTimeZoneId = "Australia/Sydney",
                ResetHourLocal = 0,
                SeasonKey = string.IsNullOrWhiteSpace(dq.SeasonKey) ? "s1" : dq.SeasonKey.Trim(),
                DurationDays = Math.Clamp(dq.DurationDays, 7, 180),
            },
            OffStore = new OffStoreSettings
            {
                HostEnabled = os.HostEnabled,
                SafeZoneOnly = true,
                MarketTaxPercent = Math.Clamp(os.MarketTaxPercent, 0, 15),
                TaxCurrency = AllowedTaxCurrencies.Contains(os.TaxCurrency) ? os.TaxCurrency : "zen",
                MaxDurationHours = Math.Clamp(os.MaxDurationHours, 1, 168),
                MaxStoresPerAccount = Math.Clamp(os.MaxStoresPerAccount, 1, 5),
            },
            WeeklyRankings = new WeeklyRankingsSettings
            {
                HostEnabled = wr.HostEnabled,
                ResetDayOfWeek = "Sunday",
                ResetHour = 23,
                ResetMinute = 59,
                TimeZoneId = "Australia/Sydney",
                TopResetEnabled = wr.TopResetEnabled,
                TopPkEnabled = wr.TopPkEnabled,
                TopBossEnabled = wr.TopBossEnabled,
                TopGuildEnabled = wr.TopGuildEnabled,
                OptOutMode = AllowedOptOutModes.Contains(wr.OptOutMode)
                    ? wr.OptOutMode
                    : "hide_public_name_keep_eligibility",
                GuildRewardRecipientPolicy = AllowedGuildPolicies.Contains(wr.GuildRewardRecipientPolicy)
                    ? wr.GuildRewardRecipientPolicy
                    : "guild_master_gift_box",
            },
        };
    }

    private static string ResolveDefaultSettingsPath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile)
            ? Path.GetDirectoryName(stateFile)
            : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "engagement-admin-settings.json");
    }

    /// <summary>Admin Panel viewmodel for the 3 Hub-toggled engagement features.</summary>
    public sealed class EngagementAdminViewModel
    {
        /// <summary>Gets or sets a value indicating whether Hub policy enables Daily Quests &amp; Free Battle Pass.</summary>
        public bool DailyQuestsHubEnabled { get; set; }

        /// <summary>Gets or sets a value indicating whether Hub policy enables Off-Store.</summary>
        public bool OffStoreHubEnabled { get; set; }

        /// <summary>Gets or sets a value indicating whether Hub policy enables Weekly Rankings.</summary>
        public bool WeeklyRankingsHubEnabled { get; set; }

        /// <summary>Gets a value indicating whether at least one engagement feature is enabled by the Hub.</summary>
        public bool AnyHubEnabled => this.DailyQuestsHubEnabled || this.OffStoreHubEnabled || this.WeeklyRankingsHubEnabled;

        /// <summary>Gets or sets a value indicating whether the active realm is Classic <c>0.97d</c>.</summary>
        public bool IsClassicRealm { get; set; }

        /// <summary>Gets or sets a value indicating whether legacy World Boss Ranking is enabled.</summary>
        public bool LegacyBossRankingEnabled { get; set; }

        /// <summary>Gets a value indicating whether both legacy boss ranking and new weekly ranking are enabled.</summary>
        public bool HasLegacyBossRankingConflict =>
            this.WeeklyRankingsHubEnabled && this.Settings.WeeklyRankings.HostEnabled && this.LegacyBossRankingEnabled;

        /// <summary>Gets or sets the host-side settings.</summary>
        public EngagementHostSettings Settings { get; set; } = new();
    }

    /// <summary>Persisted host-side engagement settings.</summary>
    public sealed class EngagementHostSettings
    {
        /// <summary>Gets or sets the Daily Quests &amp; Free Battle Pass settings.</summary>
        [JsonPropertyName("dailyQuests")]
        public DailyQuestsPassSettings DailyQuests { get; set; } = new();

        /// <summary>Gets or sets the Off-Store settings.</summary>
        [JsonPropertyName("offStore")]
        public OffStoreSettings OffStore { get; set; } = new();

        /// <summary>Gets or sets the Weekly Rankings settings.</summary>
        [JsonPropertyName("weeklyRankings")]
        public WeeklyRankingsSettings WeeklyRankings { get; set; } = new();
    }

    /// <summary>Settings for Daily Quests &amp; Free Battle Pass (<c>engagement:daily-quests-pass</c>).</summary>
    public sealed class DailyQuestsPassSettings
    {
        /// <summary>Gets or sets whether the host enabled this feature.</summary>
        [JsonPropertyName("hostEnabled")]
        public bool HostEnabled { get; set; }

        /// <summary>Gets or sets whether a paid track is enabled (always <c>false</c>).</summary>
        [JsonPropertyName("paidTrackEnabled")]
        public bool PaidTrackEnabled { get; set; }

        /// <summary>Gets or sets the reset timezone (locked to <c>Australia/Sydney</c>).</summary>
        [JsonPropertyName("resetTimeZoneId")]
        public string ResetTimeZoneId { get; set; } = "Australia/Sydney";

        /// <summary>Gets or sets the local reset hour (locked to <c>0</c>).</summary>
        [JsonPropertyName("resetHourLocal")]
        public int ResetHourLocal { get; set; }

        /// <summary>Gets or sets the pass season key.</summary>
        [JsonPropertyName("seasonKey")]
        public string SeasonKey { get; set; } = "s1";

        /// <summary>Gets or sets the season duration in days (<c>7..180</c>).</summary>
        [JsonPropertyName("durationDays")]
        public int DurationDays { get; set; } = 30;
    }

    /// <summary>Settings for Off-Store (<c>engagement:off-store</c>).</summary>
    public sealed class OffStoreSettings
    {
        /// <summary>Gets or sets whether the host enabled Off-Store.</summary>
        [JsonPropertyName("hostEnabled")]
        public bool HostEnabled { get; set; }

        /// <summary>Gets or sets whether safezone-only enforcement is enabled (always <c>true</c>).</summary>
        [JsonPropertyName("safeZoneOnly")]
        public bool SafeZoneOnly { get; set; } = true;

        /// <summary>Gets or sets the Off-Store market tax percentage (<c>0..15</c>).</summary>
        [JsonPropertyName("marketTaxPercent")]
        public int MarketTaxPercent { get; set; } = 5;

        /// <summary>Gets or sets the tax currency (<c>zen</c>, <c>wcoin_c</c>, <c>wcoin_p</c>, or <c>goblin_points</c>).</summary>
        [JsonPropertyName("taxCurrency")]
        public string TaxCurrency { get; set; } = "zen";

        /// <summary>Gets or sets the maximum Off-Store duration in hours (<c>1..168</c>).</summary>
        [JsonPropertyName("maxDurationHours")]
        public int MaxDurationHours { get; set; } = 24;

        /// <summary>Gets or sets the maximum Off-Store count per account (<c>1..5</c>).</summary>
        [JsonPropertyName("maxStoresPerAccount")]
        public int MaxStoresPerAccount { get; set; } = 1;
    }

    /// <summary>Settings for Weekly Rankings (<c>engagement:weekly-rankings</c>).</summary>
    public sealed class WeeklyRankingsSettings
    {
        /// <summary>Gets or sets whether the host enabled Weekly Rankings.</summary>
        [JsonPropertyName("hostEnabled")]
        public bool HostEnabled { get; set; }

        /// <summary>Gets or sets the weekly reset day (locked to <c>Sunday</c>).</summary>
        [JsonPropertyName("resetDayOfWeek")]
        public string ResetDayOfWeek { get; set; } = "Sunday";

        /// <summary>Gets or sets the weekly reset hour (locked to <c>23</c>).</summary>
        [JsonPropertyName("resetHour")]
        public int ResetHour { get; set; } = 23;

        /// <summary>Gets or sets the weekly reset minute (locked to <c>59</c>).</summary>
        [JsonPropertyName("resetMinute")]
        public int ResetMinute { get; set; } = 59;

        /// <summary>Gets or sets the weekly reset timezone (locked to <c>Australia/Sydney</c>).</summary>
        [JsonPropertyName("timeZoneId")]
        public string TimeZoneId { get; set; } = "Australia/Sydney";

        /// <summary>Gets or sets whether Top Reset is enabled.</summary>
        [JsonPropertyName("topResetEnabled")]
        public bool TopResetEnabled { get; set; } = true;

        /// <summary>Gets or sets whether Top PK is enabled.</summary>
        [JsonPropertyName("topPkEnabled")]
        public bool TopPkEnabled { get; set; } = true;

        /// <summary>Gets or sets whether Top Boss is enabled.</summary>
        [JsonPropertyName("topBossEnabled")]
        public bool TopBossEnabled { get; set; } = true;

        /// <summary>Gets or sets whether Top Guild is enabled.</summary>
        [JsonPropertyName("topGuildEnabled")]
        public bool TopGuildEnabled { get; set; } = true;

        /// <summary>Gets or sets the privacy opt-out mode.</summary>
        [JsonPropertyName("optOutMode")]
        public string OptOutMode { get; set; } = "hide_public_name_keep_eligibility";

        /// <summary>Gets or sets the guild reward recipient policy.</summary>
        [JsonPropertyName("guildRewardRecipientPolicy")]
        public string GuildRewardRecipientPolicy { get; set; } = "guild_master_gift_box";
    }
}
