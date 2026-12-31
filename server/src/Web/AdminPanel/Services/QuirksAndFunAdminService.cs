// <copyright file="QuirksAndFunAdminService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.ItemTrail;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Manages per-season fail-closed configuration, <c>LiveApply</c> audit log, and <c>FunCloneTag</c> purge
/// for <c>C97-AS-01</c> (Classic 0.97d 6 quirks), <c>S69-AS-01</c> (S6.3/S9 10 quirks/rules),
/// and <c>FLD-AS-01</c> (Fun / Lucky x2 Mode). All toggles default to <see langword="false"/>.
/// </summary>
public sealed class QuirksAndFunAdminService
{
    /// <summary>Hub master switch for Classic 0.97d quirks (<c>DEFAULT OFF</c>).</summary>
    public const string ClassicQuirksHubKey = "classic_097d_quirks";

    /// <summary>Hub master switch for S6.3 / S9 quirks &amp; custom rules (<c>DEFAULT OFF</c>).</summary>
    public const string S6S9QuirksHubKey = "s6_s9_quirks_and_rules";

    /// <summary>Hub master switch for Fun / Lucky x2 Mode (<c>DEFAULT OFF</c>).</summary>
    public const string FunLuckyHubKey = "fun_lucky_dupe_mode";

    /// <summary>Hub master switch for Soi Server / Public Item Trail (<c>DEFAULT OFF</c>).</summary>
    public const string PublicItemTrailHubKey = "public_item_trail";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _settingsFilePath;
    private readonly Func<EffectiveFeaturePolicyState?> _policyProvider;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IPublicItemTrailConfigStore? _publicItemTrailStore;
    private readonly FunClonePurgeService? _purgeService;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="QuirksAndFunAdminService"/> class.</summary>
    /// <param name="settingsFilePath">Optional path to per-season quirks &amp; fun settings JSON.</param>
    /// <param name="policyProvider">Provider for verified Hub feature policy.</param>
    /// <param name="clock">Optional UTC clock.</param>
    /// <param name="publicItemTrailStore">Optional shared <see cref="IPublicItemTrailConfigStore"/>.</param>
    /// <param name="purgeService">Optional <see cref="FunClonePurgeService"/>.</param>
    public QuirksAndFunAdminService(
        string? settingsFilePath = null,
        Func<EffectiveFeaturePolicyState?>? policyProvider = null,
        Func<DateTimeOffset>? clock = null,
        IPublicItemTrailConfigStore? publicItemTrailStore = null,
        FunClonePurgeService? purgeService = null)
    {
        this._settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? Path.Combine("save", "quirks-and-fun-settings.json")
            : settingsFilePath;
        this._policyProvider = policyProvider ?? new Func<EffectiveFeaturePolicyState?>(() => HubFeatureGate.Default.CurrentPolicy);
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
        this._publicItemTrailStore = publicItemTrailStore;
        this._purgeService = purgeService;
    }

    /// <summary>Creates the default singleton instance for DI.</summary>
    /// <param name="publicItemTrailStore">Shared <see cref="IPublicItemTrailConfigStore"/>.</param>
    /// <param name="purgeService">Shared <see cref="FunClonePurgeService"/>.</param>
    /// <returns>A configured <see cref="QuirksAndFunAdminService"/>.</returns>
    public static QuirksAndFunAdminService CreateDefault(
        IPublicItemTrailConfigStore? publicItemTrailStore = null,
        FunClonePurgeService? purgeService = null) =>
        new(
            settingsFilePath: null,
            policyProvider: null,
            clock: null,
            publicItemTrailStore: publicItemTrailStore,
            purgeService: purgeService);

    /// <summary>Persisted per-season Classic 0.97d quirks configuration (6 toggles, all default OFF).</summary>
    public sealed class ClassicQuirksConfig
    {
        /// <summary>Gets or sets a value indicating whether Classic Legacy Mana Shield is enabled.</summary>
        public bool ClassicLegacyManaShield { get; set; }

        /// <summary>Gets or sets a value indicating whether Classic Agility Bug simulation is enabled.</summary>
        public bool ClassicAgilityBugSimulation { get; set; }

        /// <summary>Gets or sets a value indicating whether +15 items are allowed in Classic.</summary>
        public bool ClassicAllowPlus15Items { get; set; }

        /// <summary>Gets or sets a value indicating whether MuHelper/AutoPlay override is allowed in Classic.</summary>
        public bool ClassicAllowMuHelperAutoPlay { get; set; }

        /// <summary>Gets or sets a value indicating whether 0.97p+ skills and DK Combo are allowed in Classic.</summary>
        public bool ClassicAllowPost097dSkillsAndCombo { get; set; }

        /// <summary>Gets or sets a value indicating whether strict Classic Chaos Machine rates are enforced.</summary>
        public bool ClassicStrictChaosMachineRates { get; set; }
    }

    /// <summary>Persisted per-season S6.3 / S9 quirks &amp; custom rules (10 toggles, all default OFF).</summary>
    public sealed class S6S9QuirksConfig
    {
        /// <summary>Gets or sets uncapped Mana Shield and Swell Life.</summary>
        public bool LegacyManaShieldAndSwellLifeUncapped { get; set; }

        /// <summary>Gets or sets legacy S6/S9 agility breakpoints.</summary>
        public bool LegacyAgilityBreakpoints { get; set; }

        /// <summary>Gets or sets legacy Reflect hit-recoil stunlock.</summary>
        public bool LegacyReflectStunlock { get; set; }

        /// <summary>Gets or sets DW Teleport without PvP/CS cooldown.</summary>
        public bool LegacyDwTeleportNoCooldown { get; set; }

        /// <summary>Gets or sets legacy RF and Summoner PvP rules.</summary>
        public bool LegacyRfAndSummonerPvpRules { get; set; }

        /// <summary>Gets or sets Ancient + Excellent item combinations.</summary>
        public bool AllowAncientPlusExcellent { get; set; }

        /// <summary>Gets or sets Excellent + Socket item combinations.</summary>
        public bool AllowExcellentPlusSocket { get; set; }

        /// <summary>Gets or sets Harmony options on Ancient items.</summary>
        public bool AllowHarmonyOnAncient { get; set; }

        /// <summary>Gets or sets unlimited Pentagram trades (S9 only).</summary>
        public bool PentagramUnlimitedTrades { get; set; }

        /// <summary>Gets or sets classic PK Red item drop on death.</summary>
        public bool PkRedDropItemsOnDeath { get; set; }

        /// <summary>Gets or sets PK Red death-drop percentage (0..100).</summary>
        public int PkRedDropChancePercent { get; set; }
    }

    /// <summary>Persisted per-season Fun / Lucky x2 Mode configuration (default OFF).</summary>
    public sealed class FunLuckyModeConfig
    {
        /// <summary>Gets or sets a value indicating whether Fun / Lucky x2 Mode is enabled for this season.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the Lucky x2 bonus chance (clamped 0..25%).</summary>
        public int LuckyDoubleChancePercent { get; set; }

        /// <summary>Gets or sets a value indicating whether GM <c>/dup</c> is enabled.</summary>
        public bool GmCloneCommandEnabled { get; set; }

        /// <summary>Gets or sets per-GM daily clone cap (clamped 1..100).</summary>
        public int MaxDailyGmClones { get; set; } = 10;

        /// <summary>Gets or sets a value indicating whether <c>[Fun/Clone]</c> items are account-bound.</summary>
        public bool BindFunClonesToAccount { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether the nostalgic Vault / Chaos Machine ritual is enabled.</summary>
        public bool NostalgicVaultChaosRitualEnabled { get; set; }

        /// <summary>Gets or sets the per-player daily cap for nostalgic Vault / Chaos Machine rituals (clamped 1..20, default 3).</summary>
        public int MaxDailyRitualClonesPerPlayer { get; set; } = 3;
    }

    /// <summary>Persisted per-season Soi Server / Public Item Trail configuration (<c>DEFAULT OFF</c>).</summary>
    public sealed class PublicItemTrailConfig
    {
        /// <summary>Gets or sets a value indicating whether Public Item Trail is enabled for this season.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets a value indicating whether character names are masked (e.g. <c>K***o</c>).</summary>
        public bool MaskCharacterNames { get; set; }

        /// <summary>Gets or sets daily JSONL retention days (clamped <c>1..30</c>, default <c>7</c>).</summary>
        public int RetentionDays { get; set; } = 7;
    }

    /// <summary>Audit entry recorded on save or <c>FunCloneTag</c> purge.</summary>
    public sealed class QuirksAuditEntry
    {
        /// <summary>Gets or sets UTC timestamp.</summary>
        public DateTimeOffset TimestampUtc { get; set; }

        /// <summary>Gets or sets action key.</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>Gets or sets season code.</summary>
        public string SeasonCode { get; set; } = string.Empty;

        /// <summary>Gets or sets summary detail.</summary>
        public string Summary { get; set; } = string.Empty;
    }

    /// <summary>Combined state stored in per-season settings JSON.</summary>
    public sealed class SeasonQuirksState
    {
        /// <summary>Gets or sets Classic 0.97d quirks config.</summary>
        public ClassicQuirksConfig ClassicQuirks { get; set; } = new();

        /// <summary>Gets or sets S6.3/S9 quirks config.</summary>
        public S6S9QuirksConfig S6S9Quirks { get; set; } = new();

        /// <summary>Gets or sets Fun / Lucky x2 config.</summary>
        public FunLuckyModeConfig FunLucky { get; set; } = new();

        /// <summary>Gets or sets Soi Server / Public Item Trail config.</summary>
        public PublicItemTrailConfig PublicItemTrail { get; set; } = new();

        /// <summary>Gets or sets per-season Soi Server / Public Item Trail configs.</summary>
        public Dictionary<string, PublicItemTrailConfig>? PublicItemTrailByRealm { get; set; }

        /// <summary>Gets or sets recent audit entries (capped at 50).</summary>
        public List<QuirksAuditEntry> AuditLog { get; set; } = [];
    }

    /// <summary>Checks whether a Hub switch is active under fail-closed policy rules.</summary>
    /// <param name="policy">Current Hub policy.</param>
    /// <param name="featureKey">Switch key.</param>
    /// <param name="nowUtc">Current UTC time.</param>
    /// <returns><see langword="true"/> only when valid, verified, unexpired, and enabled.</returns>
    public static bool IsHubSwitchEnabled(EffectiveFeaturePolicyState? policy, string featureKey, DateTimeOffset nowUtc)
    {
        if (policy is null || !policy.IsVerified || policy.Status != FeaturePolicyStatus.Valid)
        {
            return false;
        }

        if (policy.ExpiresAt is { } exp && exp <= nowUtc)
        {
            return false;
        }

        return !policy.GlobalDisable.Any(p => featureKey.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            && !policy.DisabledFeatures.Contains(featureKey, StringComparer.OrdinalIgnoreCase)
            && policy.EnabledFeatures.Contains(featureKey, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Checks if Hub switch <paramref name="featureKey"/> is currently enabled.</summary>
    /// <param name="featureKey">Switch key.</param>
    /// <returns><see langword="true"/> if enabled.</returns>
    public bool IsHubEnabled(string featureKey) => IsHubSwitchEnabled(this._policyProvider(), featureKey, this._clock());

    /// <summary>Loads the persisted per-season state (all toggles default OFF).</summary>
    /// <returns>The state.</returns>
    public SeasonQuirksState LoadState()
    {
        lock (this._gate)
        {
            if (!File.Exists(this._settingsFilePath))
            {
                return new SeasonQuirksState();
            }

            try
            {
                var json = File.ReadAllText(this._settingsFilePath);
                return JsonSerializer.Deserialize<SeasonQuirksState>(json, JsonOptions) ?? new SeasonQuirksState();
            }
            catch
            {
                return new SeasonQuirksState();
            }
        }
    }

    /// <summary>Saves Classic 0.97d quirks with fail-closed Hub check and audit log entry.</summary>
    /// <param name="config">Config to save.</param>
    /// <param name="isClassicRealm">True when current season is Classic 0.97d.</param>
    /// <param name="isVi">True for Vietnamese error message.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if saved.</returns>
    public bool TrySaveClassicQuirks(ClassicQuirksConfig config, bool isClassicRealm, bool isVi, out string? error)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!isClassicRealm || !this.IsHubEnabled(ClassicQuirksHubKey))
        {
            error = isVi
                ? "Tùy chọn Classic 0.97d đang bị khóa bởi Hub hoặc không thuộc season Classic."
                : "Classic 0.97d Quirks is locked by Hub or unavailable for this season.";
            return false;
        }

        var state = this.LoadState();
        state.ClassicQuirks = config;
        this.AppendAudit(state, "SaveClassicQuirks", "classic", "Updated Classic 0.97d quirks (LiveApply)");
        this.SaveState(state);
        error = null;
        return true;
    }

    /// <summary>Saves S6.3 / S9 quirks &amp; custom rules with fail-closed Hub + season check and audit log entry.</summary>
    /// <param name="config">Config to save.</param>
    /// <param name="seasonCode"><c>s6</c> or <c>s9</c>.</param>
    /// <param name="isVi">True for Vietnamese error message.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if saved.</returns>
    public bool TrySaveS6S9Quirks(S6S9QuirksConfig config, string seasonCode, bool isVi, out string? error)
    {
        ArgumentNullException.ThrowIfNull(config);
        var isS6OrS9 = string.Equals(seasonCode, "s6", StringComparison.OrdinalIgnoreCase)
            || string.Equals(seasonCode, "s9", StringComparison.OrdinalIgnoreCase);
        if (!isS6OrS9 || !this.IsHubEnabled(S6S9QuirksHubKey))
        {
            error = isVi
                ? "Quy tắc S6.3/S9 đang bị khóa bởi Hub hoặc không áp dụng cho season này."
                : "S6.3/S9 Quirks & Rules is locked by Hub or unavailable for this season.";
            return false;
        }

        if (!string.Equals(seasonCode, "s9", StringComparison.OrdinalIgnoreCase))
        {
            config.PentagramUnlimitedTrades = false;
        }

        config.PkRedDropChancePercent = Math.Clamp(config.PkRedDropChancePercent, 0, 100);

        var state = this.LoadState();
        state.S6S9Quirks = config;
        this.AppendAudit(state, "SaveS6S9Quirks", seasonCode, "Updated S6.3/S9 quirks & rules (LiveApply)");
        this.SaveState(state);
        error = null;
        return true;
    }

    /// <summary>Saves Fun / Lucky x2 settings with strict 0..25% &amp; 1..100 clamping and audit log entry.</summary>
    /// <param name="config">Config to save.</param>
    /// <param name="seasonCode"><c>classic</c>, <c>s6</c>, or <c>s9</c>.</param>
    /// <param name="isVi">True for Vietnamese error message.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if saved.</returns>
    public bool TrySaveFunLucky(FunLuckyModeConfig config, string seasonCode, bool isVi, out string? error)
    {
        ArgumentNullException.ThrowIfNull(config);
        var isSupported = string.Equals(seasonCode, "classic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(seasonCode, "s6", StringComparison.OrdinalIgnoreCase)
            || string.Equals(seasonCode, "s9", StringComparison.OrdinalIgnoreCase);
        if (!isSupported || !this.IsHubEnabled(FunLuckyHubKey))
        {
            error = isVi
                ? "Chế độ Fun / Lucky x2 đang bị khóa bởi Hub hoặc không áp dụng cho season này."
                : "Fun / Lucky x2 Mode is locked by Hub or unavailable for this season.";
            return false;
        }

        config.LuckyDoubleChancePercent = Math.Clamp(config.LuckyDoubleChancePercent, 0, 25);
        config.MaxDailyGmClones = Math.Clamp(config.MaxDailyGmClones, 1, 100);
        config.MaxDailyRitualClonesPerPlayer = Math.Clamp(config.MaxDailyRitualClonesPerPlayer, 1, 20);

        var state = this.LoadState();
        state.FunLucky = config;
        this.AppendAudit(state, "SaveFunLuckyMode", seasonCode, $"Enabled={config.Enabled}, Chance={config.LuckyDoubleChancePercent}%, Ritual={config.NostalgicVaultChaosRitualEnabled}, Bind={config.BindFunClonesToAccount}");
        this.SaveState(state);
        error = null;
        return true;
    }

    /// <summary>Saves Soi Server / Public Item Trail settings with 1..30 retention clamp and fail-closed Hub check.</summary>
    /// <param name="config">Config to save.</param>
    /// <param name="seasonCode"><c>classic</c>, <c>s6</c>, <c>s9</c>, or <c>arena</c>.</param>
    /// <param name="isVi">True for Vietnamese error message.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if saved.</returns>
    public bool TrySavePublicItemTrail(PublicItemTrailConfig config, string seasonCode, bool isVi, out string? error)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!this.IsHubEnabled(PublicItemTrailHubKey))
        {
            error = isVi
                ? "Tính năng Soi Server / Nhật ký Vật phẩm Công khai đang bị khóa bởi Hub."
                : "Soi Server / Public Item Trail is locked by Hub.";
            return false;
        }

        config.RetentionDays = Math.Clamp(config.RetentionDays, 1, 30);

        this._publicItemTrailStore?.SetSeasonConfig(seasonCode, new PublicItemTrailSeasonConfig
        {
            Enabled = config.Enabled,
            MaskCharacterNames = config.MaskCharacterNames,
            RetentionDays = config.RetentionDays,
        });

        var state = this.LoadState();
        state.PublicItemTrail = config;
        var normalizedSeason = string.IsNullOrWhiteSpace(seasonCode) ? "s6" : seasonCode.Trim().ToLowerInvariant();
        state.PublicItemTrailByRealm ??= new Dictionary<string, PublicItemTrailConfig>(StringComparer.OrdinalIgnoreCase);
        state.PublicItemTrailByRealm[normalizedSeason] = config;
        this.AppendAudit(state, "SavePublicItemTrail", seasonCode, $"Enabled={config.Enabled}, Mask={config.MaskCharacterNames}, RetentionDays={config.RetentionDays}");
        this.SaveState(state);
        error = null;
        return true;
    }

    /// <summary>Loads Public Item Trail config synced with <see cref="IPublicItemTrailConfigStore"/> if present.</summary>
    /// <param name="seasonCode">Target season code.</param>
    /// <returns>The synced configuration.</returns>
    public PublicItemTrailConfig LoadPublicItemTrailConfig(string seasonCode)
    {
        var local = this.LoadState().PublicItemTrail;
        if (this._publicItemTrailStore is null)
        {
            return local;
        }

        var shared = this._publicItemTrailStore.GetSeasonConfig(seasonCode);
        if (shared.Enabled || shared.MaskCharacterNames || shared.RetentionDays != PublicItemTrailWriter.DefaultRetentionDays)
        {
            return new PublicItemTrailConfig
            {
                Enabled = shared.Enabled,
                MaskCharacterNames = shared.MaskCharacterNames,
                RetentionDays = shared.RetentionDays,
            };
        }

        return local;
    }

    /// <summary>Executes Administrator-guarded 1-click purge of all <c>FunCloneTag</c> items.</summary>
    /// <param name="isAdministrator">Whether caller holds <c>Administrator</c> policy.</param>
    /// <param name="confirmationText">Must equal <c>PURGE</c>.</param>
    /// <param name="seasonCode">Season code.</param>
    /// <param name="purgeCallback">Optional callback performing the item purge and returning purged count.</param>
    /// <param name="isVi">True for Vietnamese error message.</param>
    /// <param name="purgedCount">Number of purged items.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if executed.</returns>
    public bool TryPurgeFunClones(
        bool isAdministrator,
        string? confirmationText,
        string seasonCode,
        Func<int>? purgeCallback,
        bool isVi,
        out int purgedCount,
        out string? error)
    {
        purgedCount = 0;
        if (!isAdministrator)
        {
            error = isVi
                ? "Chỉ Quản trị viên (Administrator) mới được xóa toàn bộ vật phẩm Fun-Clone."
                : "Only an Administrator can purge all Fun-Clone items.";
            return false;
        }

        if (!string.Equals(confirmationText?.Trim(), "PURGE", StringComparison.Ordinal))
        {
            error = isVi
                ? "Hãy nhập đúng PURGE để xác nhận xóa toàn bộ vật phẩm [Vui/Bản sao]."
                : "Type PURGE to confirm deleting all [Fun/Clone] items.";
            return false;
        }

        if (purgeCallback is not null)
        {
            purgedCount = purgeCallback();
        }
        else if (this._purgeService is not null)
        {
            var result = this._purgeService.PurgeAllFunClones(
                seasonCode,
                isAdministrator,
                confirmed: true,
                confirmationText,
                "AdminPanel",
                Array.Empty<IList<Item>>());
            purgedCount = result.PurgedCount;
        }
        var state = this.LoadState();
        this.AppendAudit(state, "PurgeFunCloneItems", seasonCode, $"Purged {purgedCount} [Fun/Clone] items");
        this.SaveState(state);
        error = null;
        return true;
    }

    private void AppendAudit(SeasonQuirksState state, string action, string seasonCode, string summary)
    {
        state.AuditLog.Insert(0, new QuirksAuditEntry
        {
            TimestampUtc = this._clock(),
            Action = action,
            SeasonCode = seasonCode,
            Summary = summary,
        });
        if (state.AuditLog.Count > 50)
        {
            state.AuditLog = state.AuditLog.Take(50).ToList();
        }
    }

    private void SaveState(SeasonQuirksState state)
    {
        lock (this._gate)
        {
            var dir = Path.GetDirectoryName(this._settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(this._settingsFilePath, JsonSerializer.Serialize(state, JsonOptions));
            HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.InvalidateCache();
        }
    }
}
