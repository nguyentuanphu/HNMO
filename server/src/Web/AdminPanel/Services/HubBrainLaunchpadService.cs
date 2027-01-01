// <copyright file="HubBrainLaunchpadService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Manages per-host Hub Brain Expansion opt-in toggles (<c>DEFAULT OFF</c>) and
/// on-demand <c>Quick Diagnose</c> Health Score (<c>0..100</c>) mapped to <c>g01..g30</c> video guides (<c>HBX-AS-01</c>).
/// </summary>
public sealed class HubBrainLaunchpadService
{
    private static readonly Regex ValidGuideIdRegex = new(@"^g(0[1-9]|[12][0-9]|30)$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _settingsFilePath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private HubBrainHostSettings? _cachedSettings;

    /// <summary>Initializes a new instance of the <see cref="HubBrainLaunchpadService"/> class.</summary>
    /// <param name="settingsFilePath">Optional path to the local Hub Brain settings JSON file.</param>
    /// <param name="clock">Optional UTC clock.</param>
    public HubBrainLaunchpadService(string? settingsFilePath = null, Func<DateTimeOffset>? clock = null)
    {
        this._settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultPath()
            : settingsFilePath;
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private static string ResolveDefaultPath()
    {
        var stateFile = HNMO.GameLogic.DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile) ? Path.GetDirectoryName(stateFile) : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "hub-brain-settings.json");
    }

    /// <summary>Creates the default singleton instance for DI.</summary>
    /// <returns>A configured <see cref="HubBrainLaunchpadService"/>.</returns>
    public static HubBrainLaunchpadService CreateDefault() => new();

    /// <summary>Per-host opt-in settings (all DEFAULT OFF).</summary>
    public sealed class HubBrainHostSettings
    {
        /// <summary>Gets or sets a value indicating whether the host opts in to the Public Server Directory (<c>hnmo.au/servers</c>).</summary>
        public bool DirectoryOptIn { get; set; }

        /// <summary>Gets or sets a value indicating whether the host opts in to Hub Holiday/Seasonal packs.</summary>
        public bool HolidayOptIn { get; set; }

        /// <summary>Gets or sets the local enforcement mode for the Anti-Cheat Reputation Feed (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>).</summary>
        public string ReputationFeedMode { get; set; } = "off";
    }

    /// <summary>Diagnostic finding returned by <c>Quick Diagnose</c>.</summary>
    public sealed class DiagnosticFinding
    {
        /// <summary>Gets or sets the machine-readable finding code.</summary>
        public string FindingCode { get; set; } = string.Empty;

        /// <summary>Gets or sets severity (<c>info</c>, <c>warning</c>, <c>critical</c>).</summary>
        public string Severity { get; set; } = "info";

        /// <summary>Gets or sets the English summary.</summary>
        public string SummaryEn { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese summary.</summary>
        public string SummaryVi { get; set; } = string.Empty;

        /// <summary>Gets or sets the validated <c>g01..g30</c> video guide ID.</summary>
        public string VideoGuideId { get; set; } = "g01";
    }

    /// <summary>Result of an on-demand <c>Quick Diagnose</c> run.</summary>
    public sealed class QuickDiagnoseResult
    {
        /// <summary>Gets or sets whether this result came from a real measurement (false when no diagnostic check ran).</summary>
        public bool IsMeasured { get; set; } = true;

        /// <summary>Gets or sets the clamped <c>0..100</c> health score.</summary>
        public int HealthScore { get; set; }

        /// <summary>Gets or sets the UTC check timestamp.</summary>
        public DateTimeOffset CheckedAtUtc { get; set; }

        /// <summary>Gets or sets the list of diagnostic findings.</summary>
        public List<DiagnosticFinding> Findings { get; set; } = [];
    }

    /// <summary>Validates and normalizes a video guide ID to <c>g01..g30</c>.</summary>
    /// <param name="guideId">Candidate guide ID.</param>
    /// <returns>Normalized guide ID (<c>g01..g30</c>), or <c>g01</c> if invalid.</returns>
    public static string NormalizeGuideId(string? guideId)
    {
        if (!string.IsNullOrWhiteSpace(guideId))
        {
            var trimmed = guideId.Trim().ToLowerInvariant();
            if (ValidGuideIdRegex.IsMatch(trimmed))
            {
                return trimmed;
            }
        }

        return "g01";
    }

    /// <summary>Normalizes the reputation feed mode to <c>off</c>, <c>warn_only</c>, or <c>auto_block</c>.</summary>
    /// <param name="mode">Raw mode.</param>
    /// <returns>Normalized mode (<c>off</c> by default).</returns>
    public static string NormalizeReputationMode(string? mode)
        => HNMO.GameLogic.HubBrain.HubBrainSettingsStore.NormalizeReputationMode(mode);

    /// <summary>Loads the persisted per-host settings (all DEFAULT OFF if absent).</summary>
    /// <returns>The host settings.</returns>
    public HubBrainHostSettings LoadSettings()
    {
        lock (this._gate)
        {
            if (this._cachedSettings is null)
            {
                if (!HNMO.GameLogic.HubBrain.HubBrainSettingsStore.TryLoad(this._settingsFilePath, out var loaded))
                {
                    this._cachedSettings = new HubBrainHostSettings();
                }
                else
                {
                    this._cachedSettings = new HubBrainHostSettings
                    {
                        DirectoryOptIn = loaded.DirectoryOptIn,
                        HolidayOptIn = loaded.HolidayOptIn,
                        ReputationFeedMode = loaded.ReputationFeedMode,
                    };
                }
            }

            return new HubBrainHostSettings
            {
                DirectoryOptIn = this._cachedSettings.DirectoryOptIn,
                HolidayOptIn = this._cachedSettings.HolidayOptIn,
                ReputationFeedMode = this._cachedSettings.ReputationFeedMode,
            };
        }
    }

    /// <summary>Saves normalized per-host opt-in settings.</summary>
    /// <param name="settings">Settings to persist.</param>
    public void SaveSettings(HubBrainHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (this._gate)
        {
            var normalizedMode = NormalizeReputationMode(settings.ReputationFeedMode);
            HNMO.GameLogic.HubBrain.HubBrainSettingsStore.Save(
                this._settingsFilePath,
                new HNMO.GameLogic.HubBrain.HubBrainSettingsStore.HubBrainHostSettings
                {
                    DirectoryOptIn = settings.DirectoryOptIn,
                    HolidayOptIn = settings.HolidayOptIn,
                    ReputationFeedMode = normalizedMode,
                });
            this._cachedSettings = new HubBrainHostSettings
            {
                DirectoryOptIn = settings.DirectoryOptIn,
                HolidayOptIn = settings.HolidayOptIn,
                ReputationFeedMode = normalizedMode,
            };
        }
    }

    /// <summary>Runs an on-demand <c>Quick Diagnose</c> check (zero background log upload) and clamps score to <c>0..100</c>.</summary>
    /// <param name="diagnoseCallback">Optional callback returning findings from Hub Smart Diagnostics.</param>
    /// <returns>The normalized diagnostic result.</returns>
    public QuickDiagnoseResult RunQuickDiagnose(Func<QuickDiagnoseResult>? diagnoseCallback = null)
    {
        var raw = diagnoseCallback?.Invoke() ?? new QuickDiagnoseResult
        {
            IsMeasured = false,
            HealthScore = 0,
            CheckedAtUtc = this._clock(),
            Findings = [],
        };

        raw.HealthScore = Math.Clamp(raw.HealthScore, 0, 100);
        if (raw.CheckedAtUtc == default)
        {
            raw.CheckedAtUtc = this._clock();
        }

        foreach (var finding in raw.Findings)
        {
            finding.VideoGuideId = NormalizeGuideId(finding.VideoGuideId);
        }

        return raw;
    }

    /// <summary>
    /// Syncs and applies a seasonal/holiday pack through AF's <see cref="HubBrainSyncClient"/>
    /// (single switch source and single fetch path), persisting active EXP/drop rates to
    /// <see cref="HNMO.GameLogic.HubBrain.HolidayRuntimeState"/>.
    /// </summary>
    public async System.Threading.Tasks.Task<HNMO.GameLogic.HubBrain.HolidayPackSnapshot> SyncAndApplyHolidayPackAsync(
        HubBrainSyncClient syncClient,
        Func<System.Threading.CancellationToken, System.Threading.Tasks.Task<byte[]?>> fetchEnvelopeFromSyncClientAsync,
        string realmKey,
        HNMO.Interfaces.SignedStudio.SignedPackVerificationContext context,
        string? holidayStateFilePath = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(syncClient);
        ArgumentNullException.ThrowIfNull(fetchEnvelopeFromSyncClientAsync);
        ArgumentNullException.ThrowIfNull(context);

        var coordinator = new HNMO.GameLogic.HubBrain.HubBrainRuntimeCoordinator(this._settingsFilePath, holidayStateFilePath);
        HNMO.GameLogic.HubBrain.HolidayPackSnapshot applied = HNMO.GameLogic.HubBrain.HolidayPackSnapshot.Vanilla(
            realmKey,
            "Holiday scheduler is disabled by Hub policy; using defaults.",
            "Lịch sự kiện mùa đang tắt theo chính sách Hub; đang dùng mặc định.");

        if (!syncClient.IsEnabled(HubBrainPackKind.HolidayPack) || !this.LoadSettings().HolidayOptIn)
        {
            HNMO.GameLogic.HubBrain.HolidayRuntimeState.ActivateFromVerifiedSnapshot(applied, holidayStateFilePath);
            return applied;
        }

        bool fetchedAny = false;
        await syncClient.SyncPackAsync(
            HubBrainPackKind.HolidayPack,
            async ct =>
            {
                var envelopeUtf8 = await fetchEnvelopeFromSyncClientAsync(ct).ConfigureAwait(false);
                if (envelopeUtf8 is null || envelopeUtf8.Length == 0)
                {
                    return false;
                }

                fetchedAny = true;
                var switches = new Dictionary<string, bool>(context.VerifiedPolicySwitches, StringComparer.Ordinal)
                {
                    ["hub-brain:holiday-scheduler"] = syncClient.IsEnabled(HubBrainPackKind.HolidayPack),
                };
                context.VerifiedPolicySwitches = switches;
                applied = coordinator.ApplyHolidayPack(realmKey, envelopeUtf8, context);
                return applied.IsActive;
            },
            cancellationToken).ConfigureAwait(false);

        if (!fetchedAny)
        {
            // Transient Hub failure must not stop an already-running holiday.
            var running = HNMO.GameLogic.HubBrain.HolidayRuntimeState.GetActiveSnapshot(context.NowUtc, holidayStateFilePath, this._settingsFilePath);
            if (running is not null)
            {
                return running.ToUnreachableHubSnapshot();
            }
        }

        return applied;
    }

    /// <summary>Stops any running holiday immediately and turns off <c>HolidayOptIn</c>.</summary>
    public void StopActiveHoliday(string? holidayStateFilePath = null)
    {
        var current = this.LoadSettings();
        current.HolidayOptIn = false;
        this.SaveSettings(current);
        HNMO.GameLogic.HubBrain.HolidayRuntimeState.StopNow(holidayStateFilePath);
    }
}
