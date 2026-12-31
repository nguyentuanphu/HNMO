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

    /// <summary>Initializes a new instance of the <see cref="HubBrainLaunchpadService"/> class.</summary>
    /// <param name="settingsFilePath">Path to the local Hub Brain settings JSON file.</param>
    /// <param name="clock">Optional UTC clock.</param>
    public HubBrainLaunchpadService(string settingsFilePath, Func<DateTimeOffset>? clock = null)
    {
        this._settingsFilePath = settingsFilePath ?? throw new ArgumentNullException(nameof(settingsFilePath));
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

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
        /// <summary>Gets or sets the clamped <c>0..100</c> health score.</summary>
        public int HealthScore { get; set; } = 100;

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
    {
        return mode?.Trim().ToLowerInvariant() switch
        {
            "warn_only" => "warn_only",
            "auto_block" => "auto_block",
            _ => "off",
        };
    }

    /// <summary>Loads the persisted per-host settings (all DEFAULT OFF if absent).</summary>
    /// <returns>The host settings.</returns>
    public HubBrainHostSettings LoadSettings()
    {
        lock (this._gate)
        {
            if (!File.Exists(this._settingsFilePath))
            {
                return new HubBrainHostSettings();
            }

            try
            {
                var json = File.ReadAllText(this._settingsFilePath);
                var parsed = JsonSerializer.Deserialize<HubBrainHostSettings>(json, JsonOptions) ?? new HubBrainHostSettings();
                parsed.ReputationFeedMode = NormalizeReputationMode(parsed.ReputationFeedMode);
                return parsed;
            }
            catch
            {
                return new HubBrainHostSettings();
            }
        }
    }

    /// <summary>Saves normalized per-host opt-in settings.</summary>
    /// <param name="settings">Settings to persist.</param>
    public void SaveSettings(HubBrainHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = new HubBrainHostSettings
        {
            DirectoryOptIn = settings.DirectoryOptIn,
            HolidayOptIn = settings.HolidayOptIn,
            ReputationFeedMode = NormalizeReputationMode(settings.ReputationFeedMode),
        };

        lock (this._gate)
        {
            var dir = Path.GetDirectoryName(this._settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(this._settingsFilePath, JsonSerializer.Serialize(normalized, JsonOptions));
        }
    }

    /// <summary>Runs an on-demand <c>Quick Diagnose</c> check (zero background log upload) and clamps score to <c>0..100</c>.</summary>
    /// <param name="diagnoseCallback">Optional callback returning findings from Hub Smart Diagnostics.</param>
    /// <returns>The normalized diagnostic result.</returns>
    public QuickDiagnoseResult RunQuickDiagnose(Func<QuickDiagnoseResult>? diagnoseCallback = null)
    {
        QuickDiagnoseResult raw;
        if (diagnoseCallback is not null)
        {
            raw = diagnoseCallback();
        }
        else
        {
            var findings = new List<DiagnosticFinding>();
            var score = 100;
            if (!File.Exists(this._settingsFilePath))
            {
                score -= 25;
                findings.Add(new DiagnosticFinding
                {
                    FindingCode = "HUB_BRAIN_SETTINGS_NOT_SAVED",
                    SummaryEn = "Hub Brain preferences have not been saved yet.",
                    SummaryVi = "Tùy chọn Hub Brain chưa được lưu.",
                    Severity = "warning",
                    VideoGuideId = "g30",
                });
            }

            var settings = this.LoadSettings();
            if (!settings.DirectoryOptIn)
            {
                score -= 15;
                findings.Add(new DiagnosticFinding
                {
                    FindingCode = "DIRECTORY_OPT_IN_OFF",
                    SummaryEn = "Public server directory opt-in is currently OFF.",
                    SummaryVi = "Tùy chọn hiển thị trên danh bạ công khai đang TẮT.",
                    Severity = "info",
                    VideoGuideId = "g30",
                });
            }

            raw = new QuickDiagnoseResult
            {
                HealthScore = score,
                CheckedAtUtc = this._clock(),
                Findings = findings,
            };
        }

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
}
