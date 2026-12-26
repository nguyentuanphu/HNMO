// <copyright file="HubStatisticsService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Counts the numbers of the statistics page of the HNMO developer's hub (i346). Every season's program counts for itself
/// and keeps its days in the save folder; the main program sends one report for all seasons every two days.
/// </summary>
internal sealed class HubStatisticsService : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FirstReportWait = TimeSpan.FromMinutes(30);
    private const int TicksPerSave = 10;

    private readonly ILogger<HubStatisticsService> _logger;
    private readonly Func<bool> _isPrimaryHub;
    private readonly DateTime _startedUtc;
    private readonly string _saveDirectory;
    private readonly string _season;

    /// <summary>Initializes a new instance of the <see cref="HubStatisticsService"/> class.</summary>
    /// <param name="logger">The logger.</param>
    public HubStatisticsService(ILogger<HubStatisticsService> logger)
        : this(
            logger,
            Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? AppContext.BaseDirectory,
            HnmoSeasonInstance.Current,
            () => HnmoSeasonInstance.IsPrimaryHubInstance(HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))),
            DateTime.UtcNow)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HubStatisticsService"/> class for tests.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="season">The season of this program.</param>
    /// <param name="isPrimaryHub">Whether this program reports for the folder.</param>
    /// <param name="startedUtc">When this program started.</param>
    internal HubStatisticsService(ILogger<HubStatisticsService> logger, string saveDirectory, string season, Func<bool> isPrimaryHub, DateTime startedUtc)
    {
        this._logger = logger;
        this._saveDirectory = saveDirectory;
        this._season = season;
        this._isPrimaryHub = isPrimaryHub;
        this._startedUtc = startedUtc;
    }

    /// <summary>Adds what was counted to the season's file.</summary>
    /// <param name="nowUtc">The time now.</param>
    internal void Save(DateTime nowUtc) => HubStatisticsStore.Add(this._saveDirectory, this._season, HubStatistics.Take(), nowUtc);

    /// <summary>Sends the report when it is due and this is the main program.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The hub's answer; none: nothing was due or there is nothing to report.</returns>
    internal async Task<HubStatisticsAnswer?> ReportIfDueAsync(DateTime nowUtc, HttpClient? client = null)
    {
        if (!DeveloperHub.IsStatisticsDue(nowUtc) || !this._isPrimaryHub())
        {
            return null;
        }

        var last = DeveloperHub.ReadState().LastStatisticsUtc;
        var seasons = HubStatisticsStore.BuildSeasons(this._saveDirectory, last, nowUtc);
        if (seasons.Count == 0)
        {
            return null;
        }

        var backup = NewestBackup(this._saveDirectory);
        var answer = await DeveloperHub.SendStatisticsAsync(
            new JsonObject
            {
                ["os"] = OsName(),
                ["uptimeSeconds"] = (long)Math.Max(0, (nowUtc - this._startedUtc).TotalSeconds),
                ["crashes"] = CrashWatchStore.ListIncidents(this._saveDirectory).Count(i => last is null || i.OccurredAtUtc.UtcDateTime > last),
                ["restarts"] = HubStatisticsStore.CountRestarts(this._saveDirectory, this._season, last),
                ["backupOk"] = backup is { } made && nowUtc - made <= TimeSpan.FromDays(2),
                ["backupAt"] = backup?.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                ["seasons"] = seasons,
            },
            nowUtc,
            client).ConfigureAwait(false);
        if (answer.Sent && !answer.Ok)
        {
            this._logger.LogInformation("HNMO developer hub: the statistics report wasn't taken ({Status}); it is tried again later.", answer.StatusCode);
        }

        return answer;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (DeveloperHub.Url.Length == 0 || DeveloperHub.IsTestHost)
        {
            return;
        }

        await Task.Yield();
        this.Try(() => HubStatisticsStore.NoteStart(this._saveDirectory, this._season, this._startedUtc));
        HubStatistics.Start();
        try
        {
            for (var ticks = 1; ; ticks++)
            {
                await Task.Delay(Tick, stoppingToken).ConfigureAwait(false);
                var now = DateTime.UtcNow;
                this.Try(() => HubStatistics.NoteOnline(LicensedPlayerLimit.Count, LicensedPlayerLimit.TotalCount, now));
                if (ticks % TicksPerSave != 0)
                {
                    continue;
                }

                this.Try(() => this.Save(now));
                if (now - this._startedUtc >= FirstReportWait)
                {
                    try
                    {
                        await this.ReportIfDueAsync(now).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        this._logger.LogWarning(ex, "HNMO developer hub: the statistics report wasn't sent.");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
        finally
        {
            this.Try(() => this.Save(DateTime.UtcNow));
            HubStatistics.Stop();
        }
    }

    /// <summary>The system as the hub knows it: a name and a version, nothing which tells computers apart.</summary>
    /// <returns>For example <c>Windows 10.0.26100</c>.</returns>
    internal static string OsName()
    {
        var name = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsLinux() ? "Linux" : "FreeBSD";
        var version = Environment.OSVersion.Version;
        return $"{name} {version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
    }

    private static DateTime? NewestBackup(string saveDirectory)
    {
        try
        {
            var folder = new DirectoryInfo(Path.Combine(saveDirectory, "backups"));
            return folder.Exists
                ? folder.EnumerateFiles("*.zip").Where(file => file.Length > 0).Select(file => (DateTime?)file.LastWriteTimeUtc).Max()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Statistics never disturb the game.
            this._logger.LogDebug(ex, "HNMO statistics: a step failed.");
        }
    }
}
