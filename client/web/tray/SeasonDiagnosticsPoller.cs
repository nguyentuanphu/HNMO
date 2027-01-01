// <copyright file="SeasonDiagnosticsPoller.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HNMO.Tray;

/// <summary>The figures a season's server measured about itself.</summary>
/// <param name="Players">The players in the game.</param>
/// <param name="OfflinePlayers">The characters which play on while their player is offline.</param>
/// <param name="Bots">The bots in the game.</param>
/// <param name="ActiveMaps">The maps with at least one of these characters.</param>
/// <param name="CpuPercent">The share of this computer's processor time.</param>
/// <param name="RamMb">The memory in megabytes.</param>
/// <param name="BytesInPerSec">Optional inbound network bytes per second.</param>
/// <param name="BytesOutPerSec">Optional outbound network bytes per second.</param>
/// <param name="BotMsPerSec">Optional busy time (including waiting) per second spent on bots.</param>
/// <param name="MonsterMsPerSec">Optional busy time (including waiting) per second spent on monsters.</param>
/// <param name="PlayerMsPerSec">Optional busy time (including waiting) per second spent on offline players.</param>
/// <param name="DbSaveMsPerSec">Optional busy time (including waiting) per second spent saving.</param>
internal sealed record SeasonMeasurement(
    int Players,
    int OfflinePlayers,
    int Bots,
    int ActiveMaps,
    double CpuPercent,
    long RamMb,
    long? BytesInPerSec = null,
    long? BytesOutPerSec = null,
    double? BotMsPerSec = null,
    double? MonsterMsPerSec = null,
    double? PlayerMsPerSec = null,
    double? DbSaveMsPerSec = null);

/// <summary>The state of a season.</summary>
/// <param name="Running">Whether its server program runs.</param>
/// <param name="Measured">Its figures, or <see langword="null"/> if it didn't answer.</param>
internal sealed record SeasonDiagnosticsSnapshot(bool Running, SeasonMeasurement? Measured);

/// <summary>
/// Asks for the figures of the seasons whose panel is open, every 2.5 seconds; it asks nothing while all panels are closed.
/// </summary>
internal sealed class SeasonDiagnosticsPoller
{
    /// <summary>The path on the web program, which answers only with the host token.</summary>
    public const string Path = "/api/control/host-window/season-diagnostics";

    /// <summary>The time between two questions.</summary>
    public const int DefaultPollIntervalMs = 2500;

    private readonly HashSet<string> _expandedRealms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _latestText = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, Task<SeasonDiagnosticsSnapshot?>> _fetcher;
    private bool _polling;

    public SeasonDiagnosticsPoller(Func<string, CancellationToken, Task<SeasonDiagnosticsSnapshot?>> fetcher)
    {
        this._fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
    }

    public bool HasExpandedRealms => this._expandedRealms.Count > 0;

    public bool IsExpanded(string realmKey)
        => !string.IsNullOrWhiteSpace(realmKey) && this._expandedRealms.Contains(realmKey);

    public string? GetDisplayText(string realmKey)
        => this._latestText.TryGetValue(realmKey, out var text) ? text : null;

    public void SetExpanded(string realmKey, bool expanded)
    {
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return;
        }

        if (expanded)
        {
            this._expandedRealms.Add(realmKey);
        }
        else
        {
            this._expandedRealms.Remove(realmKey);
            this._latestText.Remove(realmKey); // opened again, it must not show old figures as if they were new
        }
    }

    /// <summary>Asks once for every open panel; a call while another one still waits for its answers does nothing.</summary>
    /// <param name="language">The language of the window.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new texts by season.</returns>
    public async Task<IReadOnlyDictionary<string, string>> PollExpandedOnceAsync(
        string language,
        CancellationToken cancellationToken = default)
    {
        var updated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (this._polling)
        {
            return updated;
        }

        this._polling = true;
        try
        {
            foreach (string realm in this._expandedRealms.ToArray())
            {
                if (!this.IsExpanded(realm))
                {
                    continue;
                }

                SeasonDiagnosticsSnapshot? snapshot;
                try
                {
                    snapshot = await this._fetcher(realm, cancellationToken).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    snapshot = null;
                }

                if (this.IsExpanded(realm))
                {
                    updated[realm] = this._latestText[realm] = Format(snapshot, language);
                }
            }
        }
        finally
        {
            this._polling = false;
        }

        return updated;
    }

    /// <summary>Reads the answer. A figure which is missing makes the whole measurement unknown, never a zero.</summary>
    /// <param name="element">The answer.</param>
    /// <returns>The state, or <see langword="null"/> if it isn't one.</returns>
    public static SeasonDiagnosticsSnapshot? ParseSnapshot(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("running", out var running)
            || running.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return null;
        }

        SeasonMeasurement? measurement = null;
        if (element.TryGetProperty("measured", out var measured)
            && measured.ValueKind == JsonValueKind.Object
            && Number(measured, "players") is { } players
            && Number(measured, "offlinePlayers") is { } offlinePlayers
            && Number(measured, "bots") is { } bots
            && Number(measured, "activeMaps") is { } activeMaps
            && Number(measured, "cpuPercent") is { } cpuPercent
            && Number(measured, "ramMb") is { } ramMb)
        {
            long? bytesIn = Number(measured, "bytesInPerSec") is { } bi ? (long)bi : null;
            long? bytesOut = Number(measured, "bytesOutPerSec") is { } bo ? (long)bo : null;
            double? botMs = Number(measured, "botMsPerSec");
            double? monsterMs = Number(measured, "monsterMsPerSec");
            double? playerMs = Number(measured, "playerMsPerSec");
            double? dbSaveMs = Number(measured, "dbSaveMsPerSec");
            measurement = new SeasonMeasurement(
                (int)players,
                (int)offlinePlayers,
                (int)bots,
                (int)activeMaps,
                cpuPercent,
                (long)ramMb,
                bytesIn,
                bytesOut,
                botMs,
                monsterMs,
                playerMs,
                dbSaveMs);
        }

        return new SeasonDiagnosticsSnapshot(running.GetBoolean(), measurement);
    }

    /// <summary>Gets the text of a season's panel.</summary>
    /// <param name="snapshot">The state, or <see langword="null"/> if HNMO didn't answer.</param>
    /// <param name="language">The language.</param>
    /// <returns>The text.</returns>
    public static string Format(SeasonDiagnosticsSnapshot? snapshot, string language)
    {
        bool vi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        if (snapshot is null)
        {
            return vi ? "Chưa có số liệu: HNMO chưa trả lời." : "No figures: HNMO doesn't answer yet.";
        }

        if (!snapshot.Running)
        {
            return vi ? "Đang dừng." : "Stopped.";
        }

        if (snapshot.Measured is not { } m)
        {
            return vi ? "Đang chạy, chưa có số liệu." : "Running, no figures yet.";
        }

        string baseText = vi
            ? FormattableString.Invariant($"Đang chạy · {m.Players} người chơi · {m.OfflinePlayers} chơi ngoại tuyến · {m.Bots} bot · {m.ActiveMaps} bản đồ có nhân vật{Environment.NewLine}Chương trình server của season này: CPU {m.CpuPercent:0.0}% của máy này · RAM {m.RamMb} MB")
            : FormattableString.Invariant($"Running · {m.Players} players · {m.OfflinePlayers} playing offline · {m.Bots} bots · {m.ActiveMaps} maps with characters{Environment.NewLine}This season's server program: CPU {m.CpuPercent:0.0}% of this computer · RAM {m.RamMb} MB");

        if (m.BotMsPerSec is { } botMs
            && m.MonsterMsPerSec is { } monsterMs
            && m.DbSaveMsPerSec is { } dbSaveMs
            && m.BytesInPerSec is { } bytesIn
            && m.BytesOutPerSec is { } bytesOut)
        {
            string costLine = vi
                ? FormattableString.Invariant($"Thời gian bận mỗi giây: Bot {botMs:0.0} ms · Quái {monsterMs:0.0} ms · Lưu {dbSaveMs:0.0} ms · Mạng {FormatRate(bytesIn)} vào / {FormatRate(bytesOut)} ra")
                : FormattableString.Invariant($"Busy time per second: Bots {botMs:0.0} ms · Monsters {monsterMs:0.0} ms · Saving {dbSaveMs:0.0} ms · Network {FormatRate(bytesIn)} in / {FormatRate(bytesOut)} out");
            return baseText + Environment.NewLine + costLine;
        }

        return baseText;
    }

    private static string FormatRate(long bytesPerSec)
    {
        if (bytesPerSec >= 1024 * 1024)
        {
            return FormattableString.Invariant($"{bytesPerSec / (1024.0 * 1024.0):0.0} MB/s");
        }

        if (bytesPerSec >= 1024)
        {
            return FormattableString.Invariant($"{bytesPerSec / 1024.0:0.0} KB/s");
        }

        return FormattableString.Invariant($"{Math.Max(0, bytesPerSec)} B/s");
    }

    private static double? Number(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;
}
