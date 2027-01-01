// <copyright file="HostHealthDiagnosticsService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>Outcome of a single diagnostic check.</summary>
public enum DiagnosticCheckStatus
{
    /// <summary>Check ran and passed.</summary>
    Passed,

    /// <summary>Check ran and found a non-fatal warning.</summary>
    Warning,

    /// <summary>Check ran and failed.</summary>
    Failed,

    /// <summary>Check could not run (counts neither for nor against the score).</summary>
    CouldNotRun,
}

/// <summary>One diagnostic line item shown on both Hub Brain and Smart Diagnostics.</summary>
/// <param name="Key">Stable machine key (<c>database</c>, <c>disk_space</c>, <c>last_backup</c>, <c>seasons</c>, <c>version</c>).</param>
/// <param name="LabelEn">English check name.</param>
/// <param name="LabelVi">Vietnamese check name.</param>
/// <param name="Status">Check outcome.</param>
/// <param name="DetailEn">English detail.</param>
/// <param name="DetailVi">Vietnamese detail.</param>
/// <param name="FindingCode">Optional finding code when warning/failed.</param>
/// <param name="VideoGuideId">Recommended <c>g01..g30</c> guide ID.</param>
public sealed record DiagnosticCheckLine(
    string Key,
    string LabelEn,
    string LabelVi,
    DiagnosticCheckStatus Status,
    string DetailEn,
    string DetailVi,
    string? FindingCode = null,
    string VideoGuideId = "g01");

/// <summary>Inputs collected from host probes for <see cref="HostHealthDiagnosticsService"/>.</summary>
public sealed record HostHealthSnapshotInput(
    bool? DatabaseUp,
    long? FreeDiskBytes,
    bool BackupCheckAvailable,
    DateTimeOffset? LastBackupCreatedUtc,
    IReadOnlyList<HostSeasonState>? Seasons,
    string? CurrentVersion,
    bool LatestKnown,
    string? LatestVersion,
    DateTimeOffset CheckedAtUtc);

/// <summary>Full diagnostic report shared by <c>/hub-brain</c> and <c>/smart-diagnostics</c>.</summary>
public sealed record HostHealthReport(
    bool IsMeasured,
    int HealthScore,
    DateTimeOffset CheckedAtUtc,
    IReadOnlyList<DiagnosticCheckLine> Checks,
    IReadOnlyList<HubBrainLaunchpadService.DiagnosticFinding> Findings,
    string RedactedPayloadJson)
{
    /// <summary>Converts this report to a <see cref="HubBrainLaunchpadService.QuickDiagnoseResult"/>.</summary>
    /// <returns>The normalized <see cref="HubBrainLaunchpadService.QuickDiagnoseResult"/>.</returns>
    public HubBrainLaunchpadService.QuickDiagnoseResult ToQuickDiagnoseResult() => new()
    {
        IsMeasured = this.IsMeasured,
        HealthScore = this.HealthScore,
        CheckedAtUtc = this.CheckedAtUtc,
        Findings = this.Findings.ToList(),
    };
}

/// <summary>
/// Shared real-value diagnostics service used by both <c>/hub-brain</c> (R11) and <c>/smart-diagnostics</c> (R10).
/// Checks database reachability, free disk space, last backup age, running seasons, and version behind.
/// Any check that could not run reports <see cref="DiagnosticCheckStatus.CouldNotRun"/> and counts neither way.
/// </summary>
public sealed class HostHealthDiagnosticsService
{
    private const long TwoGigabytes = 2L * 1024 * 1024 * 1024;
    private const long TenGigabytes = 10L * 1024 * 1024 * 1024;

    private readonly HostOverviewService? _overviewService;
    private readonly Func<IReadOnlyList<IManageableServer>>? _serversProvider;
    private readonly Func<string?>? _saveDirProvider;
    private readonly Func<string?>? _timeZoneIdProvider;
    private readonly Func<string, (bool IsReady, long TotalBytes, long AvailableFreeBytes)>? _driveInfoProvider;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>Initializes a new instance of the <see cref="HostHealthDiagnosticsService"/> class.</summary>
    /// <param name="overviewService">Optional host overview service for DB, backup, seasons, and version probes.</param>
    /// <param name="saveDirProvider">Optional save directory provider for disk space checks.</param>
    /// <param name="serversProvider">Optional manageable servers provider for <see cref="HostOverviewService.LoadAsync"/>.</param>
    /// <param name="timeZoneIdProvider">Optional host timezone ID provider.</param>
    /// <param name="driveInfoProvider">Optional drive info provider for tests.</param>
    /// <param name="clock">Optional UTC clock.</param>
    public HostHealthDiagnosticsService(
        HostOverviewService? overviewService = null,
        Func<string?>? saveDirProvider = null,
        Func<IReadOnlyList<IManageableServer>>? serversProvider = null,
        Func<string?>? timeZoneIdProvider = null,
        Func<string, (bool IsReady, long TotalBytes, long AvailableFreeBytes)>? driveInfoProvider = null,
        Func<DateTimeOffset>? clock = null)
    {
        this._overviewService = overviewService;
        this._saveDirProvider = saveDirProvider;
        this._serversProvider = serversProvider;
        this._timeZoneIdProvider = timeZoneIdProvider;
        this._driveInfoProvider = driveInfoProvider;
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Runs the real host probes and returns the shared <see cref="HostHealthReport"/>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The evaluated <see cref="HostHealthReport"/>.</returns>
    public async Task<HostHealthReport> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = this._clock();
        bool? databaseUp = null;
        bool backupCheckAvailable = false;
        DateTimeOffset? lastBackupUtc = null;
        IReadOnlyList<HostSeasonState>? seasons = null;
        string? currentVersion = null;
        bool latestKnown = false;
        string? latestVersion = null;

        if (this._overviewService is not null)
        {
            try
            {
                var servers = this._serversProvider?.Invoke() ?? [];
                var overview = await this._overviewService.LoadAsync(servers, adminPath: null, cancellationToken).ConfigureAwait(false);
                databaseUp = overview.DatabaseUp;
                seasons = overview.Seasons;
                currentVersion = overview.Version;
                (backupCheckAvailable, lastBackupUtc) = ResolveBackupProbe(overview.LastBackup);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Leave overview probes as CouldNotRun when loading overview fails.
            }

            try
            {
                var latest = await this._overviewService.GetLatestAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
                latestKnown = latest.Known;
                latestVersion = latest.Latest?.LatestTag;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                latestKnown = false;
                latestVersion = null;
            }
        }

        long? freeDiskBytes = null;
        var saveDir = this._saveDirProvider?.Invoke();
        if (!string.IsNullOrWhiteSpace(saveDir)
            && DiskSpaceHelper.TryGetAvailableFreeBytes(saveDir, out var free, this._driveInfoProvider))
        {
            freeDiskBytes = free;
        }

        return EvaluateSnapshot(new HostHealthSnapshotInput(
            databaseUp,
            freeDiskBytes,
            backupCheckAvailable,
            lastBackupUtc,
            seasons,
            currentVersion,
            latestKnown,
            latestVersion,
            nowUtc));
    }

    /// <summary>Evaluates a <see cref="HostHealthSnapshotInput"/> deterministically.</summary>
    /// <param name="input">Captured probe values.</param>
    /// <returns>The evaluated <see cref="HostHealthReport"/>.</returns>
    public static HostHealthReport EvaluateSnapshot(HostHealthSnapshotInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var checks = new List<DiagnosticCheckLine>(5)
        {
            EvaluateDatabase(input.DatabaseUp),
            EvaluateDiskSpace(input.FreeDiskBytes),
            EvaluateLastBackup(input.BackupCheckAvailable, input.LastBackupCreatedUtc, input.CheckedAtUtc),
            EvaluateSeasons(input.Seasons),
            EvaluateVersion(input.CurrentVersion, input.LatestKnown, input.LatestVersion),
        };

        var findings = new List<HubBrainLaunchpadService.DiagnosticFinding>();
        var totalPoints = 0;
        var measuredCount = 0;

        foreach (var check in checks)
        {
            if (check.Status == DiagnosticCheckStatus.CouldNotRun)
            {
                continue;
            }

            measuredCount++;
            totalPoints += check.Status switch
            {
                DiagnosticCheckStatus.Passed => 100,
                DiagnosticCheckStatus.Warning => 60,
                _ => 0,
            };

            if (check.Status is DiagnosticCheckStatus.Warning or DiagnosticCheckStatus.Failed)
            {
                findings.Add(new HubBrainLaunchpadService.DiagnosticFinding
                {
                    FindingCode = check.FindingCode ?? check.Key.ToUpperInvariant(),
                    Severity = check.Status == DiagnosticCheckStatus.Failed ? "critical" : "warning",
                    SummaryEn = check.DetailEn,
                    SummaryVi = check.DetailVi,
                    VideoGuideId = HubBrainLaunchpadService.NormalizeGuideId(check.VideoGuideId),
                });
            }
        }

        var isMeasured = measuredCount > 0;
        var score = isMeasured ? Math.Clamp((int)Math.Round((double)totalPoints / measuredCount), 0, 100) : 0;
        var redactedJson = BuildRedactedPayloadJson(checks, score, isMeasured);

        return new HostHealthReport(isMeasured, score, input.CheckedAtUtc, checks, findings, redactedJson);
    }

    private static DiagnosticCheckLine EvaluateDatabase(bool? databaseUp)
    {
        if (databaseUp is null)
        {
            return new DiagnosticCheckLine(
                "database",
                "Database",
                "Cơ sở dữ liệu",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not run database check.",
                "Không thể kiểm tra cơ sở dữ liệu.");
        }

        return databaseUp.Value
            ? new DiagnosticCheckLine(
                "database",
                "Database",
                "Cơ sở dữ liệu",
                DiagnosticCheckStatus.Passed,
                "Database answers.",
                "Cơ sở dữ liệu phản hồi bình thường.")
            : new DiagnosticCheckLine(
                "database",
                "Database",
                "Cơ sở dữ liệu",
                DiagnosticCheckStatus.Failed,
                "Database does not answer.",
                "Cơ sở dữ liệu không phản hồi.",
                "DB_UNREACHABLE",
                "g04");
    }

    private static DiagnosticCheckLine EvaluateDiskSpace(long? freeBytes)
    {
        if (freeBytes is null)
        {
            return new DiagnosticCheckLine(
                "disk_space",
                "Free disk space",
                "Dung lượng ổ đĩa trống",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not run free disk space check.",
                "Không thể kiểm tra dung lượng ổ đĩa trống.");
        }

        var freeGb = freeBytes.Value / (1024d * 1024d * 1024d);
        if (freeBytes.Value < TwoGigabytes)
        {
            return new DiagnosticCheckLine(
                "disk_space",
                "Free disk space",
                "Dung lượng ổ đĩa trống",
                DiagnosticCheckStatus.Failed,
                string.Create(CultureInfo.InvariantCulture, $"Low free disk space ({freeGb:F1} GB)."),
                string.Create(CultureInfo.InvariantCulture, $"Ổ đĩa sắp đầy ({freeGb:F1} GB)."),
                "LOW_DISK_SPACE",
                "g12");
        }

        if (freeBytes.Value < TenGigabytes)
        {
            return new DiagnosticCheckLine(
                "disk_space",
                "Free disk space",
                "Dung lượng ổ đĩa trống",
                DiagnosticCheckStatus.Warning,
                string.Create(CultureInfo.InvariantCulture, $"Free disk space is getting low ({freeGb:F1} GB)."),
                string.Create(CultureInfo.InvariantCulture, $"Dung lượng trống hơi thấp ({freeGb:F1} GB)."),
                "DISK_SPACE_WARN",
                "g12");
        }

        return new DiagnosticCheckLine(
            "disk_space",
            "Free disk space",
            "Dung lượng ổ đĩa trống",
            DiagnosticCheckStatus.Passed,
            string.Create(CultureInfo.InvariantCulture, $"{freeGb:F1} GB free."),
            string.Create(CultureInfo.InvariantCulture, $"Còn trống {freeGb:F1} GB."));
    }

    private static DiagnosticCheckLine EvaluateLastBackup(bool available, DateTimeOffset? lastBackupUtc, DateTimeOffset nowUtc)
    {
        if (!available)
        {
            return new DiagnosticCheckLine(
                "last_backup",
                "Age of last backup",
                "Tuổi bản sao lưu gần nhất",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not check backups.",
                "Không thể kiểm tra bản sao lưu.");
        }

        if (lastBackupUtc is null)
        {
            return new DiagnosticCheckLine(
                "last_backup",
                "Age of last backup",
                "Tuổi bản sao lưu gần nhất",
                DiagnosticCheckStatus.Warning,
                "No backup found yet.",
                "Chưa có bản sao lưu nào.",
                "NO_BACKUP",
                "g18");
        }

        var age = nowUtc - lastBackupUtc.Value;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        if (age <= TimeSpan.FromHours(24))
        {
            var hours = Math.Max(0, (int)Math.Floor(age.TotalHours));
            return new DiagnosticCheckLine(
                "last_backup",
                "Age of last backup",
                "Tuổi bản sao lưu gần nhất",
                DiagnosticCheckStatus.Passed,
                $"Last backup was {hours}h ago.",
                $"Bản sao lưu gần nhất cách đây {hours} giờ.");
        }

        var days = Math.Max(1, (int)Math.Floor(age.TotalDays));
        if (age <= TimeSpan.FromDays(7))
        {
            return new DiagnosticCheckLine(
                "last_backup",
                "Age of last backup",
                "Tuổi bản sao lưu gần nhất",
                DiagnosticCheckStatus.Warning,
                $"Last backup was {days}d ago.",
                $"Bản sao lưu gần nhất cách đây {days} ngày.",
                "BACKUP_STALE",
                "g18");
        }

        return new DiagnosticCheckLine(
            "last_backup",
            "Age of last backup",
            "Tuổi bản sao lưu gần nhất",
            DiagnosticCheckStatus.Failed,
            $"Last backup is {days}d old (> 7 days).",
            $"Bản sao lưu gần nhất đã quá {days} ngày (> 7 ngày).",
            "BACKUP_OLD",
            "g18");
    }

    private static DiagnosticCheckLine EvaluateSeasons(IReadOnlyList<HostSeasonState>? seasons)
    {
        if (seasons is null)
        {
            return new DiagnosticCheckLine(
                "seasons",
                "Running seasons",
                "Các season đang chạy",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not check running seasons.",
                "Không thể kiểm tra các season đang chạy.");
        }

        var enabled = seasons.Where(s => s.Enabled).ToList();
        if (enabled.Count == 0)
        {
            return new DiagnosticCheckLine(
                "seasons",
                "Running seasons",
                "Các season đang chạy",
                DiagnosticCheckStatus.Warning,
                "No season is enabled.",
                "Chưa có season nào được bật.",
                "NO_SEASON_ENABLED",
                "g02");
        }

        var running = enabled.Where(s => s.Running).Select(s => s.Season).ToList();
        var stopped = enabled.Where(s => !s.Running).Select(s => s.Season).ToList();
        if (stopped.Count > 0)
        {
            return new DiagnosticCheckLine(
                "seasons",
                "Running seasons",
                "Các season đang chạy",
                DiagnosticCheckStatus.Failed,
                $"Enabled but not running: {string.Join(", ", stopped)} (running: {(running.Count == 0 ? "none" : string.Join(", ", running))}).",
                $"Đã bật nhưng chưa chạy: {string.Join(", ", stopped)} (đang chạy: {(running.Count == 0 ? "không có" : string.Join(", ", running))}).",
                "SEASON_NOT_RUNNING",
                "g07");
        }

        return new DiagnosticCheckLine(
            "seasons",
            "Running seasons",
            "Các season đang chạy",
            DiagnosticCheckStatus.Passed,
            $"Running: {string.Join(", ", running)}.",
            $"Đang chạy: {string.Join(", ", running)}.");
    }

    private static DiagnosticCheckLine EvaluateVersion(string? currentVersion, bool latestKnown, string? latestVersion)
    {
        if (!latestKnown || string.IsNullOrWhiteSpace(currentVersion) || string.IsNullOrWhiteSpace(latestVersion))
        {
            return new DiagnosticCheckLine(
                "version",
                "Server version",
                "Phiên bản server",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not check latest version.",
                "Không thể kiểm tra phiên bản mới nhất.");
        }

        if (!TryParseNumericVersion(currentVersion, out var cur, out var curPre)
            || !TryParseNumericVersion(latestVersion, out var lat, out var latPre))
        {
            return new DiagnosticCheckLine(
                "version",
                "Server version",
                "Phiên bản server",
                DiagnosticCheckStatus.CouldNotRun,
                "Could not check latest version.",
                "Không thể kiểm tra phiên bản mới nhất.");
        }

        var isBehind = cur < lat || (cur == lat && curPre && !latPre);
        if (isBehind)
        {
            return new DiagnosticCheckLine(
                "version",
                "Server version",
                "Phiên bản server",
                DiagnosticCheckStatus.Warning,
                $"Version behind: {currentVersion.Trim()} (latest {latestVersion.Trim()}).",
                $"Phiên bản đang cũ: {currentVersion.Trim()} (mới nhất {latestVersion.Trim()}).",
                "VERSION_BEHIND",
                "g25");
        }

        return new DiagnosticCheckLine(
            "version",
            "Server version",
            "Phiên bản server",
            DiagnosticCheckStatus.Passed,
            $"Up to date ({currentVersion.Trim()}).",
            $"Đã cập nhật mới nhất ({currentVersion.Trim()}).");
    }

    private static bool TryParseNumericVersion(string raw, out Version parsed, out bool isPrerelease)
    {
        var clean = raw.Trim().TrimStart('v', 'V');
        isPrerelease = false;
        var dash = clean.IndexOf('-');
        if (dash >= 0)
        {
            isPrerelease = true;
            clean = clean[..dash];
        }

        if (!Version.TryParse(clean, out var v))
        {
            parsed = new Version(0, 0, 0, 0);
            return false;
        }

        parsed = new Version(
            v.Major,
            v.Minor,
            v.Build >= 0 ? v.Build : 0,
            v.Revision >= 0 ? v.Revision : 0);
        return true;
    }

    internal static (bool BackupCheckAvailable, DateTimeOffset? LastBackupUtc) ResolveBackupProbe(BackupInfo? lastBackup)
    {
        if (lastBackup is null)
        {
            return (true, null);
        }

        var parsed = TryParseSydneyTimestamp(lastBackup.CreatedSydney);
        return (parsed is not null, parsed);
    }

    internal static DateTimeOffset? TryParseSydneyTimestamp(string? createdSydney, string? _ = null)
    {
        if (string.IsNullOrWhiteSpace(createdSydney))
        {
            return null;
        }

        var trimmed = createdSydney.Trim();
        if (DateTime.TryParseExact(
            trimmed,
            "yyyy-MM-dd HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var sydneyLocal))
        {
            try
            {
                var tz = HostSettings.ResolveTimeZone("Australia/Sydney");
                var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(sydneyLocal, DateTimeKind.Unspecified), tz);
                return new DateTimeOffset(utc, TimeSpan.Zero);
            }
            catch (TimeZoneNotFoundException)
            {
                return new DateTimeOffset(DateTime.SpecifyKind(sydneyLocal, DateTimeKind.Utc), TimeSpan.Zero);
            }
        }

        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
        {
            return dto;
        }

        return null;
    }

    private static string BuildRedactedPayloadJson(IReadOnlyList<DiagnosticCheckLine> checks, int score, bool isMeasured)
    {
        var payload = new
        {
            schemaVersion = 1,
            redacted = true,
            isMeasured,
            healthScore = score,
            checks = checks.ToDictionary(c => c.Key, c => c.Status.ToString()),
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        var bytes = Encoding.UTF8.GetByteCount(json);
        return bytes <= 10240 ? json : json[..Math.Min(json.Length, 4096)];
    }
}
